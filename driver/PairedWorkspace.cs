// Windows CurrentUser protection. Only the established peer is saved, never the invitation.
namespace ComsolCli {
    using System;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Net.Security;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Security.Authentication;
    using System.Threading;

    public sealed partial class TerminalLink {
        readonly string profile;
        volatile bool paired, online;
        string workspace="";
        public bool Online { get {return online;} }
        public string Latency {get;private set;}
        public bool Personal { get {return personal;} }
        public bool Paired { get {return paired;} }
        public string Workspace { get {return workspace;} }
        public TerminalLink(string models,string file,bool resume) : this(models) {
            profile=file;
            if(!File.Exists(file))return;
            paired=true;
            // The device list must know the role and permissions before any worker runs.
            try {
                byte[] data=ReadProfile();
                try{
                    using(var r=new BinaryReader(new MemoryStream(data))){
                        workspace=new Guid(ReadBytes(r,16)).ToString("N");personal=r.ReadBoolean();
                    }
                }finally{Array.Clear(data,0,data.Length);}
                LoadPermissions();
                if(resume)ConnectSaved();
                else if(RestoreRoute())Saved("配对已保留");
            }catch(Exception){Saved("配对信息无法读取，请取消配对并重新连接。");}
        }
        byte[] ReadProfile(){
            if(new FileInfo(profile).Length>65536)throw new InvalidDataException();
            return ProtectedData.Unprotect(File.ReadAllBytes(profile),Purpose,DataProtectionScope.CurrentUser);
        }
        void Saved(string message){
            Display("saved",Role+" · 已配对",message,"重新连接","取消配对",personal?"更换直连网卡":"粘贴新地址",personal?"Agent 权限":"访问范围与 Agent 权限","网络线路");
        }
        void ReplaceAddress(IPAddress next){
            if(!ValidAddress(next))throw new InvalidDataException();
            byte[] data=ProtectedData.Unprotect(File.ReadAllBytes(profile),Purpose,DataProtectionScope.CurrentUser);
            string tmp=profile+".tmp-"+Guid.NewGuid().ToString("N");
            try{
                using(var mem=new MemoryStream(data))
                using(var r=new BinaryReader(mem)){
                    if(new Guid(ReadBytes(r,16)).ToString("N")!=workspace||r.ReadBoolean()!=personal)
                        throw new InvalidDataException();
                    mem.Write(next.GetAddressBytes(),0,4);
                }
                File.WriteAllBytes(tmp,ProtectedData.Protect(data,Purpose,DataProtectionScope.CurrentUser));
                // Keep the old profile intact if a scanner holds either file.
                for(int attempt=0;;attempt++){
                    try{File.Replace(tmp,profile,null);break;}
                    catch(IOException ex){
                        int code=ex.HResult&65535;
                        if((code!=32&&code!=33)||attempt==6)throw;
                        Thread.Sleep(20<<attempt);
                    }
                }
            }finally{Array.Clear(data,0,data.Length);if(File.Exists(tmp))File.Delete(tmp);}
            if(personal){
                invitation=next.ToString();
                Display("newAddress","控制端 · 地址已更新","在计算端粘贴新地址，无需重新配对。","复制新地址","重新连接");
            }else Saved("地址已更新，原配对已保留。");
        }
        static readonly byte[] Purpose=Utf8.GetBytes("COMSOL TUI paired workspace 1");
        void SavePair(IPEndPoint endpoint,byte[] pin,byte[] secret,byte[] pfx){
            if(String.IsNullOrEmpty(profile))return;
            lock(gate){
                if(stopped)throw new IOException();
                var id=Guid.NewGuid();
                byte[] encrypted;
                using(var mem=new MemoryStream())
                using(var w=new BinaryWriter(mem)){
                    w.Write(id.ToByteArray());w.Write(personal);w.Write(endpoint.Address.GetAddressBytes());
                    w.Write((ushort)endpoint.Port);w.Write(pin);w.Write(secret);w.Write(pfx.Length);w.Write(pfx);
                    try{encrypted=ProtectedData.Protect(mem.ToArray(),Purpose,DataProtectionScope.CurrentUser);}
                    finally{Array.Clear(mem.GetBuffer(),0,(int)mem.Length);}
                }
                string temp=profile+".tmp-"+Guid.NewGuid().ToString("N");
                try {
                    File.WriteAllBytes(temp,encrypted);
                    File.Move(temp,profile);
                }finally{if(File.Exists(temp))File.Delete(temp);}
                workspace=id.ToString("N");paired=true;InitializePairAccess();
            }
        }
        bool RestoreRoute(){
            try{LoadRoute();return true;}
            catch(Exception){Saved("线路设置无法读取，请重新选择线路。配对已保留。");return false;}
        }
        void ConnectSaved(){
            if(thread!=null && thread.IsAlive||!RestoreRoute())return;
            leaving=false;reconnects=0;Latency="";listener=null;viaOverlay=false;
            Display("waiting","连接中","正在恢复已配对的设备","停止连接");
            Start(delegate{
                byte[] plain=ReadProfile();
                byte[] pin,secret,pfx;IPEndPoint ep;
                try{
                    using(var r=new BinaryReader(new MemoryStream(plain))){
                        if(new Guid(ReadBytes(r,16)).ToString("N")!=workspace||r.ReadBoolean()!=personal)
                            throw new InvalidDataException();
                        var ip=new IPAddress(ReadBytes(r,4));int port=r.ReadUInt16();
                        if(!ValidAddress(ip)||port<1024)throw new InvalidDataException();
                        ep=new IPEndPoint(ip,port);pin=ReadBytes(r,32);secret=ReadBytes(r,32);
                        int len=r.ReadInt32();
                        if(len<0||len>60000||personal!=(len>0))throw new InvalidDataException();
                        pfx=ReadBytes(r,len);
                    }
                }finally{Array.Clear(plain,0,plain.Length);}
                try {
                    lock(gate){
                        if(stopped)return;
                        LoadPermissions();
                    }
                    if(personal){
                        using(var cert=new X509Certificate2(pfx,(string)null,X509KeyStorageFlags.UserKeySet)){
                            if(!Same(pin,Hash(cert.RawData)))throw new AuthenticationException();
                            if(reverse!=null)AutoConnect(ep,cert,pin,secret);else Listen(ep,cert,pfx,secret,true);
                        }
                    }else if(reverse!=null)AutoConnect(ep,null,pin,secret);else Dial(ep,pin,secret,true);
                }finally{Array.Clear(pfx,0,pfx.Length);Array.Clear(secret,0,secret.Length);}
            });
        }
        // A team ticket authenticates a one-time exchange only. Neither participant
        // saves a pairing with the other or exposes its desktop to the other.
        const string TeamPrefix="HUB5.";
        int ticketCount;
        volatile string[] replies;
        TerminalLink[] memberLinks;
        public string[] TeamReply {get{return replies;}}
        public string TeamCode {
            get {lock(gate) return stage!="invite"||invitation==""?"":ticketCount==0?"NODE5."+invitation:TeamPrefix+ticketCount+"."+invitation;}
        }
        public bool TeamError {get{lock(gate)return stopped||stage=="error";}}
        public sealed class AdapterChoice {
            public string Address,Label;
        }
        public static AdapterChoice[] TeamAdapters(){
            var list=new System.Collections.Generic.List<AdapterChoice>();
            var other=new System.Collections.Generic.List<AdapterChoice>();
            foreach(var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()){
                if(nic.OperationalStatus!=System.Net.NetworkInformation.OperationalStatus.Up)continue;
                try{
                    string kind=AdapterKind(nic);
                    var choices=kind=="以太网"||kind=="无线 Wi-Fi"?list:other;
                    foreach(var item in nic.GetIPProperties().UnicastAddresses){
                        if(!ValidAddress(item.Address))continue;
                        choices.Add(new AdapterChoice{Address=item.Address.ToString(),Label=AdapterLabel(nic,item.Address)});
                    }
                }catch(System.Net.NetworkInformation.NetworkInformationException){continue;}
            }
            list.AddRange(other);
            return list.ToArray();
        }
        public static string[] TeamAddresses(){
            return Array.ConvertAll(TeamAdapters(),a=>a.Address);
        }
        static byte[] Ticket(string code){
            if(code==null||code.Length!=Signature.Length+96||!code.StartsWith(Signature,StringComparison.Ordinal))throw new InvalidDataException("邀请格式错误");
            var bytes=Convert.FromBase64String(code.Substring(Signature.Length));
            if(bytes.Length!=70)throw new InvalidDataException("邀请无效");
            return bytes;
        }
        public static int TeamSize(string code){
            if(code==null||code.Length>128||!code.StartsWith(TeamPrefix,StringComparison.Ordinal))throw new InvalidDataException("请粘贴中控生成的成员邀请");
            string[] parts=code.Split(new[]{'.'},3);
            int n;
            if(parts.Length!=3||!int.TryParse(parts[1],out n)||n<1||n>64)throw new InvalidDataException("邀请无效");
            Ticket(parts[2]);return n;
        }
        public void OfferTeam(string address,int count){
            IPAddress ip=IPAddress.Parse(address);
            if(!ValidAddress(ip)||count<0||count>64||paired||thread!=null)throw new InvalidDataException("请选择可连接的网卡");
            ticketCount=count;personal=true;pairingOnly=true;
            Start(delegate{Host(ip);});
        }
        public static void CheckNodeInvite(string code){
            if(code==null||!code.StartsWith("NODE5."+Signature,StringComparison.Ordinal))throw new InvalidDataException("请粘贴中控的计算端邀请");
            Ticket(code.Substring(6));
        }
        public void AcceptNode(string code){
            if(!TeamManaged||paired||thread!=null)throw new InvalidDataException("计算端尚未就绪或已配对");
            CheckNodeInvite(code);pairingOnly=true;pendingInvite=code.Substring(6);StartPair();
        }
        public void JoinTeam(string code,TerminalLink[] links){
            ticketCount=TeamSize(code);
            if(links.Length!=ticketCount||paired||thread!=null)throw new InvalidDataException();
            memberLinks=links;
            foreach(var link in links){link.personal=true;link.pairingOnly=true;}
            Start(delegate{Join(code.Split(new[]{'.'},3)[2]);});
        }
        void ReceiveInvites(SslStream stream){
            stream.ReadTimeout=60000;
            stream.WriteByte(0x54);stream.WriteByte((byte)ticketCount);
            var r=new BinaryReader(stream);
            var remote=((IPEndPoint)peer.Client.RemoteEndPoint).Address;
            var batch=new string[ticketCount];
            for(int i=0;i<batch.Length;i++){
                var raw=ReadBytes(r,70);
                var host=new IPAddress(new byte[]{raw[0],raw[1],raw[2],raw[3]});
                if(!remote.Equals(host)||BitConverter.ToUInt16(raw,4)<1024)throw new InvalidDataException();
                batch[i]="NODE5."+Signature+Convert.ToBase64String(raw);
            }
            stream.WriteByte(1);replies=batch;
        }
        void SendInvites(SslStream stream){
            if(stream.ReadByte()!=0x54||stream.ReadByte()!=ticketCount)throw new AuthenticationException();
            IPAddress ip=((IPEndPoint)peer.Client.LocalEndPoint).Address;
            DateTime limit=DateTime.UtcNow.AddSeconds(55);
            foreach(var link in memberLinks){
                if(stopped||DateTime.UtcNow>limit)throw new TimeoutException();
                link.Start(delegate{link.Host(ip);});
                while(!link.TeamError&&link.TeamCode==""&&!stopped&&DateTime.UtcNow<limit)Thread.Sleep(40);
                if(link.TeamCode=="")throw new TimeoutException();
                var data=Ticket(link.TeamCode.Substring(6));
                stream.Write(data,0,data.Length);
            }
            if(stream.ReadByte()!=1)throw new AuthenticationException();
            replies=new string[0];
        }
        void Host(IPAddress ip){
            using(RSA key=RSA.Create()){
                key.KeySize=2048;
                var request=new CertificateRequest("CN=ctui.invalid",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
                using(var generated=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2),DateTimeOffset.UtcNow.AddYears(5))){
                    byte[] pfx=generated.Export(X509ContentType.Pfx);
                    try{
                        using(var cert=new X509Certificate2(pfx,(string)null,X509KeyStorageFlags.UserKeySet))
                            Listen(new IPEndPoint(ip,0),cert,pfx,RandomBytes(32),false);
                    }finally{Array.Clear(pfx,0,pfx.Length);}
                }
            }
        }
        void Listen(IPEndPoint bind,X509Certificate2 cert,byte[] pfx,byte[] secret,bool known){
            if(!OpenListener(bind))return;
            var ep=(IPEndPoint)listener.LocalEndpoint;
            byte[] pin=Hash(cert.RawData);
            if(!known){
                using(var stream=new MemoryStream())
                using(var w=new BinaryWriter(stream)){
                    w.Write(ep.Address.GetAddressBytes());w.Write((ushort)ep.Port);w.Write(pin);w.Write(secret);
                    invitation=Signature+Convert.ToBase64String(stream.ToArray());
                }
                Display("invite","本机作为控制端 · 等待配对","复制邀请后，在另一台电脑按 F3，选「本机作为计算端」。","复制邀请","取消");
            }else Display("waiting","控制端 · 等待计算端","正在等待计算端自动接入。仅在地址更换后需要按 F4 更新线路。","停止连接","网络线路");
            DateTime until=DateTime.UtcNow.AddMinutes(3);
            int failures=0;
            while(!stopped){
                if(failures>=8)throw new AuthenticationException();
                if(known&&reconnects>0)Display("waiting","控制端 · 已掉线","正在等待计算端重新接入。","停止连接","网络线路");
                while(!stopped&&!listener.Pending()){
                    if(!known&&DateTime.UtcNow>until)throw new TimeoutException();
                    Thread.Sleep(150);
                }
                if(stopped)return;
                using(peer=listener.AcceptTcpClient()){
                    Configure(peer);
                    using(var tls=new SslStream(peer.GetStream(),false)){
                        failures++;
                        try{
                            tls.AuthenticateAsServer(cert,false,SslProtocols.Tls12,false);
                            if(!Same(ReadBytes(new BinaryReader(tls),32),secret))continue;
                            if(known){tls.WriteByte(1);tls.Write(secret,0,secret.Length);}
                        }catch(IOException){continue;}catch(AuthenticationException){continue;}
                        failures=0;
                        invitation="";
                        if(ticketCount>0){ReceiveInvites(tls);return;}
                        if(!known){
                            secret=RandomBytes(32);
                            tls.WriteByte(1);tls.Write(secret,0,secret.Length);
                            if(tls.ReadByte()!=1)throw new AuthenticationException();
                            SavePair(ep,pin,secret,pfx);known=true;
                            tls.WriteByte(1);
                        }
                        if(!RunSession(tls))return;
                    }
                }
            }
        }
        void Join(string code){
            byte[] data;
            try{data=Convert.FromBase64String(code.Substring(Signature.Length));}catch(FormatException){throw new InvalidDataException();}
            if(data.Length!=70)throw new InvalidDataException();
            using(var r=new BinaryReader(new MemoryStream(data))){
                var ip=new IPAddress(ReadBytes(r,4));int port=r.ReadUInt16();
                if(!ValidAddress(ip)||port<1024)throw new InvalidDataException();
                Dial(new IPEndPoint(ip,port),ReadBytes(r,32),ReadBytes(r,32),false);
            }
        }
        void Dial(IPEndPoint ep,byte[] pin,byte[] secret,bool known){
            int retry=0;
            while(!stopped){
                try{
                    using(peer=new TcpClient(AddressFamily.InterNetwork)){
                        if(stopped)return;
                        var ar=peer.BeginConnect(ep.Address,ep.Port,null,null);
                        using(var done=ar.AsyncWaitHandle){
                            if(!done.WaitOne(30000))throw new TimeoutException();
                            peer.EndConnect(ar);
                        }
                        Configure(peer);
                        using(var tls=new SslStream(peer.GetStream(),false,delegate(object o,X509Certificate cert,X509Chain chain,SslPolicyErrors errors){
                            return cert!=null&&Same(pin,Hash(cert.GetRawCertData()));
                        })){
                            tls.AuthenticateAsClient("ctui.invalid",null,SslProtocols.Tls12,false);
                            tls.Write(secret,0,secret.Length);
                            if(memberLinks!=null){SendInvites(tls);return;}
                            if(new BinaryReader(tls).ReadByte()!=1)throw new AuthenticationException();
                            byte[] next=ReadBytes(new BinaryReader(tls),32);
                            if(!known){
                                secret=next;
                                SavePair(ep,pin,secret,new byte[0]);
                                tls.WriteByte(1);
                                if(tls.ReadByte()!=1)throw new AuthenticationException();
                                known=true;
                            }else if(!Same(secret,next))throw new AuthenticationException();
                            retry=0;
                            if(!RunSession(tls))return;
                        }
                    }
                }catch(SocketException){if(!known)throw;}
                catch(IOException){if(!known)throw;}
                catch(TimeoutException){if(!known)throw;}
                Display("waiting","计算端 · 等待控制端","正在自动重连。仅在控制端地址更换后需要按 F4 更新线路。","停止连接","网络线路");
                WaitBeforeRetry(retry++);
            }
        }
    }
}
namespace ComsolCli {
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Web.Script.Serialization;

    // Only opt-in human disk operations carry a path for the server to resolve.
    public sealed class WorkspaceRequest {
        public int Action,Mode,Group;
        public string Model,Job,LocalFile,LocalFolder,FileName,SavedFile;
        public string[] Recipes,DiskRows;
        internal TerminalLink.FileRelay Relay;
        public bool RelayTarget;
        public string BrowseToken;
        public string RemotePath,Edit,RequestId,ComsolVersion; public bool Exclusive,TeamResult; public int Cores;
        public volatile bool Completed;
        public bool Accepted,Agent,FolderTransfer,MoveAfter;
        public string Result="";
    }
    public sealed partial class TerminalLink {
        WorkspaceRequest request, incoming, finished;
        const int UpdateWire=4,VersionWire=5;
        string localVersion="",peerVersion="",announcedVersion="",updateStatus="";
        bool peerRecipes,peerUpdates,peerTeam,peerSolvers;
        static bool SolverRelease(string value){
            return value!=null && System.Text.RegularExpressions.Regex.IsMatch(value,@"\A[1-9][0-9]?\.[0-9]{1,2}\z");
        }
        int peerDisk;
        string peerScope="";
        bool peerFolders;
        int peerEdit;
        public string LocalVersion{
            get{lock(gate)return localVersion;}
            set{lock(gate)localVersion=ValidVersion(value)?value:"";}
        }
        public string PeerVersion{get{lock(gate)return peerVersion;}}
        public string UpdateStatus{
            get{lock(gate)return updateStatus;}
            set{lock(gate)updateStatus=value??"";}
        }
        static bool ValidVersion(string value){
            return !String.IsNullOrEmpty(value)&&value.Length<=24&&
                System.Text.RegularExpressions.Regex.IsMatch(value,@"\Av(?:0|[1-9][0-9]{0,5})(?:\.(?:0|[1-9][0-9]{0,5})){2}\z");
        }
        // Legacy peers never receive new opcodes. A nested key or a version string
        // inside a job label does not constitute a capability announcement.
        void ReadCapabilities(string frame){
            peerScope="";peerRecipes=peerSolvers=peerTeam=false;peerDisk=0;peerFolders=false;peerEdit=0;peerUpdates=false;peerVersion="";
            if(!frame.Contains("\"HubVersion\"")&&!frame.Contains("\"DiskMask\""))return;
            try{
                var data=new JavaScriptSerializer().DeserializeObject(frame) as Dictionary<string,object>;
                object version,cap;
                if(data!=null&&data.TryGetValue("DiskEdit",out cap)&&cap is int)peerEdit=(int)cap;
                peerFolders=data!=null && data.TryGetValue("FolderTransfer",out cap) && Object.Equals(cap,1);
                if(data!=null&&data.TryGetValue("DiskMask",out cap)&&cap is int)peerDisk=(int)cap&7;
                if(data!=null&&data.TryGetValue("HubVersion",out version)&&ValidVersion(version as string)){
                    peerVersion=(string)version;
                    peerSolvers=data.TryGetValue("ComsolVersions",out cap)&&cap is object[];
                    peerRecipes=data.TryGetValue("RecipeSync",out cap)&&Object.Equals(cap,1);
                    peerTeam=data.TryGetValue("TeamVersion",out cap)&&Object.Equals(cap,1);
                    if(peerTeam&&data.TryGetValue("Team",out cap)){
                        var team=cap as Dictionary<string,object>;
                        object id,me,bound;
                        if(team!=null&&team.TryGetValue("TeamId",out id)&&team.TryGetValue("Me",out me)&&
                            team.TryGetValue("Bound",out bound)&&Object.Equals(bound,true)&&id is string&&me is string&&
                            !String.IsNullOrEmpty((string)id)&&!String.IsNullOrEmpty((string)me))peerScope=id+"/"+me;
                    }
                    peerUpdates=data.TryGetValue("HubUpdate",out cap)&&Object.Equals(cap,1);
                }
            }catch(ArgumentException){}catch(InvalidOperationException){}
        }
        string RestrictedFrame(){
            if(localVersion=="")return "{\"Restricted\":true}";
            var frame=new Dictionary<string,object>{{"Restricted",true},{"HubVersion",localVersion},
                {"HubUpdate",1},{"AgentMask",agentMask&UpdateHub}};
            if(Allows(6,true))frame["UpdateStatus"]=updateStatus;
            return new JavaScriptSerializer().Serialize(frame);
        }
        string published="", received="", lastSent="";
        public void Publish(string value){lock(gate)published=value;}
        long receivedAt;
        public string Snapshot(){long tick;return Snapshot(out tick);}
        public string Snapshot(out long tick){
            lock(gate){tick=receivedAt;var v=received;received="";return v;}
        }
        public WorkspaceRequest Take(){lock(gate){var q=incoming;incoming=null;return q;}}
        public WorkspaceRequest Finish(){lock(gate){var q=finished;finished=null;return q;}}
        public bool Queue(WorkspaceRequest q){
            lock(gate){
                if(updateReserved||!online||!personal||stage!="ready"||request!=null||finished!=null||source!="")return false;
                if(q==null||q.Action<1||q.Action>11||q.Action==11&&(!peerRecipes||q.Agent||q.FolderTransfer||q.Edit!=null||q.RemotePath==null||q.RemotePath.Length>400000)||q.Action==10&&(!peerTeam||q.Agent||q.FolderTransfer||q.Edit!=null||q.RemotePath==null||q.RemotePath.Length>100000)||q.Action==6&&(!q.Agent||!peerUpdates||!Allows(6,true)))return false;
                if(!String.IsNullOrEmpty(q.ComsolVersion)&&(!peerSolvers||q.Action>2||!SolverRelease(q.ComsolVersion)))return false;
                if(q.Action>=7&&q.Action<=9&&(q.Agent||(peerDisk&(1<<(q.Action-7)))==0||q.RemotePath==null||q.RemotePath.Length>1024))return false;
                if(q.MoveAfter&&(!q.FolderTransfer||peerEdit<1||q.Action==9&&!CanEdit(peerDisk,peerEdit,"move")))return false;
                if(q.Edit!=null&&(q.Action!=8||q.Agent||q.FolderTransfer||String.IsNullOrEmpty(q.LocalFile)||q.LocalFile.Length>1024||!CanEdit(peerDisk,peerEdit,q.Edit)))return false;
                if(q.FolderTransfer && (!peerFolders || (q.Action!=8 && q.Action!=9)))return false;
                request=q;
                string title=q.Action==11?"同步配方":q.Action==10?"同步团队":q.FolderTransfer?(q.Action==8?"发送文件夹":"接收文件夹"):q.Action==7?"浏览目录":q.Action==8?"发送文件":q.Action==9?"接收文件":q.Action==6?"请求更新计算端":q.Action==3?"取回结果":q.Action==4?"发送文件":q.Action==5?"接收文件":"提交作业";
                Display("busy",title,"目标 · 远程计算端","断开连接");
                return true;
            }
        }
        void ResetExchange(){
            lock(gate){
                incoming=null;lastSent=received=answer=source=destination="";
                peerScope="";peerRecipes=peerSolvers=peerTeam=false;peerDisk=0;peerFolders=false;peerEdit=0;serving=peerUpdates=false;peerVersion=announcedVersion="";
                if(request!=null&&request.Relay!=null)request.Relay.Abort();
                if(request!=null){request.Accepted=false;request.Result=request.Relay!=null?"跨端复制中断，请核对目标后重试":request.FolderTransfer?"文件夹传输中断，请检查路径、权限和磁盘空间。":"连接中断，请核对远程进度。";finished=request;request=null;}
            }
        }
        static void PutText(BinaryWriter w,string value){
            byte[] bytes=Utf8.GetBytes(value??"");
            if(bytes.Length>1048576)throw new InvalidDataException();
            w.Write(bytes.Length);w.Write(bytes);
        }
        static string GetText(BinaryReader r,int limit){
            int n=r.ReadInt32();if(n<0||n>limit)throw new InvalidDataException();
            return Utf8.GetString(ReadBytes(r,n));
        }
        static bool ValidFileName(string name){
            if(String.IsNullOrEmpty(name)||name=="."||name==".."||name.Length>240)return false;
            if(name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)return false;
            if(name[name.Length-1]==' '||name[name.Length-1]=='.')return false;
            if(System.Text.RegularExpressions.Regex.IsMatch(name.Split('.')[0].TrimEnd(),@"\A(?:con|prn|aux|nul|conin\$|conout\$|com[0-9¹²³]|lpt[0-9¹²³])\z",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant))return false;
            return String.Equals(Path.GetFileName(name),name,StringComparison.Ordinal);
        }
        // Temporary manual transfers stream single files. Never overwrite an existing file.
        static FileStream CreateIncomingFile(string folder,string name,out string path,bool existingOnly=false){
            path=null;
            if(!ValidFileName(name))throw new InvalidDataException("Invalid incoming filename");
            string root=Path.GetFullPath(folder);
            if(!existingOnly)Directory.CreateDirectory(root);
            Batch.Local(root);
            string stem=Path.GetFileNameWithoutExtension(name),extension=Path.GetExtension(name);
            for(int i=1;i<10000;i++){
                string candidate=i==1?name:stem+" ("+i+")"+extension;
                string full=Path.Combine(root,candidate);
                if(Directory.Exists(full))continue;
                try{
                    var stream=new FileStream(full,FileMode.CreateNew,FileAccess.Write,FileShare.None,262144,FileOptions.SequentialScan);
                    path=full;
                    return stream;
                }catch(IOException){
                    if(!File.Exists(full))throw;
                }
            }
            throw new IOException("too many files with the same name");
        }
        static string SizeLabel(long bytes){
            if(bytes>=1000000000L)return (bytes/1e9).ToString("F2")+" GB";
            if(bytes>=1000000L)return (bytes/1e6).ToString("F2")+" MB";
            if(bytes>=1000L)return (bytes/1e3).ToString("F1")+" KB";
            return bytes+" B";
        }
        void BeginFileProgress(bool tx,string name,long total){
            Display("busy",Role+(tx?"  /  正在发送文件":"  /  正在接收文件"),name+"  ·  "+SizeLabel(total),"断开连接");
            lock(gate){
                if(stopped)return;
                percent=total==0?100:0;
                note=(tx?"发送  ":"接收  ")+name+"  ·  0 B / "+SizeLabel(total);
                revision++;
            }
        }
        void UpdateFileProgress(bool tx,string name,long pos,long total,System.Diagnostics.Stopwatch watch,int pct){
            double seconds=Math.Max(.001,watch.Elapsed.TotalSeconds);
            double speed=pos/seconds;
            long remain=total>pos&&speed>0?(long)Math.Ceiling((total-pos)/speed):0;
            lock(gate){
                if(stopped)return;
                percent=pct;bytesPerSecond=speed;revision++;
                note=String.Format("{0}  {1}  ·  {2} / {3}  ·  {4}/s  ·  剩余 {5} s",
                    tx?"发送":"接收",name,SizeLabel(pos),SizeLabel(total),(speed/1e6).ToString("0.00")+" MB",remain);
            }
        }
        bool Pump(Stream input,Stream output,long length,bool tx,string name,bool report,out Exception failure,int diskOp=0){
            if(length<0)throw new InvalidDataException();
            failure=null;
            var watch=System.Diagnostics.Stopwatch.StartNew();
            byte[] buffer=new byte[262144];
            long pos=0;int lastPercent=report?(length==0?100:0):-1;long lastTick=0;
            bool writable=output!=null;
            while(pos<length){
                if(diskOp!=0&&!Allows(diskOp,false))throw new IOException();
                int want=(int)Math.Min((long)buffer.Length,length-pos);
                int n=input.Read(buffer,0,want);
                if(n<=0)throw new EndOfStreamException();
                if(writable){
                    try{output.Write(buffer,0,n);}
                    catch(Exception ex){
                        if(tx||!(ex is IOException||ex is UnauthorizedAccessException))throw;
                        failure=ex;writable=false;
                        try{output.Dispose();}catch{}
                    }
                }
                pos+=n;
                if(report){
                    int pct=(int)Math.Min(99.0,pos*100.0/length);
                    long now=watch.ElapsedMilliseconds;
                    if(pct!=lastPercent||now-lastTick>=200){
                        UpdateFileProgress(tx,name,pos,length,watch,pct);
                        lastPercent=pct;lastTick=now;
                    }
                }
            }
            if(!tx&&writable){
                try{output.Flush();}
                catch(Exception ex){
                    if(!(ex is IOException||ex is UnauthorizedAccessException))throw;
                    if(failure==null)failure=ex;
                }
            }
            if(report)UpdateFileProgress(tx,name,length,length,watch,100);
            return failure==null;
        }
        void SendFiles(BinaryWriter w,Batch b){
            w.Write(b.Names.Count);
            for(int i=0;i<b.Names.Count;i++){PutText(w,b.Names[i]);w.Write(b.Sizes[i]);}
            w.Write(b.Digest);Payload(w.BaseStream,b,true);
        }
        Batch ReadFiles(BinaryReader r,bool model){
            int count=r.ReadInt32();
            if(count<1||count>MaxCount||model&&count!=1)throw new InvalidDataException();
            Batch b=new Batch();
            for(int i=0;i<count;i++)b.Add(GetText(r,960),r.ReadInt32(),model);
            b.Digest=ReadBytes(r,32);Payload(r.BaseStream,b,false);
            if(!Same(Hash(b.Data),b.Digest))throw new InvalidDataException();
            return b;
        }
        void Complete(WorkspaceRequest q){
            lock(gate){
                finished=q;request=null;
                Ready(q.Result);
            }
        }
        // Two existing authenticated TLS links meet at a request boundary.
        // Only the source thread touches either data stream during the copy.
        // The controller never opens a filesystem path or buffers a whole tree.
        internal sealed class FileRelay {
            internal TerminalLink Target;
            internal string Destination;
            BinaryReader reader;
            BinaryWriter writer;
            bool copying,done,broken;
            internal void Abort(){
                lock(this){broken=true;Monitor.PulseAll(this);}
            }
            internal void Exchange(TerminalLink link,WorkspaceRequest q,BinaryReader r,BinaryWriter w){
                var until=DateTime.UtcNow.AddSeconds(6);
                lock(this){
                    if(link==Target){
                        reader=r;writer=w;Monitor.PulseAll(this);
                        while(!done&&!broken){
                            if(link.stopped||!copying&&DateTime.UtcNow>=until){Abort();break;}
                            Monitor.Wait(this,100);
                        }
                        if(broken)throw new IOException();
                        return;
                    }
                    while(reader==null&&!broken&&!link.stopped&&DateTime.UtcNow<until)Monitor.Wait(this,100);
                    if(reader==null||broken||link.stopped){Abort();throw new IOException();}
                    copying=true;
                }
                try {
                    link.Forward(q,r,w,reader,writer,Destination);
                    lock(this){done=true;Monitor.PulseAll(this);}
                }catch{Abort();throw;}
            }
        }
        static readonly object relayGate=new object();
        public bool CopyToPeer(TerminalLink target,string source,string directory,bool folder){
            if(target==null||target==this||String.IsNullOrEmpty(source)||String.IsNullOrEmpty(directory))return false;
            lock(relayGate)lock(gate)lock(target.gate){
                if((peerDisk&5)!=5||(target.peerDisk&3)!=3||peerTeam!=target.peerTeam||
                    peerTeam&&(peerScope==""||peerScope!=target.peerScope)||workspace==target.workspace||
                    folder&&(!peerFolders||!target.peerFolders))return false;
                var relay=new FileRelay{Target=target,Destination=directory};
                var get=new WorkspaceRequest{Action=9,RemotePath=source,FolderTransfer=folder,Relay=relay};
                var put=new WorkspaceRequest{Action=8,RemotePath=directory,FolderTransfer=folder,Relay=relay,RelayTarget=true};
                if(!Queue(get))return false;
                if(target.Queue(put))return true;
                request=null;Ready("目标计算端忙，请重试");return false;
            }
        }
        void Forward(WorkspaceRequest q,BinaryReader src,BinaryWriter ask,BinaryReader ack,BinaryWriter dst,string directory){
            string leaf=Path.GetFileName(q.RemotePath);
            if(!ValidFileName(leaf))throw new InvalidDataException();
            bool folder=q.FolderTransfer;
            if(folder){
                dst.Write((byte)19);PutText(dst,directory);
                if(!ack.ReadBoolean()){q.Result=GetText(ack,4096);ask.Write((byte)0);return;}
            }
            ask.Write((byte)(folder?20:18));PutText(ask,q.RemotePath);
            if(!src.ReadBoolean()){
                q.Result=GetText(src,4096);
                if(folder)dst.Write(false);else dst.Write((byte)0);
                return;
            }
            var p=new FolderProgress{Name=leaf};
            if(folder){
                int count=src.ReadInt32();p.Total=src.ReadInt64();
                if(count<1||count>DiskLimit||p.Total<0)throw new InvalidDataException();
                var parents=new bool[count];
                BeginFileProgress(false,leaf,p.Total);
                dst.Write(true);dst.Write(count);dst.Write(p.Total);
                for(int i=0;i<count;i++){
                    int parent=src.ReadInt32();string name=GetText(src,960);long size=src.ReadInt64();
                    if(!ValidFileName(name)||size< -1||size>p.Total-p.Done||
                       (i==0?parent!=-1||size!=-1||name!=leaf:parent<0||parent>=i||!parents[parent]))throw new InvalidDataException();
                    parents[i]=size<0;
                    dst.Write(parent);PutText(dst,name);dst.Write(size);
                    if(size>0)FolderBytes(src.BaseStream,dst.BaseStream,size,false,p);
                }
                if(p.Done!=p.Total)throw new InvalidDataException();
            }else{
                string name=GetText(src,960);p.Total=src.ReadInt64();
                if(name!=leaf||p.Total<0)throw new InvalidDataException();
                dst.Write((byte)17);PutText(dst,directory);PutText(dst,leaf);dst.Write(p.Total);
                if(!ack.ReadBoolean()){
                    // Stop the incoming stream on refusal instead of reading a potentially huge file.
                    throw new IOException("目标计算端拒绝接收");
                }
                BeginFileProgress(false,leaf,p.Total);
                FolderBytes(src.BaseStream,dst.BaseStream,p.Total,false,p);
                if(!ack.ReadBoolean()){q.Result=GetText(ack,4096);return;}
            }
            q.Result=GetText(ack,4096);
            q.Accepted=q.Result.StartsWith("已保存到计算端：",StringComparison.Ordinal);
        }
        void ClientExchange(BinaryReader r,BinaryWriter w){
            WorkspaceRequest q;
            string announcement="";
            lock(gate){
                q=request;
                if(q==null&&peerUpdates&&localVersion!=announcedVersion)announcement=localVersion;
            }
            Batch data=null;
            FileStream outgoingFile=null;
            string fileName=null;long fileLength=0;
            if(q!=null&&q.Action==2){
                try{data=Batch.Load(q.LocalFile,true);}
                catch(Exception ex){LogLink("transfer.prepare","failed",ex);q.Result="无法读取本机模型，单次上限 64 MiB";Complete(q);q=null;}
            }
            if(q!=null&&q.Relay==null&&q.FolderTransfer&&q.Action==9) {
                try {
                    DiskPath(q.LocalFolder,true);
                } catch(Exception ex) {
                    LogLink("transfer.prepare","failed",ex);
                    q.Result="请检查本机目录、访问权限、链接及条目数量。";
                    Complete(q);q=null;
                }
            }
            if(q!=null&&q.Relay==null&&q.Edit==null&&!q.FolderTransfer&&(q.Action==4||q.Action==8)){
                try{
                    if(q.Action==8)DiskPath(q.LocalFile,false);
                    var info=new FileInfo(q.LocalFile);
                    if(!info.Exists)throw new FileNotFoundException();
                    fileName=info.Name;
                    if(!ValidFileName(fileName))throw new InvalidDataException();
                    outgoingFile=new FileStream(q.LocalFile,FileMode.Open,FileAccess.Read,FileShare.Read,262144,FileOptions.SequentialScan);
                    fileLength=outgoingFile.Length;
                }catch(Exception ex){
                    if(outgoingFile!=null){outgoingFile.Dispose();outgoingFile=null;}
                    LogLink("transfer.prepare","failed",ex);
                    q.Result="无法读取本机文件，请检查文件是否存在及访问权限。";
                    Complete(q);q=null;
                }
            }
            var clock=System.Diagnostics.Stopwatch.StartNew();
            if(q!=null&&q.Relay!=null){
                q.Relay.Exchange(this,q,r,w);
                Complete(q);
            }else if(q!=null&&q.Edit!=null){
                w.Write((byte)21);PutText(w,q.Edit);PutText(w,q.RemotePath);PutText(w,q.LocalFile);
                q.Accepted=r.ReadBoolean();q.Result=GetText(r,4096);
                LogRequest(q,clock.Elapsed.TotalMilliseconds);
                Complete(q);
            } else if(q!=null&&q.FolderTransfer) {
                ExchangeFolder(r,w,q);
                LogRequest(q,clock.Elapsed.TotalMilliseconds);
                Complete(q);
            } else try{
                int wire=q==null?(announcement==""?0:VersionWire):q.Action==11?35:q.Action==10?32:peerTeam&&q.Action<=2?32+q.Action:q.Action>=7?q.Action+9:q.Action==6?UpdateWire:q.Action==4?6:q.Action==5?7:q.Action;
                // 0x40 adds a version field to a negotiated submit, preserving agent/team bits.
                bool versioned=q!=null&&!String.IsNullOrEmpty(q.ComsolVersion);
                if(versioned&&!peerSolvers)throw new InvalidDataException("计算端不支持选择 COMSOL 版本");
                w.Write((byte)(wire+(q!=null&&q.Agent?8:0)+(versioned?64:0)));
                if(versioned)PutText(w,q.ComsolVersion);
                if(wire==VersionWire){PutText(w,announcement);announcedVersion=announcement;}
                if(q!=null){
                    if(q.Action>=7)PutText(w,q.RemotePath);
                    if(q.Action==3)PutText(w,q.Job);
                    else if(q.Action==4||q.Action==8){PutText(w,fileName);w.Write(fileLength);}
                    else if(q.Action<=2) {
                        if(wire==33||wire==34){
                            if(String.IsNullOrEmpty(q.RequestId))q.RequestId=Guid.NewGuid().ToString("N");
                            PutText(w,q.RequestId);w.Write(q.Exclusive);w.Write(q.Cores);
                        }
                        w.Write(q.Mode);w.Write(q.Group);w.Write(q.Recipes.Length);
                        foreach(string name in q.Recipes)PutText(w,name);
                        if(q.Action==2)SendFiles(w,data);else PutText(w,q.Model);
                    }
                    if(q.Action==4||(q.Action==8&&r.ReadBoolean())){
                        BeginFileProgress(true,fileName,fileLength);
                        Exception sendFailure;
                        Pump(outgoingFile,w.BaseStream,fileLength,true,fileName,true,out sendFailure);
                        outgoingFile.Dispose();outgoingFile=null;
                    }
                    q.Accepted=r.ReadBoolean();
                    if(q.Accepted&&q.Action==3){
                        Batch b=ReadFiles(r,false);
                        try{
                            Directory.CreateDirectory(q.LocalFolder);
                            string dir=SaveBatch(b,q.LocalFolder,false);
                            q.LocalFolder=Path.Combine(q.LocalFolder,dir);
                            q.Result="已保存  "+dir+(b.Skipped==0?"":"  ·  跳过 "+b.Skipped+" 项");
                        }catch(Exception){q.Accepted=false;q.Result="无法保存结果，检查接收目录";}
                    }else if(q.Accepted&&q.Action==7){
                        int count=r.ReadInt32();
                        if(count<0||count>DiskLimit)throw new InvalidDataException();
                        q.DiskRows=new string[count];
                        for(int i=0;i<count;i++)q.DiskRows[i]=GetText(r,1200);
                        q.Result="";
                    }else if(q.Accepted&&(q.Action==5||q.Action==9)){
                        string receivedName=GetText(r,960);
                        if(!ValidFileName(receivedName)||q.Action==9&&receivedName!=Path.GetFileName(q.RemotePath))throw new InvalidDataException();
                        long receivedLength=r.ReadInt64();
                        if(receivedLength<0)throw new InvalidDataException();
                        FileStream target=null;string receivedPath=null;Exception setupError=null;
                        try{
                            if(q.Action==9)DiskPath(q.LocalFolder,true);else Directory.CreateDirectory(q.LocalFolder);
                            target=CreateIncomingFile(q.LocalFolder,receivedName,out receivedPath,q.Action==9);
                        }catch(Exception ex){setupError=ex;}
                        bool saved=false;Exception receiveFailure=null;
                        try{
                            if(target==null){
                                Exception ignored;
                                Pump(r.BaseStream,null,receivedLength,false,receivedName,true,out ignored);
                            }else{
                                BeginFileProgress(false,receivedName,receivedLength);
                                Pump(r.BaseStream,target,receivedLength,false,receivedName,true,out receiveFailure);
                                try{target.Dispose();}catch(Exception ex){if(receiveFailure==null)receiveFailure=ex;}
                                target=null;
                                saved=receiveFailure==null;
                            }
                        }catch(Exception){
                            if(target!=null){try{target.Dispose();}catch{}}
                            if(receivedPath!=null){try{File.Delete(receivedPath);}catch{}}
                            throw;
                        }
                        if(setupError==null&&saved&&receivedPath!=null){
                            q.LocalFolder=receivedPath;q.Result="已保存到本机："+receivedPath;
                        }else{
                            if(receivedPath!=null){try{File.Delete(receivedPath);}catch{}}
                            Exception saveFailure=setupError!=null?setupError:receiveFailure;
                            LogLink("transfer.save","failed",saveFailure);
                            q.Accepted=false;q.Result="无法保存文件，请检查接收目录及可用空间";
                        }
                    }else if(q.Action>=6){
                        q.Result=GetText(r,4096);
                    }else if(q.Action==4||q.Action==5){
                        q.Result=GetText(r,4096);
                        if(q.Result.Length==0)q.Result=q.Accepted?(q.Action==4?"已发送到计算端":"未收到文件"):"文件未传输";
                    }else if(q.Accepted){q.Job=GetText(r,128);q.Result="已提交至远程计算端";}
                    else q.Result=q.Action==3?"结果未就绪或超出单次传输范围":"未提交，请检查模型、配方与 CPU 组"+(versioned?"，并确认计算端仍可使用 COMSOL "+q.ComsolVersion:"");
                    LogRequest(q,clock.Elapsed.TotalMilliseconds);
                    Complete(q);
                }
            }finally{
                if(outgoingFile!=null){try{outgoingFile.Dispose();}catch{}}
            }
            // Only the normal idle poll is short. An accepted submission can take longer.
            if(q==null)r.BaseStream.ReadTimeout=IdleTimeout;
            string frame;
            try{frame=GetText(r,1048576);}
            finally{if(q==null)r.BaseStream.ReadTimeout=TransferTimeout;}
            if(q==null){
                Latency=Math.Max(1,clock.ElapsedMilliseconds)+" ms";
                latencySamples.Add(Math.Round(clock.Elapsed.TotalMilliseconds,3));
                if(latencyWindow.ElapsedMilliseconds>=30000)LogLatency();
            }
            if(frame.Length!=0)lock(gate){
                receivedAt=System.Diagnostics.Stopwatch.GetTimestamp();
                ReadCapabilities(frame);
                received=frame;
            }
        }
        static string FileDenied(bool agent){
            return agent?"Agent 不可使用文件传输":"计算端当前未授权此文件操作";
        }
        // Folder frames use parent indices and leaf names only. No peer-supplied
        // relative path is ever combined with the receiving directory.
        sealed class FolderNode {
            public string Path,Name;
            public DateTime Stamp;
            public long Size;
            public int Parent;
        }
        sealed class FolderPlan {
            public readonly List<FolderNode> Nodes=new List<FolderNode>();
            public long Total;
        }
        static FolderPlan PlanFolder(string source) {
            DiskPath(source,true);
            var root=new DirectoryInfo(source);
            if(root.Parent==null || !ValidFileName(root.Name))throw new InvalidDataException();
            var plan=new FolderPlan();
            plan.Nodes.Add(new FolderNode {Path=root.FullName,Name=root.Name,Size=-1,Parent=-1});
            for(int i=0;i<plan.Nodes.Count;i++) {
                var parent=plan.Nodes[i];
                if(parent.Size>=0)continue;
                DiskPath(parent.Path,true);
                foreach(var entry in new DirectoryInfo(parent.Path).EnumerateFileSystemInfos()) {
                    if(plan.Nodes.Count>=DiskLimit || !ValidFileName(entry.Name) ||
                        (entry.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException();
                    long size=entry is DirectoryInfo?-1:((FileInfo)entry).Length;
                    if(size>=0)plan.Total=checked(plan.Total+size);
                    plan.Nodes.Add(new FolderNode {Path=entry.FullName,Name=entry.Name,Size=size,Parent=i});
                }
            }
            return plan;
        }
        sealed class FolderProgress {
            public readonly byte[] Buffer=new byte[262144];
            public readonly System.Diagnostics.Stopwatch Clock=System.Diagnostics.Stopwatch.StartNew();
            public long Done,Total,Last;
            public string Name;
            public int Op;
        }
        void FolderBytes(Stream input,Stream output,long size,bool sending,FolderProgress progress) {
            while(size>0) {
                if(progress.Op!=0&&!Allows(progress.Op,false))throw new IOException();
                int n=input.Read(progress.Buffer,0,(int)Math.Min(progress.Buffer.Length,size));
                if(n<=0)throw new EndOfStreamException();
                output.Write(progress.Buffer,0,n);
                size-=n;progress.Done+=n;
                long now=progress.Clock.ElapsedMilliseconds;
                if(now-progress.Last>=200 || progress.Done==progress.Total) {
                    UpdateFileProgress(sending,progress.Name,progress.Done,progress.Total,progress.Clock,
                        (int)(100.0*progress.Done/progress.Total));
                    progress.Last=now;
                }
            }
        }
        void SendFolder(BinaryWriter w,FolderPlan plan,int op) {
            var progress=new FolderProgress {Name=plan.Nodes[0].Name,Total=plan.Total,Op=op};
            BeginFileProgress(true,progress.Name,progress.Total);
            w.Write(plan.Nodes.Count);w.Write(plan.Total);
            foreach(var item in plan.Nodes) {
                if(op!=0 && !Allows(op,false))throw new IOException();
                w.Write(item.Parent);PutText(w,item.Name);w.Write(item.Size);
                if(item.Size<0)continue;
                DiskPath(item.Path,false);
                using(var file=new FileStream(item.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan)) {
                    if(file.Length!=item.Size)throw new IOException();
                    FolderBytes(file,w.BaseStream,item.Size,true,progress);
                }
            }
        }
        // A cross-host cut is a copy followed by a receipt. Retire the exact
        // snapshot to a recoverable sibling only after the receiver commits.
        static FolderPlan MovePlan(string path){
            FolderPlan plan;
            if(Directory.Exists(path))plan=PlanFolder(path);
            else{
                DiskPath(path,false);
                var file=new FileInfo(path);
                plan=new FolderPlan {Total=file.Length};
                plan.Nodes.Add(new FolderNode {Path=path,Name=file.Name,Size=file.Length,Parent=-1});
            }
            foreach(var node in plan.Nodes)node.Stamp=File.GetLastWriteTimeUtc(node.Path);
            return plan;
        }
        static bool RetireSource(FolderPlan sent,Func<bool> allowed){
            try{
                if(!allowed())return false;
                var root=sent.Nodes[0];
                var now=MovePlan(root.Path);
                if(sent.Nodes.Count!=now.Nodes.Count)return false;
                for(int i=0;i<sent.Nodes.Count;i++){
                    var a=sent.Nodes[i];var b=now.Nodes[i];
                    if(a.Path!=b.Path||a.Size!=b.Size||a.Stamp!=b.Stamp)return false;
                }
                string parent=Path.GetDirectoryName(root.Path);
                string recovery=Path.Combine(parent,".hub-recovery");
                if(String.Equals(recovery,root.Path,StringComparison.OrdinalIgnoreCase))return false;
                if(!Directory.Exists(recovery))Directory.CreateDirectory(recovery);
                DiskPath(recovery,true);
                string target=FreeTarget(recovery,root.Name,root.Size<0);
                if(!allowed())return false;
                if(root.Size<0)Directory.Move(root.Path,target);else File.Move(root.Path,target);
                return true;
            }catch(Exception){return false;}
        }
        string ReceiveFolder(BinaryReader r,string destination,string expected,int op,bool moving=false) {
            DiskPath(destination,true);
            int count=r.ReadInt32();
            long total=r.ReadInt64();
            if(count<1||count>DiskLimit||total<0)throw new InvalidDataException();
            var progress=new FolderProgress {Total=total,Op=op};
            var folders=new string[count];
            string stage=Path.Combine(destination,".hub-"+Guid.NewGuid().ToString("N"));
            bool staged=false;
            try {
                for(int i=0;i<count;i++) {
                    if(op!=0 && !Allows(op,false))throw new IOException();
                    int parent=r.ReadInt32();
                    string name=GetText(r,960);
                    long size=r.ReadInt64();
                    if(!ValidFileName(name)||size< -1||size>total-progress.Done)throw new InvalidDataException();
                    if(i==0) {
                        if(parent!=-1||size!=-1&&(!moving||count!=1||size!=total)||expected!=null && name!=expected)throw new InvalidDataException();
                        progress.Name=name;
                        BeginFileProgress(false,name,total);
                        if(Directory.Exists(stage)||File.Exists(stage))throw new IOException();
                        Directory.CreateDirectory(stage);
                        staged=true;folders[0]=stage;
                        if(size>=0){
                            string file=Path.Combine(stage,name);
                            using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                                FolderBytes(r.BaseStream,stream,size,false,progress);
                            }
                            if(op!=0&&!Allows(op,false))throw new IOException();
                            string target=FreeTarget(destination,name,false);
                            File.Move(file,target);
                            return target;
                        }
                        continue;
                    }
                    if(parent<0||parent>=i||folders[parent]==null)throw new InvalidDataException();
                    DiskPath(folders[parent],true);
                    string path=Path.Combine(folders[parent],name);
                    if(size<0) {
                        if(Directory.Exists(path))throw new InvalidDataException();
                        Directory.CreateDirectory(path);
                        folders[i]=path;
                    } else using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.SequentialScan)) {
                        FolderBytes(r.BaseStream,file,size,false,progress);
                    }
                }
                if(progress.Done!=total)throw new InvalidDataException();
                DiskPath(stage,true);
                for(int i=1;i<10000;i++) {
                    if(op!=0 && !Allows(op,false))throw new IOException();
                    string name=progress.Name+(i==1?"":" ("+i+")");
                    if(!ValidFileName(name))throw new IOException();
                    string path=Path.Combine(destination,name);
                    if(File.Exists(path)||Directory.Exists(path))continue;
                    Directory.Move(stage,path);
                    staged=false;
                    return path;
                }
                throw new IOException();
            } finally {
                if(staged)try{DiskPath(stage,true);Directory.Delete(stage,true);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        // Wire 19/20 are advertised independently. Never send a tree to an old peer.
        void ServeFolder(BinaryReader r,BinaryWriter w,int op,bool agent,bool moving=false) {
            var q=new WorkspaceRequest {Action=op,FolderTransfer=true,Agent=agent,RemotePath=GetText(r,4096)};
            var watch=System.Diagnostics.Stopwatch.StartNew();
            FolderPlan plan=null;
            lock(gate){serving=true;q.Accepted=!updateReserved&&!agent&&Allows(op,false)&&(!ManagedPeer||!moving)&&(!moving||op==8||CanEdit(DiskMask,DiskEdit,"move"));}
            q.Result=FileDenied(agent);
            string physical=null;
            if(q.Accepted)try {
                physical=MemberPath(activeFiles,q.RemotePath,op);
                if(op==8)DiskPath(physical,true);
                else plan=moving?MovePlan(physical):PlanFolder(physical);
                q.Accepted=Allows(op,false);
            } catch(Exception ex) {
                LogLink("transfer.prepare","failed",ex);
                q.Accepted=false;
                q.Result="请检查计算端目录、访问权限、链接及条目数量。";
            }
            w.Write(q.Accepted);
            if(!q.Accepted)PutText(w,q.Result);
            else if(op==8) {
                // Client scans after the handshake, under the longer transfer timeout.
                q.Accepted=r.ReadBoolean();
                if(q.Accepted) {
                    string saved=ReceiveFolder(r,physical,null,op,moving);
                    PutText(w,"已保存到计算端："+ReceiptPath(activeFiles,q.RemotePath,saved));
                }
            } else {
                SendFolder(w,plan,op);
                if(moving){
                    bool saved=r.ReadBoolean();
                    w.Write(saved&&RetireSource(plan,delegate{return CanEdit(DiskMask,DiskEdit,"move");}));
                }
            }
            LogRequest(q,watch.Elapsed.TotalMilliseconds);
            lock(gate)if(stage=="busy")Ready(q.Accepted?"文件夹传输完成":"文件夹传输失败");
        }
        void ExchangeFolder(BinaryReader r,BinaryWriter w,WorkspaceRequest q) {
            w.Write((byte)(q.Action+(q.MoveAfter?14:11)));
            PutText(w,q.RemotePath);
            if(!r.ReadBoolean()) { q.Result=GetText(r,4096);return; }
            if(q.Action==8) {
                FolderPlan plan;
                try { plan=q.MoveAfter?MovePlan(q.LocalFile):PlanFolder(q.LocalFile); }
                catch(Exception ex) {
                    LogLink("transfer.prepare","failed",ex);
                    q.Result="请检查本机目录、访问权限、链接及条目数量。";
                    w.Write(false);return;
                }
                w.Write(true);
                SendFolder(w,plan,0);
                q.Result=GetText(r,4096);
                if(q.MoveAfter&&(!q.Result.StartsWith("已保存到计算端：",StringComparison.Ordinal)||!RetireSource(plan,delegate{return true;}))){
                    q.Result="请核对目标文件，源文件仍保留在原处";return;
                }
            } else {
                q.LocalFolder=ReceiveFolder(r,q.LocalFolder,Path.GetFileName(q.RemotePath),0,q.MoveAfter);
                if(q.MoveAfter){
                    w.Write(true);
                    if(!r.ReadBoolean()){q.Result="已复制到本机，远端原件未移动";return;}
                }
                q.Result="已保存到本机："+q.LocalFolder;
            }
            q.Accepted=true;
        }
        // Same-host operations. Never resolve a remote path on the controller.
        static string FreeTarget(string folder,string leaf,bool directory){
            string stem=directory?leaf:Path.GetFileNameWithoutExtension(leaf);
            for(int i=1;i<10000;i++){
                string name=i==1?leaf:stem+" ("+i+")"+leaf.Substring(stem.Length);
                if(!ValidFileName(name))throw new InvalidDataException();
                string target=Path.Combine(folder,name);
                if(!Directory.Exists(target)&&!File.Exists(target))return target;
            }
            throw new IOException();
        }
        public static string EditLocal(string action,string source,string value){
            return EditPath(action,source,value,delegate{return true;});
        }
        static string EditPath(string action,string source,string value,Func<bool> allowed){
            bool directory=Directory.Exists(source);
            DiskPath(source,directory);
            source=Path.GetFullPath(source);
            if(action=="mkdir"){
                if(!directory||!ValidFileName(value))throw new InvalidDataException();
                string path=Path.Combine(source,value);
                if(!allowed()||File.Exists(path)||Directory.Exists(path))throw new IOException();
                Directory.CreateDirectory(path);
                return path;
            }
            if(source.Length<=3||source.EndsWith(@"\")||!ValidFileName(Path.GetFileName(source)))throw new InvalidDataException();
            string target;
            if(action=="rename"){
                if(!ValidFileName(value))throw new InvalidDataException();
                target=Path.Combine(Path.GetDirectoryName(source),value);
            } else {
                if(action!="move"&&action!="copy")throw new InvalidDataException();
                DiskPath(value,true);
                if(directory && (Path.GetFullPath(value).TrimEnd('\\')+@"\").StartsWith(source+@"\",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("不能粘贴到自身或子目录");
                target=FreeTarget(value,Path.GetFileName(source),directory);
            }
            if(!allowed())throw new UnauthorizedAccessException();
            if(action!="copy"){
                if(directory)Directory.Move(source,target);else File.Move(source,target);
                return target;
            }
            if(!directory){File.Copy(source,target,false);return target;}
            var plan=PlanFolder(source);
            string stage=Path.Combine(value,".hub-"+Guid.NewGuid().ToString("N"));
            if(Directory.Exists(stage))throw new IOException();
            Directory.CreateDirectory(stage);
            try{
                var paths=new string[plan.Nodes.Count];
                paths[0]=stage;
                for(int i=1;i<plan.Nodes.Count;i++){
                    if(!allowed())throw new UnauthorizedAccessException();
                    var item=plan.Nodes[i];
                    DiskPath(item.Path,item.Size<0);
                    DiskPath(paths[item.Parent],true);
                    paths[i]=Path.Combine(paths[item.Parent],item.Name);
                    if(item.Size<0)Directory.CreateDirectory(paths[i]);
                    else File.Copy(item.Path,paths[i],false);
                }
                Directory.Move(stage,target);
                return target;
            }catch{
                try{DiskPath(stage,true);Directory.Delete(stage,true);}catch(IOException){}catch(UnauthorizedAccessException){}
                throw;
            }
        }
        void ServeEdit(BinaryReader r,BinaryWriter w,bool agent){
            string action=GetText(r,16),source=GetText(r,4096),value=GetText(r,4096);
            bool accepted=false;
            string message="请在计算端授权人工文件访问和整理权限";
            var clock=System.Diagnostics.Stopwatch.StartNew();
            lock(gate)serving=true;
            Func<bool> allowed=delegate{
                lock(gate)return !agent&&!updateReserved&&CanEdit(DiskMask,DiskEdit,action);
            };
            if(allowed())try{
                EditPath(action,source,value,allowed);
                accepted=true;message="操作完成";
            } catch(Exception ex){
                LogLink("disk.edit","failed",ex);
                message="操作失败，请检查名称、路径冲突、权限及文件占用";
            }
            w.Write(accepted);PutText(w,message);
            LogRequest(new WorkspaceRequest {Action=8,Agent=agent,Accepted=accepted,Edit=action},clock.Elapsed.TotalMilliseconds);
        }
        static bool CanEdit(int mask,int level,string action){
            if(level<1||(mask&3)!=3)return false;
            if(action=="mkdir")return true;
            return mask==7&&(action=="copy"||level==2&&(action=="move"||action=="rename"));
        }
        // Disk operations (16..23) never enter the job dispatcher or Agent API.
        // A managed link never receives arbitrary volume access. The host supplies
        // member roots only after resolving the authenticated pairing locally.
        sealed class MemberFiles {
            public string Owner;
            public string[] Roots;
            public long Until;
        }
        MemberFiles files,activeFiles;
        public void MemberStorage(string owner,string[] roots,long until){
            lock(gate){
                if(!ManagedPeer||owner!=teamOwner||String.IsNullOrEmpty(owner)||roots==null||roots.Length!=4||until<=DateTime.UtcNow.Ticks){
                    if(files==null)return;
                    files=null;
                }else{
                    if(files!=null&&files.Owner==owner&&Array.TrueForAll(new[]{0,1,2,3},i=>files.Roots[i]==roots[i])){
                        files.Until=until;return;
                    }
                    files=new MemberFiles{Owner=owner,Roots=(string[])roots.Clone(),Until=until};
                }
                AccessRevision++;published=lastSent="";
            }
        }
        int MemberAccess {
            get{
                if(files==null||files.Owner!=teamOwner||files.Until<=DateTime.UtcNow.Ticks||
                   activeFiles!=null&&activeFiles!=files||(RemoteMask&Inspect)==0)return 0;
                return RemoteMask&7;
            }
        }
        const string Volumes="TJIS";
        static string MemberPath(MemberFiles grant,string value,int op){
            if(grant==null)return value;
            if(op==7&&value=="")return value;
            if(value==null||value.Length<3||value[1]!=':'||value[2]!='\\')throw new UnauthorizedAccessException();
            int index=Volumes.IndexOf(Char.ToUpperInvariant(value[0]));
            if(index<0||String.IsNullOrEmpty(grant.Roots[index])||op==8&&index!=0||op==9&&value.Length<=3)
                throw new UnauthorizedAccessException();
            string root=grant.Roots[index];
            if(index==0&&!Directory.Exists(root)){
                string parent=Path.GetDirectoryName(root);
                if(!Directory.Exists(parent)){
                    var create=new Stack<string>();
                    while(!Directory.Exists(parent)){
                        if(String.IsNullOrEmpty(parent))throw new IOException();
                        create.Push(parent);parent=Path.GetDirectoryName(parent);
                    }
                    while(create.Count!=0){DiskPath(parent,true);parent=create.Pop();Directory.CreateDirectory(parent);}
                }
                DiskPath(parent,true);Directory.CreateDirectory(root);
            }
            DiskPath(root,true);
            string path=root;
            if(value.Length>3)foreach(string part in value.Substring(3).Split('\\')){
                if(!ValidFileName(part))throw new UnauthorizedAccessException();
                path=Path.Combine(path,part);
            }
            return path;
        }
        static List<string> MemberVolumes(MemberFiles grant,int mask){
            var rows=new List<string>();
            for(int i=0;i<4;i++){
                var root=grant.Roots[i];
                if(i!=0&&((mask&Download)==0||String.IsNullOrEmpty(root)||!Directory.Exists(root)))continue;
                rows.Add(Volumes[i]+":\\\t-1\t0");
            }
            return rows;
        }
        static string ReceiptPath(MemberFiles grant,string destination,string saved){
            return grant==null?saved:Path.Combine(destination,Path.GetFileName(saved));
        }
        const int DiskLimit=65536;
        static bool LocalDrive(DriveInfo d){
            return d.DriveType==DriveType.Fixed||d.DriveType==DriveType.Removable||
                   d.DriveType==DriveType.Ram||d.DriveType==DriveType.CDRom;
        }
        static void DiskPath(string path,bool directory){
            if(String.IsNullOrEmpty(path)||!System.Text.RegularExpressions.Regex.IsMatch(path,@"\A[A-Za-z]:\\")||
               !LocalDrive(new DriveInfo(path.Substring(0,3))))throw new InvalidDataException();
            string full=path.Substring(0,3);
            Batch.Local(full);
            string rest=path.Substring(3);
            if(directory)rest=rest.TrimEnd('\\');
            if(rest!="")foreach(string part in rest.Split('\\')){
                if(!ValidFileName(part))throw new InvalidDataException();
                full=Path.Combine(full,part);
                if((File.GetAttributes(full)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException();
            }
            if(directory?!Directory.Exists(path):!File.Exists(path))throw new InvalidDataException();
        }
        static List<string> DiskList(string path){
            var rows=new List<string>();
            if(path==""){
                foreach(var drive in DriveInfo.GetDrives())
                    if(LocalDrive(drive)&&drive.IsReady)rows.Add(drive.Name+"\t-1\t0");
                return rows;
            }
            DiskPath(path,true);
            foreach(var item in new DirectoryInfo(path).EnumerateFileSystemInfos()){
                if(rows.Count>=DiskLimit)throw new IOException();
                try{
                    if((item.Attributes&FileAttributes.ReparsePoint)!=0||!ValidFileName(item.Name))continue;
                    long size=item is DirectoryInfo?-1:((FileInfo)item).Length;
                    rows.Add(item.Name+"\t"+size+"\t"+item.LastWriteTimeUtc.Ticks);
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return rows;
        }
        void ServeDisk(BinaryReader r,BinaryWriter w,int op,bool agent){
            bool permitted;
            lock(gate){serving=true;permitted=!updateReserved&&Allows(op,agent);}
            var q=new WorkspaceRequest{Action=op,Agent=agent,RemotePath=GetText(r,4096)};
            long size=0;
            if(op==8){
                q.FileName=GetText(r,960);size=r.ReadInt64();
                if(size<0)throw new InvalidDataException();
            }
            var watch=System.Diagnostics.Stopwatch.StartNew();
            FileStream file=null;
            List<string> rows=null;
            try{
                q.Result=FileDenied(agent);
                if(permitted){
                    try{
                        string physical=MemberPath(activeFiles,q.RemotePath,op);
                        if(op==7){
                            if(activeFiles!=null&&physical!=""&&Char.ToUpperInvariant(q.RemotePath[0])!='T'&&!Allows(9,false))throw new UnauthorizedAccessException();
                            rows=activeFiles!=null&&physical==""?MemberVolumes(activeFiles,DiskMask):DiskList(physical);
                        }else if(op==8){
                            DiskPath(physical,true);
                            file=CreateIncomingFile(physical,q.FileName,out q.SavedFile,true);
                        }else{
                            DiskPath(physical,false);
                            q.FileName=Path.GetFileName(physical);
                            file=new FileStream(physical,FileMode.Open,FileAccess.Read,FileShare.Read,262144,FileOptions.SequentialScan);
                            size=file.Length;
                        }
                        q.Accepted=Allows(op,agent);
                    }catch(Exception ex){
                        LogLink("transfer.prepare","failed",ex);
                        q.Result="无法访问计算端路径，请检查本地盘、文件名、目录大小及访问权限";
                    }
                }
                if(op==8){
                    w.Write(q.Accepted);
                    if(q.Accepted){
                        BeginFileProgress(false,q.FileName,size);
                        Exception failure;
                        q.Accepted=Pump(r.BaseStream,file,size,false,q.FileName,true,out failure,op)&&Allows(op,agent);
                        file.Dispose();file=null;
                        q.Result=q.Accepted?"已保存到计算端："+ReceiptPath(activeFiles,q.RemotePath,q.SavedFile):"写入失败或授权已撤销";
                        if(q.Accepted)q.SavedFile=null;
                    }
                }
                w.Write(q.Accepted);
                if(!q.Accepted||op==8)PutText(w,q.Result);
                else if(op==7){
                    w.Write(rows.Count);
                    foreach(string row in rows){
                        if(!Allows(op,agent))throw new IOException();
                        PutText(w,row);
                    }
                }else{
                    PutText(w,q.FileName);w.Write(size);
                    BeginFileProgress(true,q.FileName,size);
                    Exception failure;
                    Pump(file,w.BaseStream,size,true,q.FileName,true,out failure,op);
                }
                LogRequest(q,watch.Elapsed.TotalMilliseconds);
                lock(gate)if(stage=="busy")Ready(q.Accepted?"文件传输完成":"文件传输失败");
            }finally{
                if(file!=null)try{file.Dispose();}catch{}
                if(q.SavedFile!=null)try{File.Delete(q.SavedFile);}catch{}
            }
        }
        void ServerExchange(BinaryReader r,BinaryWriter w){
            r.BaseStream.ReadTimeout=IdleTimeout;
            int wire=r.ReadByte();
            r.BaseStream.ReadTimeout=TransferTimeout;
            bool agent=(wire&8)!=0;if(agent)wire-=8;
            string solver=null;
            if((wire&64)!=0){
                wire-=64;
                if(wire!=1&&wire!=2&&wire!=33&&wire!=34)throw new InvalidDataException();
                solver=GetText(r,5);
                if(!SolverRelease(solver))throw new InvalidDataException();
            }
            bool teamSubmit=wire==33||wire==34;
            if(wire>=32&&wire<=34&&!ManagedPeer)throw new InvalidDataException();
            if(wire==32||wire==35){
                var control=new WorkspaceRequest{Action=wire==35?11:10,RemotePath=GetText(r,wire==35?1600000:400000)};
                lock(gate){
                    if(agent||updateReserved||!Allows(control.Action,false))control.Completed=true;
                    else {serving=true;incoming=control;}
                }
                DateTime end=DateTime.UtcNow.AddSeconds(30);
                while(!stopped&&!control.Completed){if(DateTime.UtcNow>end)throw new TimeoutException();Thread.Sleep(25);}
                w.Write(control.Accepted);PutText(w,control.Result??"");
            }else if(wire>=16&&wire<=23){
                lock(gate)activeFiles=ManagedPeer?(files??new MemberFiles()):null;
                try{
                    if(wire>=22)ServeFolder(r,w,wire-14,agent,true);
                    else if(wire==21)ServeEdit(r,w,agent);
                    else if(wire>=19)ServeFolder(r,w,wire-11,agent);
                    else ServeDisk(r,w,wire-9,agent);
                }finally{lock(gate)activeFiles=null;}
            }else if(wire<0||wire>7&&!teamSubmit||wire==VersionWire&&agent||wire==UpdateWire&&!agent)throw new InvalidDataException();
            else if(wire==VersionWire){
                string version=GetText(r,24);
                if(!ValidVersion(version))throw new InvalidDataException();
                lock(gate)peerVersion=version;
            }else if(wire!=0){
                int op=teamSubmit?wire-32:wire==UpdateWire?6:wire==6?4:wire==7?5:wire;
                // Refuse new work during installation but drain the legacy request
                // payload, preserving the frame boundary and normal heartbeat.
                bool reserved;
                lock(gate){serving=true;reserved=updateReserved;}
                var clock=System.Diagnostics.Stopwatch.StartNew();
                var q=new WorkspaceRequest{Action=op,Agent=agent};
                FileStream target=null;string incomingPath=null;Exception receiveFailure=null;
                if(op==3)q.Job=GetText(r,128);
                else if(wire==6){
                    q.FileName=GetText(r,960);
                    if(!ValidFileName(q.FileName))throw new InvalidDataException();
                    long size=r.ReadInt64();
                    if(size<0)throw new InvalidDataException();
                    bool allowed=!reserved&&Allows(4,agent);
                    Exception setupError=null;
                    if(allowed){
                        try{target=CreateIncomingFile(Path.Combine(PairRoot,"inbox"),q.FileName,out incomingPath);}
                        catch(Exception ex){setupError=ex;}
                    }
                    bool saved=false;
                    try{
                        if(!allowed){
                            Exception ignored;
                            Pump(r.BaseStream,null,size,false,q.FileName,false,out ignored);
                        }else if(target==null){
                            Exception ignored;
                            Pump(r.BaseStream,null,size,false,q.FileName,true,out ignored);
                        }else{
                            BeginFileProgress(false,q.FileName,size);
                            Pump(r.BaseStream,target,size,false,q.FileName,true,out receiveFailure);
                            try{target.Dispose();}catch(Exception ex){if(receiveFailure==null)receiveFailure=ex;}
                            target=null;
                            saved=receiveFailure==null&&setupError==null;
                        }
                    }catch(Exception){
                        if(target!=null){try{target.Dispose();}catch{}}
                        if(incomingPath!=null){try{File.Delete(incomingPath);}catch{}}
                        throw;
                    }
                    if(!allowed){
                        q.Accepted=false;q.Completed=true;
                        q.Result=FileDenied(agent);
                    }else if(!saved){
                        if(incomingPath!=null){try{File.Delete(incomingPath);}catch{}}
                        LogLink("transfer.save","failed",setupError!=null?setupError:receiveFailure);
                        q.Accepted=false;q.Completed=true;
                        q.Result="计算端保存文件失败，请检查目录及可用空间";
                    }else{q.Accepted=true;q.SavedFile=incomingPath;}
                }else if(wire!=7&&wire!=UpdateWire){
                    if(ManagedPeer&&!teamSubmit)throw new InvalidDataException("需要支持团队模式的控制端");
                    if(teamSubmit){
                        q.RequestId=GetText(r,32);q.Exclusive=r.ReadBoolean();q.Cores=r.ReadInt32();
                        if(!System.Text.RegularExpressions.Regex.IsMatch(q.RequestId,@"\A[a-f0-9]{32}\z")||q.Cores<0||q.Cores>64)throw new InvalidDataException();
                    }
                    q.ComsolVersion=solver;
                    q.Mode=r.ReadInt32();q.Group=r.ReadInt32();
                    int count=r.ReadInt32();
                    if(q.Mode<0||q.Mode>2||q.Group< -1||q.Group>65535||count<0||count>32||
                       (q.Mode==1?count!=0:count==0))throw new InvalidDataException();
                    q.Recipes=new string[count];
                    for(int i=0;i<count;i++)q.Recipes[i]=GetText(r,960);
                    if(op==2){
                        var b=ReadFiles(r,true);
                        if(!reserved&&Allows(op,agent)){
                            string dir=Path.Combine(PairRoot,"models");
                            Directory.CreateDirectory(dir);Batch.Local(dir);
                            q.Model=SaveBatch(b,dir,true);
                        }
                    }else q.Model=GetText(r,128);
                }
                var dispatch=System.Diagnostics.Stopwatch.StartNew();
                if(reserved||!Allows(op,agent)||op==1&&!ModelAllowed(q.Model)||wire==6&&!q.Accepted){
                    q.Accepted=false;q.Completed=true;
                    if(reserved)q.Result="计算端正在安装更新，请稍后重试。";
                }
                else lock(gate)incoming=q;
                DateTime limit=DateTime.UtcNow.AddMinutes(2);
                while(!stopped&&!q.Completed){
                    if(DateTime.UtcNow>limit)throw new TimeoutException();
                    Thread.Sleep(30);
                }
                if(stopped)throw new IOException();
                if(!Allows(op,agent)){
                    q.Accepted=false;
                    if(op==6)q.Result="计算端未授权更新。";
                    else if(op>=4)q.Result=FileDenied(agent);
                }
                LogLink("workspace.dispatch",q.Accepted?"ok":"rejected",null,
                    "job_id",q.Job,"duration_ms",dispatch.ElapsedMilliseconds);
                Batch result=null;
                if(wire==6&&!q.Accepted&&incomingPath!=null&&q.SavedFile!=null){
                    try{File.Delete(incomingPath);}catch{}
                    q.SavedFile=null;
                }
                if(op==3&&q.Accepted){
                    try{result=Batch.Load(ManagedPeer&&q.TeamResult?q.LocalFolder:PermittedResult(q.LocalFolder),false);}catch(Exception ex){LogLink("transfer.prepare","failed",ex);q.Accepted=false;}
                }
                if(wire==6){
                    if(q.Accepted&&String.IsNullOrEmpty(q.Result))q.Result="已保存到计算端。";
                    if(!q.Accepted&&String.IsNullOrEmpty(q.Result))q.Result="计算端未接收文件";
                }
                FileStream outgoing=null;
                if(wire==7){
                    if(q.Accepted){
                        if(String.IsNullOrEmpty(q.LocalFile)||!ValidFileName(q.FileName)){
                            q.Accepted=false;q.Result="计算端未返回有效文件";
                        }else{
                            try{
                                var info=new FileInfo(q.LocalFile);
                                if(!info.Exists)throw new FileNotFoundException();
                                outgoing=new FileStream(q.LocalFile,FileMode.Open,FileAccess.Read,FileShare.Read,262144,FileOptions.SequentialScan);
                            }catch(Exception ex){
                                if(outgoing!=null){outgoing.Dispose();outgoing=null;}
                                LogLink("transfer.prepare","failed",ex);
                                q.Accepted=false;
                                q.Result="计算端无法读取所选文件，请检查文件是否存在及访问权限。";
                            }
                        }
                    }else if(String.IsNullOrEmpty(q.Result))q.Result="计算端未发送文件";
                }
                try{
                    w.Write(q.Accepted);
                    if(op==3){
                        if(result!=null)SendFiles(w,result);
                        else if(q.Accepted)PutText(w,q.Job);
                    }else if(wire==6||wire==UpdateWire)PutText(w,q.Result);
                    else if(wire==7){
                        if(q.Accepted){
                            PutText(w,q.FileName);w.Write(outgoing.Length);
                            BeginFileProgress(true,q.FileName,outgoing.Length);
                            Exception sendFailure;
                            Pump(outgoing,w.BaseStream,outgoing.Length,true,q.FileName,true,out sendFailure);
                            outgoing.Dispose();outgoing=null;
                            q.Result="已发送到控制端。";
                        }else PutText(w,q.Result);
                    }else if(q.Accepted)PutText(w,q.Job);
                    LogRequest(q,clock.Elapsed.TotalMilliseconds);
                    lock(gate){
                        if(stage=="busy"||stage=="ready")
                            Ready(q.Accepted?(op==6?q.Result:op==3?"已回传结果":wire==6?"已接收文件":wire==7?"已发送文件":"已接收作业"):"请求未完成");
                    }
                }finally{
                    if(outgoing!=null){try{outgoing.Dispose();}catch{}}
                }
            }
            string frame;
            lock(gate){
                frame=Allows(0,false)?published:RestrictedFrame();
                if(frame==lastSent)frame="";else lastSent=frame;
            }
            PutText(w,frame);
            lock(gate)serving=false;
        }
    }
}
