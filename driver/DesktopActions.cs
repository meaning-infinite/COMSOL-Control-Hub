namespace ComsolCli
{
    using System.Drawing;
    using System.Windows.Forms;

    public sealed partial class Terminal
    {
        // Snapshots are generated on the PowerShell thread and contain no live link handles.
        string inspectorId="", inspectorStage="", inspectorNetwork="";
        string[] connectionRows=new string[0], accessRows=new string[0], routeRows=new string[0];
        public void ShowInspector(string id) {
            lock(sync) {
                if(managedId!=id || !linkPage) return;
                CloseLink(); FocusDevice(id); deviceMenu=dirty=true;
            }
        }
        public string InspectorId {get{lock(sync) return deviceMenu?Focused.Id:"";}}
        public void SetInspector(string id,string stage,string[] connection,string[] permissions,string[] routes,string network="") {
            lock(sync) {
                if(id!=InspectorId) return;
                inspectorId=id; inspectorStage=stage??""; inspectorNetwork=network??"";
                connectionRows=connection??new string[0]; accessRows=permissions??new string[0]; routeRows=routes??new string[0];
                dirty=true;
            }
        }

        sealed partial class Window
        {
            readonly StudioPanel devicesPage=new StudioPanel { BackColor=Paper };
            readonly HostPicker directory=new HostPicker(false);
            readonly StudioPanel inspector=new StudioPanel {BackColor=Snow};
            readonly ListBox actions=new SmoothBox { IntegralHeight=false, BorderStyle=BorderStyle.None,
                DrawMode=DrawMode.OwnerDrawFixed, HorizontalScrollbar=true };
            readonly TextBox note=new TextBox { Multiline=true, ReadOnly=true, BorderStyle=BorderStyle.None,
                ScrollBars=ScrollBars.Vertical, BackColor=Paper, ForeColor=Slate };
            readonly TextBox rename=new TextBox { MaxLength=24, ImeMode=ImeMode.On,BorderStyle=BorderStyle.FixedSingle };
            readonly Label heading=Caption("",Navy), countLine=Caption("",Slate), subtitle=Caption("",Slate),
                identity=Caption("",Ocean);
            readonly StudioPanel options=new StudioPanel { AutoScroll=true,BackColor=Snow };
            Button addDevice,saveDeviceName,backDevice,pencil,trash;
            string optionsKey="";
            bool bindingDevices;
            int displayedRevision;
            string displayedId;
            readonly StudioPanel pairing=new StudioPanel {Dock=DockStyle.Fill,BackColor=Snow,AutoScroll=true,Visible=false};
            readonly ComboBox gateway=new StudioChoice {DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="局域网网关"};
            readonly Label pairStatus=Caption("",Ocean);
            readonly Label[] pairLabels={
                Caption("添加设备",Navy),Caption("0   连接准备",Ocean),
                Caption("两端安装 COMSOL 和 COMSOL Hub，接入同一局域网。",Navy),
                Caption("1   在控制端生成邀请",Ocean),Caption("选择局域网网关，将复制的邀请私下发给计算端。",Navy),
                Caption("2   在计算端接受邀请",Ocean),Caption("复制收到的邀请，在本机粘贴并授权。",Navy),
                Caption("3   两端分别核对权限",Ocean),Caption("请仅连接可信设备。新配对默认开放全部权限，包括 Agent、远程更新和人工磁盘访问。配对后可按需关闭。",Navy),
                Caption("首次配对需两端互通。已配对后，可在设备详情用飞连或私有组网连接。需允许访问计算端地址和端口。",Slate)
            };
            Button hostPair,joinPair,cancelPair;
            void SendPair(string policy) {
                Modify(delegate {
                    if(!pairing.Visible || ui.busy || ui.linkRevision!=displayedRevision ||
                        displayedId!=ui.managedId || String.IsNullOrEmpty(displayedId)) return;
                    ui.returnToDevices=true;
                    ui.Send(new UiCommand {Kind="Link",DeviceId=displayedId,Policy=policy,Mode=displayedRevision,
                        Groups=new[]{gateway.SelectedIndex}});
                });
            }
            void BuildPairing() {
                hostPair=Tool("生成并复制邀请",delegate {SendPair(ui.linkStage=="invite"?"pairCopy":"pairHost");},true);
                joinPair=Tool("粘贴并授权连接",delegate {SendPair("pairJoin");},true);
                joinPair.AutoEllipsis=hostPair.AutoEllipsis=false;
                cancelPair=Tool("返回设备管理",delegate {SendPair("pairCancel");});
                gateway.FlatStyle=FlatStyle.Flat;
                gateway.BackColor=Paper;
                gateway.SelectedIndexChanged+=delegate {hostPair.Enabled=gateway.SelectedIndex>=0;};
                pairing.Controls.AddRange(pairLabels);
                pairing.Controls.AddRange(new Control[]{gateway,hostPair,joinPair,cancelPair,pairStatus});
                inspector.Controls.Add(pairing);
                pairing.Resize+=delegate {LayoutPairing();};
            }
            void LayoutPairing() {
                int w=pairing.ClientSize.Width-U(48);
                if(w<U(240))return;
                int x=U(24),y=pairing.AutoScrollPosition.Y+U(16);
                hostPair.Font=joinPair.Font=bodyFont;
                int action=Math.Max(U(162),TextRenderer.MeasureText("粘贴并授权连接",bodyFont).Width+U(32));
                int buttonHeight=Math.Max(U(40),bodyFont.Height+U(16));
                bool stack=w<action+U(205);
                int right=x+w-action;
                cancelPair.SetBounds(x+w-U(112),y,U(112),U(34));
                pairing.SuspendLayout();
                try {
                    for(int i=0;i<pairLabels.Length;i++) {
                        var label=pairLabels[i];
                        label.Font=i==0?headingFont:i==1 || i==3 || i==5 || i==7?sectionFont:i==9?metaFont:bodyFont;
                        label.AutoEllipsis=false;
                        int width=i==0?w-U(120):w;
                        int lines=TextRenderer.MeasureText(label.Text,label.Font,new Size(width-U(8),0),
                            TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height;
                        int height=Math.Max(i==0?U(36):U(28),lines+U(8));
                        label.SetBounds(x,y,width,height);
                        y+=height;
                        if(i==4 || i==6) {
                            y+=U(7);
                            if(i==4) {
                                if(gateway.ItemHeight!=U(30))gateway.ItemHeight=U(30);
                                gateway.SetBounds(x,y+(buttonHeight-gateway.Height)/2,stack?w:w-action-U(14),buttonHeight);
                                if(stack)y+=buttonHeight+U(6);
                                hostPair.SetBounds(right,y,action,buttonHeight);
                            } else {
                                pairStatus.Font=metaFont;
                                pairStatus.AutoEllipsis=false;
                                int room=stack?w:w-action-U(14);
                                int message=Math.Max(buttonHeight,TextRenderer.MeasureText(pairStatus.Text,metaFont,
                                    new Size(room-U(8),0),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+U(6));
                                pairStatus.SetBounds(x,y,room,message);
                                if(stack)y+=message+U(6);
                                joinPair.SetBounds(right,y,action,buttonHeight);
                                if(!stack)y+=message-buttonHeight;
                            }
                            y+=buttonHeight;
                        }
                        if(i%2==0)y+=U(18);
                    }
                } finally { pairing.ResumeLayout(true); }
            }
            void BindPairing() {
                displayedRevision=ui.linkRevision;
                bool choose=ui.linkStage=="address", invite=ui.linkStage=="invite";
                if(choose && gateway.Tag!=ui.linkActions) {
                    string previous=gateway.Text;
                    gateway.Items.Clear();
                    gateway.Items.AddRange(ui.linkActions);
                    gateway.Tag=ui.linkActions;
                    if(gateway.Items.Count>0)gateway.SelectedIndex=Math.Max(0,gateway.Items.IndexOf(previous));
                }
                gateway.Enabled=choose;
                hostPair.Text=invite?"再次复制邀请":"生成并复制邀请";
                hostPair.Enabled=!ui.busy && (invite || choose && gateway.SelectedIndex>=0);
                joinPair.Enabled=!ui.busy && (choose || ui.linkStage=="start");
                foreach(var button in new[]{hostPair,joinPair}) {
                    button.BackColor=button.Enabled?Ocean:Ice;
                    button.FlatAppearance.BorderColor=button.Enabled?Ocean:Stroke;
                }
                cancelPair.Enabled=!ui.busy && !String.IsNullOrEmpty(displayedId);
                cancelPair.Text=invite || ui.linkStage=="busy"?"取消邀请":"关闭";
                pairStatus.Text=ui.linkNote;
                LayoutPairing();
            }
            void BuildDevices() {
                BuildPairing();
                directory.Choose=delegate(string id) {
                    Modify(delegate {
                        if(!pairing.Visible) ui.FocusDevice(id);
                        else if(id!=ui.managedId) ui.OpenDevices(id);
                    });
                };
                directory.Reorder=delegate(string id,string target) {
                    Modify(delegate {ui.Send(new UiCommand {Kind="Reorder",DeviceId=id,Name=target});});
                };
                actions.DrawItem+=delegate(object sender,DrawItemEventArgs e) {
                    if(e.Index<0 || e.Index>=actions.Items.Count) return;
                    bool current=e.Index==actions.SelectedIndex;
                    using(var b=new SolidBrush(current?Ice:Snow)) e.Graphics.FillRectangle(b,e.Bounds);
                    if(current) using(var b=new SolidBrush(Ocean)) e.Graphics.FillRectangle(b,e.Bounds.Left,e.Bounds.Top,3,e.Bounds.Height);
                    WriteLine(e.Graphics,actions.Items[e.Index].ToString(),Font,current?Ocean:Navy,
                        new Rectangle(e.Bounds.Left+14,e.Bounds.Y,Math.Max(e.Bounds.Width,actions.HorizontalExtent)-20,e.Bounds.Height));
                };
                actions.SelectedIndexChanged+=delegate {
                    if(bindingDevices || actions.SelectedIndex<0) return;
                    lock(ui.sync) if(ui.linkRevision==displayedRevision && actions.SelectedIndex<ui.linkActions.Length)
                        ui.linkChoice=actions.SelectedIndex;
                };
                // Inline network options apply on click. Keep the same gesture in the
                // full-page adapter picker, without single-clicking file approvals.
                actions.MouseClick+=delegate(object sender,MouseEventArgs e) {
                    if(e.Button!=MouseButtons.Left || e.Clicks!=1 || actions.SelectedIndex<0 ||
                       actions.IndexFromPoint(e.Location)!=actions.SelectedIndex) return;
                    if(ui.linkStage=="routeAddress" || ui.linkStage=="address") DeviceCommand(ConsoleKey.Enter);
                };
                actions.DoubleClick+=delegate {
                    if(actions.SelectedIndex>=0 && ui.linkStage!="routeAddress" && ui.linkStage!="address")
                        DeviceCommand(ConsoleKey.Enter);
                };
                rename.TextChanged+=delegate {
                    lock(ui.sync) if(!bindingDevices && ui.renaming) ui.ReplaceName(rename.Text);
                };
                addDevice=Tool("＋  添加设备",delegate {DeviceCommand(ConsoleKey.F3);},true);
                saveDeviceName=Tool("保存名称",delegate {if(ui.renaming)DeviceCommand(ConsoleKey.Enter);},true);
                backDevice=Tool("返回",delegate {DeviceCommand(ConsoleKey.Escape);});
                pencil=Tool("",delegate {DeviceCommand(ConsoleKey.R);});
                pencil.AccessibleName="重命名设备"; pencil.FlatAppearance.BorderSize=0;
                pencil.Paint+=delegate(object sender,PaintEventArgs e) {
                    var g=e.Graphics;
                    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.ScaleTransform(scale,scale);
                    using(var p=new Pen(Ocean,1.65f)) {
                        g.DrawPolygon(p,new Point[]{new Point(7,24),new Point(8,19),new Point(21,6),new Point(25,10),new Point(12,23)});
                        g.DrawLine(p,18,9,22,13); g.DrawLine(p,16,24,25,24);
                    }
                };
                devicesPage.Controls.AddRange(new Control[]{directory,inspector,countLine,addDevice});
                trash=Tool("",delegate {
                    string id=displayedId;
                    if(Prompt(this,"删除「"+heading.Text+"」的本机配对和访问授权？模型、作业和结果将保留。","删除设备",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
                    Modify(delegate { if(ui.InspectorId==id && id!="local") ui.Send(new UiCommand{Kind="DeleteDevice",DeviceId=id}); });
                });
                trash.AccessibleName="删除设备"; trash.FlatAppearance.BorderSize=0;
                trash.Paint+=delegate(object sender,PaintEventArgs e) {
                    var g=e.Graphics; g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.ScaleTransform(scale,scale);
                    using(var pen=new Pen(Danger,1.65f)) {
                        g.DrawLines(pen,new[]{new Point(10,12),new Point(11,25),new Point(21,25),new Point(22,12)});
                        g.DrawLine(pen,8,10,24,10);g.DrawLine(pen,13,7,19,7);
                        g.DrawLine(pen,14,14,14,22);g.DrawLine(pen,18,14,18,22);
                    }
                };
                inspector.Controls.Add(trash);
                inspector.Controls.AddRange(new Control[]{heading,subtitle,identity,options,pencil,note,actions,rename,saveDeviceName,backDevice});
            }
            void DirectAction(string id,string stage,int mode,int index,string label) {
                if(label.StartsWith("人工文件整理") && label.EndsWith("关") &&
                    Prompt(this,"允许配对控制端在可访问的本地磁盘上重命名或移动文件和文件夹？仅对可信控制端开放。","允许人工整理文件",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
                if(label.StartsWith("人工文件访问") && label.EndsWith("关") &&
                    Prompt(this,"允许此配对控制端的人工操作浏览本机各磁盘？启用后，可按查看、提交和下载权限浏览、新增和读取文件。此权限独立于作业目录限制，不授予 Agent。","确认开放人工文件访问",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
                Modify(delegate {
                    if(ui.InspectorId!=id || ui.inspectorStage!=stage) return;
                    ui.returnToDevices=true;
                    ui.Send(new UiCommand { Kind="Manage",DeviceId=id,Mode=mode,Groups=new[]{index},Policy="inline",Name=label,JobDir=stage });
                });
            }
            string revealSection;
            void RevealOptions() {
                if(revealSection==null) return;
                options.AutoScrollPosition=Point.Empty;
                foreach(Control c in options.Controls) if(c is Label && c.Text==revealSection) {
                    options.AutoScrollPosition=new Point(0,c.Top);
                    break;
                }
                revealSection=null;
            }
            void FillOptions(DeviceInfo d) {
                bool loaded=d.Id==ui.inspectorId;
                string stage=ui.inspectorStage;
                string key=String.Join("|",d.Id,loaded,stage,scale,options.Width,ui.inspectorNetwork,
                    String.Join("|",ui.accessRows),String.Join("|",ui.routeRows),String.Join("|",ui.connectionRows));
                if(optionsKey==key) { if(loaded) RevealOptions(); return; }
                bool sameDevice=optionsKey.StartsWith(d.Id+"|",StringComparison.Ordinal);
                optionsKey=key;
                int scroll=sameDevice?-options.AutoScrollPosition.Y:0;
                options.SuspendLayout();
                try {
                    options.AutoScrollPosition=Point.Empty;
                    while(options.Controls.Count>0) options.Controls[0].Dispose();
                    int y=0,w=options.Width-SystemInformation.VerticalScrollBarWidth-U(6);
                    if(!loaded) {
                        var pending=Caption("正在读取设备配置…",Slate);
                        pending.SetBounds(0,0,w,U(44));options.Controls.Add(pending);return;
                    }
                    string section="";
                    foreach(int mode in new[]{3,4,5}) {
                        string[] entries=mode==3?ui.connectionRows:mode==4?ui.routeRows:ui.accessRows;
                        if(mode==3 && (d.Local || stage=="policy" || stage=="routes")) continue;
                        if(mode!=3 && !d.Paired && !d.Local) continue;
                        var order=new System.Collections.Generic.List<int>();
                        for(int i=0;i<entries.Length;i++) {
                            if(mode==5 && entries[i].StartsWith("同步本窗口")) {
                                int firstAgent=order.FindIndex(n=>entries[n].StartsWith("Agent"));
                                if(firstAgent>=0) { order.Insert(firstAgent,i); continue; }
                            }
                            order.Add(i);
                        }
                        foreach(int i in order) {
                            string label=entries[i];
                            if(label=="返回" || label.StartsWith("手动发送范围") || label.Length==0) continue;
                            if(mode==3 && (label=="单独发送模型" || label=="发送结果文件夹" || label=="取消配对" || label.Contains("权限") || label=="网络线路" || label=="进入远程工作区")) continue;
                            string title=mode==4 || mode==3?"网络连接":label.StartsWith("人工文件")?"人工文件传输":
                                label.StartsWith("Agent") || label.Contains("MCP")?"Agent 权限":"作业权限";
                            if(title!=section) {
                                section=title;
                                var group=Caption(title,Ocean);group.Font=sectionFont;
                                group.SetBounds(0,y,w,U(41));options.Controls.Add(group); y+=U(41);
                                if(title=="网络连接" && ui.inspectorNetwork.Length>0) {
                                    var info=Caption(ui.inspectorNetwork,Slate);
                                    info.Font=metaFont; info.AutoEllipsis=false; info.UseMnemonic=false;
                                    int height=TextRenderer.MeasureText(info.Text,info.Font,new Size(Math.Max(1,w-U(16)),0),
                                        TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+U(12);
                                    info.SetBounds(U(4),y,w-U(8),height); options.Controls.Add(info); y+=height;
                                }
                            }
                            int index=i,command=mode;
                            bool currentRoute=mode==4 && label.EndsWith(" · 返回概览");
                            string text=label.Replace("Agent    ","").Replace(" · 返回概览","");
                            bool toggle=text.EndsWith("    开") || text.EndsWith("    关"),on=text.EndsWith("    开");
                            if(toggle) text=text.Substring(0,text.Length-5);
                            var action=Tool(text,delegate {DirectAction(d.Id,stage,command,index,label);});
                            action.TextAlign=ContentAlignment.MiddleLeft; action.Padding=new Padding(U(12),0,U(62),0);
                            action.FlatAppearance.BorderSize=0; action.BackColor=Paper;
                            action.AccessibleName=currentRoute?text:label;
                            action.Enabled=!currentRoute;
                            action.ForeColor=text.Contains("断开") || text.Contains("移除")?Danger:Navy;
                            action.SetBounds(0,y,w,U(41)); y+=U(44);
                            action.Paint+=delegate(object sender,PaintEventArgs e) {
                                if(currentRoute) return;
                                if(!toggle) {
                                    WriteLine(e.Graphics,"›",sectionFont,Slate,new Rectangle(action.Width-U(30),0,U(22),action.Height));return;
                                }
                                var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                                int x=action.Width-U(55),top=U(10),size=U(20),shift=U(17);
                                using(var b=new SolidBrush(on?Jade:Slate)) {
                                    g.FillEllipse(b,x,top,size,size); g.FillEllipse(b,x+shift,top,size,size);
                                    g.FillRectangle(b,x+size/2,top,shift,size);
                                }
                                using(var thumb=new SolidBrush(OnAccent))g.FillEllipse(thumb,x+U(3)+(on?shift:0),top+U(3),size-2*U(3),size-2*U(3));
                            };
                            options.Controls.Add(action);
                        }
                        if(section!="") y+=U(8);
                    }
                } finally { options.ResumeLayout(true); options.AutoScrollPosition=new Point(0,scroll); if(loaded) RevealOptions(); }
            }
            void DeviceCommand(ConsoleKey key) {
                lock(ui.sync) {
                    if(ui.linkPage && (ui.linkRevision!=displayedRevision || ui.managedId!=displayedId)) return;
                    if(!ui.linkPage && ui.Focused.Id!=displayedId) return;
                    ui.Key(key,'\0',false,false);
                }
                RefreshPage();
            }
            void LayoutDevices() {
                int w=devicesPage.Width,h=devicesPage.Height,p=U(20),line=U(39);
                bool link=ui.linkPage,edit=ui.renaming;
                int divider=Math.Min(U(330),w*35/100);
                countLine.SetBounds(0,0,divider,line);
                addDevice.SetBounds(0,h-line,divider,line);
                directory.RowHeight=U(78); directory.SetBounds(0,line+U(9),divider,h-line*2-U(20));
                directory.Arrange();
                ui.deviceCount=directory.Capacity;
                int start=link && !pairing.Visible?0:divider+U(16);
                inspector.SetBounds(start,0,w-start,h);
                int wide=inspector.Width-2*p;
                int titleWidth=link?wide:Math.Min(wide-U(218),TextRenderer.MeasureText(heading.Text,headingFont).Width+U(6));
                heading.SetBounds(p,p,titleWidth,U(40));
                pencil.SetBounds(p+titleWidth,p+U(4),U(32),U(32));
                trash.SetBounds(p+titleWidth+U(38),p+U(4),U(32),U(32));
                subtitle.SetBounds(p,p+U(45),wide,U(29));
                int top=p+U(90);
                rename.SetBounds(p,top,wide,U(38));
                int info=Math.Max(U(72),Math.Min(U(158),h/4));
                note.SetBounds(p,top,wide,info);
                int row=U(43);
                if(actions.ItemHeight!=row) actions.ItemHeight=row;
                actions.SetBounds(p,top+info+U(10),wide,Math.Max(1,h-top-info-line-p-U(32)));
                ui.linkCount=Math.Max(1,actions.Height/row);
                ui.linkVisible=Math.Max(1,note.Height/Font.Height);
                identity.SetBounds(p+wide-U(143),p,U(143),line);
                identity.TextAlign=ContentAlignment.MiddleRight;
                options.SetBounds(p,top-U(8),wide,h-top-p+U(8));
                if(!link && !edit && options.Visible) FillOptions(ui.Focused);
                int y=h-line-p;
                saveDeviceName.SetBounds(p+wide-U(156),y,U(156),line);
                backDevice.SetBounds(p,y,U(94),line);
            }
            void BindDevices() {
                bindingDevices=true;
                try {
                    bool link=ui.linkPage,edit=ui.renaming;
                    DeviceInfo d=ui.Focused;
                    displayedId=link?ui.managedId:d.Id;
                    bool adding=link && !ui.remembered && displayedId!="local" &&
                        (ui.linkStage=="" || ui.linkStage=="start" || ui.linkStage=="address" ||
                        ui.linkStage=="busy" || ui.linkStage=="invite" || ui.linkStage=="error" || ui.linkStage=="closed");
                    directory.Heading=sectionFont; directory.Meta=metaFont;
                    directory.Bind(ui);
                    countLine.Font=sectionFont;
                    countLine.Text="已登记设备    "+Array.FindAll(ui.devices,item=>item.Local || item.Paired).Length;
                    pairing.Visible=adding;
                    if(adding) {
                        countLine.Visible=directory.Visible=addDevice.Visible=true;
                        foreach(Control child in inspector.Controls) if(child!=pairing)child.Visible=false;
                        addDevice.Text="正在添加设备"; addDevice.Enabled=false; addDevice.BackColor=Ice;
                        directory.Enabled=!ui.busy;
                        LayoutDevices();
                        pairing.BringToFront(); BindPairing(); return;
                    }
                    heading.Visible=subtitle.Visible=true;
                    addDevice.Text="＋  添加设备"; addDevice.BackColor=Ocean;
                    heading.Font=headingFont; identity.Font=sectionFont;
                    heading.Text=link?ui.linkTitle:edit?"重命名设备":d.Name;
                    subtitle.Text=link?ui.ManagedTitle:edit?"名称仅在本机显示，最多 24 个字符":d.Role+"     ·     "+ui.DeviceVersion(d);
                    note.Visible=actions.Visible=link;
                    countLine.Visible=directory.Visible=addDevice.Visible=!link;
                    addDevice.Enabled=directory.Enabled=!edit;
                    identity.Visible=pencil.Visible=options.Visible=!link && !edit;
                    trash.Visible=!link && !edit && !d.Local && d.Paired;
                    identity.ForeColor=d.Pending?Warning:d.Online?Jade:Slate;
                    identity.Text="●  "+d.Status+(d.Local?"": "   "+d.Latency);
                    if(!edit && !link && !String.IsNullOrWhiteSpace(d.Detail)) subtitle.Text+="    ·    "+d.Detail;
                    rename.Visible=edit;
                    saveDeviceName.Visible=edit;
                    backDevice.Visible=edit || link;
                    backDevice.Text=edit?"取消":"返回";
                    if(link) {
                        displayedRevision=ui.linkRevision;
                        string text=ui.linkNote+Environment.NewLine+String.Join(Environment.NewLine,ui.linkItems);
                        if(note.Text!=text) note.Text=text;
                        if(actions.Tag!=ui.linkActions) {
                            actions.BeginUpdate();
                            try {
                                actions.Items.Clear(); actions.Items.AddRange(ui.linkActions); actions.Tag=ui.linkActions;
                                int extent=0;
                                foreach(string line in ui.linkActions) extent=Math.Max(extent,TextRenderer.MeasureText(line,Font).Width+40);
                                actions.HorizontalExtent=extent;
                            } finally { actions.EndUpdate(); }
                        }
                        if(ui.linkChoice<actions.Items.Count && actions.SelectedIndex!=ui.linkChoice) actions.SelectedIndex=ui.linkChoice;
                    } else if(edit && !rename.Focused) {
                        rename.Text=ui.renameText; rename.Focus(); rename.SelectAll();
                    }
                    LayoutDevices();
                    if(!edit && !link) FillOptions(d);
                } finally { bindingDevices=false; }
            }

            protected override bool ProcessCmdKey(ref Message msg,Keys data) {
                Keys key=data&Keys.KeyCode;
                bool ctrl=(data&Keys.Control)!=0,shift=(data&Keys.Shift)!=0;
                if((data&Keys.Alt)!=0) {
                    if(page==transfers && ui.pendingConfirmation==null && transfers.HandleShortcut(data)) return true;
                    return base.ProcessCmdKey(ref msg,data);
                }
                if((msg.LParam.ToInt64()&(1L<<30))!=0 && (key==Keys.Enter || key==Keys.Space || key==Keys.Delete || key==Keys.F11)) return true;
                if(key==Keys.F11) {
                    WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;
                    return true;
                }
                if(ctrl && (key==Keys.OemQuestion || key==Keys.Divide) || key==Keys.F1) { ShowKeys(); return true; }
                if(ui.pendingConfirmation!=null) { Run(key==Keys.Y?ConsoleKey.Y:ConsoleKey.Escape); return true; }
                if(ui.renaming) {
                    if(key!=Keys.Enter && key!=Keys.Escape) return base.ProcessCmdKey(ref msg,data);
                    Run((ConsoleKey)key); return true;
                }
                if((ctrl && key==Keys.Oemcomma) || (key==Keys.F2 && page!=transfers)) {
                    ShowSettings();
                    return true;
                }
                if(page==flows)return base.ProcessCmdKey(ref msg,data);
                if(pairing.Visible) {
                    if(key==Keys.Escape) { SendPair("pairCancel"); return true; }
                    return base.ProcessCmdKey(ref msg,data);
                }
                // Only the active page owns Enter, Escape and text input.
                if(page==teamPane) {
                    if(titleEditing && (key==Keys.Enter || key==Keys.Escape)) { EndTeamRename(key==Keys.Enter); return true; }
                    if(Editing && key==Keys.Escape && !editChoice.DroppedDown) { EndRow(); return true; }
                    if(Editing && editName.Focused && key==Keys.Enter) { CommitEditor(false); return true; }
                    return base.ProcessCmdKey(ref msg,data);
                }
                if(ctrl && key==Keys.D) { Run(ConsoleKey.D,true); return true; }
                if(page==home && solver.Focused && (key==Keys.Enter||key==Keys.Space||key==Keys.Down)) { ChooseSolver(); return true; }
                if(page==home && key==Keys.Enter && ui.Models.Count==0 && ui.Models.Numbers.Length==0) return true;
                if(page==home && HomeKey(data)) return true;
                if(page==transfers) {
                    if(transfers.HandleShortcut(data)) return true;
                    if(key==Keys.Escape) { Navigate(0); return true; }
                    Control focused=ActiveControl;
                    while(focused is ContainerControl) focused=((ContainerControl)focused).ActiveControl;
                    if(!(focused is TextBoxBase) && (key==Keys.N || key==Keys.P || key==Keys.G)) {
                        Navigate(key==Keys.N?0:key==Keys.P?1:4);
                        return true;
                    }
                    if(key!=Keys.F3 && key!=Keys.F4 && key!=Keys.F6 && (key!=Keys.Q || focused is TextBoxBase)) return base.ProcessCmdKey(ref msg,data);
                }
                if(!ui.linkPage && (key==Keys.F4 || key==Keys.F6 || ui.deviceMenu && key==Keys.M)) {
                    Modify(delegate {
                        if(!ui.deviceMenu) ui.OpenDevices(ui.activeId);
                        revealSection=key==Keys.F6?"Agent 权限":"网络连接";
                    });
                    return true;
                }
                if(ui.deviceMenu && key==Keys.Enter && !ui.Focused.Selectable) {
                    if(ui.Focused.Pending) Run(ConsoleKey.Enter);
                    else if(!ui.Focused.Local && ui.inspectorStage=="saved" && ui.connectionRows.Length>0)
                        DirectAction(ui.InspectorId,"saved",3,0,ui.connectionRows[0]);
                    return true;
                }
                if(ctrl && key!=Keys.Enter && key!=Keys.C) return base.ProcessCmdKey(ref msg,data);
                if(key==Keys.ControlKey || key==Keys.ShiftKey) return base.ProcessCmdKey(ref msg,data);
                char ch=key>=Keys.D0 && key<=Keys.D9?(char)key:key>=Keys.NumPad0 && key<=Keys.NumPad9?
                    (char)('0'+(int)key-(int)Keys.NumPad0):key==Keys.Oemcomma?',':'\0';
                ui.Key((ConsoleKey)key,ch,shift,ctrl);
                Render(); return true;
            }
        }
    }
}
