namespace ComsolCli {
    using System;
    using System.Drawing;
    using System.Windows.Forms;
    using System.Windows.Forms.VisualStyles;

    public sealed partial class Terminal {
        internal sealed class JobsPage : UserControl {
            readonly Terminal ui;
            readonly Action refresh;
            readonly Color blue = Color.FromArgb(24,86,158), muted = Color.FromArgb(85,105,130),
                green = Color.FromArgb(12,127,98), red = Color.FromArgb(177,48,48);
            readonly Label summary = new Label(), empty = new Label();
            readonly TextBox detail = new TextBox();
            readonly ListBox list = new ListBox();
            readonly Button history, all, reload, restore, archive, kill, undo, dismiss, download, open;
            readonly ToolTip tip = new ToolTip();
            readonly Font face = new Font("Microsoft YaHei UI",10);
            DeviceView device;
            ChoiceList files;
            UiJob[] jobs;
            bool past, updating;
            string[] cpu;
            int selected;

            internal JobsPage(Terminal ui, Action refresh) {
                this.ui = ui;
                this.refresh = refresh;
                Font = face;
                BackColor = Color.White;
                ForeColor = Color.FromArgb(30,51,76);
                summary.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
                summary.AutoEllipsis = true;
                empty.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
                detail.ForeColor = empty.ForeColor = muted;
                detail.ReadOnly = detail.Multiline = true;
                detail.ScrollBars = ScrollBars.Vertical;
                detail.BackColor = BackColor;
                detail.BorderStyle = list.BorderStyle = BorderStyle.None;
                list.DrawMode = DrawMode.OwnerDrawFixed;
                list.IntegralHeight = false;
                list.DrawItem += PaintRow;
                list.SelectedIndexChanged += delegate { Choose(list.SelectedIndex,false); };
                list.MouseClick += delegate(object sender, MouseEventArgs e) {
                    if (files != null && e.Button == MouseButtons.Left) Choose(list.IndexFromPoint(e.Location),true);
                };
                list.KeyDown += delegate(object sender, KeyEventArgs e) {
                    if (files != null && e.KeyCode == Keys.Space) {
                        e.SuppressKeyPress = true;
                        Choose(list.SelectedIndex,true);
                    }
                };
                history = Command("历史记录",ConsoleKey.H,false);
                all = Command("全选",ConsoleKey.A,false);
                reload = Command("刷新",ConsoleKey.F5,false);
                restore = Command("恢复到工作区",ConsoleKey.Enter,true);
                archive = Command("归档源模型",ConsoleKey.R,true);
                kill = Command("终止作业",ConsoleKey.K,false);
                kill.ForeColor = red;
                undo = Command("撤销移除",ConsoleKey.U,false);
                dismiss = Command("移除",ConsoleKey.Delete,false);
                download = Command("下载结果",ConsoleKey.D,true);
                open = Command("打开目录",ConsoleKey.O,false);
                Controls.AddRange(new Control[]{summary,empty,list,detail});
                Resize += delegate { Arrange(); };
                VisibleChanged += delegate { if (Visible) Arrange(); };
            }

            protected override void Dispose(bool disposing) {
                if (disposing) { face.Dispose(); tip.Dispose(); }
                base.Dispose(disposing);
            }

            Button Command(string caption, ConsoleKey key, bool primary) {
                var b = new Button { Text = caption, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                    ForeColor = primary ? Color.White : blue, BackColor = primary ? blue : Color.FromArgb(235,243,253) };
                b.FlatAppearance.BorderSize = 0;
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
                    updating = true;
                    try { UpdatePage(); }
                    finally { updating = false; }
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
                    empty.Text = "暂无归档模型";
                } else if (past) {
                    summary.Text = "历史记录    " + count + " 项";
                    empty.Text = "暂无历史记录";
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
                    summary.Text = "运行 " + running + "     排队 " + pending + "     完成 " + done +
                        (failed > 0 ? "     失败 " + failed : "") + (stopped > 0 ? "     终止 " + stopped : "") +
                        (device.totalSubmitted >= 0 ? "     累计提交 " + device.totalSubmitted : "") +
                        (loads.Length == 0 ? "" : Environment.NewLine + loads + "采样  " + device.sampledAt);
                    empty.Text = device.submittedDir != null ? "读取进度…" :
                        ui.remote ? "暂无远程作业，请检查计算端是否共享进度" : "当前没有作业";
                }
                if (detail.Text != info) detail.Text = info;
                if (ui.busy) empty.Text = "读取中…";
                tip.SetToolTip(summary,summary.Text);
                list.Visible = count > 0;
                empty.Visible = count == 0;
                list.Enabled = !ui.busy;
                Arrange();
                if (list.Items.Count != count) {
                    list.BeginUpdate();
                    try {
                        while (list.Items.Count > count) list.Items.RemoveAt(list.Items.Count - 1);
                        while (list.Items.Count < count) list.Items.Add(list.Items.Count);
                    } finally { list.EndUpdate(); }
                }
                list.SelectedIndex = selected;
                list.Invalidate();
            }

            void Arrange() {
                int h = Font.Height + 15, right = ClientSize.Width - 6;
                foreach (Button b in new[]{history,reload,all}) {
                    if (!b.Visible) continue;
                    int w = TextRenderer.MeasureText(b.Text,Font).Width + 24;
                    b.SetBounds(right - w,6,w,h);
                    right -= w + 8;
                }
                int top = files != null || past ? h + 18 : 2 * Font.Height + 18;
                summary.SetBounds(8,0,Math.Max(1,right - 8),top);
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
                if (e.Index < 0 || device == null || updating) return;
                Rectangle r = e.Bounds;
                bool focus = e.Index == selected;
                using (var fill = new SolidBrush(focus ? Color.FromArgb(235,244,255) : Color.White))
                    e.Graphics.FillRectangle(fill,r);
                if (focus) using (var brush = new SolidBrush(blue)) e.Graphics.FillRectangle(brush,r.X,r.Y,3,r.Height);
                e.Graphics.DrawLine(Pens.AliceBlue,r.Left,r.Bottom - 1,r.Right,r.Bottom - 1);
                if (files != null) {
                    if (e.Index >= files.Items.Length) return;
                    CheckBoxRenderer.DrawCheckBox(e.Graphics,new Point(14,r.Y + (r.Height - 13) / 2),
                        files.Marked(e.Index) ? CheckBoxState.CheckedNormal : CheckBoxState.UncheckedNormal);
                    Write(e,files.Items[e.Index],42,0,r.Width - 52,r.Height,ForeColor);
                    return;
                }
                if (e.Index >= jobs.Length) return;
                var j = jobs[e.Index];
                Color accent = j.Status == "failed" ? red : j.Status == "done" ? green : j.Status == "running" ? blue : muted;
                int header = past ? r.Height : Font.Height + 12;
                int tag = Font.Height * 4;
                string tail = past ? j.When + "   " + Duration(j.Elapsed) : cpu[e.Index];
                int width = Math.Min(r.Width / 3,TextRenderer.MeasureText(tail,Font).Width + 12);
                Write(e,j.Stage,14,0,tag,header,accent);
                Write(e,j.Name,16 + tag,0,r.Width - width - tag - 24,header,ForeColor);
                Write(e,tail,r.Width - width,0,width - 6,header,muted);
                if (past) return;
                if (j.Status != "running") {
                    Write(e,j.When + "    " + (j.Elapsed >= 0 ? Duration(j.Elapsed) + "    " : "") + j.Detail,
                        14,header,r.Width - 24,Font.Height + 6,muted);
                    return;
                }
                int bar = Math.Max(24,r.Width / 3);
                int y = r.Top + header + Font.Height / 2;
                using (var track = new SolidBrush(Color.FromArgb(210,224,240)))
                    e.Graphics.FillRectangle(track,16,y,bar,6);
                using (var paint = new SolidBrush(j.Export ? green : blue))
                    e.Graphics.FillRectangle(paint,16,y,bar * Math.Min(100,Math.Max(0,j.Pct)) / 100,6);
                Write(e,j.Pct < 0 ? "—" : j.Pct + "%",bar + 24,header,60,Font.Height + 6,blue);
                string clocks = "已用 " + Duration(j.Elapsed) + (j.RoughEta ? "    粗估剩余 " : "    剩余 ") +
                    Duration(j.Eta) + "    " + Due(j.At,j.Eta);
                Write(e,clocks,bar + 84,header,r.Width - bar - 92,Font.Height + 6,muted);
            }

            void Write(DrawItemEventArgs e,string value,int x,int y,int width,int height,Color color) {
                if (width <= 0 || String.IsNullOrEmpty(value)) return;
                TextRenderer.DrawText(e.Graphics,value,Font,new Rectangle(x,e.Bounds.Y + y,width,height),color,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }
}
