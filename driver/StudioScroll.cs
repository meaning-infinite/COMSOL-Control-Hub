namespace ComsolCli {
    using System;
    using System.Drawing;
    using System.Windows.Forms;
    using System.Runtime.InteropServices;

    public sealed partial class Terminal {
        // The content owns its pixel position. Wheels contribute distance, never
        // resize controls. Keep sub-pixel input and discard momentum on reversal.
        sealed class WheelMotion {
            readonly Timer timer=new Timer {Interval=15};
            readonly Control owner;
            readonly Func<int,int> apply;
            double pending;
            public Action Settled;
            public WheelMotion(Control control,Func<int,int> move){
                owner=control; apply=move;
                timer.Tick+=delegate { Step(); };
                owner.Disposed+=delegate {timer.Dispose();};
                owner.VisibleChanged+=delegate {if(!owner.Visible)Stop();};
            }
            public void Stop(){timer.Stop();pending=0;}
            public void Wheel(int delta,int line,int page){
                int lines=SystemInformation.MouseWheelScrollLines;
                if(lines==0)return;
                Add(-delta/120d*(lines<0?page:Math.Min(page,lines*line)));
            }
            public void Add(double pixels){
                if(pixels==0)return;
                if(Math.Sign(pixels)!=Math.Sign(pending))pending=0;
                pending+=pixels;
                if(!Appearance.Motion) {Step();return;}
                if(!timer.Enabled)timer.Start();
            }
            public void Step(){
                if(!owner.Visible||owner.IsDisposed){Stop();return;}
                int distance=(int)Math.Round(pending);
                if(distance==0){timer.Stop();if(Settled!=null)Settled();return;}
                int delta=Appearance.Motion?Math.Sign(distance)*(int)Math.Ceiling(Math.Abs(distance)*.29):distance;
                if(apply(delta)!=delta){Stop();if(Settled!=null)Settled();}
                else {
                    pending-=delta;
                    if(!Appearance.Motion){timer.Stop();if(Settled!=null)Settled();}
                }
            }
            public static int Shift(ScrollBar bar,int delta){
                int old=bar.Value;
                bar.Value=Math.Max(0,Math.Min(Math.Max(0,bar.Maximum-bar.LargeChange+1),old+delta));
                return bar.Value-old;
            }
        }

        // Native ListView keeps its column header, keyboard, selection and bars.
        // Only the double-buffered body is painted at a fractional row origin.
        sealed class SmoothDetails : ListView {
            [DllImport("user32.dll")]
            static extern IntPtr SendMessage(IntPtr handle,int msg,IntPtr w,IntPtr l);
            readonly WheelMotion motion;
            int offset;
            public int PixelOffset {get{return offset;}}
            string emptyTitle="",emptyHint="";
            public void DescribeEmpty(string title,string hint){
                if(title==emptyTitle&&hint==emptyHint)return;
                emptyTitle=title;emptyHint=hint;
                if(Items.Count==0)Invalidate();
            }
            public SmoothDetails(){
                DoubleBuffered=true;
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
                motion=new WheelMotion(this,MovePixels);
                motion.Settled=CommitPosition;
                ColumnWidthChanged+=delegate {Invalidate();};
                SelectedIndexChanged+=delegate {if(offset!=0)Invalidate();};
            }
            public void StopMotion(){
                motion.Stop();
                if(offset!=0){offset=0;Invalidate();}
            }
            int MovePixels(int dy){
                if(Items.Count==0||TopItem==null)return 0;
                int first=TopItem.Index;
                var bounds=GetItemRect(first);
                int row=bounds.Height;
                if(row<1)return 0;
                int old=first*row+offset;
                int limit=Math.Max(0,Items.Count*row-(ClientSize.Height-bounds.Top));
                int dest=Math.Max(0,Math.Min(limit,old+dy));
                // Keep the native origin stable throughout a gesture. Toggling
                // WM_SETREDRAW on each row boundary repaints the header and bars.
                offset=dest-first*row;
                Invalidate(new Rectangle(0,bounds.Top,ClientSize.Width,ClientSize.Height-bounds.Top));
                return dest-old;
            }
            void CommitPosition(){
                if(offset==0||Items.Count==0||TopItem==null)return;
                int first=TopItem.Index;
                int height=GetItemRect(first).Height;
                if(height<=0)return;
                int position=first*height+offset;
                int shift=position/height-first;
                if(shift==0)return;
                // One native scroll for keyboard navigation, hit testing and the thumb.
                const int Scroll=0x1014;
                SendMessage(Handle,Scroll,IntPtr.Zero,(IntPtr)(shift*height));
                offset=position-TopItem.Index*height;
                Invalidate(); Update();
            }
            protected override void OnPaint(PaintEventArgs e){
                if(Items.Count==0){
                    int top=Font.Height+12;
                    EmptyState.PaintMessage(e.Graphics,new Rectangle(0,top,Width,Height-top),Font,emptyTitle,emptyHint,"\uE8B7");
                    return;
                }
                if(TopItem==null)return;
                int first=TopItem.Index;
                var row=GetItemRect(first);
                if(row.Height<=0)return;
                var g=e.Graphics;
                var state=g.Save();
                g.IntersectClip(new Rectangle(0,row.Top,ClientSize.Width,ClientSize.Height));
                int position=Math.Max(0,first*row.Height+offset);
                first=position/row.Height;
                int y=row.Top-position%row.Height;
                for(int i=first;i<Items.Count && y<ClientSize.Height;i++,y+=row.Height){
                    if(y+row.Height<e.ClipRectangle.Top||y>=e.ClipRectangle.Bottom)continue;
                    var item=Items[i];
                    int x=row.Left;
                    for(int col=0;col<Columns.Count&&col<item.SubItems.Count;col++){
                        var cell=item.SubItems[col];
                        var rect=new Rectangle(x,y,Columns[col].Width,row.Height);
                        x+=rect.Width;
                        if(OwnerDraw){
                            OnDrawSubItem(new DrawListViewSubItemEventArgs(g,rect,item,cell,i,col,Columns[col],
                                item.Selected?ListViewItemStates.Selected:0));
                        }else{
                            bool selected=item.Selected&&Enabled;
                            using(var b=new SolidBrush(selected?Ice:cell.BackColor))g.FillRectangle(b,rect);
                            rect.Inflate(-4,0);
                            WriteLine(g,cell.Text,cell.Font,cell.ForeColor,rect);
                        }
                    }
                }
                g.Restore(state);
            }
            protected override void WndProc(ref Message m){
                if(m.Msg==0x20a && ModifierKeys==Keys.None && Items.Count>0){
                    motion.Wheel((short)(m.WParam.ToInt64()>>16),GetItemRect(0).Height,ClientSize.Height);
                    return;
                }
                if(motion!=null && (m.Msg==0x115||m.Msg==0x100||m.Msg==0x1009||m.Msg==5)){
                    if(m.Msg==0x100 || m.Msg==5)CommitPosition();
                    StopMotion();
                }
                // Native hit tests use unshifted row coordinates.
                if(m.Msg==0x201||m.Msg==0x204){motion.Stop();CommitPosition();}
                if(offset!=0 && m.Msg>=0x200 && m.Msg<=0x209 && (Control.MouseButtons==MouseButtons.None||m.Msg!=0x200)){
                    long point=m.LParam.ToInt64();
                    m.LParam=new IntPtr(point+((long)offset<<16));
                }
                base.WndProc(ref m);
                if(m.Msg==0x114||m.Msg==0x115)Invalidate();
            }
        }
        sealed class SmoothBox : ListBox {
            readonly WheelMotion motion;
            int offset;
            [DllImport("user32.dll")]
            static extern int GetScrollPos(IntPtr handle,int bar);
            public SmoothBox(){
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
                motion=new WheelMotion(this,MovePixels);
                motion.Settled=CommitPosition;
                SelectedIndexChanged+=delegate {Invalidate();};
            }
            void CommitPosition(){
                if(offset==0||Items.Count==0)return;
                int position=TopIndex*ItemHeight+offset;
                if(position/ItemHeight==TopIndex)return;
                TopIndex=position/ItemHeight;
                offset=position-TopIndex*ItemHeight;
                Invalidate(); Update();
            }
            int MovePixels(int dy){
                if(Items.Count==0)return 0;
                int old=TopIndex*ItemHeight+offset;
                int next=Math.Max(0,Math.Min(Items.Count*ItemHeight-ClientSize.Height,old+dy));
                offset=next-TopIndex*ItemHeight;
                Invalidate();
                return next-old;
            }
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;
                int position=Math.Max(0,TopIndex*ItemHeight+offset);
                int x=-GetScrollPos(Handle,0),y=-(position%ItemHeight);
                for(int i=position/ItemHeight;i>=0 && i<Items.Count && y<ClientSize.Height;i++,y+=ItemHeight){
                    var rect=new Rectangle(x,y,Math.Max(ClientSize.Width,HorizontalExtent),ItemHeight);
                    bool selected=i==SelectedIndex;
                    if(DrawMode==DrawMode.OwnerDrawFixed)
                        OnDrawItem(new DrawItemEventArgs(g,Font,rect,i,selected?DrawItemState.Selected:DrawItemState.Default));
                    else{
                        if(selected)using(var fill=new SolidBrush(Ocean))g.FillRectangle(fill,rect);
                        WriteLine(g,GetItemText(Items[i]),Font,selected?OnAccent:ForeColor,rect);
                    }
                }
            }
            protected override void WndProc(ref Message m){
                if(m.Msg==0x20a && Items.Count>0){
                    motion.Wheel((short)(m.WParam.ToInt64()>>16),ItemHeight,ClientSize.Height);
                    return;
                }
                if(motion!=null&&(m.Msg==0x201||m.Msg==0x204||m.Msg==0x100||m.Msg==5)){
                    motion.Stop();CommitPosition();
                }
                if(motion!=null&&(m.Msg==0x115 || m.Msg==0x100 || m.Msg==0x184 || m.Msg==5)){
                    motion.Stop();offset=0;
                }
                if(offset!=0 && m.Msg>=0x200 && m.Msg<=0x209)
                    m.LParam=new IntPtr(m.LParam.ToInt64()+((long)offset<<16));
                base.WndProc(ref m);
                if(m.Msg==0x114||m.Msg==0x115)Invalidate();
            }
        }
        class SmoothPanel : System.Windows.Forms.Panel {
            readonly WheelMotion motion;
            public SmoothPanel(){
                DoubleBuffered=true;
                motion=new WheelMotion(this,delegate(int delta){
                    int old=-AutoScrollPosition.Y;
                    AutoScrollPosition=new Point(-AutoScrollPosition.X,Math.Max(0,old+delta));
                    return -AutoScrollPosition.Y-old;
                });
            }
            protected override void OnMouseWheel(MouseEventArgs e){
                if(!AutoScroll||!VerticalScroll.Visible){base.OnMouseWheel(e);return;}
                motion.Wheel(e.Delta,Math.Max(18,Font.Height),Height);
                if(e is HandledMouseEventArgs)((HandledMouseEventArgs)e).Handled=true;
            }
        }
    }
}
