// The Windows shell binds controls to device state without generating a console frame.
// No display dependencies are loaded by the scheduler or the console-only client.
namespace ComsolCli
{
    using System.Drawing;
    using System.Collections.Generic;
    using ComsolCli.Workflows;
    using System.IO;
    using System.Windows.Forms;

    public sealed partial class Terminal
    {
        // Loading the ICO into memory lets the updater replace it while this window is open.
        byte[] iconData;
        public void LoadIcon(string path) {
            installation=Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(path)));
            byte[] data = File.ReadAllBytes(path);
            using (var buffer = new MemoryStream(data,false))
            using (var icon = new Icon(buffer,32,32)) iconData = data;
        }
        Icon GetIcon(int size) {
            if (iconData == null) return null;
            using (var buffer = new MemoryStream(iconData,false)) return new Icon(buffer,size,size);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
        [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
        [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect value, int size);

        public static Size WindowedSize(Size area) {
            int width = (int)Math.Round(area.Width * (area.Width < 1400 ? .97 : .90));
            int height = (int)Math.Round(area.Height * (area.Height < 800 ? .98 : .94));
            return new Size(width,height);
        }

        sealed partial class Window : Form
        {
            readonly Terminal ui;
            readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer { Interval=25 };
            int destination,band=-1;
            void MoveIndicator() {
                int delta=destination-band;
                timer.Interval=delta==0?25:15;
                if(delta==0) return;
                // Animate the accent inside the destination without lighting intermediate pages.
                int travel=Math.Min(Math.Abs(delta),Math.Max(8,U(18)));
                band=!Appearance.Motion||band<0||travel<=1?destination:destination-Math.Sign(delta)*(int)Math.Floor(travel*.66);
                foreach(var b in nav)if(b.Top==destination){
                    b.Band=band;
                    b.Invalidate(new Rectangle(12,0,Math.Max(14,b.Height/8+6),b.Height));
                }
            }
            readonly StudioPanel rail=new StudioPanel {BackColor=RailFill};
            readonly RailButton[] nav=new RailButton[9];
            readonly Label brand=Caption("COMSOL Hub",RailText);
            readonly VersionLink version=new VersionLink(),quickUpdate=new VersionLink{Text="更新",AccessibleName="检查并安装 Hub 更新",TabStop=true};
            readonly HostPicker targets=new HostPicker(true);
            sealed class SettingsWindow : StudioDialog {
                protected override bool ProcessCmdKey(ref Message msg,Keys data) {
                    if(data!=Keys.Escape) return base.ProcessCmdKey(ref msg,data);
                    // Holding Escape while a nested modal closes must not close settings.
                    if((msg.LParam.ToInt64()&(1L<<30))==0 && Enabled) Hide();
                    return true;
                }
            }
            readonly Form popup=new SettingsWindow {Text="设置",ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false,
                StartPosition=FormStartPosition.Manual,KeyPreview=true,BackColor=Snow};
            readonly Label popupStatus=Caption("",Slate);
            int returnPage=-1, lastIndex=-1;
            long lastMeterCheck;
            readonly PictureBox logo=new PictureBox {SizeMode=PictureBoxSizeMode.Zoom};
            readonly Label status=Caption("",Slate);
            readonly Button accept,cancel;
            readonly SettingsPage preferences;
            readonly TransferPage transfers;
            readonly JobsPage jobs;
            readonly Icon appIcon;
            readonly string[] names={"作业提交","作业进度","文件传输","设备管理","模型归档","系统设置","意见反馈","研究流程","团队模式"};
            Control page;
            bool transfer,quitting,rendering,ready;
            string openingId,openingJob;
            float scale=1;
            int U(int n) { return (int)Math.Round(n*scale); }
            Font bodyFont,headingFont,sectionFont,metaFont,hostFont;
            // WinForms can retain an equal Font instance on inactive pages until their next layout.
            readonly Dictionary<int,Font> fonts=new Dictionary<int,Font>();
            Font Face(int size,FontStyle style) {
                int pixels=U(size),key=pixels*2+(style==FontStyle.Bold?1:0);
                Font face;
                if(!fonts.TryGetValue(key,out face)) fonts[key]=face=new Font("Microsoft YaHei UI",pixels,style,GraphicsUnit.Pixel);
                return face;
            }
            void ScaleFor(int dpi) {
                var work=Screen.FromHandle(Handle).WorkingArea;
                float nextScale=Math.Max(.85f,Math.Min(Math.Min(work.Width/1000f,(work.Height-48)/596f),dpi/96f));
                if(bodyFont!=null && nextScale==scale) return;
                scale=nextScale;
                bodyFont=Face(15,FontStyle.Regular);
                headingFont=Face(21,FontStyle.Bold);
                sectionFont=Face(17,FontStyle.Bold);
                metaFont=Face(13,FontStyle.Regular);
                Font=bodyFont;
                foreach(var button in nav) if(button!=null) button.Font=sectionFont;
                version.Font=Face(13,FontStyle.Bold); status.Font=metaFont;
                if(jobs!=null) { jobs.Typography(headingFont,sectionFont); ScalePanels(); }
                if(ready) { lock(ui.sync) ui.dirty=true; }
                hostFont=Face(15,FontStyle.Bold);
                targets.Heading=hostFont;
                directory.Heading=sectionFont; directory.Meta=metaFont;
                targets.Meta=metaFont;
                MinimumSize=SizeFromClientSize(new Size(Math.Min(U(1000),Screen.FromHandle(Handle).WorkingArea.Width-30),
                    Math.Min(U(605),Screen.FromHandle(Handle).WorkingArea.Height-60)));
            }
            void ScalePanels() {
                transfers.SetZoom(scale,bodyFont,sectionFont,metaFont);
                var area=Screen.FromHandle(Handle).WorkingArea;
                preferences.SetZoom(Math.Min(scale,(area.Height-76)/640f));
                popupStatus.Font=metaFont;
                popupStatus.Height=U(33);
                popup.MinimumSize=Size.Empty;
                popup.ClientSize=new Size(Math.Min(area.Width-36,U(860)),Math.Min(area.Height-76,U(640)));
                popup.MinimumSize=new Size(Math.Min(popup.Width,U(760)),Math.Min(popup.Height,U(510)));
            }
            public Window(Terminal owner,Screen screen) {
                ui=owner;
                Text = Product;
                StartPosition=FormStartPosition.Manual;
                AutoScaleMode=AutoScaleMode.None;
                DoubleBuffered=true;
                BackColor=Paper; ForeColor=Navy;
                appIcon=ui.GetIcon(SystemInformation.IconSize.Width);
                if(appIcon!=null) {
                    Icon=appIcon;
                    using(var large=ui.GetIcon(64)) logo.Image=large.ToBitmap();
                }
                var area=screen.WorkingArea;
                Bounds=new Rectangle(area.Location,WindowedSize(area.Size));
                int dpi=96;
                try { dpi=(int)GetDpiForWindow(Handle); } catch(EntryPointNotFoundException) { }
                ScaleFor(dpi);
                targets.Choose=SwitchTarget;
                accept=Tool("确认",delegate {Run(ConsoleKey.Y);},true);
                cancel=Tool("取消",delegate {Run(ConsoleKey.Escape);});
                rail.Controls.AddRange(new Control[]{brand,version,quickUpdate,logo,targets});
                for(int i=0;i<nav.Length;i++) {
                    int n=i;
                    nav[i]=new RailButton(n,names[i],delegate {Navigate(n);});
                    nav[i].Font=sectionFont; rail.Controls.Add(nav[i]);
                }
                version.Text=ui.version;
                quickUpdate.Click+=delegate{
                    if(ui.installing||ui.checking)return;
                    if(ui.updateVersion.Length==0){ui.Send(new UiCommand{Kind="Check"});OpenSettings(preferences.OpenUpdates);return;}
                    if(Prompt(this,"安装 v"+ui.updateVersion+" 并重启 Hub？","更新",MessageBoxButtons.OKCancel)==DialogResult.OK)
                        ui.Send(new UiCommand{Kind="Install"});
                };
                preferences=new SettingsPage(ui,RefreshPage);
                version.AccessibleName=ui.version+"，查看更新日志";
                version.Click+=delegate { OpenSettings(preferences.OpenChanges); };
                preferences.Feedback=ShowFeedback;
                preferences.Dock=DockStyle.Fill; popupStatus.Dock=DockStyle.Bottom; popupStatus.Height=U(33);
                popupStatus.Padding=new Padding(14,0,0,0);
                popup.Controls.Add(preferences); popup.Controls.Add(popupStatus);
                popup.VisibleChanged+=delegate { if(!popup.Visible) preferences.ResetFeedback(); };
                popup.FormClosing+=delegate(object sender,FormClosingEventArgs e) {
                    if(e.CloseReason==CloseReason.UserClosing) { e.Cancel=true; popup.Hide(); }
                };
                popup.KeyDown+=delegate(object sender,KeyEventArgs e) {
                    if(e.KeyCode==Keys.F1 || e.Control && (e.KeyCode==Keys.OemQuestion || e.KeyCode==Keys.Divide)) {
                        e.Handled=e.SuppressKeyPress=true; preferences.OpenKeys(); return;
                    }
                    if(e.KeyCode==Keys.F2 || (e.Control && e.KeyCode==Keys.Oemcomma)) {
                        e.Handled=e.SuppressKeyPress=true; popup.Hide();
                    }
                };
                transfers=new TransferPage(ui,RefreshPage);
                ScalePanels();
                jobs=new JobsPage(ui,RefreshPage); jobs.Typography(headingFont,sectionFont);
                BuildHome();
                BuildDevices();
                InitFlows();
                InitTeam();
                Controls.AddRange(new Control[]{rail,status,cancel,accept});
                foreach(var c in new Control[]{home,devicesPage,transfers,jobs,flows,teamPane}) {
                    c.Visible=false; Controls.Add(c);
                }
                Appearance.Attach(this);
                Appearance.Changed+=Restyle;
                ready=true;
                WindowState=FormWindowState.Maximized;
                timer.Tick+=delegate {
                    if(ui.stop.WaitOne(0)) { quitting=true; Close(); return; }
                    if(WindowState==FormWindowState.Minimized) { TickFlows(); return; }
                    try {
                        TickFlows();
                        Render();
                        if(Visible && page==home) strip.Animate();
                        MoveIndicator();
                    } catch(Exception ex) {
                        timer.Stop();
                        ui.commands.Add(new UiCommand {Kind="Error",JobDir=ex.Message});
                        quitting=true; Close();
                    }
                };
                LayoutStudio();
            }
            void Restyle(Palette previous) {
                var map=previous.Replacement(Appearance.Current);
                Appearance.Update(this,map);
                Appearance.Update(popup,map);
                RefreshPage();
            }
            protected override void OnShown(EventArgs e) {
                Render(); Refresh(); timer.Start(); Activate(); base.OnShown(e);
            }
            protected override void OnResize(EventArgs e) {
                base.OnResize(e);
                if(ready && WindowState!=FormWindowState.Minimized) LayoutStudio();
            }
            protected override void WndProc(ref Message m) {
                if(ready && m.Msg==0x001A)Appearance.Refresh();
                if(ready && m.Msg==0x02E0) {
                    var r=(Rect)Marshal.PtrToStructure(m.LParam,typeof(Rect));
                    ScaleFor((int)(m.WParam.ToInt64()&0xffff));
                    if(WindowState==FormWindowState.Normal) Bounds=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
                    LayoutStudio(); return;
                }
                base.WndProc(ref m);
            }
            void LayoutStudio() {
                int w=ClientSize.Width,h=ClientSize.Height;
                int side=U(w<U(1150)?218:244),pad=U(w<U(1100)?12:22),x=side+pad,body=w-x-pad;
                int line=Math.Min(U(49),Math.Max(U(34),(h-U(280))/7));
                rail.SetBounds(0,0,side,h);
                bool narrow=side<U(230);
                int mark=U(narrow?38:42),label=U(narrow?62:71);
                logo.SetBounds(U(narrow?14:17),U(34)-mark/2,mark,mark);
                brand.Font=Face(narrow?18:20,FontStyle.Bold);
                brand.SetBounds(label,U(6),side-label-U(5),U(29));
                int tagWidth=TextRenderer.MeasureText(version.Text,version.Font,Size.Empty,TextFormatFlags.NoPadding).Width+U(35);
                version.SetBounds(label+U(2),U(36),Math.Min(tagWidth,side-label-U(8)),U(23));
                quickUpdate.Font=metaFont;
                quickUpdate.SetBounds(version.Right+U(4),U(36),Math.Min(U(64),side-version.Right-U(7)),U(23));
                int[] order={0,7,1,2,4,3,8};
                for(int i=0;i<order.Length;i++) nav[order[i]].SetBounds(0,U(68)+i*line,side,line);
                nav[5].Font=nav[6].Font=Face(14,FontStyle.Bold);
                nav[5].SetBounds(0,h-line,side/2,line);
                nav[6].SetBounds(side/2,h-line,side-side/2,line);
                if(lastIndex>=0) destination=nav[lastIndex].Top;
                int top=U(74)+order.Length*line,available=h-line-top-U(14);
                targets.RowHeight=Math.Max(36,Math.Min(U(62),available/3));
                int zone=targets.RowHeight*targets.Slots;
                targets.SetBounds(U(9),h-line-zone-U(5),side-U(18),zone);
                targets.Arrange();
                int by=h-U(42);
                status.SetBounds(x,by,body-(accept.Visible?U(182):0),U(38));
                cancel.SetBounds(w-pad-U(172),by,U(81),U(34));
                accept.SetBounds(w-pad-U(82),by,U(81),U(34));
                if(page!=null) page.SetBounds(x,U(16),body,Math.Max(1,by-U(22)));
                if(page==home) LayoutHome();
                if(page==devicesPage) LayoutDevices();
            }
            void Modify(Action action) {
                lock(ui.sync) {
                    if(ui.busy || ui.installing || ui.pendingConfirmation!=null || ui.renaming) return;
                    action(); ui.dirty=true;
                }
                Render();
            }
            void Run(ConsoleKey key,bool ctrl=false) {
                ui.Key(key,'\0',false,ctrl);
                RefreshPage();
            }
            void RefreshPage() { lock(ui.sync) ui.dirty=true; Render(); }
            void OpenProject(string id,string dir) {
                Modify(delegate {
                    DeviceInfo device=ui.FindDevice(id);
                    if(device==null || !device.Selectable) return;
                    openingId=id; openingJob=dir;
                    if(id!=ui.activeId) ui.EnterDevice(device);
                });
            }
            void SwitchTarget(string id) {
                if(id==null) { Run(ConsoleKey.F3); return; }
                Modify(delegate {
                    var d=ui.FindDevice(id);
                    if(d==null) return;
                    if(!d.Selectable || d.Pending) { ui.CloseLink(); transfer=false; ui.OpenDevices(id); return; }
                    if(id==ui.activeId) { if(ui.deviceMenu) ui.FocusDevice(id); return; }
                    returnPage=lastIndex;
                    openingId=id;
                    ui.Send(new UiCommand {Kind="Switch",DeviceId=id,Mode=d.Local?0:1});
                });
            }
            void ShowFeedback() {
                if(ui.renaming || ui.pendingConfirmation!=null || ui.installing) return;
                Form owner=popup.Visible?popup:(Form)this;
                Control focus=owner.ActiveControl;
                using(var dialog=new FeedbackDialog(ui.version,scale)) dialog.ShowDialog(owner);
                if(!owner.IsDisposed && owner.Visible && owner.WindowState!=FormWindowState.Minimized) {
                    owner.Activate();
                    if(focus!=null && focus.CanFocus) focus.Focus();
                }
            }
            void ShowKeys() { OpenSettings(preferences.OpenKeys); }
            void ShowSettings() { OpenSettings(null); }
            void OpenSettings(Action select) {
                if(ui.renaming || ui.pendingConfirmation!=null || ui.installing) return;
                if(select!=null) select();
                else if(!popup.Visible) preferences.OpenIntro();
                preferences.Sync();
                popupStatus.Text="";
                if(!popup.Visible) {
                    var area=Screen.FromControl(this).WorkingArea;
                    popup.Location=new Point(area.Left+(area.Width-popup.Width)/2,area.Top+(area.Height-popup.Height)/2);
                    popup.Show(this);
                } else popup.Activate();
            }
            void Navigate(int index) {
                if(index==5) { ShowSettings(); return; }
                if(index==6) { ShowFeedback(); return; }
                Modify(delegate {
                    ui.CloseLink(); ui.deviceMenu=ui.settings=false;
                    if(index!=8)copiedOffer="";
                    if(!ui.busy)ui.notice="";
                    transfer=index==2;flowOpen=index==7;teamOpen=index==8;
                    if(teamOpen){teamTab=OverviewTab;return;}
                    if(flowOpen){if(flows.Controls.Count==0)GuardFlow(()=>FlowHome(-1));return;}
                    if(index==3) ui.OpenDevices(ui.activeId);
                    else if(!transfer) ui.ActivateTab(index==0?View.Workspace:index==1?View.Progress:View.Archive);
                });
            }
            public void Render() {
                if(!ready || rendering || IsDisposed) return;
                rendering=true;
                try {
                    lock(ui.sync) {
                        ui.ExpireSample();
                        if(copiedOffer!="" && (ui.offerRequest!=copiedOffer ||
                            ui.offerResult!="" && DateTime.UtcNow>=ui.offerResultUntil)){
                            copiedOffer="";ui.dirty=true;
                        }
                        // The local CPU sampler also runs while a peer is the active target.
                        long now=Stopwatch.GetTimestamp();
                        if(ui.dirty || now-lastMeterCheck>=Stopwatch.Frequency) {
                            int slots=targets.Slots;
                            targets.Bind(ui);
                            if(slots!=targets.Slots) LayoutStudio();
                            lastMeterCheck=now;
                        }
                        if(!ui.dirty && page!=null) return;
                        ui.dirty=false;
                        if(openingId!=null && !ui.busy) {
                            if(openingId==ui.activeId) {
                                if(returnPage==8) teamOpen=true;
                                else if(returnPage==7) flowOpen=true;
                                else if(returnPage==3) ui.OpenDevices(ui.activeId);
                                else if(returnPage!=2) {
                                    flowOpen=teamOpen=false;
                                    ui.Page(returnPage==0?View.Workspace:returnPage==4?View.Archive:View.Progress);
                                    if(openingJob!=null) ui.SelectJob(openingJob);
                                }
                            }
                            returnPage=-1; openingId=openingJob=null;
                        }
                        if(ui.settings) { ui.settings=false; BeginInvoke(new Action(ShowSettings)); }
                        int index=ui.deviceMenu||ui.linkPage?3:teamOpen?8:flowOpen?7:transfer?2:ui.inArchive?4:ui.monitor?1:0;
                        var tv=ui.teamData.Child("View");
                        string railTitle=ui.teamData.Text("Title").Length>0?ui.teamData.Text("Title"):tv.Text("Name").Length>0?tv.Text("Name"):"团队模式";
                        if(nav[8].Text!=railTitle){
                            nav[8].AccessibleName=nav[8].Text=railTitle;
                            teamHints.SetToolTip(nav[8],railTitle);
                        }
                        Control nextPage=index==8||index==1&&TeamProgress()?(Control)teamPane:index==7?(Control)flows:index==3?(Control)devicesPage:
                            index==2?(Control)transfers:index==0?(Control)home:jobs;

                        bool confirm=ui.pendingConfirmation!=null;
                        bool layout=accept.Visible!=confirm;
                        if(page!=nextPage) {
                            SuspendLayout();
                            var previous=page;
                            page=nextPage;
                            LayoutStudio();
                            page.BringToFront();
                            page.Visible=true;
                            if(previous!=null)previous.Visible=false;
                            ResumeLayout(false);
                        }
                        destination=nav[index].Top;
                        if(band!=destination) MoveIndicator();
                        if(lastIndex!=index) {
                            for(int i=0;i<nav.Length;i++) if(nav[i].Selected!=(i==index)) {
                                nav[i].Selected=i==index; nav[i].Invalidate();
                            }
                            lastIndex=index;
                        }
                        quickUpdate.Visible=ui.updateVersion.Length>0||Yes(TV,"Controller")||TV.Text("Name")!=""&&!Yes(TV,"Center")&&ui.activeId!="local";
                        nav[5].UpdateAvailable=ui.updateVersion.Length>0;
                        nav[3].Text=names[3]+(ui.pendingCount==0?"":"  "+ui.pendingCount);
                        accept.Visible=cancel.Visible=confirm;
                        page.Enabled=!confirm && !ui.installing && !ui.restoringDevice;
                        rail.Enabled=!confirm && !ui.renaming && !ui.installing && !ui.restoringDevice;
                        status.ForeColor=confirm?Danger:Slate;
                        string teamResult=index==8 && copiedOffer!=""?ui.OfferResult(copiedOffer):"";
                        status.Text=confirm?ui.prompt.Replace(" Y ","").Replace(" / 其他键取消",""):
                            teamResult!=""&&!ui.busy?teamResult:
                            ui.notice.Length>0?ui.notice.Replace("   U 撤销","").Replace("后按 F5","后刷新").Replace("按 F3","选择添加设备").Replace("再按 F4","再选择线路").Replace("按 D 下载","下载").Replace("空格选中当前行","选择模型"):ui.confirmation.Length>0?ui.confirmation.Replace("    P 查看进度","") :
                            ui.linkPct>=0?ui.linkNote+"   "+ui.linkPct+"%":ui.restoringDevice?"正在恢复计算目标…":
                            index==0?(ui.remote?"远程工作区    "+ui.Active.Name:"模型目录    "+ui.ModelsPath):"";
                        if(layout) LayoutStudio();
                        if(page==teamPane) BindTeam(index==1);
                        else if(page==home) BindHome();
                        else if(page==jobs) jobs.Sync();
                        else if(page==devicesPage) BindDevices();
                        if(popup.Visible) {
                            preferences.Sync();
                            if(popupStatus.Text!=preferences.Status) popupStatus.Text=preferences.Status;
                        }
                    }
                    if(page==transfers || transfers.NeedsSync) transfers.Sync();
                } finally { rendering=false; }
            }
            protected override void Dispose(bool disposing) {
                if(disposing) {
                    Appearance.Changed-=Restyle;
                    ready=false;
                    foreach(var e in engines)e.Command("exit");
                    timer.Dispose(); popup.Dispose(); DisposeTray();
                    if(appIcon!=null) appIcon.Dispose();
                    if(logo.Image!=null) logo.Image.Dispose();
                }
                base.Dispose(disposing);
                if(disposing) { foreach(var font in fonts.Values) font.Dispose(); fonts.Clear(); }
            }
        }

        Thread windowThread;
        public bool StartWindow() {
            bool opened = false;
            using (var started = new ManualResetEvent(false)) {
                windowThread = new Thread(delegate() {
                    try {
                        try { SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
                        // Keep independently launched desktops separate on the taskbar.
                        SetCurrentProcessExplicitAppUserModelID("MeaningInfinite.ComsolHub.Session"+Guid.NewGuid().ToString("N"));
                        Application.EnableVisualStyles();
                        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException,true);
                        var screen = Screen.FromPoint(System.Windows.Forms.Cursor.Position);
                        using (var view = new Window(this,screen)) {
                            view.Shown += delegate { opened = true; started.Set(); };
                            Application.Run(view);
                        }
                    } catch (Exception ex) {
                        if (opened) commands.Add(new UiCommand { Kind="Error", JobDir=ex.Message });
                    } finally {
                        if (!opened) started.Set();
                    }
                }) { IsBackground = true };
                windowThread.SetApartmentState(ApartmentState.STA);
                windowThread.Start();
                started.WaitOne();
            }
            if (!opened) return false;
            sampler = new Thread(SampleLoop) { IsBackground = true };
            sampler.Start();
            return true;
        }
        partial void CloseWindow() { if (windowThread != null) windowThread.Join(); }
    }
}
