namespace ComsolCli {
    using System.Collections.Generic;
    using System.Linq;
    using System.Drawing;
    using System.Windows.Forms;
    using ComsolCli.Workflows;
    using Map=System.Collections.Generic.Dictionary<string,object>;
    public sealed partial class Terminal {
        sealed partial class Window {
            readonly TeamButton connectNode=new TeamButton{Text="接入计算端",Symbol="\uE710",Selected=true};
            readonly TeamButton updateNodes=new TeamButton{Text="更新全部",Symbol="\uE895"};
            readonly TeamButton teamGuide=new TeamButton{Text="连接指南",Symbol="\uE82D",AccessibleName="打开连接指南"};
            const string TailscaleUp=@".\tailscale.exe up";
            sealed class GuidePage {
                public readonly string Name,Icon,Title,Hint,Key,Value;
                public readonly string[,] Rows;
                public readonly bool Steps;
                public GuidePage(string name,string icon,string title,string hint,string[,] rows,
                                 string key=null,string value="操作"){
                    Name=name;Icon=icon;Title=title;Hint=hint;Rows=rows;
                    Steps=key==null;Key=key??"操作端";Value=value;
                }
            }
            GuidePage[] ConnectionGuide(){
                return new GuidePage[]{
                    new GuidePage("三端分工","\uE716","先选对电脑","标题里的「本机」和「远端」表示当前查看的位置。",new[,]{
                        {"管理中控","管理员的电脑，负责建团队、发邀请和授权。"},
                        {"计算端","安装 COMSOL 的工作站，负责计算和保存文件。"},
                        {"成员控制端","成员的电脑，用于提交作业、看进度和取结果。"},
                        {"只用校园网","无需安装 Tailscale。"},
                        {"需要校外访问","已有配对从「校外组网」开始。"},
                        {"管理员提交作业","管理中控也可作为控制端。"}
                    },"角色或场景","说明"),
                    new GuidePage("创建团队","\uE710","创建团队","仅管理员首次使用时需要。已有团队可跳过本页。",new[,]{
                        {"管理员电脑","选择「本机工作站」"},
                        {"管理员电脑","打开「团队模式」"},
                        {"管理员电脑","点击「创建团队」"},
                        {"管理员电脑","填写「团队名称」"},
                        {"管理员电脑","确认「管理员姓名」"},
                        {"管理员电脑","点击弹窗底部的「创建团队」"},
                        {"管理中控","确认标题显示「本机 · 管理中控」"}
                    }),
                    new GuidePage("校园网接入","\uE968","接入一台计算端","两台电脑须能互访。每份邀请限一台计算端，3 分钟有效。",new[,]{
                        {"管理中控","打开「团队概览」"},
                        {"管理中控","点击「接入计算端」"},
                        {"管理中控","选择计算端可访问的以太网或 Wi-Fi 网卡"},
                        {"管理中控","点击「生成邀请」"},
                        {"管理中控","点击「复制邀请」"},
                        {"管理中控","将邀请私发给计算端负责人"},
                        {"计算端","选择「本机工作站」"},
                        {"计算端","打开「团队模式」"},
                        {"计算端","点击「接入管理中控」"},
                        {"计算端","为「团队根目录」选择专用空目录"},
                        {"计算端","在「计算端邀请」中粘贴邀请"},
                        {"计算端","点击「接入」"},
                        {"管理中控","在「团队概览」确认计算端在线"}
                    }),
                    new GuidePage("邀请成员","\uE8FA","让成员加入团队","三端保持在线。成员邀请仅限本人使用，3 分钟内有效。",new[,]{
                        {"管理中控","打开「"+teamTabs[1]+"」"},
                        {"管理中控","点击「新增成员」"},
                        {"管理中控","填写成员姓名"},
                        {"管理中控","选择成员角色"},
                        {"管理中控","点击对勾保存"},
                        {"管理中控","点击该成员行的「邀请」"},
                        {"管理中控","选择成员可访问的中控网卡"},
                        {"管理中控","点击「生成邀请」"},
                        {"管理中控","点击「复制邀请」"},
                        {"管理中控","将邀请私发给该成员"},
                        {"成员控制端","打开「团队模式」"},
                        {"成员控制端","点击「加入团队」"},
                        {"成员控制端","在「成员邀请」中粘贴邀请"},
                        {"成员控制端","点击弹窗底部的「加入团队」"}
                    }),
                    new GuidePage("校外组网","\uE774","启用 Tailscale","仅在单位允许时使用。计算端可用「登录链接」代替第 3、4 步。",new[,]{
                        {"两端分别操作","安装 Tailscale"},
                        {"两端分别操作","打开 Tailscale"},
                        {"两端分别操作","点击 Log in（登录）"},
                        {"两端分别操作","用各自获准的账号登录同一个专用网络"},
                        {"计算端","打开 Settings（设置）"},
                        {"计算端","开启 Allow incoming connections（允许传入连接）"},
                        {"计算端","按需开启 Run unattended（无人值守）"},
                        {"控制端","确认 Tailscale 中的目标计算端在线"}
                    }),
                    new GuidePage("登录链接","\uE8C8","一次性登录链接 · 授权计算端","仅限未登录的计算端。链接只发给自己，授权后设备会保持登录。",new[,]{
                        {"计算端","在文件资源管理器打开 Tailscale 安装目录"},
                        {"计算端","按 Ctrl + L 选中地址栏"},
                        {"计算端","输入 cmd 或 powershell"},
                        {"计算端","按 Enter 打开命令行窗口"},
                        {"计算端","运行 "+TailscaleUp},
                        {"计算端","复制 To authenticate, visit 下方的完整网址"},
                        {"计算端","把网址私发给自己（保持窗口打开）"},
                        {"自己的电脑","在浏览器打开自己刚生成的登录链接"},
                        {"自己的电脑","使用获准的 Tailscale 账号登录"},
                        {"自己的电脑","核对计算端名称和目标网络"},
                        {"自己的电脑","点击 Connect（连接）授权这台计算端"},
                        {"计算端","确认命令行显示 Success（成功）"},
                        {"计算端","回到「校外组网」第 5 步"}
                    }),
                    new GuidePage("添加线路","\uE71B","为已有配对添加校外线路","每对设备只需设置一次。请等文件传输结束后再修改线路。",new[,]{
                        {"计算端","打开「设备管理」"},
                        {"计算端","选中要接入的控制端"},
                        {"计算端","在「飞连 / 组网」点击「选择本机接收网卡」"},
                        {"计算端","单击「Tailscale 组网」网卡（100.x），立即应用"},
                        {"计算端","点击「复制线路」或「复制线路给控制端」"},
                        {"计算端","将线路私发给对应控制端"},
                        {"控制端","复制收到的整条线路（以 CTUI-NET. 开头）"},
                        {"控制端","打开「设备管理」"},
                        {"控制端","选中对应的计算端"},
                        {"控制端","在「飞连 / 组网」点击「粘贴线路并连接」"},
                        {"控制端","在「网络连接」确认当前线路"},
                        {"控制端","打开远程工作区"}
                    }),
                    new GuidePage("自动选路","\uE8AB","什么时候会切换线路","在「设备管理」的「网络连接」查看实际使用的线路。",new[,]{
                        {"仅配对校园网","只走校园直连，不需要组网软件。"},
                        {"两条线路可用","启动或重连时优先校园直连。"},
                        {"校园网不可达","自动尝试已保存的组网线路。"},
                        {"连接稳定","保持当前线路，避免中断文件传输。"},
                        {"仅保留校园网","两端分别点「仅用校园网」，清除备用线路。"},
                        {"校园 VPN","访问范围取决于学校授权和路由。"},
                        {"Tailscale","数据优先加密直连，必要时经加密中继。"},
                        {"协调服务","负责分发设备信息与访问规则。"}
                    },"情况","连接方式"),
                    new GuidePage("连接排查","\uE9D9","连接排查","已有配对通常无需删除。先核对操作端和目标设备。",new[,]{
                        {"已有配对","计算端在「接入管理中控」的「已有配对」中选择中控。"},
                        {"团队页缺设备","在计算端检查管理中控授权是否已同步。"},
                        {"校园地址变更","控制端点「更换本机接收地址」。"},
                        {"选择新地址后","计算端点「粘贴控制端新地址」。"},
                        {"组网不通","控制端核对线路是否来自对应的计算端。"},
                        {"端口超时","在接收端核对该端口的防火墙授权。"},
                        {"没有登录链接","已登录时通常不显示链接，无需退出重登。"},
                        {"系统代理","Hub 使用 TCP 直连，一般不受系统代理影响。"},
                        {"开启 TUN","在控制端核对 Windows 首选网卡。"},
                        {"提交时断线","重提之前先查作业队列。"}
                    },"情况","检查项"),
                    new GuidePage("重启与安全","\uEA18","重启与安全","无人值守只维持组网。远程访问还需要计算端 Hub 在线。",new[,]{
                        {"重启后","Tailscale 无人值守模式可在 Windows 登录前运行。"},
                        {"始终免密","Hub 调度需要 Windows 登录，锁屏可继续运行。"},
                        {"单台掉线","其他在线计算端仍可用。"},
                        {"全部掉线","远程提交暂停，设备联网且 Hub 恢复后各自重连。"},
                        {"账号","每人使用自己的账号。"},
                        {"邀请","不要在群聊或截图中公开邀请。"},
                        {"访问权限","只开放必要的用户、设备和端口。"},
                        {"公网","无需在路由器映射端口。"},
                        {"出口节点","无需开启 Run as exit node（作为出口节点）。"},
                        {"密钥","定期检查组网设备的密钥有效期。"},
                        {"成员离开","在组网管理后台撤销该成员的访问权限。"},
                        {"成员离开","在 Hub 中撤销该成员的授权。"}
                    },"项目","说明")
                };
            }
            void FillGuide(TeamCanvas body,GuidePage page){
                body.SuspendLayout();
                body.AutoScrollPosition=Point.Empty;
                while(body.Controls.Count>0)body.Controls[0].Dispose();
                int x=U(22),y=U(14),width=body.Width-2*x-SystemInformation.VerticalScrollBarWidth;
                int step=page.Steps?U(66):0,key=page.Steps?U(124):U(148);
                int textWidth=width-step-key-U(12);
                Action<string,string,Font,Color,int,int,int> cell=delegate(string name,string text,Font font,Color color,int left,int w,int h){
                    var label=Caption(text,color);
                    label.Name=name;label.Font=font;label.AutoEllipsis=false;
                    if(name=="guideRole"||name=="guideStep")label.Padding=new Padding(U(10),0,0,0);
                    label.SetBounds(left,y,w,h);
                    body.Controls.Add(label);
                };
                cell("guideTitle",page.Title,headingFont,Navy,x,width,U(36));y+=U(36);
                cell("guideHint",page.Hint,metaFont,Slate,x,width,U(30));y+=U(40);
                for(int i=-1;i<page.Rows.GetLength(0);i++){
                    bool header=i<0;
                    string role=header?page.Key:page.Rows[i,0];
                    string text=header?page.Value:page.Rows[i,1];
                    Font font=header?metaFont:bodyFont;
                    int h=header?U(32):Math.Max(U(35),TextRenderer.MeasureText(text,font,new Size(textWidth,0),
                        TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+U(10));
                    if(page.Steps)cell("guideStep",header?"步骤":(i+1).ToString("00"),font,Slate,x,step,h);
                    Color ink=role=="计算端"?Jade:Ocean;
                    cell("guideRole",role,font,header?Slate:page.Steps?ink:Navy,x+step,key,h);
                    cell(header?"guideHeader":"guideAction",text,font,header?Slate:Navy,x+step+key,header?width-step-key:textWidth,h);
                    if(text=="运行 "+TailscaleUp){
                        var copy=new TeamButton{Text="复制命令",AccessibleName="复制命令",Symbol="\uE8C8",Font=metaFont};
                        copy.SetBounds(x+width-U(112),y+U(1),U(110),h-U(2));
                        var command=body.Controls[body.Controls.Count-1];
                        command.Width=copy.Left-command.Left-U(4);
                        copy.Click+=delegate{
                            try{Clipboard.SetText(TailscaleUp);copy.Text="已复制";}
                            catch(System.Runtime.InteropServices.ExternalException){copy.Text="重试复制";}
                        };
                        body.Controls.Add(copy);
                    }
                    if(header){
                        foreach(Control c in body.Controls)if(c.Top==y)c.BackColor=Paper;
                    }
                    y+=h;
                    var rule=new Panel{BackColor=Stroke};
                    rule.SetBounds(x,y,width,1);body.Controls.Add(rule);y++;
                }
                body.AutoScrollMinSize=new Size(0,y+U(16));
                body.ResumeLayout(true);
            }
            void ShowTeamGuide(){
                if(teamDialog)return;
                teamDialog=true;
                try{
                    using(var d=TeamSheet("团队模式 · 连接指南",U(644))){
                        d.ClientSize=new Size(Math.Min(U(888),Screen.FromControl(this).WorkingArea.Width-U(40)),d.ClientSize.Height);
                        int rail=U(172);
                        var nav=new TeamCanvas{BackColor=Paper,AutoScroll=true,AccessibleName="指南目录"};
                        nav.SetBounds(0,0,rail,d.ClientSize.Height);
                        var body=new TeamCanvas{BackColor=Snow,AutoScroll=true,AccessibleName="指南正文"};
                        body.SetBounds(rail,0,d.ClientSize.Width-rail,d.ClientSize.Height);
                        d.Controls.AddRange(new Control[]{nav,body});
                        var heading=Caption("连接指南",Navy);heading.Font=sectionFont;
                        heading.SetBounds(U(20),U(14),rail-U(32),U(40));nav.Controls.Add(heading);
                        var buttons=new List<TeamButton>();
                        var guidePages=ConnectionGuide();
                        Action<int> show=delegate(int index){
                            FillGuide(body,guidePages[index]);
                            for(int i=0;i<buttons.Count;i++){
                                buttons[i].Selected=i==index;
                                buttons[i].Invalidate();
                            }
                        };
                        for(int i=0;i<guidePages.Length;i++){
                            int slot=i;
                            var b=new TeamButton{GuideItem=true,Text=guidePages[i].Name,Symbol=guidePages[i].Icon,Font=bodyFont,TabIndex=i};
                            b.SetBounds(U(10),U(66+46*i),rail-U(20),U(42));
                            b.Click+=delegate{show(slot);};
                            buttons.Add(b);nav.Controls.Add(b);
                        }
                        d.KeyPreview=true;
                        d.KeyDown+=delegate(object sender,KeyEventArgs e){
                            if(e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;d.DialogResult=DialogResult.Cancel;return;}
                            if(e.KeyCode!=Keys.Up&&e.KeyCode!=Keys.Down)return;
                            int next=buttons.FindIndex(b=>b.Selected)+(e.KeyCode==Keys.Up?-1:1);
                            if(next>=0&&next<buttons.Count){buttons[next].Focus();show(next);}
                            e.SuppressKeyPress=true;
                        };
                        show(0);d.Shown+=delegate{buttons[0].Focus();};
                        d.ShowDialog(this);
                    }
                }finally{teamDialog=false;}
            }
            void LayoutTeamActions(){
                int reserve=shownTab>0?236:shownTab==0&&Yes(TV,"Controller")?258:shownTab==0&&Yes(TV,"Center")?244:0;
                teamGuide.Visible=true;teamGuide.Font=bodyFont;
                teamGuide.SetBounds(teamPane.Width-U(reserve+112),U(3),U(112),U(34));
                bool show=shownTab==0&&Yes(TV,"Center")&&Yes(TV,"Admin")&&Yes(ui.teamData,"Online")&&ui.activeId=="local";
                connectNode.Visible=updateNodes.Visible=show;workerHelp.Visible=false;
                if(!show){
                    if(shownTab==0&&Yes(TV,"Controller")&&ui.activeId=="local"){
                        workerHelp.Visible=true;workerHelp.Font=bodyFont;
                        workerHelp.SetBounds(teamPane.Width-U(252),U(3),U(139),U(34));
                        connectNode.Visible=true;connectNode.Text="加入团队";connectNode.Font=bodyFont;
                        connectNode.SetBounds(teamPane.Width-U(110),U(3),U(110),U(34));
                        teamHints.SetToolTip(connectNode,"粘贴新的成员邀请，连接团队计算端");
                    }
                    return;
                }
                connectNode.Text="接入计算端";teamHints.SetToolTip(connectNode,"为新计算端生成一次性邀请");
                connectNode.Font=updateNodes.Font=bodyFont;
                connectNode.SetBounds(teamPane.Width-U(236),U(3),U(126),U(34));
                updateNodes.SetBounds(teamPane.Width-U(109),U(3),U(109),U(34));
            }
            void DialogNote(Control body,ref int y,string text){
                var hint=Caption(text,Slate);hint.Font=metaFont;
                hint.SetBounds(U(18),y,U(486),U(32));body.Controls.Add(hint);
                teamHints.SetToolTip(hint,text);y+=U(40);
            }
            void RootPicker(Control body,ref int y,List<Action> read,Map values){
                var path=new TextBox{AccessibleName="团队根目录",BorderStyle=BorderStyle.None,BackColor=Paper,ForeColor=Navy};
                var label=Caption("团队根目录",Navy);
                var pick=new TeamButton{Symbol="\uED25",AccessibleName="选择目录",Font=bodyFont};
                label.SetBounds(U(18),y,U(174),U(31));path.SetBounds(U(228),y+U(5),U(203),U(28));pick.SetBounds(U(442),y-U(2),U(36),U(32));
                body.Paint+=delegate(object sender,PaintEventArgs e){
                    var rect=path.Bounds;rect.Inflate(U(8),U(5));
                    DrawSurface(e.Graphics,Paper,rect.X,rect.Y,rect.Width,rect.Height,U(5),path.Focused?Ocean:Stroke);
                };
                path.GotFocus+=delegate{body.Invalidate();};path.LostFocus+=delegate{body.Invalidate();};
                teamHints.SetToolTip(pick,"浏览根目录");
                body.Controls.AddRange(new Control[]{label,path,pick});
                pick.Click+=delegate{
                    using(var d=new FolderBrowserDialog{Description="选择本计算端专用的空目录",SelectedPath=path.Text}){
                        if(d.ShowDialog(body)==DialogResult.OK)path.Text=d.SelectedPath;
                    }
                };
                read.Add(()=>values["Root"]=path.Text.Trim());y+=U(45);
            }
            void DialogLink(Control body,ref int y,string title,string detail,Form d){
                var button=new TeamButton{Text=title,Symbol=TeamSymbol(title),Font=bodyFont};
                button.SetBounds(U(12),y,U(157),U(37));
                var note=Caption(detail,Slate);note.Font=metaFont;note.SetBounds(U(172),y,U(322),U(37));
                body.Controls.AddRange(new Control[]{button,note});
                button.Click+=delegate{d.DialogResult=DialogResult.Cancel;BeginInvoke(new Action(()=>TeamAction(title)));};
                y+=U(41);
            }
            Form TeamSheet(string caption,int height){
                var dialog=new StudioDialog{Text=caption,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
                    AutoScaleMode=AutoScaleMode.None,BackColor=Snow,Font=bodyFont,MinimizeBox=false,MaximizeBox=false,
                    ShowInTaskbar=false,ClientSize=new Size(U(508),Math.Min(height,Screen.FromControl(this).WorkingArea.Height-U(70)))};
                return dialog;
            }
            void ConnectWorker(){
                if(teamDialog)return;
                teamDialog=true;
                try{
                    var peers=TV.Rows("Pairs").ToArray();
                    bool ready=Yes(TV,"ServiceReady"),choose=!Yes(TV,"Managed");
                    using(var d=TeamSheet("接入管理中控",U((peers.Length==0?281:326)+(choose?47:0))))
                    using(var timer=new Timer{Interval=150}){
                        var body=new TeamCanvas{Dock=DockStyle.Fill,BackColor=Snow,AutoScroll=true};
                        d.Controls.Add(body);
                        var inputs=new List<Control>();
                        int y=U(21);
                        Func<string,string,TextBox> line=delegate(string label,string value){
                            var text=Caption(label,Navy);text.SetBounds(U(21),y,U(106),U(36));
                            var input=new TextBox{Text=value,AccessibleName=label,BorderStyle=BorderStyle.None,BackColor=Paper,ForeColor=Navy,Font=bodyFont};
                            input.SetBounds(U(143),y+U(7),U(330),U(24));
                            input.GotFocus+=delegate{body.Invalidate();};input.LostFocus+=delegate{body.Invalidate();};
                            body.Paint+=delegate(object sender,PaintEventArgs e){
                                var r=input.Bounds;r.Inflate(U(9),U(6));
                                DrawSurface(e.Graphics,Paper,r.X,r.Y,r.Width,r.Height,U(4),input.Focused?Ocean:Stroke);
                            };
                            body.Controls.AddRange(new Control[]{text,input});inputs.Add(input);y+=U(49);
                            return input;
                        };
                        var name=line("计算端名称",Environment.MachineName);
                        var root=line("团队根目录","");root.Width-=U(43);
                        var folder=new TeamButton{Symbol="\uED25",AccessibleName="选择空目录",Font=bodyFont};
                        folder.SetBounds(U(442),root.Top-U(8),U(40),U(36));body.Controls.Add(folder);inputs.Add(folder);
                        teamHints.SetToolTip(folder,folder.AccessibleName);
                        folder.Click+=delegate{
                            using(var picker=new FolderBrowserDialog{Description="选择本机专用空目录",SelectedPath=root.Text}){
                                if(picker.ShowDialog(d)==DialogResult.OK)root.Text=picker.SelectedPath;
                            }
                        };
                        var code=line("计算端邀请","");code.MaxLength=256;code.UseSystemPasswordChar=true;
                        var pair=new StudioChoice{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,AccessibleName="已有配对"};
                        pair.Items.Add("使用邀请");foreach(var p in peers)pair.Items.Add(p.Text("Name")+" · "+p.Text("Id").Substring(0,6));
                        pair.SelectedIndex=0;pair.Visible=peers.Length>0;body.Controls.Add(pair);inputs.Add(pair);
                        if(peers.Length>0){
                            var label=Caption("已有配对",Navy);label.SetBounds(U(21),y,U(106),U(32));
                            pair.SetBounds(U(134),y,U(347),U(32));body.Controls.Add(label);y+=U(45);
                            pair.SelectedIndexChanged+=delegate{code.Enabled=pair.SelectedIndex==0;};
                        }
                        var login=new TeamToggle{Checked=choose||Yes(TV,"Passwordless"),Font=bodyFont,AccessibleName="始终免密"};
                        if(choose){
                            var label=Caption("始终免密",Navy);label.SetBounds(U(21),y,U(106),U(32));
                            login.SetBounds(U(134),y,U(112),U(32));inputs.Add(login);
                            body.Controls.AddRange(new Control[]{label,login});y+=U(47);
                            teamHints.SetToolTip(login,"使用已登录的 Windows 账户。关闭后改用服务，需账户密码及服务登录权限。");
                        }else login.Dispose();
                        var note=Caption(ready?"":"首次接入需 Windows 管理员授权。",Slate);
                        if(choose){
                            Action explain=delegate{
                                note.ForeColor=Slate;
                                note.Text=login.Checked?"首次需管理员授权。锁屏可运行，注销后停止。":"无人登录也能运行。需账户密码和服务登录权限。";
                                teamHints.SetToolTip(note,note.Text);
                            };
                            login.Click+=delegate{explain();};explain();
                        }
                        note.Font=metaFont;note.SetBounds(U(21),y-U(3),U(460),U(37));body.Controls.Add(note);
                        string request="";
                        int baseHeight=d.ClientSize.Height;
                        var detail=new TextBox{AccessibleName="安装诊断",ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                            Font=metaFont,Visible=false,BackColor=Paper,ForeColor=Navy,BorderStyle=BorderStyle.FixedSingle};
                        var copy=new TeamButton{Text="复制诊断",AccessibleName="复制诊断",Symbol="\uE8C8",Font=bodyFont,Visible=false};
                        teamHints.SetToolTip(copy,"复制本次安装诊断");
                        copy.Click+=delegate{
                            try{Clipboard.SetText(detail.Text);copy.Text="已复制";}
                            catch{detail.Focus();detail.SelectAll();copy.Text="请按 Ctrl+C";}
                        };
                        var cancel=Tool("取消",delegate{d.DialogResult=DialogResult.Cancel;});
                        var connect=Tool("接入",delegate{},true);
                        body.Controls.AddRange(new Control[]{detail,copy,cancel,connect});d.AcceptButton=connect;d.CancelButton=cancel;
                        Action<string> diagnostic=delegate(string log){
                            body.SuspendLayout();
                            body.AutoScrollPosition=Point.Empty;
                            bool show=log.Length!=0;
                            var area=Screen.FromControl(d).WorkingArea;
                            int extra=show?U(157):0;
                            int height=Math.Min(baseHeight+extra,area.Height-U(70));
                            d.ClientSize=new Size(d.ClientSize.Width,height);
                            if(d.Visible&&d.Bottom>area.Bottom)d.Top=Math.Max(area.Top,area.Bottom-d.Height-U(8));
                            int row=y+U(50)+extra;
                            detail.SetBounds(U(21),y+U(38),U(461),U(147));
                            if(show) CenterActions(d.ClientSize.Width,row,U(37),U(12),copy,U(155),cancel,U(112),connect,U(112));
                            else CenterActions(d.ClientSize.Width,row,U(37),U(12),cancel,U(112),connect,U(112));
                            detail.Text=log;copy.Text="复制诊断";copy.Visible=detail.Visible=show;
                            body.ResumeLayout(true);
                        };
                        diagnostic("");
                        Action<string> error=delegate(string text){
                            int split=text.IndexOf((char)30);
                            diagnostic(split<0?"":text.Substring(split+1));
                            note.ForeColor=Danger;note.Text=split<0?text:text.Substring(0,split);teamHints.SetToolTip(note,note.Text);
                            if(detail.Visible)body.ScrollControlIntoView(copy);
                        };
                        connect.Click+=delegate{
                            if(request!="")return;
                            if(!ValidLabel(name.Text.Trim())){error("请输入 1 至 32 个字符的名称");name.Focus();return;}
                            if(root.Text.Trim()==""){error("请选择本机空目录");root.Focus();return;}
                            if(pair.SelectedIndex==0&&!code.Text.Trim().StartsWith("NODE5.",StringComparison.Ordinal)){
                                error("请粘贴管理中控生成的计算端邀请");code.Focus();return;
                            }
                            var id=Guid.NewGuid().ToString("N");
                            var values=new Map{{"Request",id},{"Passwordless",choose?login.Checked:Yes(TV,"Passwordless")},{"Name",name.Text.Trim()},{"Root",root.Text.Trim()},
                                {"Code",pair.SelectedIndex==0?code.Text.Trim():""},{"Pair",pair.SelectedIndex>0?peers[pair.SelectedIndex-1].Text("Id"):""}};
                            if(!SendTeam("接入",values)){error("正在处理上一项操作，请稍后重试");return;}
                            request=id;foreach(var input in inputs)input.Enabled=false;
                            cancel.Enabled=connect.Enabled=false;connect.Text="接入中";
                            diagnostic("");teamHints.SetToolTip(note,"");
                            note.ForeColor=Ocean;note.Text="正在检查本机…";timer.Start();
                        };
                        d.FormClosing+=delegate(object sender,FormClosingEventArgs e){if(request!=""&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
                        timer.Tick+=delegate{
                            var result=ui.workerStatus.Split(new[]{'|'},3);
                            if(result.Length!=3||result[0]!=request)return;
                            if(result[1]=="busy"){note.Text=result[2];return;}
                            timer.Stop();request="";
                            if(result[1]=="ok"||result[1]=="pending"){d.DialogResult=DialogResult.OK;return;}
                            foreach(var input in inputs)input.Enabled=true;
                            code.Enabled=pair.SelectedIndex==0;cancel.Enabled=connect.Enabled=true;connect.Text="重试";
                            error(result[2]);
                        };
                        d.Shown+=delegate{code.Focus();};
                        d.ShowDialog(this);
                    }
                }finally{teamDialog=false;RefreshPage();}
            }
            void TeamPreferences(){
                if(teamDialog)return;
                teamDialog=true;
                try{
                    var v=TV;string revision=teamVersion;
                    using(var d=TeamSheet("团队设置",U(446))){
                        var body=new TeamCanvas{Dock=DockStyle.Fill,BackColor=Snow,AutoScroll=true};
                        d.Controls.Add(body);
                        var title=Caption("管理中控",Navy);title.Font=headingFont;title.SetBounds(U(24),U(11),U(175),U(38));
                        body.Controls.Add(title);
                        var host=Caption(v.Text("Name"),Slate);host.Font=metaFont;host.TextAlign=ContentAlignment.MiddleRight;
                        host.SetBounds(U(203),U(15),U(276),U(33));body.Controls.Add(host);
                        var hours=new TextBox{BorderStyle=BorderStyle.None,TextAlign=HorizontalAlignment.Center,ForeColor=Ocean,BackColor=Paper,MaxLength=3};
                        int current;
                        bool limited=Int32.TryParse(v.Text("Hours"),out current)&&current>0;
                        var limit=new TeamToggle{Checked=limited,AccessibleName="限制离线授权时长"};
                        hours.Text=limited?current.ToString():"24";hours.Visible=limited;
                        limit.Click+=delegate{hours.Visible=limit.Checked;body.Invalidate();if(limit.Checked){hours.Focus();hours.SelectAll();}};
                        var share=new TeamToggle{Checked=v.Text("ShareActivity")!="False",AccessibleName="共享作业趋势"};
                        var start=new TeamToggle{Checked=Yes(v,"AutoStart"),AccessibleName="开机自启动"};
                        var backup=new TeamButton{Text="导出备份",Selected=true,Font=bodyFont};
                        var close=new TeamButton{Text="解散团队",Font=bodyFont};
                        int y=55;
                        Action<string,string,string,Control> item=delegate(string glyph,string label,string detail,Control action){
                            int top=y;
                            var text=Caption(label,Navy);text.Font=bodyFont;text.SetBounds(U(61),U(top+8),U(310),U(24));
                            var note=Caption(detail,Slate);note.Font=metaFont;note.SetBounds(U(61),U(top+32),U(309),U(23));
                            action.SetBounds(U(385),U(top+14),U(106),U(32));
                            if(action==limit){
                                hours.AccessibleName="离线授权小时数";hours.SetBounds(U(305),U(top+20),U(53),U(26));
                                text.Width=note.Width=U(230);body.Controls.Add(hours);
                            }
                            body.Controls.AddRange(new[]{text,note,action});
                            body.Paint+=delegate(object s,PaintEventArgs e){
                                int scroll=body.AutoScrollPosition.Y;
                                DrawTeamIcon(e.Graphics,glyph,U(25),U(top+20)+scroll,U(19),action==close?Danger:Ocean);
                                using(var p=new Pen(Stroke))e.Graphics.DrawLine(p,U(24),U(top)+scroll,U(482),U(top)+scroll);
                                if(action==limit){
                                    if(limit.Checked)DrawSurface(e.Graphics,Paper,U(298),U(top+13)+scroll,U(67),U(35),U(5),Stroke);
                                    else WriteLine(e.Graphics,"不限",metaFont,Slate,new Rectangle(U(312),U(top+13)+scroll,U(55),U(35)));
                                }
                            };
                            y+=64;
                        };
                        item("\uE823","限制离线授权时长（小时）","关闭后，撤权需等计算端重新联网。",limit);
                        item("\uE9D2","向成员展示作业趋势","在团队概览显示近七天的完成与失败数量。",share);
                        item("\uE7E8","开机自启动","登录本机后自动打开 Hub，同步团队数据。",start);
                        item("\uE74E","备份管理数据","保存成员、策略和管理记录，不含模型文件。",backup);
                        item("\uE74D","停止团队协作","撤销成员授权，保留已有文件和作业记录。",close);
                        backup.Click+=delegate{TeamAction("备份");};
                        close.Click+=delegate{d.DialogResult=DialogResult.Cancel;BeginInvoke(new Action(()=>EditTeam("解散")));};
                        var save=Tool("保存设置",delegate{
                            if(!limit.Checked)current=0;
                            else if(!Int32.TryParse(hours.Text,out current)||current<1||current>168){
                                hours.Focus();hours.SelectAll();title.Text="请输入 1–168 小时";title.ForeColor=Danger;return;
                            }
                            d.DialogResult=DialogResult.OK;
                        },true);
                        CenterActions(d.ClientSize.Width,U(y+12),U(38),0,save,U(458));body.Controls.Add(save);d.AcceptButton=save;
                        if(d.ShowDialog(this)==DialogResult.OK)
                            SendTeam("设置",new Map{{"Version",revision},{"Hours",current},{"ShareActivity",share.Checked},{"AutoStart",start.Checked},{"ChangeStartup",start.Checked!=Yes(v,"AutoStart")}});
                    }
                }finally{teamDialog=false;}
            }
            void OfferDialog(bool member,Map person){
                if(teamDialog||!Yes(TV,"Center"))return;
                string request="",prior=ui.teamOffer.Split('|')[0];
                if(prior!=""&&Prompt(this,"上一份邀请仍在等待使用。撤销它并生成新邀请？","生成邀请",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
                teamDialog=true;
                try{
                    string op=member?"邀请成员":"接入计算端";
                    using(var d=TeamSheet(op,U(266))){
                        var title=Caption(member?"邀请 "+person.Text("Name"):"添加一台计算端",Navy);
                        title.Font=headingFont;title.SetBounds(U(22),U(12),U(460),U(38));
                        var hint=Caption(member?"把邀请私发给本人。在成员电脑点「团队模式 → 加入团队」。":"计算端先选本机工作站 → 团队模式 → 接入管理中控。",Slate);
                        hint.Font=metaFont;hint.SetBounds(U(22),U(53),U(468),U(30));
                        var label=Caption("中控接收网卡",Navy);label.SetBounds(U(22),U(96),U(115),U(32));
                        var ips=new StudioChoice{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,BackColor=Paper,AccessibleName="中控网卡"};
                        var adapters=TV.Rows("Adapters").ToArray();
                        ips.Items.AddRange(adapters.Select(a=>a.Text("Label")==""?a.Text("Address"):a.Text("Label")).ToArray());
                        ips.DropDownWidth=U(465);
                        if(ips.Items.Count>0)ips.SelectedIndex=0;
                        ips.SetBounds(U(142),U(99),U(342),U(32));
                        var note=Caption(ips.Items.Count==0?"未找到可用网卡，请检查网络。":"校内选以太网或 Wi-Fi，对方须能访问。邀请限用一次，3 分钟有效。",Slate);
                        note.Font=metaFont;note.SetBounds(U(22),U(144),U(466),U(32));
                        var make=Tool("生成邀请",delegate{},true);
                        CenterActions(d.ClientSize.Width,U(196),U(40),0,make,U(462));make.Enabled=ips.Items.Count>0;
                        d.Controls.AddRange(new Control[]{title,hint,label,ips,note,make});
                        bool sent=false,copied=false;
                        using(var timer=new Timer{Interval=250}){
                            var until=DateTime.UtcNow;
                            timer.Tick+=delegate{
                                if(!sent)return;
                                string result=ui.OfferResult(request);
                                if(result.Length>0){
                                    note.Text=result;make.Text="重新生成";make.Enabled=ips.Enabled=true;sent=false;
                                }
                                else if(ui.teamOffer.StartsWith(request+"|",StringComparison.Ordinal)){make.Text="复制邀请";make.Enabled=true;note.Text="邀请已生成。仅发送给指定的可信设备。";}
                                else if(DateTime.UtcNow>until){note.Text="邀请已失效，请重新生成。";prior=request;make.Text="重新生成";make.Enabled=true;sent=false;ips.Enabled=true;}
                            };
                            make.Click+=delegate{
                                if(!sent){
                                    if(ips.SelectedIndex<0)return;
                                    request=Guid.NewGuid().ToString("N");
                                    ui.WatchOffer(request);
                                    copiedOffer="";
                                    sent=SendTeam(op,new Map{{"Request",request},{"Replace",prior},{"Address",adapters[ips.SelectedIndex].Text("Address")},{"Id",person.Text("Id")}});
                                    if(!sent)note.Text="请等待上一项操作完成";
                                    if(sent){make.Enabled=ips.Enabled=false;until=DateTime.UtcNow.AddSeconds(10);make.Text="正在准备邀请…";timer.Start();}
                                    return;
                                }
                                var current=ui.teamOffer;
                                if(!current.StartsWith(request+"|",StringComparison.Ordinal))return;
                                try{
                                    var data=new DataObject();data.SetText(current.Substring(request.Length+1),TextDataFormat.UnicodeText);
                                    data.SetData("ExcludeClipboardContentFromMonitorProcessing",false,new System.IO.MemoryStream(new byte[4]));
                                    Clipboard.SetDataObject(data,true,3,60);copied=true;copiedOffer=request;d.DialogResult=DialogResult.OK;
                                }catch{note.Text="剪贴板暂时不可用，请重试。";}
                            };
                            d.ShowDialog(this);
                            if(!copied && request!="")ui.WatchOffer("");
                            if(sent&&!copied)SendTeam("取消邀请",new Map{{"Request",request}});
                        }
                    }
                }finally{teamDialog=false;}
            }
        }
    }
}
