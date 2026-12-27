namespace ComsolCli
{
    using System.Drawing;
    using System.Windows.Forms;

    public sealed partial class Terminal
    {
        sealed partial class Window
        {
            readonly StudioPanel devicesPage=new StudioPanel { BackColor=Paper };
            readonly HostPicker directory=new HostPicker(false);
            readonly StudioPanel inspector=new StudioPanel {BackColor=Snow};
            readonly ListBox actions=new ListBox { IntegralHeight=false, BorderStyle=BorderStyle.None,
                DrawMode=DrawMode.OwnerDrawFixed, HorizontalScrollbar=true };
            readonly TextBox note=new TextBox { Multiline=true, ReadOnly=true, BorderStyle=BorderStyle.None,
                ScrollBars=ScrollBars.Vertical, BackColor=Paper, ForeColor=Slate };
            readonly TextBox rename=new TextBox { MaxLength=24, ImeMode=ImeMode.On,BorderStyle=BorderStyle.FixedSingle };
            readonly Label heading=Caption("",Navy), countLine=Caption("",Slate), subtitle=Caption("",Slate),
                identity=Caption("",Ocean), summaryLine=Caption("",Navy), explanation=Caption("",Slate);
            readonly Button[] deviceTools=new Button[7];
            bool bindingDevices;
            int displayedRevision;
            string displayedId;
            void BuildDevices() {
                directory.Choose=delegate(string id) { Modify(delegate {ui.FocusDevice(id);}); };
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
                actions.DoubleClick+=delegate { if(actions.SelectedIndex>=0) DeviceCommand(ConsoleKey.Enter); };
                rename.TextChanged+=delegate {
                    lock(ui.sync) if(!bindingDevices && ui.renaming) ui.ReplaceName(rename.Text);
                };
                var keys=new[]{ConsoleKey.Enter,ConsoleKey.Escape,ConsoleKey.R,ConsoleKey.M,ConsoleKey.F4,ConsoleKey.F6,ConsoleKey.F3};
                string[] labels={"设为计算目标","返回","重命名","连接管理","网络线路","访问权限","＋  添加设备"};
                for(int i=0;i<keys.Length;i++) {
                    var key=keys[i];
                    deviceTools[i]=Tool(labels[i],delegate { DeviceCommand(key); },i==0 || i==6);
                    if(i!=6) inspector.Controls.Add(deviceTools[i]);
                }
                devicesPage.Controls.AddRange(new Control[]{directory,inspector,countLine,deviceTools[6]});
                inspector.Controls.AddRange(new Control[]{heading,subtitle,identity,summaryLine,explanation,note,actions,rename});
            }
            void DeviceCommand(ConsoleKey key) {
                lock(ui.sync) {
                    if(ui.linkPage && (ui.linkRevision!=displayedRevision || ui.managedId!=displayedId)) return;
                    if(!ui.linkPage && ui.Focused.Id!=displayedId) return;
                    if(!ui.linkPage && !ui.renaming && key==ConsoleKey.Enter && ui.Focused.Selectable && !ui.Focused.Pending) {
                        SwitchTarget(displayedId); return;
                    }
                    ui.Key(key,'\0',false,false);
                }
                RefreshPage();
            }
            void LayoutDevices() {
                int w=devicesPage.Width,h=devicesPage.Height,p=U(20),line=U(39);
                bool link=ui.linkPage,edit=ui.renaming;
                int divider=Math.Min(U(330),w*35/100);
                countLine.SetBounds(0,0,divider,line);
                deviceTools[6].SetBounds(0,h-line,divider,line);
                directory.RowHeight=U(78); directory.SetBounds(0,line+U(9),divider,h-line*2-U(20));
                directory.Arrange();
                ui.deviceCount=directory.Capacity;
                int start=link?0:divider+U(16);
                inspector.SetBounds(start,0,w-start,h);
                int wide=inspector.Width-2*p;
                heading.SetBounds(p,p,wide,U(40));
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
                identity.SetBounds(p,top,wide,line);
                summaryLine.SetBounds(p,top+line+U(4),wide,line);
                explanation.SetBounds(p,top+line*2+U(12),wide,U(56));
                int y=h-line-p;
                deviceTools[0].SetBounds(p+wide-U(156),y,U(156),line);
                deviceTools[1].SetBounds(p,y,U(94),line);
                int cell=(wide-U(12))/2;
                for(int i=2;i<=5;i++)
                    deviceTools[i].SetBounds(p+((i-2)%2)*(cell+U(12)),top+line*2+U(84)+((i-2)/2)*(line+U(10)),cell,line);
            }
            void BindDevices() {
                bindingDevices=true;
                try {
                    bool link=ui.linkPage,edit=ui.renaming;
                    DeviceInfo d=ui.Focused;
                    displayedId=link?ui.managedId:d.Id;
                    directory.Heading=sectionFont; directory.Meta=metaFont;
                    directory.Bind(ui);
                    countLine.Font=sectionFont;
                    countLine.Text="已登记设备    "+ui.devices.Length;
                    heading.Font=headingFont; identity.Font=sectionFont;
                    heading.Text=link?ui.linkTitle:edit?"重命名设备":d.Name;
                    subtitle.Text=link?ui.ManagedTitle:edit?"名称仅在本机显示，最多 24 个字符":d.Role+"     ·     "+ui.DeviceVersion(d);
                    note.Visible=actions.Visible=link;
                    countLine.Visible=directory.Visible=deviceTools[6].Visible=!link;
                    deviceTools[6].Enabled=directory.Enabled=!edit;
                    identity.Visible=summaryLine.Visible=explanation.Visible=!link && !edit;
                    identity.ForeColor=d.Pending?Color.DarkOrange:d.Online?Jade:Slate;
                    identity.Text="●  "+d.Status+(d.Local?"": "       "+d.Latency);
                    summaryLine.Text=String.IsNullOrWhiteSpace(d.Detail)?(d.Online?"暂无活动":"等待设备重新连接"):d.Detail;
                    explanation.Text=d.Pending?"有连接或传输请求待确认。":d.Local?"管理本机名称与 Agent 权限。":
                        d.Controller?"可在侧栏切换计算目标。更改线路或权限只影响这台设备。":"此控制端可以向本机提交已授权的作业。";
                    rename.Visible=edit;
                    deviceTools[0].Text=edit?"保存名称":link?"执行所选操作":d.Pending?"查看请求":
                        !d.Selectable?"查看连接":d.Id==ui.activeId?"当前计算目标":"设为计算目标";
                    deviceTools[0].Enabled=edit || (link?ui.linkActions.Length>0:d.Id!=ui.activeId || d.Pending);
                    deviceTools[1].Visible=edit || link;
                    deviceTools[1].Text=edit?"取消":"返回";
                    deviceTools[2].Visible=!edit && !link;
                    deviceTools[3].Visible=!edit && !link && !d.Local && d.Selectable;
                    deviceTools[4].Visible=!edit && !link && !d.Local && d.Paired;
                    deviceTools[5].Visible=!edit && !link && (d.Local || d.Paired);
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
                } finally { bindingDevices=false; }
            }

            void ShowKeys() {
                using(var dialog=new Form {Text="快捷键",BackColor=Snow,Font=Font,StartPosition=FormStartPosition.CenterParent,
                    MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false,KeyPreview=true,ClientSize=new Size(U(610),U(510))}) {
                    var list=new ListView {Dock=DockStyle.Fill,View=System.Windows.Forms.View.Details,FullRowSelect=true,
                        HeaderStyle=ColumnHeaderStyle.Nonclickable,BorderStyle=BorderStyle.None};
                    list.Columns.Add("按键",U(213)); list.Columns.Add("功能",U(365));
                    foreach(string pair in new[]{
                        "Ctrl + /    ·    F1|查看快捷键","Ctrl + ,    ·    F2|设置","N    /    P    /    G|工作区及刷新   /   作业进度   /   模型归档",
                        "Ctrl + D|设备管理","Ctrl + T / Ctrl + W|传输页新建或关闭标签",
                        "Ctrl + Tab / Ctrl + Shift + Tab|下一个或上一个标签","Alt + ← / → / ↑|后退、前进或上一级",
                        "Ctrl + L / Ctrl + F|编辑地址或搜索当前目录","Ctrl / Shift + 单击|切换单项或连续多选",
                        "F3    /    F4    /    F6|添加设备   /   线路   /   权限","F11|最大化或还原",
                        "M    /    Shift + M|切换模式","Tab    /    Shift + Tab|切换分区","方向键    /    W、S|移动光标",
                        "Home、End    /    PgUp、PgDn|首尾   /   翻页","空格    /    A|多选   /   全选","数字、逗号、退格|输入编号、分隔、修正",
                        "Enter    /    Ctrl + Enter|提交并查看进度   /   连续提交","F5|重新读取列表","H|切换作业历史",
                        "D    /    O|下载远程结果   /   打开目录","Del    /    U|移除记录   /   撤销移除","K|终止选中作业",
                        "R|归档、恢复或设备改名","Y    /    Esc|确认   /   取消或返回","Q|退出窗口，后台继续计算"})
                        list.Items.Add(new ListViewItem(pair.Split('|')));
                    dialog.Controls.Add(list);
                    dialog.KeyDown+=delegate(object sender,KeyEventArgs e) { if(e.KeyCode==Keys.Escape || e.KeyCode==Keys.F1 || e.Control && e.KeyCode==Keys.OemQuestion) dialog.Close(); };
                    dialog.ShowDialog(this);
                }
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
                if((ctrl && key==Keys.Oemcomma) || key==Keys.F2) {
                    ShowSettings();
                    return true;
                }
                if(ctrl && key==Keys.D) { Run(ConsoleKey.D,true); return true; }
                if(cpu.DroppedDown) return base.ProcessCmdKey(ref msg,data);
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
