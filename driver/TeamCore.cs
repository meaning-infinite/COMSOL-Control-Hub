namespace ComsolCli {
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Text.RegularExpressions;

    public sealed class TeamStore : IDisposable {
        const string Lib="winsqlite3.dll";
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode)] static extern int sqlite3_open16(string file,out IntPtr db);
        [DllImport(Lib)] static extern int sqlite3_close(IntPtr db);
        [DllImport(Lib)] static extern int sqlite3_busy_timeout(IntPtr db,int ms);
        [DllImport(Lib)] static extern IntPtr sqlite3_errmsg16(IntPtr db);
        [DllImport(Lib,CharSet=CharSet.Unicode)] static extern int sqlite3_prepare16_v2(IntPtr db,string sql,int size,out IntPtr stmt,IntPtr tail);
        [DllImport(Lib,CharSet=CharSet.Unicode)] static extern int sqlite3_bind_text16(IntPtr stmt,int index,string value,int bytes,IntPtr copy);
        [DllImport(Lib)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Lib)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int col);
        [DllImport(Lib)] static extern int sqlite3_finalize(IntPtr stmt);
        IntPtr db;
        void Check(int code){if(code!=0)throw new IOException("团队数据库 "+Marshal.PtrToStringUni(sqlite3_errmsg16(db)));}
        public TeamStore(string file) {
            try {
                Check(sqlite3_open16(file,out db));Check(sqlite3_busy_timeout(db,5000));
                Run("CREATE TABLE IF NOT EXISTS kv(k TEXT PRIMARY KEY,v TEXT NOT NULL)");
                Run("CREATE TABLE IF NOT EXISTS events(id INTEGER PRIMARY KEY,description TEXT NOT NULL)");
            } catch { Dispose();throw; }
        }
        public void Dispose(){if(db!=IntPtr.Zero){sqlite3_close(db);db=IntPtr.Zero;}}
        string[] Run(string sql,params string[] args) {
            if(db==IntPtr.Zero)throw new ObjectDisposedException("TeamStore");
            IntPtr s;Check(sqlite3_prepare16_v2(db,sql,-1,out s,IntPtr.Zero));
            try {
                for(int i=0;i<args.Length;i++)Check(sqlite3_bind_text16(s,i+1,args[i]??"",-1,new IntPtr(-1)));
                var result=new List<string>();
                for(;;){
                    int code=sqlite3_step(s);
                    if(code==101)return result.ToArray();
                    if(code!=100)Check(code);
                    result.Add(Marshal.PtrToStringUni(sqlite3_column_text16(s,0)));
                }
            } finally { sqlite3_finalize(s); }
        }
        public string Read(string key){return Run("SELECT v FROM kv WHERE k=?",key).FirstOrDefault()??"";}
        public string[] History(int offset){return Run("SELECT description FROM events ORDER BY id DESC LIMIT 100 OFFSET ?",Math.Max(0,offset).ToString());}
        public void Write(string key,string before,string after,string action){
            Run("BEGIN IMMEDIATE");
            try {
                if(Read(key)!=(before??""))throw new InvalidOperationException("内容已更新，请刷新后重试");
                Run("INSERT OR REPLACE INTO kv(k,v) VALUES(?,?)",key,after);
                if(!String.IsNullOrEmpty(action))Run("INSERT INTO events(description) VALUES(?)",DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+action);
                Run("COMMIT");
            } catch {Run("ROLLBACK");throw;}
        }
        public void Backup(string path){if(File.Exists(path))throw new IOException("备份已存在");Run("VACUUM INTO ?",path);}
        public static string Label(string value){
            var s=(value??"").Trim().Normalize();
            if(s.Length==0||new StringInfo(s).LengthInTextElements>32||s.Length>128||Regex.IsMatch(s,@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]"))
                throw new ArgumentException("名称需为 1 至 32 个可见字符");
            return s;
        }
        [DllImport("kernel32.dll")] static extern bool GetLogicalProcessorInformationEx(int kind,IntPtr data,ref int bytes);
        public static int[] Physical(int count) {
            var cores=new int[count];int bytes=0;
            GetLogicalProcessorInformationEx(0,IntPtr.Zero,ref bytes);
            if(bytes<=0)return cores;
            var data=Marshal.AllocHGlobal(bytes);
            try {
                if(!GetLogicalProcessorInformationEx(0,data,ref bytes))return cores;
                for(int p=0;p<bytes;){
                    int len=Marshal.ReadInt32(data,p+4);
                    if(len<32+IntPtr.Size+2||len>bytes-p)throw new IOException("无法核对处理器拓扑");
                    int g=Marshal.ReadInt16(data,p+32+IntPtr.Size);
                    if(g>=0&&g<count)cores[g]++;
                    p+=len;
                }
                return cores;
            } finally { Marshal.FreeHGlobal(data); }
        }
    }
    public sealed class TeamGroup {
        public int Id,Logical,Physical,Limit=-1,Extra=1;
        public int Slots {get{return Limit<0?(Logical>32?2:1):Limit;}}
    }
    public sealed class TeamTask {
        public string Key,Owner,Status,Rule="",Wait="";
        public int Group=-1,Cores,Rank,Chosen=-1,Allocated,Ahead,Position;
        public long Created,Urgent,Start;
        public double Remaining=-1,Estimate=-1,Delay=-1;
        public bool Paused,Exclusive,NeedsExport,UnknownExport,Ready;
    }
    public static class TeamPlan {
        sealed class Slot { public TeamTask Job; public double End; public bool Export; }
        public static TeamTask[] Order(TeamTask[] input,TeamGroup[] groups,long now,int hours,int burst,int licenses){
            foreach(var item in input){
                item.Ready=item.UnknownExport=false;item.Ahead=item.Position=item.Allocated=0;
                item.Chosen=-1;item.Delay=-1;item.Wait="";
            }
            var active=input.Where(j=>j.Status=="running").ToList();
            var history=input.Where(j=>j.Start>0).OrderByDescending(j=>j.Start).ToList();
            int streak=history.TakeWhile(j=>j.Urgent>0).Count();
            var used=new Dictionary<string,long>();
            foreach(var j in history)if(!used.ContainsKey(j.Owner))used[j.Owner]=j.Start;
            var pending=input.Where(j=>j.Status=="pending"&&!j.Paused).OrderBy(j=>j.Created).ToList();
            var result=new List<TeamTask>();
            var slots=active.Select(j=>new Slot{Job=j,End=j.Remaining<0?Double.PositiveInfinity:Math.Max(1,j.Remaining),Export=j.NeedsExport}).ToList();
            int position=0;
            foreach(var a in active)a.Chosen=a.Group;
            long protectAfter=now-TimeSpan.FromHours(hours).Ticks;
            while(pending.Count>0){
                bool turn=streak>=burst&&pending.Any(t=>t.Urgent==0);
                Func<TeamTask,int> tier=t=>t.Rank>0?0:t.Created<=protectAfter?1:t.Urgent>0?(turn?4:2):3;
                TeamTask j=null;int bestTier=6;long bestTime=0;
                foreach(var next in pending){
                    int priority=tier(next);
                    if(priority>bestTier)continue;
                    long time=priority==0?next.Rank:priority==3?(used.ContainsKey(next.Owner)?used[next.Owner]:0):priority==2?next.Urgent:next.Created;
                    if(priority<bestTier||time<bestTime){j=next;bestTier=priority;bestTime=time;}
                }
                pending.Remove(j);j.Position=++position;
                j.Rule=tier(j)==0?"人工调度":tier(j)==1?"等待保护":j.Urgent>0?"加急":"";
                used[j.Owner]=now+position;streak=j.Urgent>0?streak+1:0;
                double best=Double.PositiveInfinity;int bestBusy=Int32.MaxValue;bool extra=false;
                foreach(var g in groups){
                    if(j.Group>=0&&j.Group!=g.Id||g.Slots==0||g.Physical<=0||j.Cores>g.Physical)continue;
                    int request=j.Exclusive?g.Physical:j.Cores>0?j.Cores:Math.Max(1,g.Physical/g.Slots);
                    var own=slots.Where(s=>s.Job.Chosen==g.Id).ToList();
                    foreach(double at in new[]{0d}.Concat(slots.Select(s=>s.End).Distinct().OrderBy(x=>x))){
                        if(Double.IsInfinity(at)||at>best)break;
                        if(licenses>0&&slots.Count(s=>s.End>at)>=licenses)continue;
                        var busy=own.Where(s=>s.End>at).ToList();
                        if(busy.Any(s=>s.Job.Exclusive)||j.Exclusive&&busy.Count>0)continue;
                        bool overflow=busy.Count>=g.Slots||busy.Sum(s=>s.Job.Allocated>0?s.Job.Allocated:s.Job.Cores)+request>g.Physical;
                        if(overflow&&(j.Urgent==0||g.Extra==0||busy.Count>=g.Slots+g.Extra))continue;
                        if(at==best&&(overflow&&!extra||overflow==extra&&busy.Count>=bestBusy))break;
                        best=at;bestBusy=busy.Count;extra=overflow;j.Chosen=g.Id;j.Allocated=request;
                        j.UnknownExport=slots.Any(s=>s.Export&&s.End<=at&&(s.Job.Chosen==g.Id||licenses>0));
                        break;
                    }
                }
                if(j.Chosen<0){
                    j.Wait="等待资源或前项估时";
                    var target=groups.FirstOrDefault(g=>(j.Group<0||g.Id==j.Group)&&g.Slots>0&&g.Physical>=j.Cores);
                    if(target!=null){j.Chosen=target.Id;j.Allocated=target.Physical;}
                }else{
                    j.Delay=best;j.Ready=best==0;
                    if(extra&&j.Ready)j.Rule="加急并行";
                    else if(j.Ready&&j.Rule==""&&result.Any(p=>!p.Ready))j.Rule="空闲回填";
                    if(!j.Ready)j.Wait=j.Exclusive?"资源预留":"等待计算位置";
                }
                if(!j.Ready&&j.Exclusive&&j.Chosen>=0&&j.Rule=="")j.Rule="资源预留";
                j.Ahead=result.Count(p=>p.Chosen==j.Chosen&&j.Chosen>=0);
                result.Add(j);
                if(j.Chosen>=0)slots.Add(new Slot{Job=j,End=j.Estimate>0?best+j.Estimate:Double.PositiveInfinity,Export=j.UnknownExport});
            }
            foreach(var j in input.Where(j=>j.Paused&&j.Status=="pending")){j.Rule="已暂停";result.Add(j);}
            return result.ToArray();
        }
    }
    public static class DofReader {
        static readonly Regex line=new Regex(@"(?:求解的自由度数|求解自由度数|Number of degrees of freedom solved for|HUB_DOF)\s*[:：=]\s*([\d,]+)(?:[^\r\n\d]*?([\d,]+)\s*(?:internal DOFs?|个?内部自由度))?",RegexOptions.IgnoreCase);
        sealed class Cursor {public long Pos,Min,Max,Last,Internal; public string Tail="";public DateTime Stamp;}
        static readonly Dictionary<string,Cursor> files=new Dictionary<string,Cursor>(StringComparer.OrdinalIgnoreCase);
        public static string Read(string file){
            lock(files){
                try{
                    var f=new FileInfo(file);
                    if(!f.Exists)return "";
                    Cursor c;
                    if(files.Count>4096)files.Clear();
                    if(!files.TryGetValue(file,out c)||c.Pos>f.Length||c.Pos==f.Length&&c.Stamp!=f.LastWriteTimeUtc)files[file]=c=new Cursor();
                    if(c.Pos<f.Length){
                        using(var s=f.Open(FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                            s.Position=c.Pos;
                            using(var reader=new StreamReader(s,Encoding.UTF8,true)){
                                var text=c.Tail+reader.ReadToEnd();
                                int cut=text.LastIndexOf('\n')+1;
                                c.Tail=text.Substring(Math.Max(cut,text.Length-512));
                                foreach(Match m in line.Matches(text.Substring(0,cut))){
                                    long n;
                                    if(!Int64.TryParse(m.Groups[1].Value.Replace(",",""),out n)||n<=0)continue;
                                    c.Last=n;c.Max=Math.Max(c.Max,n);c.Min=c.Min==0?n:Math.Min(c.Min,n);
                                    Int64.TryParse(m.Groups[2].Value.Replace(",",""),out c.Internal);
                                }
                                c.Pos=s.Position;c.Stamp=f.LastWriteTimeUtc;
                            }
                        }
                    }
                    return c.Last==0?"":c.Last.ToString("N0",CultureInfo.InvariantCulture)+(c.Min==c.Max?"":" ("+c.Min+"–"+c.Max+")")+(c.Internal>0?" + "+c.Internal+" 内部":"");
                }catch(IOException){return "";}catch(UnauthorizedAccessException){return "";}
            }
        }
    }
}
