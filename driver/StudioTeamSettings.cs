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
                        var label=Caption("中控网卡",Navy);label.SetBounds(U(22),U(96),U(115),U(32));
                        var ips=new StudioChoice{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,BackColor=Paper,AccessibleName="中控网卡"};
                        ips.Items.AddRange(TV.Rows("Adapters").Select(a=>a.Text("Address")).ToArray());
                        if(ips.Items.Count>0)ips.SelectedIndex=0;
                        ips.SetBounds(U(142),U(99),U(342),U(32));
                        var note=Caption(ips.Items.Count==0?"未找到可用网卡，请检查网络。":member?"请选择对方可访问的地址。邀请仅限一次使用，3 分钟内有效。":"邀请限用一次，3 分钟内有效。",Slate);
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
                                    request=Guid.NewGuid().ToString("N");
                                    ui.WatchOffer(request);
                                    copiedOffer="";
                                    sent=SendTeam(op,new Map{{"Request",request},{"Replace",prior},{"Address",ips.Text},{"Id",person.Text("Id")}});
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
