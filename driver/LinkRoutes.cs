// Optional alternate direction for approved campus VPN or private overlay routes.
// TLS identities stay unchanged. No proxy, firewall or system route is edited.
namespace ComsolCli {
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.NetworkInformation;
    using System.Net.Security;
    using System.Net.Sockets;
    using System.Security.Authentication;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading;

    public sealed partial class TerminalLink {
        const string RoutePrefix="CTUI-NET.";
        IPEndPoint reverse, proposed;
        string networkId="";
        IPAddress sourceAddress;
        readonly List<string> networkIds=new List<string>();
        static bool Internal(IPAddress ip){
            byte[] a=ip.GetAddressBytes();
            return a.Length==4&&(a[0]==10||a[0]==172&&a[1]>=16&&a[1]<=31||
                a[0]==192&&a[1]==168||a[0]==100&&a[1]>=64&&a[1]<128);
        }
        // Only a compute-side selection may await a local system-assigned port.
        bool ValidReceiverPort(int port){return port>=1024||!personal&&port==0;}
        void LoadRoute(){
            reverse=null;networkId="";sourceAddress=null;
            if(profile==null||!File.Exists(profile+".route"))return;
            byte[] plain=ProtectedData.Unprotect(File.ReadAllBytes(profile+".route"),Purpose,DataProtectionScope.CurrentUser);
            using(var r=new BinaryReader(new MemoryStream(plain))){
                if(r.ReadString()!=workspace)return;
                IPAddress ip=new IPAddress(ReadBytes(r,4));int port=r.ReadUInt16();
                if(!Internal(ip)||!ValidReceiverPort(port))throw new InvalidDataException();
                reverse=new IPEndPoint(ip,port);networkId=r.ReadString();
                if(r.BaseStream.Position<r.BaseStream.Length){
                    sourceAddress=new IPAddress(ReadBytes(r,4));
                    if(!Internal(sourceAddress)||networkId=="")throw new InvalidDataException();
                }
            }
        }
        void SaveRoute(IPEndPoint ep,string id,IPAddress address=null){
            if(!paired||String.IsNullOrEmpty(workspace))throw new InvalidOperationException();
            string file=profile+".route",tmp=file+"."+Guid.NewGuid().ToString("N");
            if(ep==null){File.Delete(file);reverse=null;networkId="";sourceAddress=null;return;}
            if(!Internal(ep.Address)||!ValidReceiverPort(ep.Port)||address!=null&&(id==""||!Internal(address)))throw new InvalidDataException();
            try{
                using(var mem=new MemoryStream())
                using(var w=new BinaryWriter(mem)){
                    w.Write(workspace);w.Write(ep.Address.GetAddressBytes());w.Write((ushort)ep.Port);w.Write(id);
                    if(address!=null)w.Write(address.GetAddressBytes());
                    File.WriteAllBytes(tmp,ProtectedData.Protect(mem.ToArray(),Purpose,DataProtectionScope.CurrentUser));
                }
                ReplacePreference(tmp,file);
                reverse=ep;networkId=id;sourceAddress=address;
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        public bool ReopenRoute {get;private set;}
        void UseRoute(IPEndPoint ep,string id,IPAddress address){
            // Commit only after an explicit selection. Examining a route never drops a session.
            SaveRoute(ep,id,address);
            if(online || thread!=null&&thread.IsAlive){
                ReopenRoute=true;Dispose();
            }else ConnectSaved();
        }
        readonly List<string> routeActions=new List<string>();
        string RouteName {get{return reverse==null?"校园直连":"飞连 / 组网";}}
        static void AddRoute(List<string> labels,List<string> actions,string id,string title){
            actions.Add(id);labels.Add(title);
        }
        IPEndPoint CampusEndpoint(){
            byte[] plain=ProtectedData.Unprotect(File.ReadAllBytes(profile),Purpose,DataProtectionScope.CurrentUser);
            try{
                using(var reader=new BinaryReader(new MemoryStream(plain))){
                    if(new Guid(ReadBytes(reader,16)).ToString("N")!=workspace||reader.ReadBoolean()!=personal)
                        throw new InvalidDataException();
                    return new IPEndPoint(new IPAddress(ReadBytes(reader,4)),reader.ReadUInt16());
                }
            }finally{Array.Clear(plain,0,plain.Length);}
        }
        static bool AddressPresent(IPAddress ip){
            foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces()){
                if(adapter.OperationalStatus!=OperationalStatus.Up)continue;
                foreach(var ua in adapter.GetIPProperties().UnicastAddresses)if(ip.Equals(ua.Address))return true;
            }
            return false;
        }
        [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
        [System.Runtime.InteropServices.DllImport("iphlpapi.dll",ExactSpelling=true)]
        static extern uint GetBestInterface(uint destination,out uint index);
        static bool OnSubnet(IPAddress target,IPAddress local,IPAddress mask){
            if(mask==null||mask.Equals(IPAddress.Any))return false;
            byte[] a=target.GetAddressBytes(),b=local.GetAddressBytes(),m=mask.GetAddressBytes();
            if(a.Length!=4||b.Length!=4||m.Length!=4)return false;
            for(int i=0;i<4;i++)if((a[i]&m[i])!=(b[i]&m[i]))return false;
            return true;
        }
        // OS routing-table lookup only. This is not proof the peer is reachable.
        string RouteHint(){
            string intro="两端选同一线路。恢复校园直连无需重新配对。";
            if(!personal||reverse==null)return intro;
            try{
                uint index;
                if(GetBestInterface(BitConverter.ToUInt32(reverse.Address.GetAddressBytes(),0),out index)!=0)
                    return "Windows 未找到到计算端的路由。请检查 VPN 或组网是否已连接。";
                string best="",selected=networkId==""?"自动":"指定网卡已离线";
                bool localSubnet=false;
                foreach(var n in NetworkInterface.GetAllNetworkInterfaces()){
                    if(n.OperationalStatus!=OperationalStatus.Up||!n.Supports(NetworkInterfaceComponent.IPv4))continue;
                    var props=n.GetIPProperties();
                    if(props.GetIPv4Properties().Index==index){
                        best=Clean(n.Name);
                        if(networkId==""&&n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211)
                            foreach(var a in props.UnicastAddresses)
                                if(a.Address.AddressFamily==AddressFamily.InterNetwork&&OnSubnet(reverse.Address,a.Address,a.IPv4Mask))
                                    localSubnet=true;
                    }
                    if(n.Id==networkId)selected=Clean(n.Name);
                }
                if(best!="")return "Windows 首选 "+best+" · Hub "+selected+
                    (localSubnet&&!online?"。目标与本机 Wi-Fi 同网段，校外请核对路由和计算端地址。":"");
            }catch(Exception){}
            return intro;
        }
        static string ProxyEntry(IPAddress ip,bool tun){
            if(!Internal(ip))throw new InvalidDataException();
            return tun?ip+"/32":"IP-CIDR,"+ip+"/32,DIRECT,no-resolve";
        }
        void CopySetting(string value,string tip){
            var data=new System.Windows.Forms.DataObject();
            data.SetText(value,System.Windows.Forms.TextDataFormat.UnicodeText);
            data.SetData("ExcludeClipboardContentFromMonitorProcessing",false,new MemoryStream(new byte[4]));
            System.Windows.Forms.Clipboard.SetDataObject(data,true,3,60);
            note=tip;revision++;
        }
        // Only the selected device's inspector sees the endpoint. Never log this text.
        public string RouteStatus(){
            lock(gate){
                if(!paired||stage!="waiting"&&stage!="vpnListen"&&stage!="saved"&&stage!="ready")return "";
                string detail=online?"":note;
                if(reverse==null){
                    if(online)return "校园直连";
                    return "校园直连 · "+detail+"\n"+(personal?
                        "校外连接需在计算端选接收网卡，复制线路到这里。":
                        "校外连接需选择本机接收网卡，再复制线路给控制端。");
                }
                string summary=RouteName+" · "+(reverse.Port==0?"正在分配端口":reverse.ToString());
                if(personal)summary+="\n"+RouteHint();
                return detail==""?summary:summary+"\n"+detail;
            }
        }
        public void RoutePage(){
            if(!paired)return;
            routeActions.Clear();
            var options=RouteLabels(routeActions);
            Display("routes",Role+"    "+(online?"已连接":"已选")+" · "+RouteName,
                RouteHint(),options);
            focus=reverse==null?0:routeActions.IndexOf(personal?"adapter":"copyVpn");
        }
        public string[] RouteOptions(){
            lock(gate) { return paired?RouteLabels(new List<string>()):new string[0]; }
        }
        string[] RouteLabels(List<string> actions){
            var options=new List<string>();
            AddRoute(options,actions,"campus","校园  ·  "+(online&&reverse==null?"已连接 · 返回概览":"恢复校园直连"));
            AddRoute(options,actions,"address","校园  ·  "+(personal?"更换本机接收地址":"粘贴控制端新地址"));
            if(personal)AddRoute(options,actions,"copyCampus","校园  ·  复制接收地址");
            AddRoute(options,actions,"vpn","飞连 / 组网  ·  "+(personal?"粘贴线路并连接":"选择本机接收网卡"));
            if(reverse!=null){
                if(personal){
                    AddRoute(options,actions,"adapter","飞连 / 组网  ·  更换出站网卡");
                    AddRoute(options,actions,"exclude","飞连 / 组网  ·  复制 TUN 排除地址");
                    AddRoute(options,actions,"rule","飞连 / 组网  ·  复制规则模式直连条目");
                }else if(reverse.Port!=0)AddRoute(options,actions,"copyVpn","飞连 / 组网  ·  复制线路给控制端");
            }
            return options.ToArray();
        }
        void SelectCampus(){
            if(online&&reverse==null){Home();return;}
            if(personal&&!AddressPresent(CampusEndpoint().Address)){
                Interfaces();note="原地址已失效。选择当前校园网地址后，复制给计算端。";return;
            }
            UseRoute(null,"",null);
        }
        void PasteCampus(){
            IPAddress next;
            if(!IPAddress.TryParse(System.Windows.Forms.Clipboard.GetText().Trim(),out next)||!ValidAddress(next)){
                note="请先在控制端点击「复制接收地址」。";revision++;return;
            }
            ReplaceAddress(next);UseRoute(null,"",null);
        }
        static IPEndPoint ParseRoute(string text){
            if(!text.StartsWith(RoutePrefix,StringComparison.Ordinal)||text.Length>96)return null;
            string[] parts=text.Substring(RoutePrefix.Length).Split(':');
            IPAddress remoteIp;ushort port;
            if(parts.Length!=2||!IPAddress.TryParse(parts[0],out remoteIp)||!Internal(remoteIp)||
               remoteIp.ToString()!=parts[0]||!UInt16.TryParse(parts[1],out port)||port<1024)return null;
            return new IPEndPoint(remoteIp,port);
        }
        void RouteChoice(int index){
            if(stage=="routes"){
                string action=routeActions[index];
                focus=index;
                if(action=="campus"){SelectCampus();return;}
                if(action=="address"){
                    if(personal)Interfaces();else PasteCampus();
                    return;
                }
                if(action=="copyCampus"){
                    IPAddress ip=CampusEndpoint().Address;
                    if(!AddressPresent(ip)){note="原地址已失效，请点「更换本机接收地址」。";revision++;return;}
                    CopySetting(ip.ToString(),"地址已复制。在计算端点「粘贴控制端新地址」。");return;
                }
                if(action=="copyVpn"){CopyRoute();return;}
                if(action=="exclude"||action=="rule"){
                    bool tun=action=="exclude";
                    CopySetting(ProxyEntry(reverse.Address,tun),tun?"已复制单机 /32，添加到 TUN 的 route-exclude-address。":
                        "已复制。仅规则模式有效，放在其他匹配规则前。");return;
                }
                if(personal){
                    if(action=="vpn"){
                        var target=ParseRoute(System.Windows.Forms.Clipboard.GetText().Trim());
                        if(target==null){
                            note="需要计算端复制的 CTUI-NET. 内网线路，请核对地址和端口。";revision++;return;
                        }
                        // A fresh paste uses Windows routing, never a stale VPN source IP.
                        if(online&&target.Equals(reverse)&&networkId==""){Home();return;}
                        UseRoute(target,"",null);return;
                    }
                    proposed=reverse;
                }
                addresses.Clear();networkIds.Clear();
                var labels=new List<string>();
                if(personal){
                    labels.Add("系统自动选择"+(reverse!=null&&networkId==""?"    当前":""));
                    networkIds.Add("");addresses.Add(null);
                }
                foreach(var n in NetworkInterface.GetAllNetworkInterfaces()){
                    if(n.OperationalStatus!=OperationalStatus.Up||n.NetworkInterfaceType==NetworkInterfaceType.Loopback)continue;
                    IPInterfaceProperties props;
                    try{props=n.GetIPProperties();}catch(NetworkInformationException){continue;}
                    foreach(var a in props.UnicastAddresses){
                        if(!Internal(a.Address))continue;
                        addresses.Add(a.Address);networkIds.Add(n.Id);
                        bool active=reverse!=null&&(personal?n.Id==networkId&&a.Address.Equals(sourceAddress):a.Address.Equals(reverse.Address));
                        labels.Add(Clean(n.Name)+"    "+a.Address+(active?"    当前":""));
                    }
                }
                if(labels.Count==0){note="未发现可用的内网地址。";revision++;return;}
                Display("routeAddress",personal?"控制端 · 出站网卡":"计算端 · 接收网卡",personal?
                    "选择后连接。VPN 未提供独立网卡时，选系统自动选择。":"校园 VPN 选校内可达地址，私有组网选虚拟网卡。只接受已配对设备。",labels.ToArray());return;
            }
            if(personal){
                if(online&&proposed.Equals(reverse)&&networkIds[index]==networkId&&Object.Equals(addresses[index],sourceAddress)){Home();return;}
                UseRoute(proposed,networkIds[index],addresses[index]);return;
            }
            SelectReceiver(addresses[index]);
        }
        void SelectReceiver(IPAddress address){
            if(reverse!=null&&reverse.Address.Equals(address)&&(online||backgroundWait!=null)){
                Home();return;
            }
            // Independent controllers may have identical campus ports. Port zero is a
            // local, pending selection until the worker binds an exclusive listener.
            UseRoute(new IPEndPoint(address,0),"",null);
        }
        void CopyRoute(){
            if(reverse==null||reverse.Port==0)return;
            CopySetting(RoutePrefix+reverse,"线路已复制。在控制端选对应设备，点「飞连 / 组网 · 粘贴线路并连接」。");
        }
        void BindAdapter(TcpClient client){
            if(networkId=="")return;
            foreach(var n in NetworkInterface.GetAllNetworkInterfaces()){
                if(n.Id!=networkId||n.OperationalStatus!=OperationalStatus.Up)continue;
                var props=n.GetIPProperties();
                foreach(var a in props.UnicastAddresses){
                    if(!Internal(a.Address)||sourceAddress!=null&&!a.Address.Equals(sourceAddress))continue;
                    client.Client.Bind(new IPEndPoint(a.Address,0));
                    client.Client.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,
                        IPAddress.HostToNetworkOrder(props.GetIPv4Properties().Index));
                    return;
                }
            }
            throw new InvalidOperationException("Adapter unavailable");
        }
        static string ConnectFailure(SocketError code){
            switch(code){
                case SocketError.NetworkUnreachable:case SocketError.HostUnreachable:
                    return "网络不可达，请核对出站网卡及到计算端的路由。";
                case SocketError.ConnectionRefused:
                    return "TCP 连接被拒绝，请核对计算端监听地址和端口。";
                case SocketError.TimedOut:
                    return "TCP 超时，请核对网络访问范围、计算端监听和防火墙。";
                default:return "TCP 连接失败，请核对线路和出站网卡。";
            }
        }
        void RetryVpn(string step,Exception error,string message){
            if(stopped)return;
            var socket=error as SocketException;
            LogLink("link.retry","failed",error,"step",step,"socket_code",socket==null?0:socket.ErrorCode);
            if(socket!=null)message+=" ("+socket.ErrorCode+")";
            Display("waiting","控制端 · 正在重试",message+" 正在重试。","停止连接","网络线路");
        }
        void ReverseConnect(X509Certificate2 cert,byte[] secret){
            int fail=0;
            while(!stopped){
                if(fail==0)Display("waiting","控制端 · 正在连接计算端","正在连接计算端 TCP 端口。","停止连接","网络线路");
                string step="adapter";
                try{
                    using(peer=new TcpClient(AddressFamily.InterNetwork)){
                        if(stopped)return;
                        BindAdapter(peer);
                        step="tcp";
                        var ar=peer.BeginConnect(reverse.Address,reverse.Port,null,null);
                        using(var done=ar.AsyncWaitHandle){
                            if(!done.WaitOne(30000))throw new TimeoutException();
                            peer.EndConnect(ar);
                        }
                        step="tls";
                        Configure(peer);
                        using(var tls=new SslStream(peer.GetStream(),false)){
                            tls.AuthenticateAsServer(cert,false,SslProtocols.Tls12,false);
                            step="pair";
                            if(!Same(ReadBytes(new BinaryReader(tls),32),secret))throw new AuthenticationException();
                            tls.WriteByte(1);tls.Write(secret,0,secret.Length);
                            if(!RunSession(tls))return;
                        }
                    }
                    fail=0;
                }catch(InvalidOperationException ex){
                    if(step!="adapter")throw;
                    RetryVpn(step,ex,"指定的网卡或地址不可用，请连接 VPN 或更换出站网卡。");
                }catch(SocketException ex){
                    RetryVpn(step,ex,step=="adapter"?"无法绑定出站网卡。":ConnectFailure(ex.SocketErrorCode));
                }catch(TimeoutException ex){
                    RetryVpn(step,ex,ConnectFailure(SocketError.TimedOut));
                }catch(AuthenticationException ex){
                    if(!stopped){
                        LogLink("link.error","failed",ex,"step",step);
                        Saved(step=="pair"?"TCP 已接通，配对验证失败。请核对是否复制了对应设备的线路。":
                            "TCP 已接通，TLS 验证失败。请核对计算端和端口。");
                    }
                    return;
                }catch(IOException ex){
                    RetryVpn(step,ex,step=="pair"?"TCP 已接通，配对验证中断，请核对设备。":"TCP 已接通，TLS 握手中断，请核对端口。");
                }
                WaitBeforeRetry(fail++);
            }
        }
        void ReverseListen(byte[] pin,byte[] secret){
            if(!OpenListener(reverse))return;
            lock(gate){
                if(stopped)return;
                if(reverse.Port==0)SaveRoute((IPEndPoint)listener.LocalEndpoint,"");
            }
            int rejected=0;
            while(!stopped){
                Display("vpnListen","计算端 · 等待控制端","首次使用此线路时，将地址复制给控制端。","复制线路","停止连接","网络线路");
                while(!stopped&&!listener.Pending())Thread.Sleep(150);
                if(stopped)return;
                if(++rejected>8)throw new AuthenticationException();
                using(peer=listener.AcceptTcpClient()){
                    Configure(peer);
                    using(var tls=new SslStream(peer.GetStream(),false,delegate(object o,X509Certificate cert,X509Chain chain,SslPolicyErrors errors){
                        return cert!=null&&Same(pin,Hash(cert.GetRawCertData()));
                    })){
                        try{
                            tls.AuthenticateAsClient("ctui.invalid",null,SslProtocols.Tls12,false);
                            tls.Write(secret,0,secret.Length);
                            if(tls.ReadByte()!=1||!Same(ReadBytes(new BinaryReader(tls),32),secret))continue;
                        }catch(IOException){continue;}catch(AuthenticationException){continue;}
                        rejected=0;
                        if(!RunSession(tls))return;
                    }
                }
            }
        }
    }
}
