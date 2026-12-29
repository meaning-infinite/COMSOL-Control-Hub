namespace ComsolCli {
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.IO;
    using System.Text.RegularExpressions;
    using System.Windows.Forms;

    public sealed partial class Terminal {
        sealed class VersionLink : Button {
            bool hot;
            public VersionLink() {
                DoubleBuffered=ResizeRedraw=true;
                FlatStyle=FlatStyle.Flat;
                Cursor=Cursors.Hand;
                AccessibleRole=AccessibleRole.Link;
                TabStop=false;
            }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot=true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot=false; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;
                g.Clear(Navy);
                int mid=Height/2, x=Width-mid;
                var ink=hot?Snow:Color.FromArgb(168,230,239);
                DrawSurface(g,hot?Color.FromArgb(39,91,122):Color.FromArgb(30,64,91),
                    0,0,Width,Height,mid,Color.Empty);
                WriteLine(g,Text,Font,ink,new Rectangle(mid-1,0,Width-2*mid-4,Height));
                g.SmoothingMode=SmoothingMode.AntiAlias;
                float r=Height*.14f;
                using(var pen=new Pen(ink,Height*.065f)) {
                    pen.LineJoin=LineJoin.Round;
                    g.DrawLines(pen,new[]{new PointF(x-r,mid-r),new PointF(x,mid),new PointF(x-r,mid+r)});
                }
            }
        }

        // One source for the offline log and the API document. Older entries
        // include two-part version numbers and are not in chronological order.
        sealed class ChangeLog : UserControl {
            sealed class Entry {
                public Version Number;
                public string Tag,Date,Body;
                public int Top,Height;
            }
            // The first same-screen terminal shipped in 1.23.0. Native
            // desktop controls replaced the terminal renderer in 4.0.0.
            sealed class Phase {
                public readonly Version First;
                public readonly Button Toggle;
                public int Top=-1;
                public bool Expanded;
                public Phase(string name,string start) {
                    First=new Version(start);
                    Toggle=new SoftButton {Name="toggle"+name,AccessibleName=name+" 阶段",
                        TextAlign=ContentAlignment.MiddleLeft,FlatStyle=FlatStyle.Flat,
                        ForeColor=Ocean,BackColor=Paper,Cursor=Cursors.Hand,Visible=false};
                    Toggle.FlatAppearance.BorderSize=0;
                    Toggle.FlatAppearance.MouseOverBackColor=Ice;
                }
            }
            readonly Phase tui=new Phase("TUI","1.23.0"),cli=new Phase("CLI","1.0");
            readonly List<Entry> visibleRows=new List<Entry>();
            Phase Stage(Entry row) {
                if(row.Number.Major>=4)return null;
                return row.Number>=tui.First?tui:cli;
            }
            readonly List<Entry> entries=new List<Entry>(), rows=new List<Entry>();
            readonly VScrollBar bar=new VScrollBar {Dock=DockStyle.Right};
            readonly WheelMotion motion;
            readonly TextBox query;
            readonly Label count;
            readonly string root,installed;
            Font title,small;
            const TextFormatFlags Wrap=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|
                TextFormatFlags.NoPadding|TextFormatFlags.PreserveGraphicsClipping;
            int U(int n) {return (int)Math.Round(n*Font.Size/14);}
            int BodyWidth {get{return Math.Max(1,ClientSize.Width-bar.Width-U(182));}}
            public ChangeLog(string root,string version,TextBox query,Label count) {
                this.root=root; installed=version; this.query=query; this.count=count;
                Name="changeLog"; AccessibleName="更新日志";
                Dock=DockStyle.Fill; BackColor=Snow; DoubleBuffered=ResizeRedraw=true;
                AutoScaleMode=AutoScaleMode.None;
                motion=new WheelMotion(this,delegate(int dy){return WheelMotion.Shift(bar,dy);});
                foreach(var phase in new[]{tui,cli}) {
                    var group=phase;
                    group.Toggle.Click+=delegate {
                        motion.Stop();
                        group.Expanded=!group.Expanded;
                        MeasureRows();
                    };
                    Controls.Add(group.Toggle);
                }
                bar.ValueChanged+=delegate {PositionHeaders();Invalidate();};
                bar.Scroll+=delegate {motion.Stop();};
                Controls.Add(bar);
                query.TextChanged+=delegate {Filter();};
                query.KeyDown+=delegate(object sender,KeyEventArgs e) {
                    if(e.KeyCode==Keys.PageUp || e.KeyCode==Keys.PageDown) {
                        e.SuppressKeyPress=true;
                        motion.Add((e.KeyCode==Keys.PageDown?1:-1)*bar.LargeChange);
                    }
                };
                FontChanged+=delegate {MeasureRows();};
                Resize+=delegate {MeasureRows();};
                VisibleChanged+=delegate {if(Visible)MeasureRows();};
            }
            public void LoadEntries() {
                if(entries.Count>0)return;
                try {
                    bool section=false;
                    foreach(var line in File.ReadLines(Path.Combine(root,"docs","API.md"))) {
                        if(line.StartsWith("## ")) {
                            if(section)break;
                            section=line.Contains("变更记录");
                        }
                        if(!section || !line.StartsWith("| v"))continue;
                        string[] cells=line.Trim('|').Split(new[]{'|'},3);
                        Version number;
                        if(cells.Length!=3 || !Version.TryParse(cells[0].Trim().Substring(1),out number))continue;
                        entries.Add(new Entry {Number=number,Tag=cells[0].Trim(),Date=cells[1].Trim(),
                            Body=Regex.Replace(cells[2].Trim(),@"\[(.*?)\]\([^)]+\)","$1").Replace("`","").Replace("**","").Replace(@"\|","|")});
                    }
                    entries.Sort(delegate(Entry a,Entry b){return b.Number.CompareTo(a.Number);});
                } catch(IOException) {entries.Clear();}
                  catch(UnauthorizedAccessException) {entries.Clear();}
                Filter();
            }
            public void ResetView() {
                motion.Stop();
                query.Clear();
                bar.Value=0;
            }
            void Filter() {
                motion.Stop();
                bar.Value=0; rows.Clear();
                string key=query.Text.Trim();
                foreach(var row in entries)
                    if((row.Tag+" "+row.Date+" "+row.Body).IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0)rows.Add(row);
                count.Text=key.Length==0?"共 "+entries.Count+" 个版本":"匹配 "+rows.Count+" / "+entries.Count+" 个版本";
                MeasureRows();
            }
            void PositionHeaders() {
                foreach(var phase in new[]{tui,cli}) {
                    int y=phase.Top-bar.Value;
                    bool show=phase.Top>=0 && y<Height && y+U(50)>0;
                    if(show)phase.Toggle.SetBounds(U(12),y+U(4),Math.Max(1,Width-bar.Width-U(24)),U(42));
                    phase.Toggle.Visible=show;
                }
            }
            void MeasureRows() {
                if(!Visible || Width<100)return;
                if(title==null || title.Size!=U(17)) {
                    ReleaseFonts();
                    title=new Font(Font.FontFamily,U(17),FontStyle.Bold,GraphicsUnit.Pixel);
                    small=new Font(Font.FontFamily,U(12),GraphicsUnit.Pixel);
                }
                int y=0;
                tui.Top=cli.Top=-1;
                bool searching=query.Text.Trim().Length>0;
                visibleRows.Clear();
                foreach(var row in rows) {
                    var phase=searching?null:Stage(row);
                    if(phase!=null) {
                        if(phase.Top<0) {
                            phase.Top=y;
                            var group=rows.FindAll(item=>Stage(item)==phase);
                            string range=group[group.Count-1].Tag+" – "+group[0].Tag;
                            phase.Toggle.Text=(phase.Expanded?"    −    ":"    ＋   ")+phase.Toggle.AccessibleName+
                                "      "+range+"      ·      "+group.Count+" 个版本";
                            phase.Toggle.AccessibleDescription=phase.Expanded?"收起":"展开";
                            y+=U(50);
                        }
                        if(!phase.Expanded)continue;
                    }
                    visibleRows.Add(row);
                    row.Top=y;
                    int h=TextRenderer.MeasureText(row.Body,Font,new Size(BodyWidth,0),Wrap).Height;
                    row.Height=Math.Max(U(82),h+U(row.Tag==installed?56:34));
                    y+=row.Height;
                }
                bar.Maximum=Math.Max(0,y-1);
                bar.LargeChange=Math.Max(1,Height);
                bar.SmallChange=Math.Max(1,Font.Height);
                bar.Value=Math.Min(bar.Value,Math.Max(0,y-Height));
                bar.Visible=y>Height;
                PositionHeaders();
                Invalidate();
            }
            protected override void OnMouseWheel(MouseEventArgs e) {
                motion.Wheel(e.Delta,Font.Height,Height);
                if(e is HandledMouseEventArgs)((HandledMouseEventArgs)e).Handled=true;
            }
            protected override bool ProcessCmdKey(ref Message msg,Keys key) {
                if(key==Keys.PageUp || key==Keys.PageDown || key==Keys.Up || key==Keys.Down) {
                    int step=key==Keys.Up||key==Keys.Down?bar.SmallChange:bar.LargeChange;
                    motion.Add(key==Keys.Up||key==Keys.PageUp?-step:step);
                    return true;
                }
                return base.ProcessCmdKey(ref msg,key);
            }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;
                if(rows.Count==0) {
                    TextRenderer.DrawText(g,entries.Count==0?"未能读取安装目录中的 docs/API.md":"没有匹配的更新，请换个关键词。",
                        Font,ClientRectangle,Slate,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                    return;
                }
                int axis=U(133), x=U(158);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var line=new Pen(Stroke,Math.Max(1,U(1)))) {
                    g.DrawLine(line,0,0,Width,0);
                    for(int i=0;i<visibleRows.Count;i++) {
                        var row=visibleRows[i];
                        int y=row.Top-bar.Value;
                        if(y>=Height)break;
                        if(y+row.Height<0)continue;
                        bool current=row.Tag==installed;
                        int center=y+U(28),r=U(current?5:4);
                        if(current)DrawSurface(g,Color.FromArgb(240,247,255),U(6),y+U(4),Width-bar.Width-U(12),row.Height-U(8),U(9),Color.Empty);
                        bool start=i==0 || visibleRows[i-1].Top+visibleRows[i-1].Height!=row.Top;
                        bool end=i==visibleRows.Count-1 || row.Top+row.Height!=visibleRows[i+1].Top;
                        g.DrawLine(line,axis,start?center:y,axis,end?center:y+row.Height);
                        g.FillEllipse(current?Brushes.RoyalBlue:Brushes.White,axis-r,center-r,2*r,2*r);
                        using(var ring=new Pen(current?Ocean:Color.FromArgb(151,177,201),Math.Max(1,U(2))))
                            g.DrawEllipse(ring,axis-r,center-r,2*r,2*r);
                        WriteLine(g,row.Tag,title,current?Ocean:Navy,new Rectangle(U(22),y+U(13),U(103),U(29)));
                        WriteLine(g,row.Date,small,Slate,new Rectangle(U(22),y+U(42),U(106),U(21)));
                        int top=y+U(17);
                        if(current) {
                            WriteLine(g,"当前版本",small,Ocean,new Rectangle(x,top,BodyWidth,U(18)));
                            top+=U(22);
                        }
                        TextRenderer.DrawText(g,row.Body,Font,new Rectangle(x,top,BodyWidth,row.Height-U(20)),Navy,Wrap);
                        if(!current && !end)g.DrawLine(line,x,y+row.Height-1,x+BodyWidth,y+row.Height-1);
                    }
                }
            }
            void ReleaseFonts() {
                if(title!=null)title.Dispose();
                if(small!=null)small.Dispose();
            }
            protected override void Dispose(bool disposing) {
                if(disposing)ReleaseFonts();
                base.Dispose(disposing);
            }
        }
    }
}
