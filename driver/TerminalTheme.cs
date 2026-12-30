// Native desktop controls. No terminal rows, ANSI formatting or console hit testing.
namespace ComsolCli
{
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Windows.Forms;

    public sealed partial class Terminal
    {
        sealed class PickList : DataGridView
        {
            public ChoiceList Data;
            public Action<int> Pick;
            public Action<int,bool,bool> Choose;
            public delegate bool KeyHandler(ref Message message,Keys key);
            public KeyHandler Route;
            public int[] Order=new int[0];
            public int AnchorIndex;
            int sort=-1,unit,hover=-1,indexShown=-1;
            bool descending,custom;
            string marks="";
            public int ItemHeight { get { return RowTemplate.Height; } }
            readonly WheelMotion motion;
            readonly VScrollBar pixels=new VScrollBar();
            int BodyHeight {get{return Math.Max(0,ClientSize.Height-ColumnHeadersHeight);}}
            public int ScrollPosition {get{return pixels.Value;}}
            int MovePixels(int dy) { return WheelMotion.Shift(pixels,dy); }
            void RefreshBody() {
                hover=-1;
                Invalidate(new Rectangle(0,ColumnHeadersHeight,ClientSize.Width,BodyHeight));
            }
            protected override void OnMouseWheel(MouseEventArgs e) {
                motion.Wheel(e.Delta,ItemHeight,Math.Max(1,BodyHeight));
                if(e is HandledMouseEventArgs)((HandledMouseEventArgs)e).Handled=true;
            }
            int RowAt(int y) {
                if(y<ColumnHeadersHeight||y>=ClientSize.Height)return -1;
                int row=(y-ColumnHeadersHeight+ScrollPosition)/ItemHeight;
                return row<Order.Length?row:-1;
            }
            // Headers are native. Render the virtual rows independently so the
            // clipped first and last cells share the same origin as hit testing.
            protected override void OnRowPrePaint(DataGridViewRowPrePaintEventArgs e) { e.Handled=true; }
            public string EmptyTitle="",EmptyHint="";
            void DrawBody(Graphics g) {
                int first=ScrollPosition/ItemHeight;
                if(first<0||Data==null||BodyHeight<=0)return;
                int top=ColumnHeadersHeight;
                var body=new Rectangle(0,top,ClientSize.Width,BodyHeight);
                var save=g.Save();
                g.IntersectClip(body);
                using(var fill=new SolidBrush(Snow))g.FillRectangle(fill,body);
                if(Order.Length==0)EmptyState.PaintMessage(g,body,Font,EmptyTitle,EmptyHint,"\uE8A5");
                int y=top-ScrollPosition%ItemHeight;
                for(int i=first;i<Order.Length&&y<body.Bottom;i++,y+=ItemHeight) {
                    bool selected=Enabled&&Data.Marked(Order[i]);
                    if(selected || i==hover) {
                        using(var fill=new SolidBrush(selected?Ice:MutedFill))
                            g.FillRectangle(fill,0,y,body.Width,ItemHeight);
                        if(selected)DrawSurface(g,Ocean,0,y+3,Math.Max(3,unit/26),ItemHeight-6,2,Color.Empty);
                    }
                    if(Appearance.RuledRows)using(var line=new Pen(Stroke))
                        g.DrawLine(line,0,y+ItemHeight-1,body.Width,y+ItemHeight-1);
                    int x=-HorizontalScrollingOffset;
                    foreach(DataGridViewColumn c in Columns){
                        var cell=new Rectangle(x+6,y,c.Width-12,ItemHeight);
                        if(cell.Right>0 && cell.Left<body.Right){
                            var value=new DataGridViewCellValueEventArgs(c.Index,i);
                            OnCellValueNeeded(value);
                            if(c.Index==0) {
                                int marker=ItemHeight/2;
                                if(selected)WriteLine(g,"✓",Font,Ocean,new Rectangle(cell.X,cell.Y,marker,cell.Height));
                                cell.X+=marker; cell.Width-=marker;
                            }
                            WriteLine(g,(string)value.Value,c.DefaultCellStyle.Font??Font,
                                selected?(c.Index==0?Ocean:Navy):c.Index==0&&Enabled?Navy:Slate,cell,c.Index==2);
                        }
                        x+=c.Width;
                    }
                }
                g.Restore(save);
            }
            public PickList() {
                motion=new WheelMotion(this,MovePixels);
                ScrollBars=ScrollBars.None;
                pixels.Scroll+=delegate { motion.Stop(); };
                pixels.ValueChanged+=delegate { RefreshBody(); };
                Controls.Add(pixels);
                AllowUserToResizeColumns=false;
                DoubleBuffered=true; BorderStyle=BorderStyle.None; BackgroundColor=Snow;
                CellBorderStyle=DataGridViewCellBorderStyle.None;
                ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.Single;
                GridColor=Stroke; RowHeadersVisible=false; EnableHeadersVisualStyles=false;
                ReadOnly=true; AllowUserToAddRows=false; AllowUserToDeleteRows=false;
                AllowUserToResizeRows=false; TabStop=false; VirtualMode=true;
                ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
                ColumnHeadersDefaultCellStyle.BackColor=ColumnHeadersDefaultCellStyle.SelectionBackColor=Ice;
                ColumnHeadersDefaultCellStyle.ForeColor=ColumnHeadersDefaultCellStyle.SelectionForeColor=Navy;
                ColumnHeadersDefaultCellStyle.WrapMode=DataGridViewTriState.False;
                DefaultCellStyle.Padding=new Padding(4,0,4,0);
                foreach(string title in new[]{"名称","修改日期","大小"})
                    Columns.Add(new DataGridViewTextBoxColumn { HeaderText=title, MinimumWidth=56,
                        SortMode=DataGridViewColumnSortMode.Programmatic,Resizable=DataGridViewTriState.False });
                Columns[2].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
                Resize+=delegate { FitColumns(); };
                ColumnHeaderMouseClick+=delegate(object sender,DataGridViewCellMouseEventArgs e) {
                    if(e.Button==MouseButtons.Left && e.ColumnIndex>=0 && Cursor!=Cursors.VSplit) SortBy(e.ColumnIndex);
                };
            }
            void ResizePair(int left,int width) {
                var a=Columns[left]; var b=Columns[left+1];
                int total=a.Width+b.Width;
                int next=Math.Max(a.MinimumWidth,Math.Min(width,total-b.MinimumWidth));
                if(a.Width==next)return;
                custom=true;
                a.Width=next; b.Width=total-next;
            }
            // Native grids use a reversible desktop line which disappears on repaint.
            // Capture the pointer and resize the real column for the entire drag.
            int drag=-1,origin,initial;
            int Divider(Point location) {
                if(location.Y<0 || location.Y>=ColumnHeadersHeight) return -1;
                for(int i=0;i<Columns.Count-1;i++) {
                    var rect=GetCellDisplayRectangle(i,-1,false);
                    if(rect.Width>0 && Math.Abs(location.X-rect.Right)<=Math.Max(4,unit/24)) return i;
                }
                return -1;
            }
            protected override void OnMouseDown(MouseEventArgs e) {
                motion.Stop();
                if(e.Y>=ColumnHeadersHeight && e.Button==MouseButtons.Left) {
                    int row=RowAt(e.Y);
                    if(row>=0&&e.Clicks==1)Choose(Order[row],(ModifierKeys&Keys.Control)!=0,(ModifierKeys&Keys.Shift)!=0);
                    return;
                }
                int hit=Divider(e.Location);
                if(e.X>=GetCellDisplayRectangle(Columns.Count-1,-1,false).Right-Math.Max(4,unit/24))return;
                if(hit<0 || e.Button!=MouseButtons.Left) { base.OnMouseDown(e); return; }
                custom=true;
                if(e.Clicks>1) { ResizePair(hit,Columns[hit].GetPreferredWidth(DataGridViewAutoSizeColumnMode.AllCells,true)); return; }
                drag=hit; origin=e.X; initial=Columns[drag].Width;
                Capture=true; Cursor=Cursors.VSplit;
            }
            protected override void OnMouseMove(MouseEventArgs e) {
                if(drag>=0) {
                    ResizePair(drag,initial+e.X-origin);
                    Cursor=Cursors.VSplit; Invalidate(); return;
                }
                if(e.Y>=ColumnHeadersHeight){SetHover(RowAt(e.Y)); Cursor=Cursors.Default;return;}
                SetHover(-1);
                base.OnMouseMove(e);
                if(Divider(e.Location)>=0) Cursor=Cursors.VSplit;
                else if(Cursor==Cursors.VSplit) Cursor=Cursors.Default;
            }
            protected override void OnMouseUp(MouseEventArgs e) {
                if(drag>=0) { drag=-1; Capture=false; Invalidate(); return; }
                base.OnMouseUp(e);
            }
            protected override void OnMouseCaptureChanged(EventArgs e) {
                if(!Capture && drag>=0) {drag=-1; Invalidate();}
                base.OnMouseCaptureChanged(e);
            }
            protected override void OnPaint(PaintEventArgs e) {
                if(e.ClipRectangle.Top<ColumnHeadersHeight) {
                    base.OnPaint(e);
                    if(pixels.Visible)
                        using(var brush=new SolidBrush(Ice))e.Graphics.FillRectangle(brush,pixels.Left,0,pixels.Width,ColumnHeadersHeight);
                }
                DrawBody(e.Graphics);
                if(drag>=0) {
                    int x=GetCellDisplayRectangle(drag,-1,false).Right;
                    using(var pen=new Pen(Ocean,Math.Max(2,unit/50))) e.Graphics.DrawLine(pen,x,0,x,Height);
                }
            }
            public void Fit(int scale,Font body,Font meta) {
                if(unit!=scale) {
                    motion.Stop();pixels.Value=0;
                    unit=scale; custom=false;
                    Font=body; ColumnHeadersDefaultCellStyle.Font=meta;
                    Columns[1].DefaultCellStyle.Font=Columns[2].DefaultCellStyle.Font=meta;
                    RowTemplate.Height=scale*34/100; ColumnHeadersHeight=scale*31/100;
                    if(RowCount>0) { int count=RowCount; RowCount=0; RowCount=count; }
                }
                FitColumns();
            }
            void FitColumns() {
                if(unit==0||Columns.Count!=3)return;
                int total=RowCount*ItemHeight, page=Math.Max(1,BodyHeight);
                int gutter=total>page?SystemInformation.VerticalScrollBarWidth:0;
                int width=ClientSize.Width-gutter;
                pixels.SetBounds(width,ColumnHeadersHeight,gutter,page);
                pixels.Maximum=Math.Max(0,total-1);
                pixels.SmallChange=ItemHeight; pixels.LargeChange=page;
                pixels.Value=Math.Min(pixels.Value,Math.Max(0,total-page));
                pixels.Visible=gutter>0;
                int min=Columns[0].MinimumWidth;
                if(width<3*min)return;
                bool compact=width<unit*44/10;
                int size=custom?Columns[2].Width:unit*(compact?74:88)/100;
                int date=custom?Columns[1].Width:unit*(compact?105:147)/100;
                size=Math.Max(min,Math.Min(size,width-2*min));
                date=Math.Max(min,Math.Min(date,width-size-min));
                Columns[0].Width=width-size-date;
                Columns[1].Width=date; Columns[2].Width=size;
            }
            CatalogFile FileAt(int index) {
                return Data.Files==null?null:Data.Files[index];
            }
            public void SortBy(int column) {
                descending=sort==column && !descending;
                sort=column;
                foreach(DataGridViewColumn c in Columns)
                    c.HeaderCell.SortGlyphDirection=c.Index!=sort?SortOrder.None:descending?SortOrder.Descending:SortOrder.Ascending;
                SortRows(); Invalidate();
            }
            void SortRows() {
                if(sort<0 || Data==null) return;
                Array.Sort(Order,delegate(int a,int b) {
                    var x=FileAt(a); var y=FileAt(b);
                    int value=0;
                    if(sort!=0 && x!=null && y!=null) value=sort==1?x.Modified.CompareTo(y.Modified):x.Bytes.CompareTo(y.Bytes);
                    if(value==0) value=StringComparer.CurrentCultureIgnoreCase.Compare(Data.Items[a],Data.Items[b]);
                    if(value==0) value=a.CompareTo(b);
                    return descending?-value:value;
                });
            }
            public void Bind(ChoiceList list) {
                bool reset=Data!=list;
                if(reset) {
                    if(Data==null || !Array.TrueForAll(Order,i=>i<list.Items.Length && Data.Items[i]==list.Items[i])) {
                        motion.Stop();pixels.Value=0;
                    }
                    Data=list; hover=-1; AnchorIndex=list.Index;
                    Order=new int[list.Items.Length];
                    for(int i=0;i<Order.Length;i++) Order[i]=i;
                    SortRows();
                    if(RowCount!=Order.Length) {RowCount=Order.Length; FitColumns();}
                }
                string stamp=String.Join(",",list.Selected());
                if(!reset && indexShown==list.Index && stamp==marks) return;
                if(indexShown!=list.Index && RowCount>0 && IsHandleCreated && Visible) {
                    int row=Array.IndexOf(Order,list.Index);
                    int top=row*ItemHeight;
                    if(row>=0 && (top+ItemHeight<=ScrollPosition || top>=ScrollPosition+BodyHeight)) {
                        motion.Stop();
                        MovePixels(top-BodyHeight/2-ScrollPosition);
                    }
                }
                indexShown=list.Index; marks=stamp; Invalidate();
            }
            protected override bool ProcessCmdKey(ref Message message,Keys key) {
                // Grid navigation must follow the sorted projection, including Enter and Tab.
                return (Route!=null && Route(ref message,key)) || base.ProcessCmdKey(ref message,key);
            }

            protected override void OnMouseLeave(EventArgs e) { SetHover(-1); base.OnMouseLeave(e); }
            void SetHover(int row) {
                if(hover==row) return;
                int previous=hover;
                hover=row;
                foreach(int i in new[]{previous,row})if(i>=0) {
                    int y=ColumnHeadersHeight+i*ItemHeight-ScrollPosition;
                    int top=Math.Max(ColumnHeadersHeight,y);
                    if(top<y+ItemHeight)Invalidate(new Rectangle(0,top,ClientSize.Width,y+ItemHeight-top));
                }
            }
            protected override void OnCellValueNeeded(DataGridViewCellValueEventArgs e) {
                if(e.RowIndex<0 || e.RowIndex>=Order.Length) return;
                int i=Order[e.RowIndex];
                var file=FileAt(i);
                if(e.ColumnIndex==0) e.Value=(i+1)+"   "+Data.Items[i];
                else if(file==null || file.Bytes<0) e.Value="—";
                else if(e.ColumnIndex==1) e.Value=new DateTime(file.Modified,DateTimeKind.Utc).ToLocalTime().ToString(
                    !custom && Columns[1].Width<unit*14/10?"yyyy/MM/dd":"yyyy/MM/dd HH:mm");
                else if(file.Bytes>=1048576) e.Value=file.Bytes>=1073741824 ?
                    (file.Bytes/1073741824.0).ToString("0.#")+" GB":(file.Bytes/1048576.0).ToString("0.#")+" MB";
                else e.Value=((file.Bytes+1023)/1024).ToString("N0")+" KB";
            }
        }
        static GraphicsPath RoundPath(int x,int y,int w,int h,int radius) {
            var path=new GraphicsPath();
            int d=Math.Min(Math.Min(radius,Appearance.Radius)*2,Math.Min(w,h));
            if(d==0){path.AddRectangle(new Rectangle(x,y,w,h));return path;}
            path.AddArc(x,y,d,d,180,90); path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+h-d,d,d,0,90); path.AddArc(x,y+h-d,d,d,90,90);
            path.CloseFigure();return path;
        }
        static void DrawSurface(Graphics g,Color color,int x,int y,int w,int h,int radius,Color border) {
            if(w<3 || h<3) return;
            var mode=g.SmoothingMode;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var shape=RoundPath(x,y,w-1,h-1,radius))
            using(var fill=new SolidBrush(color)) {
                g.FillPath(fill,shape);
                if(!border.IsEmpty) using(var pen=new Pen(border)) g.DrawPath(pen,shape);
            }
            g.SmoothingMode=mode;
        }
        // Leave selection, arrow keys and screen-reader support to the native control.
        sealed class StudioChoice : ComboBox {
            public bool ShowPalette;
            public StudioChoice() {
                FlatStyle=FlatStyle.Flat;
                DropDownStyle=ComboBoxStyle.DropDownList;
                BackColor=MutedFill; ForeColor=Navy;
                DrawMode=DrawMode.OwnerDrawFixed;
                ItemHeight=Font.Height+6;
            }
            protected override void OnFontChanged(EventArgs e) {
                base.OnFontChanged(e);
                ItemHeight=Font.Height+6;
            }
            protected override void OnDrawItem(DrawItemEventArgs e) {
                if(e.Index<0 || e.Index>=Items.Count)return;
                bool field=(e.State&DrawItemState.ComboBoxEdit)!=0;
                bool selected=(e.State&DrawItemState.Selected)!=0;
                var r=e.Bounds;
                using(var fill=new SolidBrush(field?BackColor:selected?Ice:Snow))e.Graphics.FillRectangle(fill,r);
                int inset=Math.Max(5,r.Height/3);
                r.X+=inset; r.Width-=2*inset;
                if(ShowPalette) {
                    var preview=Appearance.Preview(e.Index);
                    int size=Math.Max(8,r.Height/2);
                    DrawSurface(e.Graphics,preview[Role.Ocean],r.X,r.Y+(r.Height-size)/2,size,size,3,Color.Empty);
                    r.X+=size+inset; r.Width-=size+inset;
                }
                WriteLine(e.Graphics,GetItemText(Items[e.Index]),Font,Enabled?Navy:Slate,r);
                if((e.State&DrawItemState.Focus)!=0)e.DrawFocusRectangle();
            }
            // The native arrow and 3D frame ignore the control's dark palette.
            // Keep the combo's input and popup, replacing only that chrome.
            protected override void WndProc(ref Message m) {
                base.WndProc(ref m);
                if(!IsHandleCreated || Width<24 || Height<8 || SystemInformation.HighContrast)return;
                if(m.Msg==0x000F) {
                    using(var g=CreateGraphics())PaintFrame(g);
                } else if((m.Msg==0x0317 || m.Msg==0x0318) && m.WParam!=IntPtr.Zero) {
                    using(var g=Graphics.FromHdc(m.WParam))PaintFrame(g);
                }
            }
            void PaintFrame(Graphics g) {
                int width=SystemInformation.VerticalScrollBarWidth+4;
                using(var fill=new SolidBrush(BackColor)) {
                    g.FillRectangle(fill,Width-width,0,width,Height);
                    using(var edge=new Pen(fill,3))g.DrawRectangle(edge,1,1,Width-3,Height-3);
                }
                using(var border=new Pen(Focused?Ocean:Stroke))g.DrawRectangle(border,0,0,Width-1,Height-1);
                int x=Width-width/2-2,y=Height/2;
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using(var arrow=new Pen(Navy,1.5f))
                    g.DrawLines(arrow,new[]{new Point(x-4,y-2),new Point(x,y+2),new Point(x+4,y-2)});
            }
            protected override bool ProcessCmdKey(ref Message msg,Keys key) {
                if(key==Keys.Escape && DroppedDown) {
                    DroppedDown=false;
                    return true;
                }
                return base.ProcessCmdKey(ref msg,key);
            }
        }

        sealed class SoftButton : Button {
            public SoftButton() { DoubleBuffered=true; ResizeRedraw=true; UseMnemonic=false; }
            protected override void OnPaint(PaintEventArgs e) {
                if(Width<3 || Height<3)return;
                var g=e.Graphics;
                var state=g.Save();
                using(var shape=RoundPath(0,0,Width-1,Height-1,Math.Min(10,Height/4+1))) {
                    if(Parent!=null && Parent.BackColor.A==255) g.Clear(Parent.BackColor);
                    g.SetClip(shape,CombineMode.Intersect);
                    if(!Enabled && Text.Length>0) {
                        using(var fill=new SolidBrush(MutedFill))g.FillRectangle(fill,ClientRectangle);
                        TextRenderer.DrawText(g,Text,Font,ClientRectangle,Slate,TextFormatFlags.HorizontalCenter |
                            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
                            TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);
                    } else base.OnPaint(e);
                    g.Restore(state);
                    if(FlatAppearance.BorderSize>0) {
                        var color=Enabled?FlatAppearance.BorderColor:Stroke;
                        using(var pen=new Pen(color.IsEmpty?Stroke:color)) {
                            g.SmoothingMode=SmoothingMode.AntiAlias;
                            g.DrawPath(pen,shape);
                        }
                    }
                }
            }
        }

        // Dialogs borrow the owner's icon. The main window owns its lifetime.
        class StudioDialog : Form {
            public StudioDialog() {
                StartPosition=FormStartPosition.CenterParent;
                ShowInTaskbar=false;
                AutoScaleMode=AutoScaleMode.None;
                BackColor=Snow; ForeColor=Navy;
            }
            protected override void OnLoad(EventArgs e) {
                if(Owner!=null){Icon=Owner.Icon;ShowIcon=true;}
                base.OnLoad(e);
            }
        }

        // No interactive overlay: the underlying list keeps its context menu and keyboard focus.
        sealed class EmptyState : Control {
            string hint="",symbol="";
            public EmptyState(){ DoubleBuffered=true; ResizeRedraw=true; TabStop=false; BackColor=Snow; }
            public void Describe(string title,string detail,string icon="\uE8A5"){
                if(Text==title&&hint==detail&&icon==symbol)return;
                Text=title;hint=detail;symbol=icon;
                AccessibleName=title;AccessibleDescription=detail;Invalidate();
            }
            protected override void OnPaint(PaintEventArgs e){
                PaintMessage(e.Graphics,ClientRectangle,Font,Text,hint,symbol);
            }
            public static void PaintMessage(Graphics g,Rectangle area,Font font,string title,string hint,string symbol){
                if(area.Width<20||area.Height<1||String.IsNullOrEmpty(title))return;
                int line=font.Height+4,size=line+4;
                bool tall=area.Height>=line*4;
                var flags=TextFormatFlags.NoPrefix|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine;
                if(area.Height<line*2){
                    TextRenderer.DrawText(g,title,font,area,Slate,flags);return;
                }
                int y=area.Top+(area.Height-(tall?size+10:0)-(hint==""?1:2)*line)/2;
                if(tall){
                    using(var face=new Font("Segoe MDL2 Assets",size-4,GraphicsUnit.Pixel))
                        TextRenderer.DrawText(g,symbol,face,new Rectangle(area.Left,y,area.Width,size),Ocean,flags);
                    y+=size+10;
                }
                using(var bold=new Font(font,FontStyle.Bold))
                    TextRenderer.DrawText(g,title,bold,new Rectangle(area.Left+6,y,area.Width-12,line),Navy,flags);
                TextRenderer.DrawText(g,hint,font,new Rectangle(area.Left+6,y+line,area.Width-12,line),Slate,flags);
            }
        }

        // All dimensions are in the owning dialog's scaled pixels.
        static void CenterActions(int width,int y,int height,int gap,Control a,int wa,
                                  Control b=null,int wb=0,Control c=null,int wc=0) {
            int total=wa+(b==null?0:gap+wb)+(c==null?0:gap+wc);
            a.SetBounds(Math.Max(0,(width-total)/2),y,wa,height);
            if(b!=null) b.SetBounds(a.Right+gap,y,wb,height);
            if(c!=null) c.SetBounds(b.Right+gap,y,wc,height);
        }

        static DialogResult Prompt(Control owner,string message,string caption="COMSOL Hub",
                MessageBoxButtons buttons=MessageBoxButtons.OK,MessageBoxIcon icon=MessageBoxIcon.None,
                MessageBoxDefaultButton focus=MessageBoxDefaultButton.Button1) {
            Control parent=owner.FindForm()??owner;
            using(var d=CreatePrompt(parent,message,caption,buttons,icon,focus)) return d.ShowDialog(parent);
        }

        static Form CreatePrompt(Control parent,string message,string caption,MessageBoxButtons buttons,
                                 MessageBoxIcon icon,MessageBoxDefaultButton focus) {
            float scale=parent.Font.Unit==GraphicsUnit.Pixel?parent.Font.Size/15f:1f;
            Func<int,int> px=n=>(int)Math.Round(n*scale);
            var area=Screen.FromControl(parent).WorkingArea;
            int width=Math.Min(px(460),area.Width-px(40)),pad=px(24);
            bool pair=buttons!=MessageBoxButtons.OK,yesNo=buttons==MessageBoxButtons.YesNo;
            bool safe=pair&&focus==MessageBoxDefaultButton.Button2;
            var d=new StudioDialog{Text=caption,Font=parent.Font,BackColor=Snow,ForeColor=Navy,ShowInTaskbar=false,
                    AutoScaleMode=AutoScaleMode.None,FormBorderStyle=FormBorderStyle.FixedDialog,
                    StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false};
            var body=new Panel{AutoScroll=true};
            int inset=icon==MessageBoxIcon.None?0:px(46);
            if(inset>0) {
                var symbol=icon==MessageBoxIcon.Warning?SystemIcons.Warning:
                    icon==MessageBoxIcon.Question?SystemIcons.Question:SystemIcons.Information;
                body.Paint+=delegate(object sender,PaintEventArgs e){
                    e.Graphics.DrawIcon(symbol,new Rectangle(0,0,px(32),px(32)));
                };
            }
            var text=new Label{Text=message,UseMnemonic=false,AutoSize=true,Left=inset,
                MaximumSize=new Size(width-pad*2-inset-SystemInformation.VerticalScrollBarWidth,0)};
            body.Controls.Add(text);
            d.Controls.Add(body);
            int height=Math.Min(Math.Max(px(36),text.PreferredSize.Height),area.Height-px(180));
            body.SetBounds(pad,pad,width-pad*2,height);
            text.Top=Math.Max(0,(px(32)-text.PreferredSize.Height)/2);
            int row=body.Bottom+px(20);
            d.ClientSize=new Size(width,row+px(58));
            var ok=Tool(yesNo?"是":"确定",delegate{},!safe);
            ok.DialogResult=yesNo?DialogResult.Yes:DialogResult.OK;
            ok.TabStop=true;
            d.Controls.Add(ok);
            Button cancel=null;
            if(pair) {
                cancel=Tool(yesNo?"否":"取消",delegate{},safe);
                cancel.DialogResult=yesNo?DialogResult.No:DialogResult.Cancel;
                cancel.TabStop=true;
                d.Controls.Add(cancel);
            }
            CenterActions(width,row,px(38),px(12),ok,px(112),cancel,px(112));
            d.AcceptButton=safe?cancel:ok;
            d.ActiveControl=safe?cancel:ok;
            d.CancelButton=cancel??ok;
            d.KeyPreview=true;
            d.KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.KeyData==(Keys.Control|Keys.C)) {
                    try { Clipboard.SetText(caption+Environment.NewLine+message); }
                    catch(System.Runtime.InteropServices.ExternalException) {}
                    e.SuppressKeyPress=true;
                } else if(yesNo&&(e.KeyData==Keys.Y||e.KeyData==Keys.N)) {
                    d.DialogResult=e.KeyData==Keys.Y?DialogResult.Yes:DialogResult.No;
                    e.SuppressKeyPress=true;
                }
            };
            return d;
        }

        static Button Tool(string name,Action action,bool primary=false) {
            var b=new SoftButton { Text=name, FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand,
                ForeColor=primary?OnAccent:Navy, BackColor=primary?Ocean:Snow, TabStop=false,
                UseVisualStyleBackColor=false, AutoEllipsis=true, Margin=Padding.Empty };
            b.FlatAppearance.BorderColor=primary?Ocean:Stroke;
            b.FlatAppearance.MouseOverBackColor=primary?AccentHover:Ice;
            b.Click+=delegate { action(); };
            return b;
        }
        static Label Caption(string text, Color ink) {
            return new Label { Text=text, ForeColor=ink, TextAlign=ContentAlignment.MiddleLeft,
                AutoEllipsis=true, UseMnemonic=false, Margin=Padding.Empty };
        }
        static void WriteLine(Graphics g,string text,Font face,Color ink,Rectangle rect,bool right=false) {
            if(rect.Width<=0 || rect.Height<=0) return;
            TextRenderer.DrawText(g,text??"",face,rect,ink,TextFormatFlags.SingleLine |
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | (right?TextFormatFlags.Right:TextFormatFlags.Left));
        }
        sealed class StudioPanel : SmoothPanel {
            public StudioPanel() { DoubleBuffered=true; ResizeRedraw=true; }
        }

        // Sidebar buttons draw geometry at the monitor's scale, without an icon font dependency.
        sealed class RailButton : Button
        {
            readonly int kind;
            public bool Selected;
            public int Band=-10000;
            bool updateAvailable;
            public bool UpdateAvailable {
                set { if(value!=updateAvailable){updateAvailable=value;Invalidate();} }
            }
            bool hot;
            float hover;
            readonly System.Windows.Forms.Timer fade=new System.Windows.Forms.Timer {Interval=15};
            long started;
            float origin;
            void HoverTo(bool over) {
                hot=over; origin=hover; started=Stopwatch.GetTimestamp();
                if(Appearance.Motion)fade.Start();
                else { hover=over?1:0; Invalidate(); }
            }
            protected override void Dispose(bool disposing) {
                if(disposing)fade.Dispose();
                base.Dispose(disposing);
            }
            internal RailButton(int id,string title,Action action) {
                fade.Tick+=delegate {
                    double t=Math.Min(1,(Stopwatch.GetTimestamp()-started)*1000.0/Stopwatch.Frequency/Appearance.Transition);
                    hover=origin+((hot?1:0)-origin)*(float)(t*(2-t));
                    if(t>=1)fade.Stop();
                    Invalidate();
                };
                kind=id; Text=title; AccessibleName=title; TabStop=false;
                Cursor=Cursors.Hand; FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
                SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,true);
                Click+=delegate {action();};
            }
            protected override void OnMouseEnter(EventArgs e) { HoverTo(true); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { HoverTo(false); base.OnMouseLeave(e); }
            protected override void OnPaint(PaintEventArgs e) {
                Graphics g=e.Graphics;
                g.Clear(RailFill);
                if(hover>0 && !Selected)
                    DrawSurface(g,Color.FromArgb((int)(255*hover),RailHover),8,3,Width-16,Height-6,9,Color.Empty);
                if(Selected) {
                    int accentOffset=Math.Max(-6,Math.Min(6,(Band-Top)/2));
                    DrawSurface(g,Appearance.SubtleNavigation?Ice:Ocean,8,3,Width-16,Height-6,9,Color.Empty);
                    DrawSurface(g,Appearance.SubtleNavigation?Ocean:OnAccent,15,accentOffset+10,Math.Max(3,Height/12),Height-20,2,Color.Empty);
                }
                Color ink=Selected?(Appearance.SubtleNavigation?Navy:OnAccent):RailText;
                if(updateAvailable)using(var dot=new SolidBrush(RailAccent))
                    g.FillEllipse(dot,Width-15,5,7,7);
                float scale=Height/46f;
                var save=g.Save();
                float left=kind==5||kind==6?Width*.15f:Width*.205f;
                if(kind==8){
                    var flags=TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine;
                    int span=TextRenderer.MeasureText(g,Text,Font,Size.Empty,flags).Width;
                    int spanWithIcon=span+(int)(32*scale);
                    if(spanWithIcon<=Width-48) left=(Width-spanWithIcon)/2f;
                    else {
                        var area=new Rectangle(24,3,Width-48,Height-6);
                        float pixels=Math.Min(Height*.28f,Font.GetHeight(g)*.68f);
                        using(var small=new Font(Font.FontFamily,pixels,FontStyle.Bold,GraphicsUnit.Pixel)){
                            if(TextRenderer.MeasureText(g,Text,small,Size.Empty,flags).Width>area.Width){
                                flags=(flags&~TextFormatFlags.SingleLine)|TextFormatFlags.WordBreak|TextFormatFlags.EndEllipsis;
                            }
                            TextRenderer.DrawText(g,Text,small,area,ink,flags|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                        }
                        g.Restore(save);return;
                    }
                }
                g.TranslateTransform(left,13*scale);
                g.ScaleTransform(scale,scale);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var p=new Pen(ink,1.55f)) {
                    p.LineJoin=LineJoin.Round;
                    switch(kind) {
                    case 0:
                        g.DrawRectangle(p,1,2,18,16); g.DrawLine(p,1,7,19,7); g.DrawLine(p,8,7,8,18); break;
                    case 1:
                        for(int i=0;i<3;i++) {g.DrawLine(p,1,4+i*6,4,4+i*6); g.DrawLine(p,7,4+i*6,19-i*2,4+i*6);} break;
                    case 2:
                        g.DrawLines(p,new[]{new Point(1,6),new Point(18,6),new Point(13,1)});
                        g.DrawLines(p,new[]{new Point(19,14),new Point(2,14),new Point(7,19)}); break;
                    case 3:
                        g.DrawRectangle(p,1,2,18,12); g.DrawLine(p,10,14,10,18); g.DrawLine(p,5,18,15,18); break;
                    case 4:
                        g.DrawRectangle(p,1,2,18,4); g.DrawRectangle(p,3,6,14,12); g.DrawLine(p,7,10,13,10); break;
                    case 8:
                        g.DrawEllipse(p,6,1,7,7);g.DrawArc(p,2,11,15,13,180,180);
                        g.DrawArc(p,14,4,5,6,280,150);g.DrawArc(p,14,12,7,10,275,85);break;
                    case 7:
                        g.DrawEllipse(p,1,1,6,6); g.DrawEllipse(p,13,13,6,6);
                        g.DrawLines(p,new[]{new Point(7,4),new Point(16,4),new Point(16,11)});
                        g.DrawLines(p,new[]{new Point(13,16),new Point(4,16),new Point(4,9)}); break;
                    case 5:
                        for(int i=0;i<3;i++) {
                            int x=i==1?13:6,y=4+i*6;
                            g.DrawLine(p,1,y,x-2,y); g.DrawEllipse(p,x-2,y-2,4,4); g.DrawLine(p,x+2,y,19,y);
                        } break;
                    default:
                        g.DrawPolygon(p,new[]{new Point(1,2),new Point(19,2),new Point(19,15),new Point(9,15),new Point(4,19),new Point(4,15),new Point(1,15)});
                        g.DrawLine(p,5,7,15,7); g.DrawLine(p,5,10,12,10); break;
                    }
                }
                g.Restore(save);
                int offset=(int)(left+(kind==8?32:kind>=5 && kind!=7 && kind!=8?29:37)*scale);
                WriteLine(g,Text,Font,ink,new Rectangle(offset,0,Width-offset-4,Height));
            }
        }

    }
}
