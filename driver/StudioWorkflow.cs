namespace ComsolCli {
    using System.Collections.Generic;
    using System.Linq;
    using System.Drawing;
    using System.Windows.Forms;
    using ComsolCli.Workflows;
    using Binding=ComsolCli.Workflows.Binding;

    public sealed partial class Terminal {
        public string WorkflowBatch {get;set;}
        sealed partial class Window {
            readonly Panel flows=new Panel {BackColor=Paper,AllowDrop=true};
            readonly List<Engine> engines=new List<Engine>();
            readonly List<string> recoveryErrors=new List<string>();
            Hub bridge;
            string library,runRoot;
            bool flowOpen;
            Action refreshFlow;
            long lastFlow;
            int flowVersion;
            void InitFlows(){
                if(String.IsNullOrEmpty(ui.TransferFolder))return;
                library=Path.Combine(ui.TransferFolder,"workflows");
                runRoot=Path.Combine(library,"runs");
                bridge=new Hub(ui.installation,ui.ModelsPath);
                flows.DragEnter+=delegate(object o,DragEventArgs a){
                    if(a.Data.GetDataPresent(DataFormats.FileDrop))a.Effect=DragDropEffects.Copy;
                };
                flows.DragDrop+=delegate(object o,DragEventArgs a){
                    var paths=a.Data.GetData(DataFormats.FileDrop) as string[];
                    if(paths!=null && paths.Length==1)GuardFlow(()=>ImportFlow(paths[0]));
                };
                if(Directory.Exists(runRoot))foreach(string dir in Directory.GetDirectories(runRoot)){
                    try{
                        var path=Path.Combine(dir,"state.json");if(!File.Exists(path))continue;
                        var s=Data.Decode<Research>(File.ReadAllText(path));
                        Data.Check(s.id==Path.GetFileName(dir),"运行标识不符");
                        s.binding.flow.Validate();AttachFlow(s);
                    }catch(Exception e){recoveryErrors.Add(Path.GetFileName(dir)+"  "+e.Message);}
                }
                ui.workflowBusy=engines.Any(x=>x.Active);
            }
            void AttachFlow(Research s){
                var e=new Engine(runRoot,s,bridge,new DesktopAgent(s.binding.provider));
                e.Notify=message=>{
                    if(IsDisposed || !IsHandleCreated)return;
                    try{BeginInvoke(new Action(delegate{
                        if(tray!=null && tray.Visible)tray.ShowBalloonTip(5000,s.binding.flow.name,message,ToolTipIcon.Info);
                        else if(!flowOpen)status.Text=s.binding.flow.name+" · "+message;
                    }));}catch(InvalidOperationException){}
                };
                e.Start();engines.Add(e);ui.workflowBusy=engines.Any(x=>x.Active);
            }
            void TickFlows(){
                if(Stopwatch.GetTimestamp()-lastFlow<Stopwatch.Frequency/2)return;
                lastFlow=Stopwatch.GetTimestamp();
                ui.workflowBusy=engines.Any(x=>x.Active);
                if(flowOpen && Visible && refreshFlow!=null)GuardFlow(refreshFlow);
            }
            void GuardFlow(Action action){
                try{action();}catch(Exception e){Prompt(this,e.Message,"工作流",MessageBoxButtons.OK,MessageBoxIcon.Information);}
            }
            void Later(Func<Action> task){
                int v=flowVersion;
                ThreadPool.QueueUserWorkItem(delegate{
                    Action result;
                    try{result=task();}catch(Exception e){string msg=e.Message;result=()=>Prompt(this,msg,"工作流");}
                    try{BeginInvoke(new Action(delegate{if(!IsDisposed && v==flowVersion)GuardFlow(result);}));}
                    catch(InvalidOperationException){}
                });
            }
            Button Act(string title,Action action,bool primary=false){
                var b=Tool(title,()=>GuardFlow(action),primary);
                b.Size=new Size(U(30+title.Length*16),U(34));b.Margin=new Padding(0,0,U(7),U(6));b.TabStop=true;return b;
            }
            Label Line(string text,Color color,int height=32){
                var label=Caption(text,color);label.Size=new Size(U(320),U(height));return label;
            }
            FlowLayoutPanel Bar(params Control[] controls){
                var p=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top,WrapContents=true,Margin=Padding.Empty};
                p.Controls.AddRange(controls);return p;
            }
            void AddRow(Control parent,Control c,int height=0){
                if(height>0)c.Height=U(height);
                c.Dock=DockStyle.Top;parent.Controls.Add(c);c.BringToFront();
            }
            Panel Card(){
                return new Panel{BackColor=Snow,Padding=new Padding(U(16)),AutoScroll=true,Dock=DockStyle.Fill,Margin=Padding.Empty};
            }
            Panel BeginFlow(string title,params Control[] buttons){
                flowVersion++;refreshFlow=null;flows.SuspendLayout();
                while(flows.Controls.Count>0)flows.Controls[0].Dispose();
                var area=new Panel{Dock=DockStyle.Fill,AutoScroll=true};
                var h=Line(title,Navy,40);h.Font=headingFont;h.Width=U(162);
                var header=Bar(new Control[]{h}.Concat(buttons).ToArray());
                header.Padding=new Padding(0,0,0,U(10));
                flows.Controls.Add(area);flows.Controls.Add(header);
                flows.ResumeLayout(true);return area;
            }
            void Columns(Control area,Panel left,Panel right,int ratio){
                var table=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty};
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,ratio));
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,U(12)));
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100-ratio));
                table.Controls.Add(left,0,0);table.Controls.Add(right,2,0);area.Controls.Add(table);
            }
            void ImportFlow(string path){
                Data.Check(path.EndsWith(".workflow.json",StringComparison.OrdinalIgnoreCase),"请拖入 .workflow.json 文件");
                EditFlow(new Binding{flow=Flow.Import(path)},null);
            }
            void PickFlow(){
                using(var dialog=new OpenFileDialog{Filter="工作流|*.workflow.json"})
                    if(dialog.ShowDialog(this)==DialogResult.OK)ImportFlow(dialog.FileName);
            }
            void EmptyFlow(Control area,string title,string hint){
                var empty=new EmptyState{Font=bodyFont};
                empty.Describe(title,hint,"\uE8FD");
                AddRow(area,empty,148);
            }
            void FlowHome(int tab){
                if(library==null)return;
                if(tab<0)tab=Directory.Exists(library) && Directory.GetFiles(library,"*.local.json").Length>0?0:1;
                var area=BeginFlow("研究流程",Act("我的工作流",()=>FlowHome(0),tab==0),Act("模板",()=>FlowHome(1),tab==1),
                    Act("运行记录",()=>FlowHome(2),tab==2),Act("导入工作流",PickFlow));
                var sync=new List<Action>();
                Action<string,string,string,Button[]> card=(title,subtitle,note,buttons)=>{
                    var row=new Panel{BackColor=Snow,Padding=new Padding(U(18),U(9),U(18),U(9))};
                    var label=Line(title,Ocean);label.Font=sectionFont;
                    AddRow(row,label);AddRow(row,Line(subtitle,Navy),34);AddRow(row,Line(note,Slate),34);AddRow(row,Bar(buttons));
                    AddRow(area,row,160);AddRow(area,new Panel(),10);
                };
                foreach(string msg in recoveryErrors)AddRow(area,Line("无法恢复 "+msg,Danger));
                if(tab==1){
                    AddRow(area,Line("从研究目标开始。选择一个模板，或将 .workflow.json 文件拖到此处。",Slate),46);
                    foreach(string mode in new[]{"single","joint"}){
                        bool single=mode=="single";string file=Path.Combine(ui.installation,"docs",mode+".workflow.json");
                        card(single?"01    持续研究":"02    联合验证",single?"每轮一份作业，结果返回后由助手判断下一步。":"一轮提交多个关联作业，结果齐备后交给助手综合判断。",
                            single?"适合器件优化、寻找共振与验证模型":"适合双向入射、实验与对照、联合容差",
                            new[]{Act("使用模板",()=>ImportFlow(file),true)});
                    }
                }else if(tab==0){
                    AddRow(area,Bar(Act("＋ 新建",()=>FlowHome(1),true)));
                    var saved=Directory.Exists(library)?Directory.GetFiles(library,"*.local.json"):new string[0];
                    if(saved.Length==0)EmptyFlow(area,"暂无工作流","点击「新建」选择模板，或导入已有工作流。");
                    foreach(string path in saved.OrderByDescending(File.GetLastWriteTimeUtc)){
                        try{
                            var b=Data.Decode<Binding>(File.ReadAllText(path));b.flow.Validate();
                            var match=engines.LastOrDefault(x=>x.View.binding.flow.name==b.flow.name && x.View.binding.project==b.project);
                            var buttons=new List<Button>{Act("编辑",()=>EditFlow(b,path)),Act("启动",()=>LaunchFlow(b),true),Act("导出",()=>ExportFlow(b.flow))};
                            if(match!=null)buttons.Add(Act("查看运行",()=>MonitorFlow(match)));
                            card(b.flow.name,b.flow.goal,b.provider+"    ·    "+(b.automatic?"限额内自动":"逐轮确认")+"    ·    "+b.project,buttons.ToArray());
                        }catch(Exception ex){AddRow(area,Line(ex.Message,Danger));}
                    }
                }else{
                    if(engines.Count==0)EmptyFlow(area,"暂无运行记录","启动工作流后，可在这里查看每轮进度。");
                    foreach(var engine in engines.OrderByDescending(x=>x.View.started)){
                        var s=engine.View;
                        var row=new Panel{BackColor=Snow,Padding=new Padding(U(16),U(8),U(16),0)};
                        var title=Line(s.binding.flow.name+"    ·    "+s.started,Navy);title.Font=sectionFont;AddRow(row,title);
                        var state=Line("",Ocean);AddRow(row,state);
                        sync.Add(()=>{var v=engine.View;state.Text=v.status+"    ·    "+v.binding.provider+"    ·    第 "+v.round+" 轮    "+v.reason;});
                        AddRow(row,Bar(Act("查看运行",()=>MonitorFlow(engine),true)));AddRow(area,row,120);AddRow(area,new Panel(),10);
                    }
                }
                refreshFlow=()=>sync.ForEach(a=>a());refreshFlow();
            }
            void ExportFlow(Flow flow){
                flow.Validate();
                using(var d=new SaveFileDialog{Filter="工作流|*.workflow.json",FileName="research.workflow.json"}){
                    if(d.ShowDialog(this)==DialogResult.OK)Data.Save(d.FileName,flow);
                }
            }
            void LaunchFlow(Binding b){
                b.Validate();
                Data.Check(!engines.Any(e=>e.Active && e.View.binding.project==b.project && e.View.binding.flow.name==b.flow.name),"同一课题的此流程正在运行，请查看运行记录。");
                string message="助手将获得勾选资料的副本，可在独立目录中准备模型。请确认提示词和资料适合发送给所选助手。\n"+
                    b.provider+" · "+b.inputs.Length+" 份资料 · "+b.devices.Length+" 台设备\n"+
                    b.rounds+" 轮 / "+b.jobs+" 份作业 / 并发 "+b.parallel+" / "+b.minutes+" 分钟\n"+
                    (b.automatic?"授权在上述限额内自动提交求解并导出。":"每轮确认后才提交求解。")+"\n停止研究不会终止已提交的计算。";
                if(Prompt(this,message,"启动研究 · "+b.flow.name,MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
                AttachFlow(new Research{binding=Data.Decode<Binding>(Data.Encode(b))});
                MonitorFlow(engines.Last());
            }
            void EditFlow(Binding b,string path){
                var f=b.flow;
                var name=new TextBox{Text=f.name,MaxLength=80};
                var goal=new TextBox{Text=f.goal,Multiline=true,ScrollBars=ScrollBars.Vertical,MaxLength=8000};
                var folder=new TextBox{ReadOnly=true,Text=b.project};
                var files=new CheckedListBox{CheckOnClick=true,IntegralHeight=false,HorizontalScrollbar=true};
                var devices=new CheckedListBox{CheckOnClick=true,IntegralHeight=false};
                var provider=new StudioChoice{DropDownStyle=ComboBoxStyle.DropDownList};
                provider.Items.AddRange(new[]{"Codex","DSH"});provider.SelectedItem=b.provider;
                var automatic=new CheckBox{Text="授权限额内自动提交，取消则逐轮确认",Checked=b.automatic};
                var limits=new[]{b.rounds,b.jobs,b.parallel,b.minutes}.Select(x=>new NumericUpDown{Minimum=1,Maximum=100000,Value=x,Width=U(76)}).ToArray();
                var list=new ListBox{IntegralHeight=false,AllowDrop=true};
                var prompt=new TextBox{Multiline=true,ScrollBars=ScrollBars.Vertical,MaxLength=4000};
                var hold=new CheckBox{Text="完成此步后等待我确认"};
                var detail=Line("",Ocean);
                var ids=new List<string>();
                Action read=delegate{
                    f.name=name.Text.Trim();f.goal=goal.Text.Trim();b.project=folder.Text;b.provider=(string)provider.SelectedItem;
                    b.inputs=files.CheckedItems.Cast<string>().ToArray();b.devices=devices.CheckedIndices.Cast<int>().Select(i=>ids[i]).ToArray();
                    b.automatic=automatic.Checked;b.rounds=(int)limits[0].Value;b.jobs=(int)limits[1].Value;
                    b.parallel=(int)limits[2].Value;b.minutes=(int)limits[3].Value;b.Validate();
                    Directory.CreateDirectory(library);if(path==null)path=Path.Combine(library,Data.Id()+".local.json");
                    Data.Save(path,b);
                };
                var area=BeginFlow(path==null?"新建工作流":"编辑工作流",Act("返回",()=>FlowHome(-1)),
                    Act("保存",delegate{read();FlowHome(0);}),Act("保存并启动",delegate{read();LaunchFlow(b);},true));
                var left=Card();var right=Card();Columns(area,left,right,48);
                var type=Line(f.mode=="joint"?"联合验证    /    多份作业":"持续研究    /    单份作业",Ocean);type.Font=sectionFont;
                AddRow(left,type);AddRow(left,name,30);AddRow(left,Line("研究目标",Slate));AddRow(left,goal,74);
                Action<string> load=dir=>{
                    if(dir!=folder.Text)b.parameters.Clear();
                    folder.Text=dir;files.Items.Clear();
                    if(!Directory.Exists(dir))return;
                    var picked=dir==b.project?b.inputs:new string[0];
                    var found=Directory.EnumerateFiles(dir).Where(x=>new[]{".md",".mph",".csv",".txt",".tsv",".psd1"}.Contains(Path.GetExtension(x).ToLowerInvariant())).Select(Path.GetFileName).Take(200).ToList();
                    foreach(string child in new[]{"results","output"}){
                        string sub=Path.Combine(dir,child);
                        if(Directory.Exists(sub))found.AddRange(Directory.EnumerateFiles(sub).Take(60).Select(x=>Path.Combine(child,Path.GetFileName(x))));
                    }
                    foreach(string file in picked.Concat(found).Distinct(StringComparer.OrdinalIgnoreCase)){
                        bool select=dir==b.project?picked.Contains(file):file.Equals("AGENTS.md",StringComparison.OrdinalIgnoreCase)||file.Equals("README.md",StringComparison.OrdinalIgnoreCase);
                        files.Items.Add(file,select);
                    }
                };
                AddRow(left,Line("课题目录与资料副本",Slate));
                AddRow(left,Bar(Act("选目录",delegate{
                    using(var d=new FolderBrowserDialog{SelectedPath=folder.Text,ShowNewFolderButton=false})
                        if(d.ShowDialog(this)==DialogResult.OK)load(d.SelectedPath);
                }),Act("加资料",delegate{
                    Data.Check(Directory.Exists(folder.Text),"请先选择课题目录");
                    using(var d=new OpenFileDialog{InitialDirectory=folder.Text,Multiselect=true}){
                        if(d.ShowDialog(this)!=DialogResult.OK)return;
                        string prefix=folder.Text.TrimEnd('\\')+"\\";
                        foreach(string file in d.FileNames){
                            Data.Check(file.StartsWith(prefix,StringComparison.OrdinalIgnoreCase),"请在课题目录中选择资料");
                            string rel=file.Substring(prefix.Length);Data.FileIn(folder.Text,rel);
                            int i=files.Items.IndexOf(rel);if(i<0)files.Items.Add(rel,true);else files.SetItemChecked(i,true);
                        }
                    }
                }),Act("读参数",delegate{
                    string rel=files.SelectedItem as string;
                    Data.Check(rel!=null && rel.EndsWith(".mph",StringComparison.OrdinalIgnoreCase),"请先选中一个 .mph 模型");
                    string file=Data.FileIn(folder.Text,rel);
                    status.Text="只读加载模型参数…";
                    Later(delegate{
                        string output=ReadParameters(file);
                        return delegate{
                            if(Path.Combine(folder.Text,rel)==file)b.parameters[rel]=output;
                            ShowFlowText("全局参数  ·  "+rel,output);
                        };
                    });
                })));
                AddRow(left,folder,28);AddRow(left,files,86);load(b.project);
                AddRow(left,Line("研究助手",Slate));AddRow(left,provider,32);
                var info=Line("",Jade);AddRow(left,info);
                Action detect=delegate{
                    string key=(string)provider.SelectedItem;info.Text="正在检测…";
                    Later(delegate{string exe=new DesktopAgent(key).Detect();return delegate{
                        if(key==(string)provider.SelectedItem)info.Text=exe==""?"未检测到 "+key+" 命令":key+" 命令可用，启动时检查登录";
                    };});
                };
                provider.SelectedIndexChanged+=delegate{detect();};detect();
                AddRow(left,Line("允许的计算设备",Slate));
                Action scan=delegate{
                    string[] selected=ids.Count==0?b.devices:devices.CheckedIndices.Cast<int>().Select(i=>ids[i]).ToArray();
                    Later(delegate{
                        var names=new Dictionary<string,string>{{"local","本机"}};
                        try{names=bridge.Devices();}catch(IOException){}
                        return delegate{
                            devices.Items.Clear();ids.Clear();
                            foreach(var pair in names){ids.Add(pair.Key);devices.Items.Add(pair.Value,selected.Contains(pair.Key));}
                        };
                    });
                };
                AddRow(left,devices,66);AddRow(left,Bar(Act("刷新设备",scan)));scan();
                var head=Line("每轮执行",Ocean);head.Font=sectionFont;AddRow(right,head);
                AddRow(right,Line("拖动可选步骤调整顺序，核心步骤固定",Slate),38);
                list.DrawMode=DrawMode.OwnerDrawFixed;list.ItemHeight=U(27);list.BorderStyle=BorderStyle.None;
                list.DrawItem+=delegate(object sender,DrawItemEventArgs e){
                    if(e.Index<0 || e.Index>=f.steps.Count)return;
                    bool on=(e.State&DrawItemState.Selected)!=0;
                    using(var brush=new SolidBrush(on?Ice:Snow))e.Graphics.FillRectangle(brush,e.Bounds);
                    var rect=e.Bounds;rect.X+=U(8);rect.Width-=U(12);
                    WriteLine(e.Graphics,(e.Index+1).ToString("00")+"     "+f.steps[e.Index],bodyFont,on?Ocean:Navy,rect);
                };
                AddRow(right,list,220);
                Step chosen=null;
                Action<int> sync=i=>{
                    chosen=null;list.Items.Clear();
                    foreach(var step in f.steps)list.Items.Add(step);
                    list.SelectedIndex=Math.Max(0,Math.Min(i,f.steps.Count-1));
                };
                list.SelectedIndexChanged+=delegate{
                    chosen=null;var step=list.SelectedItem as Step;if(step==null)return;
                    detail.Text=step.ToString();
                    prompt.Text=step.prompt;hold.Checked=step.pause;
                    prompt.ReadOnly=!new[]{"plan","review","analyze","confirm","notify"}.Contains(step.type);
                    chosen=step;
                };
                prompt.TextChanged+=delegate{if(chosen!=null)chosen.prompt=prompt.Text;};
                hold.CheckedChanged+=delegate{if(chosen!=null){chosen.pause=hold.Checked;int idx=list.SelectedIndex;list.Items[idx]=chosen;}};
                Action<List<Step>,int> update=(old,i)=>{
                    try{f.Validate();}catch{f.steps=old;throw;}sync(i);
                };
                int drag=-1;Point origin=Point.Empty;
                list.MouseDown+=(o,e)=>{drag=list.IndexFromPoint(e.Location);origin=e.Location;};
                list.MouseMove+=(o,e)=>{
                    if(e.Button!=MouseButtons.Left||drag<0||Math.Abs(origin.Y-e.Y)<5||Flow.Core.Contains(f.steps[drag].type))return;
                    list.DoDragDrop(f.steps[drag],DragDropEffects.Move);drag=-1;
                };
                list.DragOver+=(o,e)=>{if(e.Data.GetDataPresent(typeof(Step)))e.Effect=DragDropEffects.Move;};
                list.DragDrop+=(o,e)=>GuardFlow(delegate{
                    var step=e.Data.GetData(typeof(Step)) as Step;
                    int i=list.IndexFromPoint(list.PointToClient(new Point(e.X,e.Y)));
                    if(i<0||!f.steps.Contains(step))return;
                    var old=f.steps.ToList();f.steps.Remove(step);f.steps.Insert(i,step);update(old,i);
                });
                var extra=new StudioChoice{DropDownStyle=ComboBoxStyle.DropDownList,Width=U(115)};
                string[] options=Flow.Labels.Keys.Except(Flow.Core).ToArray();
                foreach(var k in options)extra.Items.Add(Flow.Labels[k]);extra.SelectedIndex=0;
                AddRow(right,Bar(extra,Act("插入",delegate{
                    var old=f.steps.ToList();int i=Math.Min(f.steps.Count-1,list.SelectedIndex+1);
                    f.steps.Insert(i,new Step{type=options[extra.SelectedIndex]});update(old,i);
                }),Act("删除",delegate{
                    Data.Check(chosen!=null && !Flow.Core.Contains(chosen.type),"核心步骤不能删除");
                    var old=f.steps.ToList();int i=list.SelectedIndex;f.steps.RemoveAt(i);update(old,i);
                })));
                AddRow(right,detail);AddRow(right,prompt,80);AddRow(right,hold,36);
                var auth=Line("计算授权",Ocean);auth.Font=sectionFont;AddRow(right,auth,38);
                AddRow(right,automatic,32);
                var budget=Bar();
                for(int i=0;i<4;i++){
                    var l=Line(new[]{"最大轮数","最多作业","并发上限","累计分钟"}[i],Slate);l.Width=U(86);
                    var pair=Bar(l,limits[i]);pair.Dock=DockStyle.None;pair.WrapContents=false;pair.Margin=new Padding(0,0,U(14),U(4));
                    budget.Controls.Add(pair);
                }
                AddRow(right,budget);
                AddRow(right,Line("达到上限时暂停调度，保留研究记录。",Slate),38);
                sync(0);
            }
            void ShowFlowText(string title,string text){
                using(var win=new StudioDialog{Text=title,Font=bodyFont,StartPosition=FormStartPosition.CenterParent,Size=new Size(U(690),U(460))}){
                    win.Controls.Add(new TextBox{Text=text,ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Both,WordWrap=false,Dock=DockStyle.Fill});
                    win.ShowDialog(this);
                }
            }
            string ReadParameters(string file){
                string root=Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(ui.WorkflowBatch)));
                var info=new ProcessStartInfo(Path.Combine(root,@"java\win64\jre\bin\java.exe"),
                    "-cp \""+Path.Combine(root,@"plugins\*")+";"+Path.Combine(ui.installation,"driver")+"\" WorkflowParameters \""+file+"\""){
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,WorkingDirectory=root};
                using(var p=Process.Start(info)){
                    var output=p.StandardOutput.ReadToEndAsync();
                    if(!p.WaitForExit(120000)){p.Kill();throw new TimeoutException("读取超时，请检查 COMSOL 许可");}
                    Data.Check(p.ExitCode==0,"读取失败，请检查模型版本、文件和 COMSOL 许可");
                    return output.Result;
                }
            }
            void MonitorFlow(Engine engine){
                var initial=engine.View;
                var area=BeginFlow("研究进度",Act("返回",()=>FlowHome(2)),Act("本轮后暂停",()=>engine.Command("after")),
                    Act("暂停",()=>engine.Command("pause")),Act("停止研究",delegate{
                        if(Prompt(this,"停止后将不再调度。已提交作业仍继续运行。","停止研究",MessageBoxButtons.OKCancel)==DialogResult.OK)engine.Command("stop");
                    }));
                var left=Card();var right=Card();Columns(area,left,right,43);
                var title=Line(initial.binding.flow.name,Ocean);title.Font=sectionFont;AddRow(left,title,42);
                var state=Line("",Jade);var elapsed=Line("",Slate);AddRow(left,state);AddRow(left,elapsed);
                var steps=new List<Label>();
                foreach(var step in initial.binding.flow.steps){
                    var row=Line("",Slate);steps.Add(row);AddRow(left,row,40);
                }
                var jobList=new ListBox{IntegralHeight=false,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=U(48),BorderStyle=BorderStyle.None};
                jobList.DrawItem+=delegate(object sender,DrawItemEventArgs ev){
                    var jobsNow=engine.View.jobs;
                    if(ev.Index<0||ev.Index>=jobsNow.Count||ev.Index>=jobList.Items.Count)return;
                    var job=jobsNow[ev.Index];var box=ev.Bounds;
                    using(var fill=new SolidBrush((ev.State&DrawItemState.Selected)!=0?Ice:Snow))ev.Graphics.FillRectangle(fill,box);
                    Color ink=job.failed?Danger:job.exported?Jade:Ocean;
                    WriteLine(ev.Graphics,jobList.Items[ev.Index].ToString(),bodyFont,ink,
                        new Rectangle(box.X+U(9),box.Y,Math.Max(1,box.Width-U(18)),U(34)));
                    if(job.exported || job.percent>=0){
                        var line=new Rectangle(box.X+U(9),box.Y+U(35),Math.Max(1,box.Width-U(18)),U(4));
                        using(var track=new SolidBrush(Stroke))ev.Graphics.FillRectangle(track,line);
                        line.Width=line.Width*(job.exported?100:Math.Min(100,job.percent))/100;
                        using(var bar=new SolidBrush(ink))ev.Graphics.FillRectangle(bar,line);
                    }
                };
                AddRow(left,Line("本轮作业",Ocean));AddRow(left,jobList,106);
                AddRow(left,Bar(Act("查看作业",delegate{
                    var s=engine.View;int idx=jobList.SelectedIndex;
                    Data.Check(idx>=0 && idx<s.jobs.Count && s.jobs[idx].job!="","请选择已提交作业");
                    var job=s.jobs[idx];string id="local",dir=job.job;
                    if(job.device=="local")Data.Check(Hub.Routes.TryGetValue("local|"+job.job,out dir),"请等待作业快照");
                    else Data.Check(Hub.Routes.TryGetValue(job.device,out id),"请等待原设备连接");
                    flowOpen=false;OpenProject(id,dir);RefreshPage();
                }),Act("运行目录",()=>Process.Start("explorer.exe","\""+engine.Folder+"\""))));
                var banner=Line("本轮依据与等待原因",Ocean);banner.Font=sectionFont;AddRow(right,banner,42);
                var info=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BackColor=Paper,BorderStyle=BorderStyle.None};
                AddRow(right,info,148);
                var note=new TextBox{Multiline=true,ScrollBars=ScrollBars.Vertical,MaxLength=4000};
                AddRow(right,Line("补充要求或回复助手",Slate));AddRow(right,note,68);
                Action add=delegate{if(note.Text.Trim()!=""){engine.Command("note:"+note.Text.Trim());note.Clear();}};
                var resume=Act("继续",delegate{
                    var s=engine.View;
                    if(s.request!="" && Prompt(this,"此前的助手请求未确认完成。核实后重新发送？","重试助手",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
                    add();engine.Command("resume");
                },true);
                var replan=Act("重新规划",delegate{add();engine.Command("replan");});
                AddRow(right,Bar(resume,Act("补充",add),replan));
                AddRow(right,Line("研究历程    ·    最近在前",Ocean));
                var rounds=new StudioChoice{DropDownStyle=ComboBoxStyle.DropDownList,Width=U(132)};
                AddRow(right,Bar(rounds,Act("本轮结果",delegate{
                    Data.Check(rounds.SelectedIndex>=0,"完成结果校验后可打开");
                    var folder=Path.Combine(engine.Folder,"work","results",(rounds.SelectedIndex+1).ToString());
                    Data.Check(Directory.Exists(folder),"本轮尚无已校验结果");
                    Process.Start("explorer.exe","\""+folder+"\"");
                })));
                var history=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,BackColor=Snow};
                AddRow(right,history,200);
                refreshFlow=delegate{
                    var s=engine.View;bool waiting=s.status!="运行中" && s.status!="等待设备";
                    state.Text=s.status+"    ·    第 "+s.round+" 轮"+(s.afterRound?"    ·    本轮后暂停":"");
                    while(rounds.Items.Count<s.round)rounds.SelectedIndex=rounds.Items.Add("第 "+(rounds.Items.Count+1)+" 轮");
                    elapsed.Text=s.binding.provider+"    ·    "+(int)(engine.Elapsed/60)+" 分 "+(int)(engine.Elapsed%60)+" 秒    ·    已提交 "+s.submitted+" 份";
                    for(int i=0;i<steps.Count;i++){
                        bool done=i<s.index || i==s.index && s.status=="已结束";
                        var row=steps[i];row.Text=(done?"  ✓  ":i==s.index?"  ●  ":"  ○  ")+s.binding.flow.steps[i]+
                            (i<s.times.Count?"   "+(int)s.times[i]+" s":i==s.index && !waiting?"    "+(int)TimeSpan.FromTicks(DateTime.UtcNow.Ticks-s.since).TotalSeconds+" s":"");
                        row.ForeColor=done?Jade:i==s.index?Ocean:Slate;row.BackColor=i==s.index && !done?Ice:Snow;
                    }
                    var values=s.jobs.Select(j=>j.label+"   "+j.name+"   "+(j.failed?"失败":j.exported?"已导出":j.stage)+(j.percent>=0 && !j.exported?"   "+j.percent+"%":"")).ToArray();
                    if(!values.SequenceEqual(jobList.Items.Cast<string>())){
                        int n=jobList.SelectedIndex;jobList.Items.Clear();jobList.Items.AddRange(values);
                        if(values.Length>0)jobList.SelectedIndex=Math.Max(0,Math.Min(values.Length-1,n));
                    }
                    string text=s.reason+"\r\n"+s.summary+"\r\n"+s.estimate+"\r\n"+String.Join("\r\n",s.jobs.Select(j=>j.label+" · "+j.model+" · "+j.recipe+" · "+String.Join(", ",j.outputs)))+
                        (s.note!=""?"\r\n待投递："+s.note:"");
                    if(info.Text!=text)info.Text=text;
                    string log=String.Join("\r\n\r\n",s.history.AsEnumerable().Reverse());
                    if(history.Text!=log)history.Text=log;
                    resume.Enabled=waiting && engine.Active && s.status!="达到上限" && !s.jobs.Any(j=>j.intent && j.job=="" || j.downloading && j.folder=="");
                    resume.Enabled=resume.Enabled && s.status!="部分失败";
                    resume.Text=s.status=="等待审核"?"批准提交":"继续";resume.Width=U(98);
                    resume.BackColor=resume.Enabled?Ocean:Paper;
                    replan.Enabled=waiting && engine.Active && s.status!="达到上限" && (s.status=="部分失败"||!s.jobs.Any(j=>j.intent));
                };
                refreshFlow();
            }
        }
    }
}
