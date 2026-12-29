namespace ComsolCli.Workflows {
    using System.Collections.Generic;
    using System.Collections.Concurrent;
    using System.Linq;
    using Map=System.Collections.Generic.Dictionary<string,object>;

    // The local controller alone knows the collection path. Keep paths off the public pipe.
    public sealed class Hub {
        public static readonly ConcurrentDictionary<string,string> Folders=new ConcurrentDictionary<string,string>();
        public static readonly ConcurrentDictionary<string,string> Routes=new ConcurrentDictionary<string,string>();
        static readonly object gate=new object();
        public readonly string models;
        readonly string driver;
        public Func<string,string> Exchange;
        public Hub(string install,string modelsRoot){
            driver=Path.Combine(install,"driver");models=modelsRoot;Exchange=Pipe;
        }
        string Pipe(string request){
            lock(gate){
                foreach(var a in AppDomain.CurrentDomain.GetAssemblies()){
                    var t=a.GetType("ComsolCli.AgentPipe");
                    if(t!=null)return (string)t.GetMethod("Call").Invoke(null,new object[]{driver,request});
                }
                throw new IOException("请检查设备的 Agent 授权");
            }
        }
        public Map Call(string tool,string device,Map args=null){
            if(args==null)args=new Map();
            if(device!=""){
                args["target"]=device=="local"?"local":"remote";
                if(device!="local")args["device"]=device;
            }
            Map result;
            try{result=Data.Read(Exchange(Data.Encode(new{tool=tool,@params=args})));}
            catch(Exception){throw new IOException("中台连接中断，请核对设备和权限");}
            if(result==null || result.ContainsKey("error"))throw new IOException(result.Text("error"));
            return result;
        }
        public Dictionary<string,string> Devices(){
            var names=new Dictionary<string,string>{{"local","本机"}};
            foreach(var item in Call("list_devices","").Rows("devices"))
                names[item.Text("device")]=item.Text("name")+"  ·  "+item.Text("status");
            return names;
        }
        public string Catalog(string[] choices){
            var names=new List<string>();
            foreach(var id in choices){
                try{
                    var w=Call("get_workspace",id);
                    names.Add(id+"  "+Data.Encode(w["recipes"]));
                }catch(IOException){}
            }
            return String.Join("\n",names);
        }
        public Map Pick(Research s,BatchJob b){
            var candidates=new List<Tuple<double,Map>>();
            var list=Call("list_devices","").Rows("devices").ToList();
            foreach(string id in s.binding.devices){
                string name="本机";
                int busy=s.jobs.Count(j=>j.device==id && j.job!="" && !j.exported && !j.failed);
                if(id!="local"){
                    var d=list.FirstOrDefault(x=>x.Text("device")==id);
                    if(d==null || d.Text("status")!="ready" || d.Text("can_submit")!="True" ||
                        d.Text("can_upload")!="True" || d.Text("can_download")!="True")continue;
                    name=d.Text("name");busy+=Convert.ToInt32(d["queued_jobs"]);
                }
                Map w;
                try{w=Call("get_workspace",id);}catch(IOException){continue;}
                if(w.Text("device")!=id || !((System.Collections.IEnumerable)w["recipes"]).Cast<string>().Contains(b.recipe))continue;
                var cpu=w.Child("cpu");
                if(cpu.Text("status")!="ok" && !(cpu.Text("status")=="legacy" && s.binding.devices.Length==1))continue;
                var best=cpu.Rows("groups").OrderByDescending(g=>Convert.ToDouble(g["idle_cores"])).FirstOrDefault();
                if(best==null)continue;
                var m=w.Rows("models").SingleOrDefault(x=>x.Text("source")=="local" && x.Text("name")==b.copy);
                if(m==null)continue;
                candidates.Add(Tuple.Create(Convert.ToDouble(best["idle_cores"])-1000*busy,
                    new Map{{"id",id},{"name",name},{"group",best["id"]},{"model",m["id"]}}));
            }
            if(candidates.Count==0)return null;
            return candidates.OrderByDescending(x=>x.Item1).First().Item2;
        }
    }
}
