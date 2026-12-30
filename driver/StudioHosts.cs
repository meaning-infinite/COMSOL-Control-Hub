namespace ComsolCli
{
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Windows.Forms;

    public sealed partial class Terminal
    {
        // Presentation only. Scheduling and agent calls still require fresh samples.
        sealed class MeterSample {
            public int[] Groups,Percent;
            public long Tick;
            public bool Stale;
        }
        readonly Dictionary<string,MeterSample> meterSamples=new Dictionary<string,MeterSample>();
        public void ClearHostSample(string id) {
            lock(sync) { if(meterSamples.Remove(id)) dirty=true; }
        }
        public void SetHostSample(string id,int[] groups,int[] percent,int ageMs) {
            if(groups==null || percent==null || groups.Length!=percent.Length || groups.Length==0 ||
                groups.Length>64 || ageMs<0 || ageMs>=4000 || Array.Exists(percent,p=>p<0 || p>100)) return;
            lock(sync) {
                meterSamples[id]=new MeterSample {Groups=(int[])groups.Clone(),Percent=(int[])percent.Clone(),
                    Tick=Stopwatch.GetTimestamp()-ageMs*Stopwatch.Frequency/1000};
                dirty=true;
            }
        }
        MeterSample MeterFor(DeviceInfo d) {
            MeterSample sample;
            meterSamples.TryGetValue(d.Id,out sample);
            if(d.Local) {
                var local=workspaces["local"];
                if(local.sample!=null && (sample==null || sample.Tick!=local.sampleTick) &&
                    local.sample.Length>0 && Array.TrueForAll(local.sample,g=>g.Count>0 && g.Idle>=0 && g.Idle<=g.Count)) {
                    meterSamples[d.Id]=sample=new MeterSample {Tick=local.sampleTick,
                        Groups=Array.ConvertAll(local.sample,g=>(int)g.Id),
                        Percent=Array.ConvertAll(local.sample,g=>(int)Math.Round(100*(1-g.Idle/g.Count),MidpointRounding.AwayFromZero))};
                }
            }
            if(sample==null) return null;
            long elapsed=Stopwatch.GetTimestamp()-sample.Tick;
            if(elapsed>=30*Stopwatch.Frequency) { meterSamples.Remove(d.Id); return null; }
            sample.Stale=!d.Online || elapsed>=4*Stopwatch.Frequency;
            return sample;
        }

        // The two selectors share device identity and scrolling, but have different selection semantics.
        sealed class HostPicker : System.Windows.Forms.Panel {
            sealed class Row {
                public DeviceInfo Device;
                public MeterSample Cpu;
            }
            readonly List<Row> rows=new List<Row>();
            readonly WheelMotion motion;
            readonly VScrollBar bar=new VScrollBar {Dock=DockStyle.Right,SmallChange=1};
            readonly ToolTip tip=new ToolTip {InitialDelay=680,ReshowDelay=560,AutoPopDelay=9000};
            readonly bool compact;
            int hot=-1;
            string active="",focused="",signature="";
            public Action<string> Choose;
            public Action<string,string> Reorder;
            string pressed;
            int drop=-1, origin;
            public Font Heading,Meta;
            public int RowHeight=78;
            public int Slots {get{return Math.Min(3,Math.Max(2,Count));}}
            public int Capacity {get{return Math.Max(1,Math.Min(compact?3:100,Height/RowHeight));}}
            int Count {get{return compact && rows.Count==1?2:rows.Count;}}
            public HostPicker(bool compact) {
                this.compact=compact;
                BackColor=compact?RailFill:Snow;
                DoubleBuffered=ResizeRedraw=true;
                Cursor=Cursors.Hand;
                motion=new WheelMotion(this,delegate(int delta){return WheelMotion.Shift(bar,delta);});
                bar.Scroll+=delegate {motion.Stop();};
                Controls.Add(bar);
                bar.ValueChanged+=delegate { hot=-1; Invalidate(); };
            }
            protected override void Dispose(bool disposing) { if(disposing) tip.Dispose(); base.Dispose(disposing); }
            void ScrollTo(int value) { motion.Stop();bar.Value=Math.Max(0,Math.Min(value,(Count-Capacity)*RowHeight)); }
            public void Arrange() {
                bar.Visible=!compact && Count>Capacity;
                bar.Maximum=Math.Max(0,Count*RowHeight-1);
                bar.LargeChange=Capacity*RowHeight;bar.SmallChange=RowHeight;
                bar.Value=Math.Min(bar.Value,Math.Max(0,(Count-Capacity)*RowHeight));
            }
            public void Bind(Terminal ui) {
                var key=new StringBuilder();
                foreach(var id in new List<string>(ui.meterSamples.Keys))
                    if(!Array.Exists(ui.devices,d=>d.Id==id && (d.Local || d.Paired && d.Controller)))
                        ui.meterSamples.Remove(id);
                rows.Clear();
                foreach(var d in ui.devices) {
                    if(!d.Local && (!d.Paired || compact && !d.Controller)) continue;
                    var data=ui.MeterFor(d);
                    rows.Add(new Row { Device=d,Cpu=data });
                    key.Append(d.Id).Append('|').Append(d.Name).Append('|').Append(d.Status).Append('|').Append(d.Latency);
                    if(!compact) key.Append(d.Detail).Append(d.Version).Append(d.Role);
                    if(data!=null) key.Append(data.Stale).Append(String.Join(",",data.Groups)).Append(':').Append(String.Join(",",data.Percent));
                }
                string next=compact?ui.activeId:ui.linkPage?"":ui.Focused.Id;
                string code=key.ToString();
                if(signature==code && active==ui.activeId && focused==next) return;
                signature=code; active=ui.activeId;
                Arrange();
                if(focused!=next) {
                    int index=rows.FindIndex(r=>r.Device.Id==next);
                    if(index*RowHeight<bar.Value || (index+1)*RowHeight>bar.Value+Capacity*RowHeight)
                        ScrollTo((index-Capacity+1)*RowHeight);
                }
                focused=next;
                if(hot>=0) UpdateTip(hot);
                Invalidate();
            }
            int Hit(int y) {return y<0 || y>=Capacity*RowHeight?-1:(bar.Value+y)/RowHeight;}
            bool dragging;
            int Track {get{return compact && Count>Capacity?Math.Max(9,Meta.Height*2/3):0;}}
            void Scrub(int y) { ScrollTo((int)Math.Round(((double)y*Count/Height-Capacity/2.0)*RowHeight)); }
            protected override void OnMouseDown(MouseEventArgs e) {
                motion.Stop();
                if(!compact && e.Button==MouseButtons.Left && Reorder!=null) {
                    int index=Hit(e.Y);
                    if(index>=0 && index<rows.Count) {
                        pressed=rows[index].Device.Id; origin=e.Y; drop=-1; Capture=true;
                    }
                }
                if(Track>0 && e.X>=Width-Track && e.Button==MouseButtons.Left) {
                    Capture=dragging=true; Scrub(e.Y);
                }
            }
            protected override void OnMouseUp(MouseEventArgs e) {
                if(pressed!=null && drop>=0 && drop<rows.Count && ClientRectangle.Contains(e.Location)) {
                    string id=pressed, target=rows[drop].Device.Id;
                    if(id!=target) Reorder(id,target);
                }
                pressed=null; drop=-1; Invalidate();
                base.OnMouseUp(e);
            }
            protected override void OnMouseCaptureChanged(EventArgs e) { pressed=null; drop=-1; Invalidate(); dragging=false; base.OnMouseCaptureChanged(e); }
            protected override void OnMouseClick(MouseEventArgs e) {
                int i=Hit(e.Y);
                if(drop>=0 || dragging || e.X>=Width-Track || e.Button!=MouseButtons.Left || i<0 || i>=Count) return;
                Choose(i<rows.Count?rows[i].Device.Id:null);
            }
            protected override void OnMouseWheel(MouseEventArgs e) { motion.Add(-e.Delta*RowHeight/120d); }
            protected override void OnMouseMove(MouseEventArgs e) {
                if(pressed!=null && (drop>=0 || Math.Abs(e.Y-origin)>SystemInformation.DragSize.Height)) {
                    if(e.Y<6) ScrollTo(bar.Value-RowHeight);
                    if(e.Y>Height-6) ScrollTo(bar.Value+RowHeight);
                    drop=Hit(Math.Max(0,Math.Min(e.Y,Capacity*RowHeight-1)));
                    tip.Hide(this); Invalidate(); return;
                }
                if(dragging) { Scrub(e.Y); return; }
                int i=e.X>=Width-Track?-1:Hit(e.Y);
                if(hot==i) return;
                hot=i; Invalidate();
                UpdateTip(i);
            }
            void UpdateTip(int i) {
                string text="";
                if(i>=0 && i<rows.Count) {
                    var row=rows[i]; text=row.Device.Status;
                    if(row.Cpu!=null && row.Cpu.Stale) text+="    上次有效采样";
                    if(row.Cpu!=null) for(int k=0;k<row.Cpu.Percent.Length;k++)
                        text+="    G"+row.Cpu.Groups[k]+"  "+row.Cpu.Percent[k]+"%";
                    if(row.Cpu==null && row.Device.Online && compact) text+="    暂无 CPU 采样";
                } else if(i==rows.Count && rows.Count==1 && compact) text="添加计算端";
                if(tip.GetToolTip(this)!=text) tip.SetToolTip(this,text);
            }
            protected override void OnMouseLeave(EventArgs e) { hot=-1; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;
                int width=Width-(bar.Visible?bar.Width:Track);
                if(width<40 || Heading==null) return;
                if(Track>0) {
                    int pos=(int)((double)bar.Value*Height/(Count*RowHeight));
                    using(var thumb=new SolidBrush(RailText))
                        g.FillRectangle(thumb,Width-Track/2-2,pos,4,Height*Capacity/Count);
                }
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.IntersectClip(new Rectangle(0,0,width,Capacity*RowHeight));
                for(int i=bar.Value/RowHeight;i<Count && i*RowHeight<bar.Value+Capacity*RowHeight;i++) {
                    int y=i*RowHeight-bar.Value,x=compact?2:6,w=width-2*x,h=RowHeight-5;
                    if(i==rows.Count) {
                        using(var p=new Pen(hot==i?RailAccent:RailText,1.5f)) {
                            p.DashStyle=DashStyle.Dash; g.DrawRectangle(p,x+2,y+2,w-5,h-5);
                            p.DashStyle=DashStyle.Solid;p.Width=4;
                            g.DrawLine(p,width/2-10,y+h/2,width/2+10,y+h/2);
                            g.DrawLine(p,width/2,y+h/2-10,width/2,y+h/2+10);
                        }
                        continue;
                    }
                    var d=rows[i].Device; bool selected=d.Id==focused;
                    Color background=selected?Ice:i==hot?MutedFill:Snow;
                    DrawSurface(g,background,x,y,w,h,9,drop==i?Ocean:compact?Stroke:Color.Empty);
                    if(selected) using(var b=new SolidBrush(Ocean)) g.FillRectangle(b,x+2,y+10,3,h-20);
                    int pad=Math.Max(10,Heading.Height/2),first=compact?h*2/3:h/2;
                    // Use distinct shapes for pending and offline hosts in monochrome.
                    var dot=new Rectangle(x+pad,y+first/2-4,8,8);
                    if(d.Pending) {
                        using(var b=new SolidBrush(Warning))g.FillRectangle(b,dot);
                    } else if(d.Online) {
                        using(var b=new SolidBrush(Jade))g.FillEllipse(b,dot);
                    } else using(var pen=new Pen(Slate,1.5f))g.DrawEllipse(pen,dot);
                    string ping=d.Local?"":!d.Online?"离线":String.IsNullOrEmpty(d.Latency)?d.Status:d.Latency;
                    int end=TextRenderer.MeasureText(ping,Meta,Size.Empty,TextFormatFlags.NoPadding).Width+pad;
                    int room=w-end-pad-18;
                    string label=d.Name??"";
                    if(compact && label.Length>5 && TextRenderer.MeasureText(label,Heading,Size.Empty,TextFormatFlags.NoPadding).Width>room) {
                        // Keep workstation numbers visible when adjacent names have the same prefix.
                        var elements=System.Globalization.StringInfo.ParseCombiningCharacters(label);
                        for(int keep=elements.Length-1;keep>=2;keep--) {
                            int tail=Math.Min(3,keep/2);
                            label=d.Name.Substring(0,elements[keep-tail])+"…"+d.Name.Substring(elements[elements.Length-tail]);
                            if(TextRenderer.MeasureText(label,Heading,Size.Empty,TextFormatFlags.NoPadding).Width<=room) break;
                        }
                    }
                    WriteLine(g,label,Heading,Navy,new Rectangle(x+pad+15,y,room,first));
                    WriteLine(g,ping,Meta,Slate,new Rectangle(x+w-end,y,end-pad,first),true);
                    var meter=rows[i].Cpu;
                    if(!compact) {
                        string sub=d.Role+"    "+d.Status;
                        WriteLine(g,sub,Meta,Slate,new Rectangle(x+pad,y+first,w-2*pad,h-first-3));
                        continue;
                    }
                    bool sampled=meter!=null && meter.Groups.Length!=0;
                    int n=sampled?meter.Groups.Length:1;
                    int gap=Math.Min(Math.Max(4,pad/2),(w-2*pad)/(n*2));
                    int span=w-2*pad+gap,thick=Math.Max(4,h/11);
                    int bottom=y+first+(h-first-thick)/3;
                    for(int k=0;k<n;k++) {
                        int left=x+pad+k*span/n,length=(k+1)*span/n-k*span/n-gap;
                        using(var b=new SolidBrush(Stroke)) g.FillRectangle(b,left,bottom,length,thick);
                        if(!sampled) continue;
                        int pct=Math.Max(0,Math.Min(100,meter.Percent[k]));
                        if(pct==0 || length<=0)continue;
                        int fill=Math.Max(1,length*pct/100);
                        if(meter.Stale) {
                            using(var b=new HatchBrush(HatchStyle.ForwardDiagonal,Slate,Stroke))
                                g.FillRectangle(b,left,bottom,fill,thick);
                        } else using(var b=new SolidBrush(pct>89?Warning:Jade))
                            g.FillRectangle(b,left,bottom,fill,thick);
                    }
                }
            }
        }
    }
}
