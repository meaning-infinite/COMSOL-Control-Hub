namespace ComsolCli {
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;

    public sealed class TeamUsage {
        public string Name,Path,Largest="";
        public long Inputs,Solved,Results,Other,Total,LargestBytes,Stale;
        public int Errors;
    }
    public sealed class TeamStorage {
        public volatile bool Paused,Done;
        public string Error="",Source,Target;
        public long Files,Bytes,Copied;
        public DateTime Started;
        public TeamUsage[] Usage;
        readonly Dictionary<string,string> verified=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool GetVolumeNameForVolumeMountPoint(string path,StringBuilder volume,int length);
        public static string Volume(string root){
            var name=new StringBuilder(1024);
            return GetVolumeNameForVolumeMountPoint(root,name,name.Capacity)?name.ToString():root;
        }
        static string Root(string path) {
            if(String.IsNullOrWhiteSpace(path)||path.Length<4||path[1]!=':'||path[2]!='\\'||path.Substring(2).Contains(":"))
                throw new IOException("请选择本地磁盘上的独立子目录");
            var full=Path.GetFullPath(path).TrimEnd('\\');
            if(full.Length<4)throw new IOException("不能选用磁盘根目录");
            for(var p=new DirectoryInfo(full);p!=null;p=p.Parent){
                try {if((File.GetAttributes(p.FullName)&FileAttributes.ReparsePoint)!=0)throw new IOException("不允许文件系统链接");}
                catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
            }
            return full;
        }
        public static void Ensure(string path){Directory.CreateDirectory(Root(path));Root(path);}
        public static bool Within(string path,string root){
            return Root(path).StartsWith(Root(root)+"\\",StringComparison.OrdinalIgnoreCase);
        }
        public static void Separate(string x,string y){
            if((Root(x)+"\\").StartsWith(Root(y)+"\\",StringComparison.OrdinalIgnoreCase)||
               (Root(y)+"\\").StartsWith(Root(x)+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("不能使用相同或嵌套目录");
        }
        static IEnumerable<FileInfo> Walk(string path,bool strict,TeamUsage u){
            var todo=new Stack<string>();todo.Push(Root(path));
            while(todo.Count>0){
                var dir=todo.Pop();
                FileSystemInfo[] children;
                try {children=new DirectoryInfo(Root(dir)).GetFileSystemInfos();}
                catch(Exception){if(strict)throw;u.Errors++;continue;}
                foreach(var item in children){
                    if((item.Attributes&FileAttributes.ReparsePoint)!=0){
                        if(strict)throw new IOException("迁移目录含链接 "+item.Name);
                        u.Errors++;continue;
                    }
                    if(item is DirectoryInfo)todo.Push(item.FullName);else yield return (FileInfo)item;
                }
            }
        }
        public static TeamStorage Scan(string[] names,string[] paths){
            var task=new TeamStorage();
            Task.Run(delegate {
                try {
                    var totals=new Dictionary<string,TeamUsage>();
                    for(int i=0;i<paths.Length;i++){
                        TeamUsage u;
                        if(!totals.TryGetValue(names[i],out u))totals[names[i]]=u=new TeamUsage{Name=names[i],Path=paths[i]};
                        if(!Directory.Exists(paths[i]))continue;
                        foreach(var f in Walk(paths[i],false,u)){
                            try{
                                long n=f.Length;u.Total+=n;
                                if(f.FullName.Contains("\\已求解\\"))u.Solved+=n;
                                else if(f.FullName.Contains("\\输入\\")||f.FullName.Contains("\\模型\\"))u.Inputs+=n;
                                else if(f.FullName.Contains("\\导出结果\\")&&!f.FullName.Contains("\\log\\"))u.Results+=n;
                                else u.Other+=n;
                                if(n>u.LargestBytes){u.LargestBytes=n;u.Largest=f.FullName;}
                                if(f.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-90))u.Stale+=n;
                            }catch(IOException){u.Errors++;}
                        }
                    }
                    task.Usage=totals.Values.OrderByDescending(x=>x.Total).ToArray();
                }catch(Exception e){task.Error=e.Message;}finally{task.Done=true;}
            });return task;
        }
        static string Digest(string file){
            using(var sha=SHA256.Create())using(var s=File.OpenRead(Root(file)))return BitConverter.ToString(sha.ComputeHash(s));
        }
        public static TeamStorage Migrate(string source,string target){
            Separate(source,target);
            var task=new TeamStorage{Source=Root(source),Target=Root(target),Started=DateTime.UtcNow};
            Task.Run(delegate {
                try{
                    var files=Walk(task.Source,true,null).ToArray();
                    long need=0;
                    foreach(var f in files){
                        if(f.Extension.Equals(".lock",StringComparison.OrdinalIgnoreCase)||f.Extension.Equals(".recovery",StringComparison.OrdinalIgnoreCase))
                            throw new IOException("检测到占用或恢复文件，延后迁移");
                        string dest=task.Target+f.FullName.Substring(task.Source.Length);
                        task.Bytes+=f.Length;
                        if(!File.Exists(dest))need+=f.Length;
                        else if(Digest(dest)!=Digest(f.FullName))throw new IOException("目标有同名不同内容文件 "+f.Name);
                    }
                    if(new DriveInfo(Path.GetPathRoot(task.Target)).AvailableFreeSpace<need)throw new IOException("目标空间不足");
                    Ensure(task.Target);
                    byte[] block=new byte[1024*1024];
                    foreach(var f in files){
                        var relative=f.FullName.Substring(task.Source.Length);
                        var dest=task.Target+relative;
                        Ensure(Path.GetDirectoryName(dest));
                        if(!File.Exists(dest)){
                            var temp=Path.Combine(Path.GetDirectoryName(dest),"TEMP_"+Guid.NewGuid().ToString("N"));
                            try {
                                using(var input=File.OpenRead(Root(f.FullName)))using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                                    int n;
                                    while((n=input.Read(block,0,block.Length))>0){
                                        while(task.Paused)Thread.Sleep(150);
                                        output.Write(block,0,n);task.Copied+=n;
                                    }
                                    output.Flush(true);
                                }
                                if(Digest(temp)!=Digest(f.FullName))throw new IOException("复制校验失败 "+f.Name);
                                File.SetLastWriteTimeUtc(temp,f.LastWriteTimeUtc);File.Move(temp,dest);
                            } finally { if(File.Exists(temp))File.Delete(temp); }
                        }else task.Copied+=f.Length;
                        var hash=Digest(dest);
                        if(hash!=Digest(f.FullName))throw new IOException("源文件已改变 "+f.Name);
                        task.verified.Add(relative,hash);task.Files++;
                    }
                }catch(Exception e){task.Error=e.Message;}finally{task.Done=true;}
            });return task;
        }
        // Local UI confirmation only. Never accept deletion manifests from the wire.
        public int RemoveVerified(){
            if(!Done||Error!="")throw new IOException("请先完成迁移");
            int count=0;
            foreach(var pair in verified){
                var file=Source+pair.Key;
                try{
                    if(File.Exists(file)&&!File.Exists(file+".lock")&&Digest(Target+pair.Key)==pair.Value&&Digest(file)==pair.Value){
                        File.Delete(file);count++;
                    }
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return count;
        }
    }
}
