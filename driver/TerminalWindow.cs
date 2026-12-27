// The Windows shell binds controls to device state without generating a console frame.
// No display dependencies are loaded by the scheduler or the console-only client.
namespace ComsolCli
{
    using System.Drawing;
    using System.IO;
    using System.Windows.Forms;

    public sealed partial class Terminal
    {
        // Loading the ICO into memory lets the updater replace it while this window is open.
        byte[] iconData;
        public void LoadIcon(string path) {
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
            readonly Label indicator=new Label {BackColor=Color.FromArgb(87,201,232),Width=4,Height=40};
            int destination;
            void MoveIndicator() {
                int delta=destination-indicator.Top;
                if(!SystemInformation.IsMenuAnimationEnabled) { if(delta!=0) indicator.Top=destination; return; }
                if(delta!=0) indicator.Top+=Math.Abs(delta)<3?delta:(int)(delta*.32);
            }
            readonly StudioPanel rail=new StudioPanel {BackColor=Navy};
            readonly RailButton[] nav=new RailButton[7];
            readonly Label title=Caption("",Navy), brand=Caption("COMSOL",Snow), version=Caption("",Stroke);
            readonly PictureBox logo=new PictureBox {SizeMode=PictureBoxSizeMode.Zoom};
            readonly Label status=Caption("",Slate);
            readonly Button target,accept,cancel;
            readonly SettingsPage preferences;
            readonly TransferPage transfers;
            readonly JobsPage jobs;
            readonly Icon appIcon;
            readonly string[] names={"工作区","作业进度","文件传输","设备管理","模型归档","设置","快捷键"};
            Control page;
            bool transfer,quitting,rendering,ready;
            string openingId,openingJob;
            float scale=1;
            int U(int n) { return (int)Math.Round(n*scale); }
            Font bodyFont,headingFont;
            void ScaleFor(int dpi) {
                float nextScale=Math.Max(1,Math.Min(2.5f,dpi/96f));
                if(bodyFont!=null && nextScale==scale) return;
                scale=nextScale;
                var prior=bodyFont; var head=headingFont;
                bodyFont=new Font("Microsoft YaHei UI",U(14),FontStyle.Regular,GraphicsUnit.Pixel);
                headingFont=new Font("Microsoft YaHei UI",U(21),FontStyle.Bold,GraphicsUnit.Pixel);
                Font=bodyFont; title.Font=headingFont;
                if(prior!=null && !Object.ReferenceEquals(prior,Font)) prior.Dispose();
                if(head!=null && !Object.ReferenceEquals(head,title.Font)) head.Dispose();
                MinimumSize=SizeFromClientSize(new Size(Math.Min(U(985),Screen.FromHandle(Handle).WorkingArea.Width-30),
                    Math.Min(U(605),Screen.FromHandle(Handle).WorkingArea.Height-60)));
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
                target=Tool("",delegate {Run(ConsoleKey.D,true);});
                accept=Tool("确认",delegate {Run(ConsoleKey.Y);},true);
                cancel=Tool("取消",delegate {Run(ConsoleKey.Escape);});
                rail.Controls.AddRange(new Control[]{brand,version,logo,indicator});
                for(int i=0;i<nav.Length;i++) {
                    int n=i;
                    nav[i]=new RailButton(n,names[i],delegate {Navigate(n);});
                    rail.Controls.Add(nav[i]);
                }
                indicator.BringToFront();
                version.Text="控制中台   "+ui.version;
                preferences=new SettingsPage(ui,RefreshPage);
                transfers=new TransferPage(ui,RefreshPage);
                jobs=new JobsPage(ui,RefreshPage);
                BuildHome();
                BuildDevices();
                Controls.AddRange(new Control[]{rail,title,target,status,cancel,accept});
                foreach(var c in new Control[]{home,devicesPage,preferences,transfers,jobs}) {
                    c.Visible=false; Controls.Add(c);
                }
                ready=true;
                WindowState=FormWindowState.Maximized;
                timer.Tick+=delegate {
                    if(ui.stop.WaitOne(0)) { quitting=true; Close(); return; }
                    if(WindowState==FormWindowState.Minimized) return;
                    try {
                        Render();
                        if(page==home) strip.Animate();
                        MoveIndicator();
                    } catch(Exception ex) {
                        timer.Stop();
                        ui.commands.Add(new UiCommand {Kind="Error",JobDir=ex.Message});
                        quitting=true; Close();
                    }
                };
                LayoutStudio();
            }
            protected override void OnShown(EventArgs e) {
                Render(); Refresh(); timer.Start(); Activate(); base.OnShown(e);
            }
            protected override void OnResize(EventArgs e) {
                base.OnResize(e);
                if(ready && WindowState!=FormWindowState.Minimized) LayoutStudio();
            }
            protected override void WndProc(ref Message m) {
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
                int side=U(w<U(1150)?148:175),pad=U(w<U(1100)?14:25),x=side+pad,body=w-x-pad;
                int line=U(46);
                rail.SetBounds(0,0,side,h);
                logo.SetBounds(U(14),U(23),U(34),U(34));
                brand.SetBounds(U(55),U(17),side-U(57),line);
                version.SetBounds(U(15),h-line,side-U(17),line);
                for(int i=0;i<nav.Length;i++)
                    nav[i].SetBounds(0,i<5?U(85)+i*line:h-(8-i)*line,side,line);
                indicator.Height=line;
                foreach(var item in nav) if(item.Selected) destination=item.Top;
                int tw=Math.Min(body/2,U(300));
                title.SetBounds(x,U(13),body-tw,U(43));
                target.SetBounds(w-pad-tw,U(16),tw,U(38));
                int by=h-U(44);
                status.SetBounds(x,by,body-(accept.Visible?U(182):0),U(38));
                cancel.SetBounds(w-pad-U(172),by,U(81),U(34));
                accept.SetBounds(w-pad-U(82),by,U(81),U(34));
                if(page!=null) page.SetBounds(x,U(70),body,Math.Max(1,by-U(78)));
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
            void Navigate(int index) {
                if(index==6) { ShowKeys(); return; }
                Modify(delegate {
                    ui.CloseLink(); ui.deviceMenu=ui.settings=false;
                    transfer=index==2;
                    if(index==3) ui.OpenDevices(ui.activeId);
                    else if(index==5) ui.ToggleSettings();
                    else if(!transfer) ui.ActivateTab(index==0?View.Workspace:index==1?View.Progress:View.Archive);
                });
            }
            public void Render() {
                if(!ready || rendering || IsDisposed) return;
                rendering=true;
                try {
                    lock(ui.sync) {
                        ui.ExpireSample();
                        if(!ui.dirty && page!=null) return;
                        ui.dirty=false;
                        if(openingId!=null && !ui.busy) {
                            if(openingId==ui.activeId) {
                                ui.Page(View.Progress);
                                if(openingJob!=null) ui.SelectJob(openingJob);
                            }
                            openingId=openingJob=null;
                        }
                        int index=ui.deviceMenu||ui.linkPage?3:ui.settings?5:transfer?2:ui.inArchive?4:ui.monitor?1:0;
                        Control nextPage=index==3?(Control)devicesPage:index==5?(Control)preferences:
                            index==2?(Control)transfers:index==0?(Control)home:jobs;
                        destination=nav[index].Top;
                        bool confirm=ui.pendingConfirmation!=null;
                        bool layout=page!=nextPage || accept.Visible!=confirm;
                        if(page!=nextPage) {
                            if(page!=null) page.Visible=false;
                            page=nextPage;
                            page.Visible=true;
                            for(int i=0;i<nav.Length;i++) { nav[i].Selected=i==index; nav[i].Invalidate(); }
                        } else if(index==4 || index==1) {
                            nav[1].Selected=index==1; nav[4].Selected=index==4;
                            nav[1].Invalidate(); nav[4].Invalidate();
                        }
                        title.Text=index==1 && ui.workspace.history?"作业历史":ui.linkPage?ui.ManagedTitle:names[index];
                        target.Text="计算目标    "+ui.Active.Name+"     "+(ui.Active.Selectable?"●":"离线")+"  ▾";
                        target.ForeColor=ui.Active.Selectable?Ocean:Color.Firebrick;
                        nav[5].Text=ui.updateVersion.Length>0?"设置   •":names[5];
                        nav[3].Text=names[3]+(ui.pendingCount==0?"":"  "+ui.pendingCount);
                        accept.Visible=cancel.Visible=confirm;
                        page.Enabled=!confirm && !ui.installing && !ui.restoringDevice;
                        rail.Enabled=target.Enabled=!confirm && !ui.renaming && !ui.installing && !ui.restoringDevice;
                        status.ForeColor=confirm?Color.Firebrick:Slate;
                        status.Text=confirm?ui.prompt.Replace(" Y ","").Replace(" / 其他键取消",""):
                            ui.notice.Length>0?ui.notice.Replace("   U 撤销","").Replace("后按 F5","后刷新").Replace("按 F3","选择添加设备").Replace("再按 F4","再选择线路").Replace("按 D 下载","下载").Replace("空格选中当前行","勾选模型"):ui.confirmation.Length>0?ui.confirmation.Replace("    P 查看进度","") :
                            ui.linkPct>=0?ui.linkNote+"   "+ui.linkPct+"%":ui.restoringDevice?"正在恢复计算目标…":
                            index==0?(ui.remote?"远程工作区    "+ui.Active.Name:"模型目录    "+ui.ModelsPath):"";
                        if(layout) LayoutStudio();
                        if(page==home) BindHome();
                        else if(page==jobs) jobs.Sync();
                        else if(page==devicesPage) BindDevices();
                        else if(page==preferences) preferences.Sync();
                    }
                    if(page==transfers) transfers.Sync();
                } finally { rendering=false; }
            }
            protected override void OnFormClosing(FormClosingEventArgs e) {
                if(quitting || e.CloseReason==CloseReason.WindowsShutDown) return;
                e.Cancel=true;
                lock(ui.sync) if(!ui.busy && !ui.installing) ui.commands.Add(new UiCommand{Kind="Quit"});
            }
            protected override void Dispose(bool disposing) {
                if(disposing) {
                    ready=false;
                    timer.Dispose();
                    if(appIcon!=null) appIcon.Dispose();
                    if(logo.Image!=null) logo.Image.Dispose();
                    if(bodyFont!=null) bodyFont.Dispose();
                    if(headingFont!=null) headingFont.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        Thread windowThread;
        public bool StartWindow() {
            bool opened = false;
            using (var started = new ManualResetEvent(false)) {
                windowThread = new Thread(delegate() {
                    try {
                        try { SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
                        // Use a stable taskbar group instead of the PowerShell host's identity.
                        SetCurrentProcessExplicitAppUserModelID("MeaningInfinite.ComsolTui");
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
