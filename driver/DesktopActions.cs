namespace ComsolCli
{
    using System.Drawing;
    using System.Windows.Forms;

    public sealed partial class Terminal
    {
        sealed partial class Window
        {
            readonly StudioPanel devicesPage=new StudioPanel { BackColor=Snow };
            readonly ListView deviceList=new ListView { View=System.Windows.Forms.View.Details, FullRowSelect=true,
                MultiSelect=false, HideSelection=false, BorderStyle=BorderStyle.None, HeaderStyle=ColumnHeaderStyle.Nonclickable };
            readonly ListBox actions=new ListBox { IntegralHeight=false, BorderStyle=BorderStyle.None,
                DrawMode=DrawMode.OwnerDrawFixed, HorizontalScrollbar=true };
            readonly TextBox note=new TextBox { Multiline=true, ReadOnly=true, BorderStyle=BorderStyle.None,
                ScrollBars=ScrollBars.Vertical, BackColor=Paper, ForeColor=Slate };
            readonly TextBox rename=new TextBox { MaxLength=24, ImeMode=ImeMode.On };
            readonly Label heading=Caption("",Ocean);
            readonly Button[] deviceTools=new Button[7];
            bool bindingDevices;
            int displayedRevision;
            void BuildDevices() {
                var sizing=new ImageList { ImageSize=new Size(1,U(42)) };
                deviceList.SmallImageList=sizing;
                deviceList.Disposed+=delegate {sizing.Dispose();};
                foreach(string caption in new[]{"设备名称","角色","连接","中台版本","延迟","活动"}) deviceList.Columns.Add(caption);
                deviceList.SelectedIndexChanged+=delegate {
                    if(bindingDevices || deviceList.SelectedItems.Count==0) return;
                    var id=(string)deviceList.SelectedItems[0].Tag;
                    Modify(delegate { ui.FocusDevice(id); });
                };
                deviceList.DoubleClick+=delegate { if(deviceList.SelectedItems.Count!=0) Run(ConsoleKey.Enter); };
                actions.DrawItem+=delegate(object sender,DrawItemEventArgs e) {
                    if(e.Index<0 || e.Index>=actions.Items.Count) return;
                    bool current=e.Index==actions.SelectedIndex;
                    using(var b=new SolidBrush(current?Ice:Snow)) e.Graphics.FillRectangle(b,e.Bounds);
                    WriteLine(e.Graphics,actions.Items[e.Index].ToString(),Font,current?Ocean:Navy,
                        new Rectangle(e.Bounds.Left+14,e.Bounds.Y,Math.Max(e.Bounds.Width,actions.HorizontalExtent)-20,e.Bounds.Height));
                };
                actions.SelectedIndexChanged+=delegate {
                    if(bindingDevices || actions.SelectedIndex<0) return;
                    lock(ui.sync) if(ui.linkRevision==displayedRevision && actions.SelectedIndex<ui.linkActions.Length)
                        ui.linkChoice=actions.SelectedIndex;
                };
                actions.DoubleClick+=delegate { if(actions.SelectedIndex>=0) Run(ConsoleKey.Enter); };
                rename.TextChanged+=delegate {
                    lock(ui.sync) if(!bindingDevices && ui.renaming) ui.ReplaceName(rename.Text);
                };
                var keys=new[]{ConsoleKey.Enter,ConsoleKey.Escape,ConsoleKey.R,ConsoleKey.M,ConsoleKey.F4,ConsoleKey.F6,ConsoleKey.F3};
                string[] labels={"切换目标","返回","改名","管理","线路","权限","添加设备"};
                for(int i=0;i<keys.Length;i++) {
                    var key=keys[i];
                    deviceTools[i]=Tool(labels[i],delegate {
                        if(key==ConsoleKey.Enter && ui.linkPage && displayedRevision!=ui.linkRevision) { RefreshPage(); return; }
                        Run(key);
                    },i==0);
                    devicesPage.Controls.Add(deviceTools[i]);
                }
                devicesPage.Controls.AddRange(new Control[]{heading,deviceList,note,actions,rename});
            }
            void LayoutDevices() {
                int w=devicesPage.Width,h=devicesPage.Height,p=U(18),line=U(35),y=h-p-line;
                int cursor=p;
                for(int i=0;i<deviceTools.Length;i++) {
                    int width=U(i==0?133:i==6?103:76);
                    deviceTools[i].SetBounds(cursor,y,width,line);
                    if(deviceTools[i].Visible) cursor+=width+U(8);
                }
                heading.SetBounds(p,p,w-2*p,line);
                rename.SetBounds(p,p+line+U(8),w-2*p,line);
                int top=p+line+U(12),info=Math.Max(U(90),(h-top)/3);
                note.SetBounds(p,top,w-2*p,info);
                actions.SetBounds(p,top+info+U(12),w-2*p,Math.Max(1,y-top-info-U(20)));
                actions.ItemHeight=U(39);
                deviceList.SetBounds(p,top,w-2*p,Math.Max(1,y-top-p));
                int[] spans={25,12,12,14,11,26};
                for(int i=0;i<spans.Length;i++) deviceList.Columns[i].Width=(w-2*p-U(24))*spans[i]/100;
                ui.deviceCount=Math.Max(1,deviceList.Height/U(24)-1);
                ui.linkCount=Math.Max(1,actions.Height/actions.ItemHeight);
                ui.linkVisible=Math.Max(1,note.Height/Font.Height);
            }
            void BindDevices() {
                bindingDevices=true;
                try {
                    bool link=ui.linkPage, edit=ui.renaming;
                    heading.Text=link?ui.linkTitle:edit?"设备名称":"已连接和已配对的设备";
                    note.Visible=actions.Visible=link;
                    deviceList.Visible=!link && !edit;
                    rename.Visible=edit;
                    deviceTools[0].Text=edit?"保存":link?"执行所选操作":ui.DeviceAction;
                    deviceTools[0].Enabled=!link || ui.linkActions.Length>0;
                    for(int i=2;i<7;i++) deviceTools[i].Visible=!edit && (!link || i==4 || i==5);
                    if(link) {
                        displayedRevision=ui.linkRevision;
                        string text=ui.linkNote+Environment.NewLine+String.Join(Environment.NewLine,ui.linkItems);
                        if(note.Text!=text) note.Text=text;
                        if(actions.Tag!=ui.linkActions) {
                            actions.BeginUpdate();
                            actions.Items.Clear(); actions.Items.AddRange(ui.linkActions); actions.Tag=ui.linkActions;
                            int extent=0;
                            foreach(string line in ui.linkActions) extent=Math.Max(extent,TextRenderer.MeasureText(line,Font).Width+40);
                            actions.HorizontalExtent=extent;
                            actions.EndUpdate();
                        }
                        if(ui.linkChoice<actions.Items.Count) actions.SelectedIndex=ui.linkChoice;
                    } else if(edit) {
                        if(!rename.Focused) { rename.Text=ui.renameText; rename.Focus(); rename.SelectAll(); }
                    } else {
                        if(deviceList.Tag!=ui.devices) {
                            deviceList.BeginUpdate();
                            deviceList.Items.Clear();
                            foreach(var d in ui.devices) {
                                var row=new ListViewItem(new[]{(d.Id==ui.activeId?"●  ":"")+d.Name,d.Role,d.Status,ui.DeviceVersion(d),d.Latency??"",d.Detail??""});
                                row.Tag=d.Id; row.ForeColor=d.Id==ui.activeId?Ocean:Navy;
                                deviceList.Items.Add(row);
                            }
                            deviceList.EndUpdate(); deviceList.Tag=ui.devices;
                        }
                        var selected=deviceList.Items[ui.deviceIndex];
                        if(!selected.Selected) { selected.Selected=true; selected.EnsureVisible(); }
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
                        "Ctrl + D|切换计算目标","F3    /    F4    /    F6|添加设备   /   线路   /   权限","F11|最大化或还原",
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
                if((data&Keys.Alt)!=0) return base.ProcessCmdKey(ref msg,data);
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
                    if(page==preferences) Run(ConsoleKey.Escape); else Navigate(5);
                    return true;
                }
                if(ctrl && key==Keys.D) { Run(ConsoleKey.D,true); return true; }
                if(cpu.DroppedDown) return base.ProcessCmdKey(ref msg,data);
                if(page==preferences || page==transfers) {
                    if(key==Keys.Escape) { if(page==preferences) Run(ConsoleKey.Escape); else Navigate(0); return true; }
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
