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
            void LayoutTeamActions(){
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
                var dialog=new Form{Text=caption,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
                    AutoScaleMode=AutoScaleMode.None,BackColor=Snow,Font=bodyFont,MinimizeBox=false,MaximizeBox=false,
                    ShowInTaskbar=false,ClientSize=new Size(U(508),Math.Min(height,Screen.FromControl(this).WorkingArea.Height-U(70)))};
                Appearance.Attach(dialog);
                return dialog;
            }
            void WorkerGuide(){
                if(teamDialog)return;
                teamDialog=true;
                try{
                    using(var d=TeamSheet("接入管理中控",U(414))){
                        var body=new TeamCanvas{Dock=DockStyle.Fill,BackColor=Snow,AutoScroll=true};d.Controls.Add(body);
                        bool installed=Yes(TV,"Managed");
                        string script=System.IO.Path.Combine(ui.installation,"driver","TeamMachine.ps1");
                        var heading=Caption(installed?"调度服务尚未就绪":"先在这台计算端部署调度服务",Navy);
                        heading.Font=headingFont;heading.SetBounds(U(22),U(11),U(460),U(42));
                        var caption=Caption(installed?"检查 ComsolHubTeam 服务后，用计算账户重开 Hub。":"安装脚本位于这台电脑的 Hub 安装目录内。",Slate);
                        caption.Font=metaFont;caption.SetBounds(U(22),U(53),U(464),U(28));
                        var path=Caption(script,Navy);path.Font=metaFont;path.BackColor=Paper;
                        path.AccessibleName="部署脚本完整路径";path.UseMnemonic=false;path.AutoEllipsis=true;
                        path.SetBounds(U(29),U(91),U(406),U(45));path.TextAlign=ContentAlignment.MiddleLeft;teamHints.SetToolTip(path,script);
                        var copy=new TeamButton{Symbol="\uE8C8",AccessibleName="复制脚本路径",Font=bodyFont,BackColor=Paper};
                        copy.SetBounds(U(444),U(96),U(38),U(35));teamHints.SetToolTip(copy,copy.AccessibleName);
                        body.Controls.AddRange(new Control[]{heading,caption,path,copy});
                        body.Paint+=delegate(object x,PaintEventArgs e){
                            int offset=body.AutoScrollPosition.Y;
                            DrawSurface(e.Graphics,Paper,U(20),U(85)+offset,U(421),U(55),U(4),Stroke);
                            for(int i=0;i<3;i++)DrawTeamIcon(e.Graphics,new[]{"\uE72E","\uE7F8","\uE71B"}[i],U(23),U(162+i*61)+offset,U(18),Ocean);
                        };
                        string[] steps={"准备专用计算账户","由 Windows 管理员部署","回到本机工作站，接入管理中控"};
                        string[] details={"登录该账户，配置 Hub 和 COMSOL，排空队列并退出 Hub。","审核旧版限制，用 Windows PowerShell 5.1 预检并安装。","用计算账户重开 Hub，点同一入口，选空目录并粘贴计算端邀请。"};
                        for(int i=0;i<steps.Length;i++){
                            var label=Caption(steps[i],Navy);label.Font=bodyFont;label.SetBounds(U(54),U(156+i*61),U(425),U(26));
                            var note=Caption(details[i],Slate);note.Font=metaFont;note.AutoSize=false;note.TextAlign=ContentAlignment.TopLeft;
                            note.SetBounds(U(54),U(184+i*61),U(426),U(39));teamHints.SetToolTip(note,details[i]);
                            body.Controls.AddRange(new Control[]{label,note});
                        }
                        copy.Click+=delegate{try{Clipboard.SetText(script);caption.Text="已复制部署脚本路径";}catch{caption.Text="剪贴板暂不可用，请打开脚本目录。";}};
                        var open=Tool("查看部署指南",delegate{
                            try{System.Diagnostics.Process.Start("notepad.exe","\""+System.IO.Path.Combine(ui.installation,"docs","团队模式.md")+"\"");}
                            catch{MessageBox.Show(d,"请打开安装目录内的 docs\\团队模式.md");}
                        },true);
                        var folder=Tool("打开脚本目录",delegate{
                            try{System.Diagnostics.Process.Start("explorer.exe","/select,\""+script+"\"");}
                            catch{caption.Text="请复制路径后在资源管理器中打开所在目录。";}
                        });
                        folder.SetBounds(U(22),U(354),U(224),U(38));open.SetBounds(U(258),U(354),U(224),U(38));
                        body.Controls.AddRange(new Control[]{folder,open});
                        d.Shown+=delegate{open.Focus();};d.ShowDialog(this);
                    }
                }finally{teamDialog=false;}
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
                        save.SetBounds(U(24),U(y+12),U(458),U(38));body.Controls.Add(save);d.AcceptButton=save;
                        if(d.ShowDialog(this)==DialogResult.OK)
                            SendTeam("设置",new Map{{"Version",revision},{"Hours",current},{"ShareActivity",share.Checked},{"AutoStart",start.Checked},{"ChangeStartup",start.Checked!=Yes(v,"AutoStart")}});
                    }
                }finally{teamDialog=false;}
            }
            void OfferDialog(bool member,Map person){
                if(teamDialog||!Yes(TV,"Center"))return;
                string request=Guid.NewGuid().ToString("N"),prior=ui.teamOffer.Split('|')[0];
                if(prior!=""&&MessageBox.Show(this,"上一份邀请仍在等待使用。撤销它并生成新邀请？","生成邀请",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
                teamDialog=true;
                try{
                    string op=member?"邀请成员":"接入计算端";
                    using(var d=TeamSheet(op,U(266))){
                        var title=Caption(member?"邀请 "+person.Text("Name"):"添加一台计算端",Navy);
                        title.Font=headingFont;title.SetBounds(U(22),U(12),U(460),U(38));
                        var hint=Caption(member?"把邀请私发给本人。在成员电脑点「团队模式 → 加入团队」。":"计算端先选本机工作站 → 团队模式 → 接入管理中控。",Slate);
                        hint.Font=metaFont;hint.SetBounds(U(22),U(53),U(468),U(30));
                        var label=Caption("中控网卡",Navy);label.SetBounds(U(22),U(96),U(115),U(32));
                        var ips=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,BackColor=Paper,AccessibleName="中控网卡"};
                        ips.Items.AddRange(TV.Rows("Adapters").Select(a=>a.Text("Address")).ToArray());
                        if(ips.Items.Count>0)ips.SelectedIndex=0;
                        ips.SetBounds(U(142),U(99),U(342),U(32));
                        var note=Caption(ips.Items.Count==0?"未找到可用网卡，请检查网络。":member?"请选择对方可访问的地址。邀请仅限一次使用，3 分钟内有效。":"请等计算端完成部署再生成邀请。邀请限用一次，3 分钟内有效。",Slate);
                        note.Font=metaFont;note.SetBounds(U(22),U(144),U(466),U(32));
                        var make=Tool("生成邀请",delegate{},true);
                        make.SetBounds(U(22),U(196),U(462),U(40));make.Enabled=ips.Items.Count>0;
                        d.Controls.AddRange(new Control[]{title,hint,label,ips,note,make});
                        bool sent=false,copied=false;
                        using(var timer=new Timer{Interval=250}){
                            var until=DateTime.UtcNow;
                            timer.Tick+=delegate{
                                if(!sent)return;
                                if(ui.teamOffer.StartsWith(request+"|",StringComparison.Ordinal)){make.Text="复制邀请";make.Enabled=true;note.Text="邀请已生成。仅发送给指定的可信设备。";}
                                else if(DateTime.UtcNow>until){note.Text=String.IsNullOrEmpty(ui.notice)?"邀请已失效，请重新生成。":ui.notice;make.Text="重新生成";make.Enabled=true;sent=false;ips.Enabled=true;}
                            };
                            make.Click+=delegate{
                                if(!sent){
                                    sent=SendTeam(op,new Map{{"Request",request},{"Replace",prior},{"Address",ips.Text},{"Id",person.Text("Id")}});
                                    if(sent){make.Enabled=ips.Enabled=false;until=DateTime.UtcNow.AddSeconds(10);make.Text="正在准备邀请…";timer.Start();}
                                    return;
                                }
                                var current=ui.teamOffer;
                                if(!current.StartsWith(request+"|",StringComparison.Ordinal))return;
                                try{
                                    var data=new DataObject();data.SetText(current.Substring(request.Length+1),TextDataFormat.UnicodeText);
                                    data.SetData("ExcludeClipboardContentFromMonitorProcessing",false,new System.IO.MemoryStream(new byte[4]));
                                    Clipboard.SetDataObject(data,true,3,60);copied=true;d.DialogResult=DialogResult.OK;
                                }catch{note.Text="剪贴板暂时不可用，请重试。";}
                            };
                            d.ShowDialog(this);
                            if(sent&&!copied)SendTeam("取消邀请",new Map{{"Request",request}});
                        }
                    }
                }finally{teamDialog=false;}
            }
        }
    }
}
