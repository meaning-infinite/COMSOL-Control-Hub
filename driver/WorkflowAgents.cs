namespace ComsolCli.Workflows {
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.RegularExpressions;
    using Map = System.Collections.Generic.Dictionary<string,object>;

    public interface IAgentProvider {
        string Detect();
        string Send(string cwd,string session,string prompt,Action<string> remember);
        void Interrupt();
    }

    public sealed class DesktopAgent : IAgentProvider {
        readonly bool codex;
        volatile Process current;
        public DesktopAgent(string provider){codex=provider=="Codex";}
        public string Detect(){
            string name=codex?"codex":"dsh";
            var dirs=(Environment.GetEnvironmentVariable("PATH")??"").Split(';').ToList();
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"npm"));
            if(codex)dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Microsoft","WindowsApps"));
            foreach(var dir in dirs){
                if(String.IsNullOrWhiteSpace(dir)||!Path.IsPathRooted(dir.Trim('"')))continue;
                foreach(string ext in new[]{".exe",".cmd"}){
                    string path=Path.Combine(dir.Trim('"'),name+ext);
                    if(File.Exists(path))return path;
                }
            }
            if(codex){
                using(var p=Start(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                    "-NoProfile -NonInteractive -Command \"[Console]::OutputEncoding=[Text.UTF8Encoding]::new(); Get-AppxPackage OpenAI.Codex | Sort-Object Version -Descending | Select-Object -First 1 -ExpandProperty InstallLocation\"",Environment.SystemDirectory)){
                    if(!p.WaitForExit(12000)){p.Kill();return "";}
                    string dir=p.StandardOutput.ReadToEnd().Trim();
                    if(dir.Length>0 && File.Exists(Path.Combine(dir,@"app\resources\codex.exe")))return Path.Combine(dir,@"app\resources\codex.exe");
                }
            }
            return "";
        }
        static Process Start(string exe,string args,string cwd){
            if(exe.EndsWith(".cmd",StringComparison.OrdinalIgnoreCase)){
                Data.Check(exe.IndexOfAny(new[]{'"','%','!','\r','\n'})<0,"命令路径不受支持");
                args="/d /s /c \"\""+exe+"\" "+args+"\"";exe=Path.Combine(Environment.SystemDirectory,"cmd.exe");
            }
            var info=new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=cwd,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=new UTF8Encoding(false),StandardErrorEncoding=new UTF8Encoding(false)};
            info.EnvironmentVariables.Remove("CODEX_THREAD_ID");info.EnvironmentVariables.Remove("CODEX_INTERNAL_ORIGINATOR_OVERRIDE");
            var p=new Process{StartInfo=info};
            p.Start();p.BeginErrorReadLine();return p;
        }
        public void Interrupt(){
            Process p=current;
            try{
                if(p!=null && !p.HasExited){
                    using(var stop=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"taskkill.exe"),
                        "/PID "+p.Id+" /T /F"){UseShellExecute=false,CreateNoWindow=true}))stop.WaitForExit(3500);
                }
            }catch(Exception){try{if(p!=null && !p.HasExited)p.Kill();}catch(Exception){}}
        }
        public string Send(string cwd,string session,string prompt,Action<string> remember){
            string exe=Detect();Data.Check(exe.Length>0,codex?"未找到 Codex，请检查桌面安装":"未找到 dsh，请安装 DSH CLI 并配置 headless");
            Data.Check(Regex.IsMatch(session,@"\A[a-zA-Z0-9_-]{0,160}\z"),"会话 ID 无效");
            string args=codex?"app-server --listen stdio://":"--profile headless --json --permission-mode workspace-write"+
                (session==""?"":" --session-id "+session)+" -";
            using(var p=Start(exe,args,cwd)){
                current=p;
                try{
                    var input=new StreamWriter(p.StandardInput.BaseStream,new UTF8Encoding(false)){AutoFlush=true,NewLine="\n"};
                    if(codex)return Codex(input,p.StandardOutput,cwd,session,prompt,remember);
                    input.WriteLine(prompt);input.Close();
                    string answer=Dsh(p.StandardOutput,session,remember);
                    Data.Check(p.WaitForExit(15000) && p.ExitCode==0,"DSH 未成功退出");return answer;
                }finally{
                    try{p.StandardInput.Close();}catch(IOException){}
                    if(!p.WaitForExit(2000))Interrupt();
                    current=null;
                }
            }
        }
        public static string Dsh(TextReader reader,string session,Action<string> remember){
            string line;bool opened=false;
            while((line=reader.ReadLine())!=null){
                var e=Data.Read(line);
                switch(e.Text("type")){
                case "session":
                    string id=e.Text("sessionId");
                    Data.Check(!opened && id!="" && (session==""||id==session),"DSH 会话不符");
                    opened=true;remember(session=id);break;
                case "error":throw new InvalidDataException("DSH 调用失败，请核查登录、额度与权限");
                case "final":
                    Data.Check(opened && e.Text("sessionId")==session && e.Child("reason").Text("kind")=="completed","DSH 未正常完成");
                    return e.Text("text");
                }
            }
            throw new InvalidDataException("DSH 未返回 final，请检查 headless 配置及额度");
        }
        public static string Codex(TextWriter writer,TextReader reader,string cwd,string session,string prompt,Action<string> remember){
            Action<object> send=x=>writer.WriteLine(Data.Encode(x));
            Func<Map> receive=delegate{
                for(;;){
                    string line=reader.ReadLine();Data.Check(line!=null,"Codex 已断开，请检查登录和额度");
                    var obj=Data.Read(line);
                    if(!obj.ContainsKey("method") || !obj.ContainsKey("id"))return obj;
                    send(new{id=obj["id"],error=new{code=-32601,message="Interactive tool unavailable"}});
                }
            };
            int seq=0;
            Func<string,object,Map> rpc=delegate(string method,object args){
                send(new{id=++seq,method=method,@params=args});
                for(;;){
                    var o=receive(); if(o.Text("id")!=seq.ToString())continue;
                    Data.Check(!o.ContainsKey("error"),"Codex "+method+" 失败，请检查版本、登录和额度");
                    return o.Child("result");
                }
            };
            rpc("initialize",new{clientInfo=new{name="comsol_hub",title="COMSOL Hub",version="1.0"}});
            send(new{method="initialized"});
            Map opt=new Map{{"cwd",cwd},{"sandbox","workspace-write"},{"approvalPolicy","never"}};
            if(session!="")opt["threadId"]=session;
            string tid=rpc(session==""?"thread/start":"thread/resume",opt).Child("thread").Text("id");
            Data.Check(tid!="" && (session==""||session==tid),"Codex 会话不符");remember(tid);
            string turn=rpc("turn/start",new{threadId=tid,input=new[]{new{type="text",text=prompt}}}).Child("turn").Text("id");
            Data.Check(turn!="","Codex 未返回回合 ID");
            string answer="";
            for(;;){
                var msg=receive();var p=msg.Child("params");
                if(p.Text("threadId")!=tid)continue;
                if(msg.Text("method")=="item/completed" && p.Text("turnId")==turn && p.Child("item").Text("type")=="agentMessage")
                    answer=p.Child("item").Text("text");
                if(msg.Text("method")=="turn/completed" && p.Child("turn").Text("id")==turn){
                    Data.Check(p.Child("turn").Text("status")=="completed" && answer!="","Codex 本轮未完成，请检查额度和权限");
                    return answer;
                }
            }
        }
    }
}
