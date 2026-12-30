namespace ComsolCli {
    using System;
    using System.Drawing;
    using System.Windows.Forms;

    public sealed partial class Terminal {
        // Win32 owner-drawn ListBox erases its client area before WM_DRAWITEM. Use one
        // buffered surface for the viewport and a native scrollbar for long queues.
        sealed class JobViewport : System.Windows.Forms.Panel {
            readonly VScrollBar scroll=new VScrollBar { Dock=DockStyle.Right };
            public DrawItemEventHandler DrawRow;
            public Action<int> SelectRow;
            string[] stamps=new string[0];
            int cursor=-1;
            int itemHeight=50;
            public int ItemHeight { get {return itemHeight;} set {itemHeight=value; SetRange(); Invalidate();} }
            readonly WheelMotion motion;
            int First {get{return scroll.Value/ItemHeight;}}
            int End {get{return Math.Min(stamps.Length,(scroll.Value+Height+ItemHeight-1)/ItemHeight);}}
            public JobViewport() {
                BackColor=Snow;
                DoubleBuffered=ResizeRedraw=true;
                motion=new WheelMotion(this,delegate(int dy){return WheelMotion.Shift(scroll,dy);});
                scroll.Scroll+=delegate { motion.Stop(); };
                scroll.ValueChanged+=delegate { Invalidate(); };
                Controls.Add(scroll);
                Cursor=Cursors.Hand;
                Resize+=delegate { SetRange(); };
            }
            void SetRange() {
                int total=stamps.Length*ItemHeight;
                scroll.Maximum=Math.Max(0,total-1);
                scroll.LargeChange=Math.Max(1,Height);
                scroll.SmallChange=ItemHeight;
                scroll.Visible=total>Height;
                scroll.Value=Math.Min(scroll.Value,Math.Max(0,total-Height));
            }
            public void Bind(string[] next,int selected) {
                bool reset=next.Length!=stamps.Length;
                var before=stamps; stamps=next;
                if(reset) SetRange();
                if(cursor!=selected && selected>=0) {
                    motion.Stop();
                    int top=selected*ItemHeight;
                    if(top<scroll.Value)scroll.Value=top;
                    else if(top+ItemHeight>scroll.Value+Height)scroll.Value=Math.Max(0,top+ItemHeight-Height);
                }
                cursor=selected;
                if(reset) { Invalidate(); return; }
                for(int i=First;i<End;i++)
                    if(stamps[i]!=before[i]) Invalidate(new Rectangle(0,i*ItemHeight-scroll.Value,Width,ItemHeight));
            }
            protected override void OnMouseWheel(MouseEventArgs e) {
                motion.Wheel(e.Delta,Math.Min(ItemHeight,Math.Max(24,Font.Height*2)),Height);
            }
            protected override void OnMouseDown(MouseEventArgs e) {
                motion.Stop(); int index=(scroll.Value+e.Y)/ItemHeight;
                if(e.Button==MouseButtons.Left && index<stamps.Length && e.Clicks==1) SelectRow(index);
            }
            protected override void OnPaint(PaintEventArgs e) {
                int right=Width-(scroll.Visible?scroll.Width:0);
                for(int i=First;i<End;i++) {
                    var r=new Rectangle(0,i*ItemHeight-scroll.Value,right,ItemHeight);
                    if(r.IntersectsWith(e.ClipRectangle))
                        DrawRow(this,new DrawItemEventArgs(e.Graphics,Font,r,i,DrawItemState.Default));
                }
            }
        }

        internal sealed class JobsPage : UserControl {
            readonly Terminal ui;
            readonly Action refresh;
            readonly Label summary = new Label();
            readonly EmptyState empty=new EmptyState();
            readonly TextBox detail = new TextBox();
            readonly JobViewport list = new JobViewport();
            readonly StudioPanel metrics=new StudioPanel {BackColor=Paper};
            readonly string[] captions={"运行中","排队","已完成","失败","已终止","累计提交"};
            int[] values=new int[6];
            Font number,emphasis;
            readonly Button history, all, reload, restore, archive, kill, undo, dismiss, download, open;
            readonly ToolTip tip = new ToolTip();

            DeviceView device;
            ChoiceList files;
            UiJob[] jobs;
            bool past, updating;
            string[] cpu;
            int selected;

            internal JobsPage(Terminal ui, Action refresh) {
                this.ui = ui;
                this.refresh = refresh;
                DoubleBuffered=true;
                metrics.Paint+=PaintMetrics;
                BackColor = Snow;
                ForeColor = Navy;
                summary.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
                summary.AutoEllipsis = true;
                detail.ForeColor = empty.ForeColor = Slate;
                detail.ReadOnly = detail.Multiline = true;
                detail.ScrollBars = ScrollBars.Vertical;
                detail.BackColor = BackColor;
                detail.BorderStyle=BorderStyle.None;
                list.DrawRow=PaintRow;
                list.SelectRow=delegate(int index){ Choose(index,files!=null); };
                history = Command("历史记录",ConsoleKey.H,false);
                all = Command("全选",ConsoleKey.A,false);
                reload = Command("刷新",ConsoleKey.F5,false);
                restore = Command("恢复到工作区",ConsoleKey.Enter,true);
                archive = Command("归档源模型",ConsoleKey.R,true);
                kill = Command("终止作业",ConsoleKey.K,false);
                kill.ForeColor = Danger;
                undo = Command("撤销移除",ConsoleKey.U,false);
                dismiss = Command("移除",ConsoleKey.Delete,false);
                download = Command("下载结果",ConsoleKey.D,true);
                open = Command("打开目录",ConsoleKey.O,false);
                Controls.AddRange(new Control[]{metrics,summary,empty,list,detail});
                Resize += delegate { Arrange(); };
                VisibleChanged += delegate { if (Visible) Arrange(); };
            }

            protected override void Dispose(bool disposing) {
                if (disposing) { tip.Dispose(); }
                base.Dispose(disposing);
            }

            public void Typography(Font title,Font body) {
                number=title; emphasis=body;
                metrics.Invalidate();
            }
            void PaintMetrics(object sender,PaintEventArgs e) {
                if(number==null) return;
                Color[] accents={Ocean,Warning,Jade,Danger,Slate,Navy};
                int cell=metrics.Width/6;
                for(int i=0;i<6;i++) {
                    int x=i*cell,w=cell-6,h=metrics.Height;
                    DrawSurface(e.Graphics,Snow,x,0,w,h,9,Stroke);
                    using(var brush=new SolidBrush(accents[i])) e.Graphics.FillRectangle(brush,x+1,h/4,3,h/2);
                    WriteLine(e.Graphics,captions[i],emphasis??Font,Navy,new Rectangle(x+14,6,w-20,h*4/10));
                    WriteLine(e.Graphics,values[i]<0?"—":values[i].ToString(),number,accents[i],
                        new Rectangle(x+14,h*4/10,w-20,h*6/10));
                }
            }

            Button Command(string caption, ConsoleKey key, bool primary) {
                var b = new SoftButton { Text = caption, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                    ForeColor = primary ? OnAccent : Navy, BackColor = primary ? Ocean : MutedFill };
                b.FlatAppearance.BorderSize = 0;
                b.FlatAppearance.MouseOverBackColor=primary?AccentHover:Ice;
                b.Click += delegate {
                    lock (ui.sync) {
                        if (CurrentView()) ui.Key(key,'\0',false,false);
                    }
                    refresh();
                };
                Controls.Add(b);
                return b;
            }

            // Recheck identity when a snapshot arrived between painting and clicking.
            bool CurrentView() {
                if (device != ui.workspace || ui.pendingConfirmation != null || ui.busy || ui.installing ||
                    ui.restoringDevice || ui.settings || ui.deviceMenu) return false;
                if (files != null) return ui.inArchive && files == device.archived;
                if (!ui.monitor || past != device.history) return false;
                if (past) return jobs == device.records;
                return selected < 0 ? device.jobs.Length == 0 : selected == device.job &&
                    selected < device.jobs.Length && jobs[selected].Dir == device.jobs[selected].Dir;
            }

            void Choose(int i, bool toggle) {
                if (updating || i < 0) return;
                lock (ui.sync) {
                    if (CurrentView()) {
                        if (files != null) {
                            files.Page(i - files.Index);
                            if (toggle) ui.Key(ConsoleKey.Spacebar,' ',false,false);
                        } else if (past) device.record = i;
                        else if (i < device.jobs.Length && device.jobs[i].Dir == jobs[i].Dir) device.job = i;
                    }
                }
                refresh();
            }

            public void Sync() {
                lock (ui.sync) {
                    SuspendLayout();
                    updating = true;
                    try { UpdatePage(); }
                    finally { updating = false; ResumeLayout(false); }
                }
            }

            void UpdatePage() {
                device = ui.workspace;
                files = ui.inArchive ? device.archived : null;
                past = files == null && device.history;
                jobs = past ? device.records : device.jobs;
                int count = files == null ? jobs.Length : files.Items.Length;
                selected = count == 0 ? -1 : files != null ? files.Index : past ? device.record : device.job;
                UiJob row = selected < 0 || files != null ? null : jobs[selected];
                bool live = files == null && !past, local = live && !ui.remote && row != null;
                metrics.Visible=live;
                history.Visible = files == null;
                history.Text = past ? "返回进度" : "历史记录" + (device.totalEnded >= 0 ? "  " + device.totalEnded : "");
                all.Visible = reload.Visible = restore.Visible = files != null;
                all.Enabled = count > 0;
                all.Text = files != null && files.HasMarks && files.Count == count ? "取消全选" : "全选";
                restore.Enabled = files != null && files.Count > 0 && !ui.remote;
                undo.Visible = live && device.undoDir != null;
                dismiss.Visible = live && row != null && row.CanDismiss && !row.MonitorOnly;
                kill.Visible = local && row.Status == "running";
                archive.Visible = local && row.CanArchive;
                open.Visible = download.Visible = live && ui.remote && row != null && !row.MonitorOnly && row.Status == "done";
                string info = row == null ? "" : row.Name + "    " + row.When + "    " + row.Detail;
                if (row != null && row.MonitorOnly) info = "只读 · 请在计算端发送结果文件夹    " + info;
                if (files != null) {
                    summary.Text = "共 " + count + " 个模型     已选 " + files.Count + (files.Numbers.Length>0?"     编号 "+files.Numbers:"");
                    info = selected < 0 ? "" : "archive/" + files.Items[selected];
                    empty.Describe("暂无归档模型","归档的模型会显示在这里。","\uE7B8");
                } else if (past) {
                    summary.Text = "历史记录    " + count + " 项";
                    empty.Describe("暂无历史记录","作业结束后，可在这里查看运行记录。","\uE81C");
                } else {
                    int running = 0, pending = 0, done = 0, failed = 0, stopped = 0;
                    cpu = new string[count];
                    for (int i = 0; i < count; ++i) {
                        cpu[i] = ui.JobCpu(jobs[i]);
                        switch (jobs[i].Status) {
                            case "running": running++; break;
                            case "pending": pending++; break;
                            case "done": done++; break;
                            case "failed": failed++; break;
                            default: stopped++; break;
                        }
                    }
                    string loads = "";
                    foreach (CpuGroup g in device.layout)
                        loads += "G" + g.Id + "  " + g.Count + " 核  " + ui.Usage(g.Id) + "      ";
                    int[] updated={running,pending,done,failed,stopped,device.totalSubmitted};
                    for(int i=0;i<values.Length;i++) if(values[i]!=updated[i]) {
                        values=updated; metrics.Invalidate(); break;
                    }
                    summary.Text=loads+"采样  "+device.sampledAt;
                    if(device.submittedDir!=null)empty.Describe("正在读取进度","等待计算端回传作业状态。","\uE895");
                    else if(ui.remote)empty.Describe("暂无远程作业","请确认计算端已共享进度，或在工作区提交作业。","\uE7F8");
                    else empty.Describe("当前没有作业","在「作业提交」选择模型并提交，即可在这里查看进度。","\uE9D2");
                }
                if (detail.Text != info) detail.Text = info;
                if (ui.busy) empty.Describe("正在读取数据","","\uE895");
                if(tip.GetToolTip(summary)!=summary.Text) tip.SetToolTip(summary,summary.Text);
                list.Visible = count > 0;
                empty.Visible = count == 0;
                list.Enabled = !ui.busy;
                Arrange();
                var stamps=new string[count];
                for(int i=0;i<count;i++) {
                    string tag=(i==selected?"selected":"")+i;
                    if(files!=null) stamps[i]=tag+files.Marked(i)+files.Items[i];
                    else {
                        UiJob j=jobs[i];
                        stamps[i]=String.Join("|",tag,j.Dir,j.Status,j.Stage,j.Name,j.When,j.Detail,j.Pct,
                            j.Elapsed,j.Eta,j.RoughEta,j.Export,past?"history":cpu[i],Due(j.At,j.Eta));
                    }
                }
                list.Bind(stamps,selected);
            }

            void Arrange() {
                int h = Font.Height + 15, right = ClientSize.Width - 6;
                int bar=files==null && !past?Font.Height*9/2:0;
                metrics.SetBounds(0,0,ClientSize.Width,bar);
                foreach (Button b in new[]{history,reload,all}) {
                    if (!b.Visible) continue;
                    int w = TextRenderer.MeasureText(b.Text,Font).Width + 24;
                    b.SetBounds(right - w,bar+6,w,h);
                    right -= w + 8;
                }
                int top=bar+h+18;
                summary.SetBounds(10,bar,Math.Max(1,right-10),top-bar);
                int bottom = ClientSize.Height - 6;
                right = ClientSize.Width - 6;
                bool actions = false;
                foreach (Button b in new[]{restore,archive,kill,download,open,dismiss,undo}) {
                    if (!b.Visible) continue;
                    actions = true;
                    int w = TextRenderer.MeasureText(b.Text,Font).Width + 24;
                    b.SetBounds(right - w,bottom - h,w,h);
                    right -= w + 8;
                }
                if (actions) bottom -= h + 8;
                int details = (ClientSize.Height < 310 ? 1 : 2) * Font.Height + 4;
                detail.SetBounds(10,bottom - details,Math.Max(1,ClientSize.Width - 20),details);
                int height = files != null ? Font.Height + 20 : past ? Font.Height + 28 : 2 * Font.Height + 32;
                if (list.ItemHeight != height) list.ItemHeight = height;
                list.SetBounds(0,top,ClientSize.Width,Math.Max(1,detail.Top - top - 8));
                ui.recordCount=ui.cards=ui.rows=Math.Max(1,list.Height/height);
                empty.Bounds = list.Bounds;
            }

            void PaintRow(object sender, DrawItemEventArgs e) {
                if (e.Index < 0 || device == null) return;
                Rectangle r = e.Bounds;
                bool focus = e.Index == selected;
                using (var fill = new SolidBrush(focus ? Ice : Snow))
                    e.Graphics.FillRectangle(fill,r);
                if (focus) using (var brush = new SolidBrush(Ocean)) e.Graphics.FillRectangle(brush,r.X,r.Y,3,r.Height);
                using(var divider=new Pen(Stroke))e.Graphics.DrawLine(divider,r.Left,r.Bottom - 1,r.Right,r.Bottom - 1);
                if (files != null) {
                    if (e.Index >= files.Items.Length) return;
                    bool marked=files.Marked(e.Index);
                    int side=Math.Min(22,Math.Max(14,Font.Height*3/4)),x=14,top=r.Y+(r.Height-side)/2;
                    DrawSurface(e.Graphics,marked?Ocean:Snow,x,top,side,side,3,marked?Ocean:Slate);
                    if(marked)using(var pen=new Pen(OnAccent,Math.Max(2,side/8)))
                        e.Graphics.DrawLines(pen,new[]{new Point(x+side/5,top+side/2),new Point(x+side*2/5,top+side*7/10),new Point(x+side*4/5,top+side/4)});
                    Write(e,files.Items[e.Index],42,0,r.Width - 52,r.Height,ForeColor);
                    return;
                }
                if (e.Index >= jobs.Length) return;
                var j = jobs[e.Index];
                Color accent = j.Status == "failed" ? Danger : j.Status == "done" ? Jade : j.Status == "running" ? Ocean : j.Status == "pending" ? Warning : Slate;
                int header = past ? r.Height : Font.Height + 12;
                int tag = Font.Height * 5;
                string tail = past ? j.When + "   " + Duration(j.Elapsed) : cpu[e.Index];
                int width = Math.Min(r.Width / 3,TextRenderer.MeasureText(tail,Font).Width + 12);
                Write(e,j.Stage,14,0,tag,header,accent);
                WriteLine(e.Graphics,j.Name,emphasis??Font,Navy,new Rectangle(16+tag,r.Y,r.Width-width-tag-24,header));
                Write(e,tail,r.Width - width,0,width - 6,header,Slate);
                if (past) return;
                if (j.Status != "running") {
                    Write(e,j.When + "    " + (j.Elapsed >= 0 ? Duration(j.Elapsed) + "    " : "") + j.Detail,
                        14,header,r.Width - 24,Font.Height + 6,Slate);
                    return;
                }
                int bar = Math.Max(24,r.Width / 3);
                int y = r.Top + header + Font.Height / 2;
                using (var track = new SolidBrush(Stroke))
                    e.Graphics.FillRectangle(track,16,y,bar,6);
                using (var paint = new SolidBrush(j.Export ? Jade : Ocean))
                    e.Graphics.FillRectangle(paint,16,y,bar * Math.Min(100,Math.Max(0,j.Pct)) / 100,6);
                int valueWidth=Math.Max(60,Font.Height*3);
                Write(e,j.Pct < 0 ? "—" : j.Pct + "%",bar + 24,header,valueWidth,Font.Height + 6,Ocean);
                string clocks = "已用 " + Duration(j.Elapsed) + (j.RoughEta ? "    粗估剩余 " : "    剩余 ") +
                    Duration(j.Eta) + "    " + Due(j.At,j.Eta);
                Write(e,clocks,bar + 24+valueWidth,header,r.Width - bar - 32-valueWidth,Font.Height + 6,Slate);
            }

            void Write(DrawItemEventArgs e,string value,int x,int y,int width,int height,Color color) {
                if (width <= 0 || String.IsNullOrEmpty(value)) return;
                TextRenderer.DrawText(e.Graphics,value,Font,new Rectangle(x,e.Bounds.Y + y,width,height),color,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }
}
