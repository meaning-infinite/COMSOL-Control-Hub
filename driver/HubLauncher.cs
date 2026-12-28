// Thin Windows GUI entry. The running desktop owns the session and its hot restart.
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("COMSOL 控制中台")]
[assembly: AssemblyProduct("COMSOL Control Hub")]
[assembly: AssemblyVersion("1.0.0.0")]
internal static class HubLauncher {
    [STAThread]
    static int Main() {
        string root=AppDomain.CurrentDomain.BaseDirectory;
        string entry=Path.Combine(root,"cli.ps1");
        try {
            if(!File.Exists(entry)) throw new FileNotFoundException("请保留完整的工具目录，缺少 cli.ps1。");
            string host=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
            var info=new ProcessStartInfo(host,"-NoProfile -STA -NonInteractive -ExecutionPolicy Bypass -File \""+entry+"\"") {
                WorkingDirectory=root, UseShellExecute=false, CreateNoWindow=true, WindowStyle=ProcessWindowStyle.Hidden
            };
            string id=Guid.NewGuid().ToString("N");
            info.EnvironmentVariables["COMSOL_TUI_LAUNCHER"]=id;
            info.EnvironmentVariables["COMSOL_TUI_DESKTOP"]=id;
            info.EnvironmentVariables.Remove("COMSOL_EXPORT_RESTORE");
            info.EnvironmentVariables["PSModulePath"]=Path.Combine(Path.GetDirectoryName(host),"Modules")+";"+Environment.GetEnvironmentVariable("PSModulePath");
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\ComsolDesktop-"+id))
            using(var child=Process.Start(info)) {
                while(!ready.WaitOne(150)) {
                    if(child.HasExited) {
                        if(child.ExitCode==0 || ready.WaitOne(0)) return 0;
                        throw new InvalidOperationException("桌面启动失败。可运行 run.bat 查看详细错误。");
                    }
                }
            }
            return 0;
        } catch(Exception ex) {
            MessageBox.Show(ex.Message,"COMSOL 控制中台",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
}
