// Per-installation preferences. Both peers apply their own policy, never the other's paths.
namespace ComsolCli {
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Security.Cryptography;
    using System.Windows.Forms;

    public sealed partial class TerminalLink {
        string outputRoot, pickRoot, pickDir, pickKind;
        public string McpEntry {get;set;}
        string[] pickPaths=new string[0];
        string permittedOutput="", permitKey="", modelScope="", resultScope="";
        // The original policy stored a relative folder in PairRoot/output. A colon
        // cannot occur in an old folder name, so old grants stay unambiguous.
        const string JobScope="jobs:", LegacyScope="legacy:";
        string LegacyOutputRoot {get{return Path.Combine(PairRoot,"output");}}
        public string ModelRoot {get{return folder;}}
        public string JobOutputRoot {
            get{
                if(workspace.Length!=32)throw new InvalidOperationException("Missing pairing");
                return Path.Combine(OutputRoot,"远程作业",workspace);
            }
        }
        bool UsesJobRoot {get{return resultScope.StartsWith(JobScope,StringComparison.Ordinal);}}
        string ScopeFolder {
            get{
                if(UsesJobRoot)return resultScope.Substring(JobScope.Length);
                if(resultScope.StartsWith(LegacyScope,StringComparison.Ordinal))return resultScope.Substring(LegacyScope.Length);
                return resultScope;
            }
        }
        public bool ModelAllowed(string id){return modelScope==""||String.Equals(modelScope,id,StringComparison.OrdinalIgnoreCase);}
        public bool VisibleJob(string model,string result){
            try{
                if(modelScope!=""&&String.IsNullOrEmpty(model))return false;
                if(paired&&!String.IsNullOrEmpty(model)){
                    string source=Path.GetFullPath(model),root=Path.Combine(PairRoot,"models");
                    if(!Below(root,source))return false;
                    if(modelScope!=""){
                        string expected=Path.Combine(root,modelScope);
                        if(!String.Equals(Path.GetDirectoryName(source),expected,StringComparison.OrdinalIgnoreCase)||
                           !AllowedFile(expected,source))return false;
                    }else if(File.Exists(source))Batch.Local(source);
                    else ExistingParent(Path.GetDirectoryName(source));
                }
                if(paired)ResolveResult(result,true);
                return true;
            }catch(Exception){return false;}
        }
        public string PermittedResult(string requested){
            return ResolveResult(requested,false);
        }
        static bool Below(string root,string path){
            return path.StartsWith(root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase);
        }
        public static void EnsureJobFolder(string path){
            ExistingParent(path);
            Directory.CreateDirectory(path);
            Batch.Local(path);
        }
        static void ExistingParent(string path){
            for(string p=path;p!=null;p=Path.GetDirectoryName(p)){
                try{
                    var attributes=File.GetAttributes(p);
                    if((attributes&FileAttributes.Directory)==0||(attributes&FileAttributes.ReparsePoint)!=0)
                        throw new InvalidDataException();
                    Batch.Local(p);
                    return;
                }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
            }
            throw new InvalidDataException();
        }
        string ResolveResult(string requested,bool preview){
            if(!paired||workspace.Length!=32||String.IsNullOrEmpty(requested))throw new InvalidDataException();
            string path=Path.GetFullPath(requested).TrimEnd('\\');
            bool current=Below(JobOutputRoot,path);
            string root=current?JobOutputRoot:LegacyOutputRoot;
            if(!Below(root,path))throw new InvalidDataException();
            string limit=root;
            lock(gate){
                if(resultScope!=""){
                    if(UsesJobRoot!=current)throw new InvalidDataException();
                    if(ScopeFolder!="")limit=Child(root,ScopeFolder);
                    if(!Directory.Exists(limit))throw new InvalidDataException();
                }
            }
            // The queue can publish a pending job before its result folder exists.
            // A preview validates the existing parent chain. Downloads always
            // require a real directory and recheck it immediately before reading.
            if(Directory.Exists(path))Batch.Local(path);
            else if(preview)ExistingParent(path);
            else throw new InvalidDataException();
            if(String.Equals(path,limit,StringComparison.OrdinalIgnoreCase)||Below(limit,path))return path;
            if(Below(path,limit))return limit;
            throw new InvalidDataException();
        }
        public static bool TeamManaged;
        int teamMask,teamAgent;
        string teamOwner="";
        public void TeamGrant(int mask,int agent,string owner=""){
            lock(gate){
                if(teamMask==mask&&teamAgent==agent&&teamOwner==owner)return;
                if(teamOwner!=owner||mask==0)files=null;
                teamOwner=owner;
                teamMask=mask;teamAgent=agent;published="";lastSent="";AccessRevision++;
            }
        }
        bool ManagedPeer {get{return TeamManaged&&paired&&!personal;}}
        int agentMask, peerMask=7;
        bool shareWindow=true, manualDisk, manualMove;
        public int DiskEdit {get{lock(gate)return ManagedPeer||DiskMask==0?0:manualMove?2:1;}}
        public int DiskMask {get{lock(gate)return ManagedPeer?MemberAccess:paired&&!personal&&manualDisk&&(peerMask&Inspect)!=0?peerMask:0;}}
        public bool UnscopedJobs {get{return modelScope==""&&resultScope==""&&Allows(0,false);}}
        public bool ShareWindow {get{return !ManagedPeer&&shareWindow&&modelScope==""&&resultScope==""&&Allows(0,false);}}
        public const int Inspect=1, Submit=2, Download=4, ReadResult=8, UpdateHub=16;
        bool CanGrantUpdate { get { return paired && workspace.Length!=0; } }
        public string OutputRoot {get{return outputRoot??Path.Combine(Path.GetDirectoryName(folder),"output");}}
        public string ManagedRoot {get;set;}
        public string PairRoot {get{return ManagedPeer&&!String.IsNullOrEmpty(ManagedRoot)?Path.Combine(ManagedRoot,"接收区",workspace):Path.Combine(Path.GetDirectoryName(profile),"workspaces",workspace);}}
        public string ExportRoot {get{return permittedOutput.Length==0?OutputRoot:Child(OutputRoot,permittedOutput);}}
        public bool HasAgent {get{return agentMask!=0 && (!paired||personal);}}
        public int AgentMask {get{return ManagedPeer?agentMask&teamAgent:agentMask;}}
        public int AccessRevision {get;private set;}
        public int RemoteMask {get{return ManagedPeer?peerMask&teamMask:peerMask;}}
        public bool Allows(int operation,bool agent) {
            lock(gate){
                if(operation==11)return !agent&&(RemoteMask&(Inspect|Submit))==(Inspect|Submit);
                if(operation==10)return ManagedPeer&&!agent&&(RemoteMask&Inspect)!=0;
                if(ManagedPeer&&(operation==4||operation==5))return false;
                if(operation>=7&&operation<=9)return !agent&&(DiskMask&(1<<(operation-7)))!=0;
                if(operation==6)return agent&&CanGrantUpdate&&(AgentMask&UpdateHub)!=0;
                if(operation<0||operation>5||operation==2&&modelScope!="")return false;
                if(operation>=4&&agent)return false;
                int access=operation==0?Inspect:operation==3||operation==5?Download:Submit;
                return (RemoteMask&access)!=0 && (!agent||(AgentMask&access)!=0);
            }
        }
        public void ConfigurePaths(string root){
            lock(gate){
                outputRoot=Path.GetFullPath(root);
                LoadPermissions();
            }
        }
        string PolicyFile {get{return profile+".access";}}
        string Identity {get{return paired?workspace:"local";}}
        // Initialize only at creation. Never replace a stored denial or restore
        // broad permissions when an existing pairing loses its policy file.
        public void InitializeLocalAccess(){
            lock(gate){
                if(paired || profile==null || File.Exists(PolicyFile))return;
                agentMask=Inspect|Submit|Download|ReadResult;
                SavePermissions();
            }
        }
        void InitializePairAccess(){
            LoadPermissions();
            if(!pairingOnly || File.Exists(PolicyFile))return;
            agentMask=Inspect|Submit|Download|UpdateHub|(personal?ReadResult:0);
            manualDisk=!personal&&!TeamManaged;
            SavePermissions();
        }
        void LoadPermissions(){
            if(profile==null||paired&&workspace.Length==0)return;
            lock(gate){
                if(permitKey==Identity)return;
                permitKey=Identity;manualDisk=manualMove=false;agentMask=0;peerMask=7;shareWindow=true;permittedOutput=modelScope=resultScope="";
                if(!File.Exists(PolicyFile))return;
                try{
                    byte[] data=ProtectedData.Unprotect(File.ReadAllBytes(PolicyFile),Purpose,DataProtectionScope.CurrentUser);
                    using(var r=new BinaryReader(new MemoryStream(data))){
                        if(r.ReadString()!=Identity)return;
                        agentMask=r.ReadInt32()&(CanGrantUpdate?31:15);peerMask=r.ReadInt32()&7;permittedOutput=r.ReadString();
                        if(r.BaseStream.Position<r.BaseStream.Length){modelScope=r.ReadString();resultScope=r.ReadString();}
                        if(r.BaseStream.Position<r.BaseStream.Length)shareWindow=r.ReadBoolean();
                        if(r.BaseStream.Position<r.BaseStream.Length)manualDisk=r.ReadBoolean();
                        if(r.BaseStream.Position<r.BaseStream.Length)manualMove=r.ReadBoolean();
                    }
                }catch(Exception){agentMask=peerMask=0;permittedOutput=""; }
            }
        }
        static void ReplacePreference(string tmp,string file){
            for(int attempt=0;;attempt++){
                try{
                    if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
                    return;
                }catch(IOException){if(attempt>=4||!File.Exists(tmp))throw;}
                catch(UnauthorizedAccessException){if(attempt>=4||!File.Exists(tmp))throw;}
                System.Threading.Thread.Sleep(20*(1+attempt));
            }
        }
        void SavePermissions(){
            if(profile==null||String.IsNullOrEmpty(Identity))throw new IOException();
            string tmp=PolicyFile+".tmp-"+Guid.NewGuid().ToString("N");
            try{
                using(var data=new MemoryStream())
                using(var w=new BinaryWriter(data)){
                    w.Write(Identity);w.Write(agentMask);w.Write(peerMask);w.Write(permittedOutput);w.Write(modelScope);w.Write(resultScope);w.Write(shareWindow);
                    w.Write(manualDisk);w.Write(manualMove);
                    File.WriteAllBytes(tmp,ProtectedData.Protect(data.ToArray(),Purpose,DataProtectionScope.CurrentUser));
                }
                ReplacePreference(tmp,PolicyFile);
                permitKey=Identity;
                AccessRevision++;
                if(paired&&!personal){published="";lastSent="";}
            }catch{
                permitKey="";LoadPermissions();throw;
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        static string Child(string root,string rel){
            if(Path.IsPathRooted(rel))throw new InvalidDataException();
            string p=Path.GetFullPath(Path.Combine(root,rel));
            if(!Inside(root,p))throw new InvalidDataException();
            return p;
        }
        public static bool Inside(string root,string path){
            try{
                string full=Path.GetFullPath(path);
                string prefix=Path.GetFullPath(root).TrimEnd('\\')+"\\";
                if(!full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return false;
                Batch.Local(full);return true;
            }catch(Exception){return false;}
        }
        public static bool AllowedFile(string root,string file){
            return File.Exists(file)&&Inside(root,file)&&(File.GetAttributes(file)&(FileAttributes.System|FileAttributes.Hidden))==0;
        }
        static string Flag(bool value){return value?"开":"关";}
        static string ModelLabel(string path){
            try{
                Batch.Local(path);
                string[] files=Directory.GetFiles(path,"*.mph");
                string folderName=Path.GetFileName(path);
                if(files.Length!=1||!AllowedFile(path,files[0])||folderName.Length<18)return null;
                string date=folderName.Substring(7,2)+"-"+folderName.Substring(9,2);
                string time=folderName.Substring(12,2)+":"+folderName.Substring(14,2)+":"+folderName.Substring(16,2);
                return Clean(Path.GetFileName(files[0]))+"    "+date+" "+time;
            }catch(Exception){return null;}
        }
        public string[] PermissionOptions(){
            lock(gate) { LoadPermissions(); return PolicyLabels(); }
        }
        string[] PolicyLabels(){
            var entries=new List<string>();
            bool worker=paired&&!personal;
            if(worker){
                entries.Add("查看配对区的模型与进度    "+Flag((peerMask&Inspect)!=0));
                entries.Add("写入 models 并提交计算    "+Flag((peerMask&Submit)!=0));
                entries.Add("下载 output 中的结果    "+Flag((peerMask&Download)!=0));
                entries.Add("手动发送范围    output"+(permittedOutput==""?"":"\\"+permittedOutput));
                entries.Add("远程模型    "+(modelScope==""?"配对区 / models":"仅 "+(ModelLabel(Path.Combine(PairRoot,"models",modelScope))??"原模型已移除")+"  ·  禁止上传"));
                entries.Add("远程下载    "+(resultScope==""?"本设备全部新旧结果":
                    (UsesJobRoot?"新作业":"旧作业")+(ScopeFolder==""?" / 全部":" / "+ScopeFolder)));
            }
            entries.Add("Agent    查看模型、配方与进度    "+Flag((agentMask&Inspect)!=0));
            entries.Add("Agent    提交计算    "+Flag((agentMask&Submit)!=0));
            entries.Add("Agent    取回结果    "+Flag((agentMask&Download)!=0));
            if(worker)entries.Add("同步本窗口作业进度    "+Flag(ShareWindow));
            if(!worker)entries.Add("Agent    读取结果表格    "+Flag((agentMask&ReadResult)!=0));
            if(CanGrantUpdate)entries.Add("Agent    "+(worker?"允许对方更新本机中台":"更新此计算端中台")+"    "+Flag((agentMask&UpdateHub)!=0));
            if(worker&&!ManagedPeer)entries.Add("人工文件整理 · 允许重命名与移动    "+Flag(manualMove));
            if(worker&&!ManagedPeer)entries.Add("人工文件访问 · 全部本地盘浏览、读取及新增    "+Flag(manualDisk));
            if(!worker&&!String.IsNullOrEmpty(McpEntry))entries.Add("复制 MCP 启动命令");
            entries.Add("返回");
            return entries.ToArray();
        }
        public void Permissions(){
            bool worker=paired&&!personal;
            Display("policy",worker?"计算端权限":"Agent 权限",ManagedPeer?"团队文件限定在成员自己的目录。查看、提交和下载分别控制浏览、新增和读取。":worker?
                "人工文件访问独立于作业目录限制，仅供配对控制端，按查看、提交、下载权限分别浏览、新增、读取。":
                "仅开放已开启的操作。远程操作还需计算端授权。",PermissionOptions());
        }
        void ChangePermission(int index){
            int offset=paired&&!personal?6:0;
            if(index==choices.Length-1){Home();return;}
            if(offset>0&&!ManagedPeer&&index==choices.Length-3){
                manualMove=!manualMove;SavePermissions();Permissions();return;
            }
            if(offset>0&&!ManagedPeer&&index==choices.Length-2){
                manualDisk=!manualDisk;if(!manualDisk)manualMove=false;SavePermissions();Permissions();return;
            }
            if(offset>0&&index==9){
                if(modelScope!=""||resultScope!=""||!Allows(0,false)){
                    note="当前目录或查看权限受限，仅同步授权范围内的作业。";revision++;return;
                }
                shareWindow=!shareWindow;SavePermissions();Permissions();return;
            }
            if(CanGrantUpdate&&index==offset+4){
                agentMask^=UpdateHub;SavePermissions();Permissions();return;
            }
            if(offset==0&&index==(CanGrantUpdate?5:4)){
                Clipboard.SetText("powershell.exe -NoProfile -NonInteractive -File \""+McpEntry+"\"");
                note="已复制。请在 Agent 的 MCP 设置中添加本地 stdio 服务。";revision++;return;
            }
            if(offset>0&&index==3){Browse("scope",OutputRoot,OutputRoot);return;}
            if(offset>0&&index==5){ResultRoots();return;}
            if(offset>0&&index==4){
                string root=Path.Combine(PairRoot,"models");
                Browse("modelScope",root,root);return;
            }
            if(index<offset)peerMask^=1<<index;
            else agentMask^=1<<(index-offset);
            SavePermissions();Permissions();
        }
        void Home(){
            if(online)Ready(personal?"进入远程工作区，选好模型后按 Enter 提交。":"本机接收已授权的远程作业。");
            else if(backgroundWait!=null){
                var previous=backgroundWait;backgroundWait=null;
                Display(previous.Stage,previous.Status,previous.Note,previous.Choices);
            }
            else if(paired)Saved("已保存配对");
            else StartPage();
        }
        bool pairingOnly;
        public void BeginPairing(){
            lock(gate){
                if(stopped||paired||stage!="start"||pairingOnly)return;
                pairingOnly=true;
                StartPage();
            }
        }
        void StartPage(){
            var options=new List<string>{"本机作为控制端    创建邀请，向对方提交作业","本机作为计算端    接受邀请，在本机运行 COMSOL"};
            if(!pairingOnly)options.Add("Agent 权限");
            Display("start","本机在这次连接中做什么？",
                "仅连接可信设备。新配对默认开放作业、Agent、更新和人工磁盘访问。",options.ToArray());
        }
        void ResultRoots(){
            pickRoot=pickDir="";pickKind="resultRoots";
            pickPaths=new[]{"",JobOutputRoot,LegacyOutputRoot,null};
            Display("browse","远程下载范围","仅限本设备。进入目录可继续缩小范围。",
                "允许本设备全部新旧结果","▸  新作业 · output / 远程作业 / 本设备","▸  旧作业 · 配对区 / output","返回");
            focus=resultScope==""?0:UsesJobRoot?1:2;
        }
        void ChooseResultRoot(int index,bool select){
            if(index==3){Permissions();focus=5;return;}
            if(index==0){resultScope="";SavePermissions();Permissions();focus=5;return;}
            string root=pickPaths[index];
            Browse("resultScope",root,root);
            if(select)StepBrowser(0,true);
        }
        void Browse(string kind,string root,string current){
            if(Directory.Exists(root))Batch.Local(root);
            else EnsureJobFolder(root);
            if(current!=root&&!Inside(root,current))throw new InvalidDataException();
            var labels=new List<string>();
            var paths=new List<string>();
            bool files=kind=="model";
            bool scope=kind=="scope"||kind=="modelScope"||kind=="resultScope";
            var dirs=new List<string>();
            var models=new List<string>();
            foreach(string p in Directory.EnumerateFileSystemEntries(current)){
                string name=Path.GetFileName(p);
                if(name.StartsWith(".")||name.StartsWith("TEMP_",StringComparison.OrdinalIgnoreCase)||name!=Clean(name))continue;
                FileAttributes attr=File.GetAttributes(p);
                if((attr&(FileAttributes.Hidden|FileAttributes.System|FileAttributes.ReparsePoint))!=0)continue;
                if((attr&FileAttributes.Directory)!=0){
                    if(kind=="modelScope"&&(!name.StartsWith("模型_")||current!=root))continue;
                    dirs.Add(p);
                }
                else if(files&&name.EndsWith(".mph",StringComparison.OrdinalIgnoreCase))models.Add(p);
                if(dirs.Count+models.Count>8192)throw new InvalidDataException();
            }
            dirs.Sort(StringComparer.CurrentCultureIgnoreCase);
            models.Sort(StringComparer.CurrentCultureIgnoreCase);
            if(!files&&current!=root || scope || !files&&dirs.Count==0){
                labels.Add(scope?(current==root?"允许整个目录":"只允许此目录及子目录"):"发送此目录");paths.Add("");
            }
            foreach(string p in models){labels.Add(Path.GetFileName(p));paths.Add(p);}
            foreach(string p in dirs){
                if(kind=="modelScope"){
                    string label=ModelLabel(p);
                    if(label==null)continue;
                    labels.Add(label+(Path.GetFileName(p)==modelScope?"    当前":""));
                }else labels.Add("▸  "+Path.GetFileName(p));
                paths.Add(p);
            }
            labels.Add(current==root?"返回":"上一级");paths.Add(null);
            pickRoot=root;pickDir=current;pickKind=kind;pickPaths=paths.ToArray();
            string pathLabel=(files?"models":"output")+(current==root?"":current.Substring(root.Length));
            if(kind=="result"&&permittedOutput!="")pathLabel="output\\"+permittedOutput+current.Substring(root.Length);
            if(kind=="modelScope")pathLabel="配对区 / models"+current.Substring(root.Length);
            if(kind=="resultScope")pathLabel=(root==JobOutputRoot?"新作业 / 本设备":"旧作业 / 本设备")+current.Substring(root.Length);
            Display("browse",kind=="modelScope"?"选择一个模型后将禁止上传新模型":kind=="resultScope"?"远程下载范围":files?"发送模型":kind=="scope"?"限制手动发送范围":"发送结果文件夹",
                    pathLabel,labels.ToArray());
            if(scope && current==root){
                string permitted=kind=="modelScope"?modelScope:kind=="resultScope"?
                    (UsesJobRoot==(root==JobOutputRoot)?ScopeFolder:""):permittedOutput;
                if(permitted!=""){
                    int index=paths.IndexOf(Path.Combine(root,permitted.Split('\\')[0]));
                    focus=index>0?index:paths.Count-1;
                }
            }
        }
        void StepBrowser(int index,bool select){
            if(pickKind=="resultRoots"){ChooseResultRoot(index,select);return;}
            string path=pickPaths[index];
            if(path==null){
                if(pickDir!=pickRoot){
                    string previous=pickDir;
                    Browse(pickKind,pickRoot,Path.GetDirectoryName(previous));
                    focus=Array.IndexOf(pickPaths,previous);
                }else if(pickKind=="resultScope"){
                    bool current=pickRoot==JobOutputRoot;
                    ResultRoots();focus=current?1:2;
                }else if(pickKind=="scope"||pickKind=="modelScope"){
                    Permissions();focus=pickKind=="scope"?3:4;
                }else Home();
                return;
            }
            if(path=="")path=pickDir;
            if(path!=pickRoot&&!Inside(pickRoot,path))throw new InvalidDataException();
            if(path!=pickDir&&pickKind!="modelScope"&&Directory.Exists(path)&&(!select||pickKind=="model")){
                Browse(pickKind,pickRoot,path);return;
            }
            if(pickKind=="modelScope"||pickKind=="resultScope"){
                string selected=path==pickRoot?"":path.Substring(pickRoot.Length).TrimStart('\\');
                if(!Directory.Exists(path))throw new InvalidDataException();
                Batch.Local(path);
                if(pickKind=="modelScope"){
                    if(selected!=""&&ModelLabel(path)==null)throw new InvalidDataException();
                    modelScope=selected;
                }else resultScope=(pickRoot==JobOutputRoot?JobScope:LegacyScope)+selected;
                SavePermissions();Permissions();focus=pickKind=="modelScope"?4:5;return;
            }
            if(pickKind=="scope"){
                permittedOutput=path==pickRoot?"":path.Substring(pickRoot.Length).TrimStart('\\');
                SavePermissions();Permissions();focus=3;return;
            }
            if(pickKind=="model"&&!AllowedFile(folder,path))throw new InvalidDataException();
            if(pickKind=="result"&&(!Directory.Exists(path)||path!=ExportRoot&&!Inside(ExportRoot,path)))throw new InvalidDataException();
            source=path;Display("busy","正在核对文件","准备发送清单","取消传输");
        }
        public void Navigate(int rev,int index,int mode){
            lock(gate){
                if(stopped||updateReserved||rev!=revision&&mode<3)return;
                try{
                    if(mode>=3){
                        if(stage=="busy"||stage=="closing"||stage=="review"||stage=="receive"){
                            note="当前正在传输或确认文件。请先完成或取消。";revision++;return;
                        }
                        if(mode==3){
                            if(stage!="waiting"&&stage!="vpnListen"&&stage!="invite")Home();
                            return;
                        }
                        if(!paired){note="完成配对后可以切换线路。";revision++;return;}
                        KeepWaiting();
                        if(mode==4)RoutePage();
                        if(mode==5)Permissions();
                        return;
                    }
                    if(stage=="browse"&&mode!=0){
                        if(index<0||index>=pickPaths.Length)return;
                        StepBrowser(mode==1?pickPaths.Length-1:index,mode==2);return;
                    }
                    if(mode==1){
                        if(stage=="routeAddress"||paired&&(stage=="address"||stage=="newAddress")){RoutePage();return;}
                        if(stage=="invite"||stage=="grant"||stage=="error"||stage=="closed"){Dispose();return;}
                        if(stage=="routes"||stage=="policy"||stage=="address"||stage=="grant"||stage=="forget"){Home();return;}
                        if(stage=="review"||stage=="receive"){Choose(rev,0);return;}
                    }
                    Choose(rev,index);
                }catch(Exception){note="目录不可用，已保留原设置";revision++;}
            }
        }
    }
}
