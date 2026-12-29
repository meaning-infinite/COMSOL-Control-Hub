using System;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Threading;

// The Service Control Manager supplies the dedicated account and process lifetime.
// The only executable entry point is the installed CLI, never a client-supplied path.
sealed class TeamService : ServiceBase {
    readonly ManualResetEvent stop=new ManualResetEvent(false);
    Thread supervisor;
    static void Main(){Run(new TeamService{ServiceName="ComsolHubTeam",CanStop=true});}
    protected override void OnStart(string[] args){
        supervisor=new Thread(Supervise){IsBackground=true};
        supervisor.Start();
    }
    void Supervise(){
        while(!stop.WaitOne(0)){
            try{
                string home=Environment.GetCommandLineArgs()[1];
                var si=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                    "-NoProfile -NonInteractive -File \""+Path.Combine(home,"cli.ps1")+"\" -TeamWorker"){
                    UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=home};
                using(var p=Process.Start(si)){
                    while(!p.WaitForExit(1000)){
                        if(stop.WaitOne(0)){
                            // Only stop the controller. Existing Batch processes retain their recovery files.
                            if(!p.HasExited)p.Kill();
                            return;
                        }
                    }
                    EventLog.WriteEntry("团队调度器退出 "+p.ExitCode+"，稍后重试",EventLogEntryType.Warning);
                }
            }catch(Exception e){EventLog.WriteEntry(e.Message,EventLogEntryType.Error);}
            stop.WaitOne(10000);
        }
    }
    protected override void OnStop(){stop.Set();if(supervisor!=null)supervisor.Join(5000);}
}
