// Workflow definitions travel between installations. Bindings and receipts never do.
namespace ComsolCli.Workflows {
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.RegularExpressions;
    using System.Web.Script.Serialization;
    using Map = System.Collections.Generic.Dictionary<string,object>;

    public static class Data {
        public static JavaScriptSerializer Json {get{return new JavaScriptSerializer {MaxJsonLength=4194304,RecursionLimit=48};}}
        public static string Encode(object x){return Json.Serialize(x);}
        public static T Decode<T>(string s){return Json.Deserialize<T>(s);}
        public static Map Read(string s){return Decode<Map>(s);}
        public static string Text(this Map m,string k){
            object v; return m!=null && m.TryGetValue(k,out v) && v!=null?Convert.ToString(v,System.Globalization.CultureInfo.InvariantCulture):"";
        }
        public static Map Child(this Map m,string k){object v;return m!=null && m.TryGetValue(k,out v)?v as Map:null;}
        public static IEnumerable<Map> Rows(this Map m,string k){
            object v;
            if(m!=null && m.TryGetValue(k,out v) && v is System.Collections.IEnumerable)
                foreach(object row in (System.Collections.IEnumerable)v) if(row is Map)yield return (Map)row;
        }
        public static void Check(bool good,string reason){if(!good)throw new InvalidDataException(reason);}
        public static string Id(){return Guid.NewGuid().ToString("N");}
        public static void Save(string path,object obj){
            string tmp=Path.Combine(Path.GetDirectoryName(path),"TEMP_"+Id());
            byte[] b=new UTF8Encoding(false).GetBytes(Encode(obj));
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(b,0,b.Length);f.Flush(true);}
            if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
        }
        public static string FileIn(string root,string relative){
            Check(!String.IsNullOrWhiteSpace(relative) && !Path.IsPathRooted(relative),"文件必须在授权目录内");
            string p=Path.GetFullPath(root);
            Check((File.GetAttributes(p)&FileAttributes.ReparsePoint)==0,"不允许链接根目录");
            foreach(string name in relative.Split('/','\\')){
                Check(name!="" && name!="." && name!=".." && name.TrimEnd(' ','.')==name &&
                    name.IndexOfAny(Path.GetInvalidFileNameChars())<0,"无效的相对文件名");
                p=Path.Combine(p,name);
                Check((File.GetAttributes(p)&FileAttributes.ReparsePoint)==0,"不允许链接文件或目录");
            }
            Check(File.Exists(p) && new FileInfo(p).Length>0,"文件缺失或为空 "+relative);
            return p;
        }
        public static string Hash(string path){
            using(var h=System.Security.Cryptography.SHA256.Create())
            using(var s=File.OpenRead(path))return BitConverter.ToString(h.ComputeHash(s)).Replace("-","");
        }
        public static void Copy(string src,string dst){
            for(var d=new DirectoryInfo(Path.GetDirectoryName(dst));d!=null;d=d.Parent)
                if(d.Exists)Check((d.Attributes&FileAttributes.ReparsePoint)==0,"不允许目标链接目录");
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            if(File.Exists(dst))Check((File.GetAttributes(dst)&FileAttributes.ReparsePoint)==0,"不允许目标链接文件");
            if(File.Exists(dst)){Check(Hash(src)==Hash(dst),"已有文件内容不一致 "+dst);return;}
            string tmp=Path.Combine(Path.GetDirectoryName(dst),"TEMP_"+Id());
            File.Copy(src,tmp); File.Move(tmp,dst);
        }
    }
    public class Step {
        public string type="",prompt="";
        public bool pause;
        public override string ToString(){return Flow.Labels[type]+(pause?"  ·  确认":"");}
    }
    public class Flow {
        public int version=1;
        public string name="",goal="",mode="single";
        public List<Step> steps=new List<Step>();
        public static readonly string[] Core={"plan","prepare","submit","wait","collect","review"};
        public static readonly Dictionary<string,string> Labels=new Dictionary<string,string>{
            {"plan","分析与制定方案"},{"prepare","检查就绪作业"},{"submit","选择设备并提交"},
            {"wait","等待计算完成"},{"collect","取回并校验结果"},{"review","判读与决策"},
            {"confirm","人工确认"},{"analyze","补充分析"},{"check","复核结果"},{"archive","归档本轮"},{"notify","发送桌面通知"}};
        public static Flow Import(string path){
            Data.Check(new FileInfo(path).Length<=262144,"模板超过 256 KB");
            string s=File.ReadAllText(path);
            Map m=Data.Read(s);
            Data.Check(m!=null && m.Count==5 && m.ContainsKey("steps") && m["steps"] is System.Collections.IList && m.Text("version")=="1" && m["version"] is int &&
                m["name"] is string && m["goal"] is string && m["mode"] is string,"仅支持 v1 工作流定义，请检查字段");
            foreach(Map p in m.Rows("steps"))
                Data.Check(p.Count==3 && p["type"] is string && p["prompt"] is string && p["pause"] is bool,"步骤仅接受 type、prompt 和 pause");
            Flow f=Data.Decode<Flow>(s);f.Validate();
            Data.Check(m.Rows("steps").Count()==f.steps.Count,"步骤类型不正确");
            return f;
        }
        public void Validate(){
            Data.Check(version==1 && (mode=="single"||mode=="joint") && !String.IsNullOrWhiteSpace(name) && name.Length<=80 &&
                goal!=null && goal.Length<=8000 && steps!=null && steps.Count<=32,"检查模板名称、研究目标和步骤数量");
            int index=0;
            foreach(var step in steps){
                Data.Check(step!=null && step.type!=null && Labels.ContainsKey(step.type) && step.prompt!=null && step.prompt.Length<=4000,"未知步骤或说明过长");
                if(Core.Contains(step.type)){
                    Data.Check(index<Core.Length && step.type==Core[index],"核心步骤须按制定、检查、提交、等待、取回、判读排列");index++;
                } else {
                    Data.Check(index<6,"判读与决策须在最后");
                    if(step.type=="check"||step.type=="archive")Data.Check(index==5,"复核与归档须在取回之后");
                }
            }
            Data.Check(index==6,"缺少必要步骤");
        }
    }
    public class Binding {
        public Flow flow;
        public string project="",provider="Codex";
        public string[] inputs=new string[0],devices=new string[0];
        public Dictionary<string,string> parameters=new Dictionary<string,string>();
        public bool automatic;
        public int rounds=5,jobs=10,parallel=2,minutes=480;
        public void Validate(){
            flow.Validate();
            Data.Check(!String.IsNullOrWhiteSpace(flow.goal) && Directory.Exists(project),"请填写研究目标，选择现有课题目录");
            Data.Check(provider=="Codex"||provider=="DSH","请选择助手");
            Data.Check(devices.Length>0 && devices.All(x=>Regex.IsMatch(x,@"\A(local|[a-f0-9]{32})\z")),"请勾选已授权的设备");
            Data.Check(rounds>0 && jobs>0 && parallel>0 && minutes>0 && (flow.mode!="joint"||jobs>=2),"请检查资源限制");
        }
    }
    public class BatchJob {
        public string model="",recipe="",label="",device="",name="",job="",stage="",digest="",copy="",result="";
        public string[] outputs;
        public bool intent,exported,downloading,failed;
        public int percent=-1;
        public string folder="";
    }
    public class Decision {
        public string action="",summary="",estimate="",request="";
        public BatchJob[] jobs;
        public static Decision Parse(string json,string request,string mode){
            var map=Data.Read(json);
            Data.Check(map!=null && map.Text("request")==request,"回复与本次请求不匹配");
            var d=new Decision{request=request,action=map.Text("action"),summary=map.Text("summary"),estimate=map.Text("estimate")};
            Data.Check(new[]{"READY","ASK","DONE","STOP"}.Contains(d.action) && !String.IsNullOrWhiteSpace(d.summary),"缺少有效决策或依据");
            if(d.action=="READY"){
                var jobs=new List<BatchJob>();
                foreach(var j in map.Rows("jobs")){
                    Data.Check(j.Count==4 && j.ContainsKey("outputs") && j["outputs"] is System.Collections.IList,"作业仅接受 label、model、recipe、outputs");
                    var b=new BatchJob{model=j.Text("model"),recipe=j.Text("recipe"),label=j.Text("label"),
                        outputs=((System.Collections.IList)j["outputs"]).Cast<string>().ToArray()};
                    Data.Check(b.model.EndsWith(".mph",StringComparison.OrdinalIgnoreCase) && b.recipe.Length>0 && b.label.Length>0 &&
                        b.outputs.Length>0 && b.outputs.All(x=>!String.IsNullOrWhiteSpace(x) && !Path.IsPathRooted(x) &&
                        !x.Contains("..") && !x.Contains(":") && !x.Contains("?") &&
                        (!x.Contains("*") || Regex.IsMatch(x,@"\A\*[^*\\/:]*\.[a-zA-Z0-9]+\z"))),"需要模型、配方和预期输出的相对文件名");
                    jobs.Add(b);
                }
                Data.Check(map.ContainsKey("jobs") && map["jobs"] is System.Collections.IList && ((System.Collections.IList)map["jobs"]).Count==jobs.Count &&
                    d.estimate.Length>0 && (mode=="joint"?jobs.Count>=2:jobs.Count==1) &&
                    jobs.Select(x=>x.label).Distinct().Count()==jobs.Count,"检查作业数量、唯一标签及计算成本");
                d.jobs=jobs.ToArray();
            }
            return d;
        }
    }
    public class Research {
        public Binding binding;
        public string id=Data.Id(),session="",status="运行中",reason="",request="",note="",summary="",estimate="",started=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        public int round=1,index,submitted,attempt;
        public double seconds;
        public long since=DateTime.UtcNow.Ticks;
        public bool frozen,approved,afterRound,initialized;
        public List<double> times=new List<double>();
        public List<BatchJob> jobs=new List<BatchJob>();
        public List<string> history=new List<string>();
        public List<string> used=new List<string>();
    }
}
