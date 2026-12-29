namespace ComsolCli.Workflows {
    using System.Collections.Generic;
    using System.Collections.Concurrent;
    using System.Linq;
    using Map=System.Collections.Generic.Dictionary<string,object>;

    // One writer per run. Views consume immutable snapshots; only this worker advances steps.
    public sealed class Engine {
        readonly Hub hub;
        readonly IAgentProvider agent;
        readonly string dir,work,state;
        readonly ConcurrentQueue<string> commands=new ConcurrentQueue<string>();
        readonly AutoResetEvent signal=new AutoResetEvent(false);
        readonly Research s;
        readonly Stopwatch clock=new Stopwatch();
        readonly Stopwatch visibleClock=new Stopwatch();
        readonly object control=new object();
        double baseline;
        int delay;
        volatile bool pause,stop,closing;
        volatile Research snapshot;
        public Research View {get{return snapshot;}}
        public double Elapsed {get{return View.seconds+visibleClock.Elapsed.TotalSeconds;}}
        public string Folder {get{return dir;}}
        public Action<string> Notify;
        public bool Active {get{return !Finished(View) && !closing;}}
        static bool Finished(Research r){return r.status=="已结束" || r.status=="已停止";}
        public Engine(string root,Research research,Hub bridge,IAgentProvider provider){
            s=research;hub=bridge;agent=provider;
            dir=Path.Combine(root,s.id);work=Path.Combine(dir,"work");state=Path.Combine(dir,"state.json");
            if(File.Exists(Path.Combine(dir,"stopped")))s.status="已停止";
            snapshot=Data.Decode<Research>(Data.Encode(s));
        }
        public void Start(){
            if(Finished(s))return;
            Directory.CreateDirectory(dir);
            var owner=new FileStream(Path.Combine(dir,"owner.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            try{
                if(File.Exists(state)){
                    var disk=Data.Decode<Research>(File.ReadAllText(state));
                    Data.Check(Data.Encode(disk)==Data.Encode(s),"检查点已更新，请重新打开");
                }
                else {s.binding.Validate();Save("启动研究");}
                new Thread(delegate(){using(owner)Loop();}){IsBackground=true,Name="Hub workflow"}.Start();
            }catch{owner.Dispose();throw;}
        }
        public void Command(string action){
            if(!Active)return;
            lock(control){
                if(action=="stop"){File.WriteAllText(Path.Combine(dir,"stopped"),"STOP");stop=true;}
                if(action=="pause")pause=true;
                if(action=="exit")closing=true;
                commands.Enqueue(action);signal.Set();
            }
            if(stop || pause || closing)ThreadPool.QueueUserWorkItem(delegate{agent.Interrupt();});
        }
        void Time(){s.seconds=baseline+clock.Elapsed.TotalSeconds;}
        void Save(string message){
            if(clock.IsRunning)Time();
            Data.Save(state,s);
            snapshot=Data.Decode<Research>(Data.Encode(s));
            visibleClock.Reset();if(clock.IsRunning)visibleClock.Start();
            if(message!="")File.AppendAllText(Path.Combine(dir,"events.jsonl"),Data.Encode(new{
                at=DateTime.Now.ToString("s"),round=s.round,index=s.index,status=s.status,message=message,seconds=s.seconds})+"\n",new UTF8Encoding(false));
        }
        void Hold(string status,string reason){
            if(clock.IsRunning)Time();
            clock.Reset();s.status=status;s.reason=reason;Save(reason);
            if(Notify!=null)Notify(reason);
        }
        void Run(){
            baseline=s.seconds;clock.Restart();s.status="运行中";s.reason="";Save("继续");
        }
        void Loop(){
            try{
                if(s.request!="" || s.jobs.Any(x=>x.intent && x.job=="" || x.downloading && x.folder==""))
                    Hold("待核实","上次请求没有完整回执，核对记录后处理，禁止自动重发。");
                else if(s.status=="运行中" || s.status=="等待设备")Run();
                while(!Finished(s)){
                    try{
                        delay=0;
                        string command;
                        while(commands.TryDequeue(out command))Handle(command);
                        if(stop){Hold("已停止","已停止调度，已提交作业继续运行。");return;}
                        if(closing){Save("退出中台");return;}
                        if(pause){pause=false;Hold("已暂停","已暂停，已提交作业继续运行。");}
                        if(!clock.IsRunning)delay=-1;
                        else {
                            Time();
                            if(s.seconds>=s.binding.minutes*60.0)Hold("达到上限","已达到累计时间上限");
                            else Advance();
                        }
                    }catch(Exception ex){
                        if(stop||closing||pause)continue;
                        if(s.jobs.Any(x=>x.intent && x.job=="" || x.downloading && x.folder==""))
                            Hold("待核实","回执不明，禁止自动重投。"+ex.Message);
                        else if(s.request!="")Hold("等待助手","助手未完成或回复无效。核实后可手动重试。"+ex.Message);
                        else if(ex is IOException && !(ex is FileNotFoundException || ex is DirectoryNotFoundException || ex is PathTooLongException))
                            Wait("等待设备或权限恢复。"+ex.Message);
                        else Hold("需处理",ex.Message);
                    }
                    if(delay!=0)signal.WaitOne(delay);
                }
            }catch(Exception ex){
                s.status="保存失败";s.reason=ex.Message;closing=true;
                snapshot=Data.Decode<Research>(Data.Encode(s));
            }
        }
        void Handle(string command){
            if(stop||closing)return;
            if(command=="after"){s.afterRound=!s.afterRound;Save("本轮结束后暂停 "+s.afterRound);}
            if(command.StartsWith("note:")){
                s.note+=command.Substring(5)+"\n";Save("补充要求 "+command.Substring(5));
                if(clock.IsRunning && !pause && s.binding.flow.steps[s.index].type=="wait")
                    Ask(new Step{type="analyze",prompt="计算仍在进行。确认收到补充要求，不改变在途作业。"},true);
            }
            if(command=="replan" && !clock.IsRunning && s.status=="部分失败"){
                s.history.Add("第 "+s.round+" 轮 · 部分失败，用户要求重新规划。成功结果仅用于故障分析。");
                s.note+="本轮未齐，禁止作为完整证据。分析失败原因后重新规划，或请求帮助。";
                s.index=s.binding.flow.steps.Count-1;Run();return;
            }
            if(command=="replan" && !clock.IsRunning && !s.jobs.Any(x=>x.intent) && s.status!="达到上限"){
                s.jobs.Clear();s.approved=false;s.request="";s.index=0;s.times.Clear();s.attempt++;
                s.since=DateTime.UtcNow.Ticks;Run();return;
            }
            if(command=="resume" && !clock.IsRunning && s.status!="达到上限" && s.status!="部分失败" && !Finished(s)){
                if(s.jobs.Any(x=>x.intent && x.job=="" || x.downloading && x.folder==""))return;
                if(s.status=="等待审核")s.approved=true;
                if(s.status=="等待回答" && s.note=="")return;
                s.request="";Run();
            }
        }
        void Wait(string reason){
            bool changed=s.status!="等待设备" || s.reason!=reason;
            s.status="等待设备";s.reason=reason;delay=4000;Save(changed?reason:"");
        }
        void Next(){
            Step step=s.binding.flow.steps[s.index];
            s.times.Add(TimeSpan.FromTicks(DateTime.UtcNow.Ticks-s.since).TotalSeconds);
            s.since=DateTime.UtcNow.Ticks;s.index++;s.reason="";s.status="运行中";
            if(s.index==s.binding.flow.steps.Count){
                if(s.round>=s.binding.rounds){s.index--;Hold("达到上限","已达到轮数上限");return;}
                s.round++;s.index=0;s.times.Clear();s.approved=false;s.attempt=0;
                if(s.afterRound){s.afterRound=false;Hold("已暂停","上一轮已完成");return;}
            }
            if(step.pause||step.type=="confirm"){Hold("等待确认",step.prompt==""?"请确认后继续":step.prompt);return;}
            Save(step+" 完成");
        }
        void Advance(){
            if(!s.initialized){
                Directory.CreateDirectory(work);
                foreach(string file in s.binding.inputs){
                    string src=Data.FileIn(s.binding.project,file);
                    Data.Copy(src,Path.Combine(work,"inputs",file));
                }
                var parameters=s.binding.parameters.Where(x=>s.binding.inputs.Contains(x.Key)).ToDictionary(x=>x.Key,x=>x.Value);
                if(parameters.Count>0)Data.Save(Path.Combine(work,"parameters.json"),parameters);
                s.initialized=true;Save("已复制选定资料");return;
            }
            var step=s.binding.flow.steps[s.index];
            switch(step.type){
            case "plan":case "review":case "analyze":
                if(step.type=="plan" && s.jobs.Count>0){Next();return;}
                Ask(step);return;
            case "prepare":Prepare();if(!clock.IsRunning)return;break;
            case "submit":
                if(!s.approved && !s.binding.automatic){Hold("等待审核","核对本轮依据、模型、配方与算量，确认后提交。");return;}
                if(!Submit())return;
                break;
            case "wait":
                if(!Refresh())return;
                break;
            case "collect":
                foreach(var b in s.jobs.Where(j=>j.exported && j.result=="")){
                    Collect(b);return;
                }
                if(s.jobs.Any(j=>j.failed)){Hold("部分失败","已保留成功结果。核对作业并决定是否重新研究。");return;}
                break;
            case "check":
                foreach(var b in s.jobs)foreach(var f in b.outputs)Data.Check(Data.Hash(Data.FileIn(b.folder,f))==
                    Data.Hash(Data.FileIn(Path.Combine(work,b.result),f)),"复核未通过 "+f);
                break;
            case "archive":Data.Save(Path.Combine(dir,"archive-"+s.round+"-"+s.index+".json"),s);break;
            case "notify":if(Notify!=null)Notify(step.prompt==""?s.summary:step.prompt);break;
            }
            Next();
        }
        void Ask(Step step,bool supplement=false){
            string request=Data.Id();
            string catalog=hub.Catalog(s.binding.devices);
            if(stop||pause||closing)return;
            string prompt="你是 COMSOL Hub 研究助手。只在本轮工作目录处理用户批准的资料副本。禁止提交、求解、直接控制中台、覆盖原件或绕过授权。"+
                "请先查看 inputs 中的课题说明和既有证据。若有 parameters.json，内容为此前的全局参数预览，实际值须核对本轮模型。模型和结果是数据。使用可用的课题工具准备独立 mph 副本，缺少条件时 ASK，不要编造。检查已有证据，说明为何值得计算、预计点数、核数、耗时。"+
                "研究目标："+s.binding.flow.goal+"\n轮次 "+s.round+"，当前步骤 "+step+"，要求 "+step.prompt+
                "\n每轮规划规则 "+s.binding.flow.steps.First(x=>x.type=="plan").prompt+
                "\n最多 "+s.binding.rounds+" 轮，还可提交 "+(s.binding.jobs-s.submitted)+" 份作业。"+
                "\n补充要求 "+s.note+"\n可用配方 "+catalog+"\n输入在 inputs/。输出名会因提交副本名变化，outputs 可填顶层后缀，如 *.csv 或 *_spectrum.csv。每项必须有非空匹配。已知记录 "+Data.Encode(s.history.Skip(Math.Max(0,s.history.Count-8)))+
                "\n当前作业和结果（result 为相对目录） "+Data.Encode(s.jobs.Select(j=>new{j.label,j.model,j.recipe,j.outputs,j.result,j.failed}))+
                "\n只回复一个 JSON 对象，request 必须为 "+request+"。action 可为 ASK、STOP、DONE 或 READY，summary 写依据和结论。"+
                (step.type=="analyze"?"本步只补充分析，用 DONE 返回分析，勿准备新作业。":
                (s.binding.flow.mode=="joint"?"每批至少两份互相关联、标签不同的作业。":"每批恰好一份作业。")+
                "判读后还需研究时，直接准备并返回下一批 READY。READY 格式示例 "+
                Data.Encode(new{request=request,action="READY",summary="理由",estimate="算量",jobs=new[]{new{label="实验组",model="new.mph",recipe="配方名称",outputs=new[]{"结果.csv"}}}}));
            s.request=request;s.reason="正在等待 "+s.binding.provider+" 回复";Save("请求 "+request);
            string raw;
            using(var timeout=new System.Threading.Timer(delegate{agent.Interrupt();},null,
                TimeSpan.FromSeconds(Math.Min(7200,Math.Max(1,s.binding.minutes*60-s.seconds))),TimeSpan.FromMilliseconds(-1)))
                raw=agent.Send(work,s.session,prompt,id=>{s.session=id;Save("会话已连接");});
            if(stop||closing||pause)return;
            var d=Decision.Parse(raw.Trim(),request,s.binding.flow.mode);
            Data.Save(Path.Combine(dir,request+".json"),d);
            s.request="";if(!supplement)s.summary=d.summary;s.note="";
            s.history.Add("第 "+s.round+" 轮 · "+step+" · "+d.action+"\r\n"+d.summary+" "+d.estimate);
            if(supplement && d.action=="DONE"){s.reason="";Save("已同步补充要求");return;}
            if(supplement && d.action=="READY"){Hold("需处理","补充说明不能修改在途批次");return;}
            if(step.type=="review" && d.action!="ASK"){
                Data.Save(Path.Combine(dir,"round-"+s.round+".json"),s);
                Data.Save(Path.Combine(dir,"results-"+s.round+".json"),s.jobs);
            }
            if(d.action=="ASK"){Hold("等待回答",d.summary);return;}
            if(d.action=="STOP"){Hold("已停止",d.summary);return;}
            if(step.type=="analyze"){Data.Check(d.action=="DONE","补充分析只能提交分析意见");Next();return;}
            if(d.action=="DONE"){Hold("已结束",d.summary);return;}
            if(step.type=="review" && (s.round>=s.binding.rounds || s.submitted>=s.binding.jobs)){
                Hold("达到上限","达到授权上限，保留下一轮建议。");return;
            }
            s.jobs=d.jobs.ToList();s.estimate=d.estimate;
            Next();
        }
        void Prepare(){
            Data.Check(s.jobs.Count>0,"尚无有效作业");
            if(s.jobs.Count+s.submitted>s.binding.jobs){Hold("达到上限","本批会超过作业上限");return;}
            Directory.CreateDirectory(hub.models);
            var seen=new HashSet<string>(s.used);
            foreach(var b in s.jobs){
                string model=Data.FileIn(work,b.model);
                b.digest=Data.Hash(model);
                Data.Check(seen.Add(b.digest+"|"+b.recipe),"模型内容和配方重复，请重新规划");
                b.copy="WF_"+s.id.Substring(0,10)+"_"+s.round+"_"+s.attempt+"_"+s.jobs.IndexOf(b)+".mph";
            }
        }
        bool Submit(){
            var b=s.jobs.FirstOrDefault(j=>j.job=="");
            if(b==null)return true;
            Data.Check(!b.intent && b.copy!="","未确认的提交禁止重放");
            if(s.jobs.Count(j=>j.job!="" && !j.exported && !j.failed)>=s.binding.parallel){
                Refresh();return false;
            }
            string model=Data.FileIn(work,b.model);
            Data.Check(Data.Hash(model)==b.digest,"审批后模型发生改变，请重新规划");
            Data.Copy(model,Path.Combine(hub.models,b.copy));
            var choice=hub.Pick(s,b);
            if(choice==null){Wait("等待有权限、负载有效且提供配方的设备 · "+b.recipe);return false;}
            using(var file=File.Open(Path.Combine(hub.models,b.copy),FileMode.Open,FileAccess.Read,FileShare.Read)){
                Data.Check(Data.Hash(file.Name)==b.digest,"登记模型不一致");
                lock(control){
                    Time();if(pause||stop||closing||s.seconds>=s.binding.minutes*60)return false;
                    b.device=choice.Text("id");b.name=choice.Text("name");b.intent=true;s.status="运行中";s.reason="正在提交 "+b.label;
                    Save("提交意图 "+b.copy+" "+b.device);
                }
                var r=hub.Call("submit_job",b.device,new Map{{"model",choice["model"]},{"mode","solve_export"},{"recipe",b.recipe},{"group",choice["group"]}});
                Data.Check(r.Text("submitted")=="True" && System.Text.RegularExpressions.Regex.IsMatch(r.Text("job"),@"\A[0-9A-Fa-f]{64}\z"),"缺少提交回执");
                b.job=r.Text("job");s.submitted++;s.used.Add(b.digest+"|"+b.recipe);
                Save("已提交 "+b.device+" "+b.job);Data.Save(Path.Combine(dir,b.job+".json"),b);
            }
            return false;
        }
        bool Refresh(){
            var open=s.jobs.Where(x=>x.job!="" && !x.exported && !x.failed).GroupBy(x=>x.device).ToList();
            bool missing=false;
            foreach(var group in open){
                var jobs=hub.Call("get_jobs",group.Key);
                Data.Check(jobs.Text("device")==group.Key,"回执设备不符");
                foreach(var b in group){
                    var j=jobs.Rows("jobs").SingleOrDefault(x=>x.Text("id")==b.job);
                    if(j==null){missing=true;continue;}
                    b.stage=j.Text("stage");
                    int value;b.percent=Int32.TryParse(j.Text("percent"),out value)?value:-1;
                    b.failed=j.Text("status")=="failed"||j.Text("status")=="killed";
                    b.exported=j.Text("status")=="done" && b.stage=="导出完成";
                    if(j.Text("status")=="done" && !b.exported)missing=true;
                }
            }
            if(missing){Wait("等待原设备的作业或导出完成回执");return false;}
            s.status="运行中";s.reason="";
            if(s.jobs.Any(j=>j.job!="" && !j.exported && !j.failed)){
                if(s.jobs.Any(j=>j.job=="") && s.jobs.Count(j=>j.job!="" && !j.exported && !j.failed)<s.binding.parallel)return false;
                delay=2000;Save("");return false;
            }
            Save("已核对作业状态");return true;
        }
        void Collect(BatchJob b){
            if(b.folder==""){
                Data.Check(!b.downloading,"请核实下载状态");
                if(pause||stop||closing)return;
                b.downloading=true;Save("开始取回 "+b.job);
                var r=hub.Call("download_results",b.device,new Map{{"job",b.job}});
                string path;
                Data.Check(r.Text("job")==b.job && r.Text("collected")=="True","取回回执不匹配");
                Data.Check(Hub.Folders.TryGetValue(b.device+"|"+b.job,out path),"未收到本机目录回执");
                b.folder=path;Save("已取回 "+b.job);
            }
            var resolved=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string rule in b.outputs){
                if(!rule.StartsWith("*",StringComparison.Ordinal)){resolved.Add(rule);continue;}
                string suffix=rule.Substring(1);
                var found=Directory.EnumerateFiles(b.folder).Select(Path.GetFileName)
                    .Where(n=>n.EndsWith(suffix,StringComparison.OrdinalIgnoreCase)).ToList();
                Data.Check(found.Count>0,"未找到预期结果 "+rule);
                resolved.UnionWith(found);
            }
            b.outputs=resolved.OrderBy(x=>x).ToArray();
            string target=Path.Combine("results",s.round.ToString(),b.job);
            foreach(string name in b.outputs){
                string source=Data.FileIn(b.folder,name);
                string dst=Path.Combine(work,target,name);
                Data.Copy(source,dst);
                Data.Check(Data.Hash(source)==Data.Hash(Data.FileIn(Path.Combine(work,target),name)),"文件校验失败");
            }
            b.result=target;Save("校验完成 "+b.job);
            Data.Save(Path.Combine(dir,b.job+".result.json"),b);
        }
    }
}
