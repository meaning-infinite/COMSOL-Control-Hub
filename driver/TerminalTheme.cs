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
            bool descending,customizing,custom;
            string marks="";
            public int ItemHeight { get { return RowTemplate.Height; } }
            public PickList() {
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
                        SortMode=DataGridViewColumnSortMode.Programmatic,Resizable=DataGridViewTriState.True });
                Columns[2].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
                ColumnWidthChanged+=delegate { if(!customizing && unit>0) custom=true; };
                ColumnHeaderMouseClick+=delegate(object sender,DataGridViewCellMouseEventArgs e) {
                    if(e.Button==MouseButtons.Left && e.ColumnIndex>=0 && Cursor!=Cursors.VSplit) SortBy(e.ColumnIndex);
                };
                ColumnDividerDoubleClick+=delegate(object sender,DataGridViewColumnDividerDoubleClickEventArgs e) {
                    if(e.ColumnIndex>=0) { e.Handled=true; custom=true; AutoResizeColumn(e.ColumnIndex,DataGridViewAutoSizeColumnMode.AllCells); }
                };
            }
            public void Fit(int scale,Font body,Font meta) {
                if(unit!=scale) {
                    unit=scale; custom=false;
                    Font=body; ColumnHeadersDefaultCellStyle.Font=meta;
                    Columns[1].DefaultCellStyle.Font=Columns[2].DefaultCellStyle.Font=meta;
                    RowTemplate.Height=scale*34/100; ColumnHeadersHeight=scale*31/100;
                    if(RowCount>0) { int count=RowCount; RowCount=0; RowCount=count; }
                }
                if(custom) return;
                int width=ClientSize.Width-SystemInformation.VerticalScrollBarWidth;
                int date=width<scale*44/10?scale*105/100:scale*147/100;
                int size=width<scale*44/10?scale*74/100:scale*88/100;
                customizing=true;
                try {
                    Columns[0].Width=Math.Max(scale*108/100,width-date-size);
                    Columns[1].Width=date; Columns[2].Width=size;
                } finally { customizing=false; }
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
                    Data=list; hover=-1; AnchorIndex=list.Index;
                    Order=new int[list.Items.Length];
                    for(int i=0;i<Order.Length;i++) Order[i]=i;
                    SortRows();
                    if(RowCount!=Order.Length) RowCount=Order.Length;
                }
                string stamp=String.Join(",",list.Selected());
                if(!reset && indexShown==list.Index && stamp==marks) return;
                if(indexShown!=list.Index && RowCount>0 && IsHandleCreated && Visible) {
                    int row=Array.IndexOf(Order,list.Index),first=FirstDisplayedScrollingRowIndex;
                    int n=Math.Max(1,DisplayedRowCount(false));
                    if(row>=0 && (row<first || row>=first+n)) FirstDisplayedScrollingRowIndex=Math.Max(0,row-n/2);
                }
                indexShown=list.Index; marks=stamp; Invalidate();
            }
            protected override bool ProcessCmdKey(ref Message message,Keys key) {
                // Grid navigation must follow the sorted projection, including Enter and Tab.
                return (Route!=null && Route(ref message,key)) || base.ProcessCmdKey(ref message,key);
            }
            protected override void OnCellMouseDown(DataGridViewCellMouseEventArgs e) {
                if(e.Button==MouseButtons.Left && e.Clicks==1 && e.RowIndex>=0 && e.RowIndex<Order.Length)
                    Choose(Order[e.RowIndex],(ModifierKeys&Keys.Control)!=0,(ModifierKeys&Keys.Shift)!=0);
                base.OnCellMouseDown(e);
            }
            protected override void OnCellMouseEnter(DataGridViewCellEventArgs e) {
                SetHover(e.RowIndex); base.OnCellMouseEnter(e);
            }
            protected override void OnMouseLeave(EventArgs e) { SetHover(-1); base.OnMouseLeave(e); }
            void SetHover(int row) {
                if(hover==row) return;
                if(hover>=0 && hover<RowCount) InvalidateRow(hover);
                hover=row;
                if(row>=0 && row<RowCount) InvalidateRow(row);
            }
            protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e) {
                if(e.RowIndex>=0 && e.RowIndex<Order.Length) {
                    bool selected=Enabled && Data.Marked(Order[e.RowIndex]);
                    e.CellStyle.BackColor=selected?Ocean:hover==e.RowIndex?Ice:Snow;
                    e.CellStyle.ForeColor=selected?Snow:e.ColumnIndex==0 && Enabled?Navy:Slate;
                    e.Paint(e.ClipBounds,DataGridViewPaintParts.Background|DataGridViewPaintParts.ContentForeground);
                    e.Handled=true;
                } else base.OnCellPainting(e);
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
        static readonly Color Paper=Color.FromArgb(242,245,249), Navy=Color.FromArgb(19,44,72),
            Ocean=Color.FromArgb(24,86,158), Ice=Color.FromArgb(227,239,253),
            Slate=Color.FromArgb(78,99,121), Jade=Color.FromArgb(0,119,104),
            Stroke=Color.FromArgb(211,222,234), Snow=Color.White;

        static Button Tool(string name,Action action,bool primary=false) {
            var b=new Button { Text=name, FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand,
                ForeColor=primary?Snow:Navy, BackColor=primary?Ocean:Snow, TabStop=false,
                UseVisualStyleBackColor=false, AutoEllipsis=true, Margin=Padding.Empty };
            b.FlatAppearance.BorderColor=primary?Ocean:Stroke;
            b.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(29,107,186):Ice;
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
                TextFormatFlags.NoPadding | (right?TextFormatFlags.Right:TextFormatFlags.Left));
        }
        sealed class StudioPanel : System.Windows.Forms.Panel {
            public StudioPanel() { DoubleBuffered=true; ResizeRedraw=true; }
        }

        // Sidebar buttons draw geometry at the monitor's scale, without an icon font dependency.
        sealed class RailButton : Button
        {
            readonly int kind;
            public bool Selected;
            bool hot;
            internal RailButton(int id,string title,Action action) {
                kind=id; Text=title; AccessibleName=title; TabStop=false;
                Cursor=Cursors.Hand; FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
                SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,true);
                Click+=delegate {action();};
            }
            protected override void OnMouseEnter(EventArgs e) { hot=true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hot=false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnPaint(PaintEventArgs e) {
                Graphics g=e.Graphics;
                g.Clear(Selected?Ocean:hot?Color.FromArgb(36,67,99):Navy);
                Color ink=Selected?Snow:Color.FromArgb(211,225,242);
                float scale=Height/46f;
                var save=g.Save();
                g.TranslateTransform((kind>=5?11:19)*scale,13*scale);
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
                    case 5:
                        for(int i=0;i<3;i++) {
                            int x=i==1?13:6,y=4+i*6;
                            g.DrawLine(p,1,y,x-2,y); g.DrawEllipse(p,x-2,y-2,4,4); g.DrawLine(p,x+2,y,19,y);
                        } break;
                    default:
                        g.DrawEllipse(p,1,1,18,18); g.DrawArc(p,7,5,6,6,180,250); g.DrawLine(p,10,11,10,12); g.DrawLine(p,10,14,10,16); break;
                    }
                }
                g.Restore(save);
                int offset=(int)((kind>=5?40:51)*scale);
                WriteLine(g,Text,Font,ink,new Rectangle(offset,0,Width-offset-4,Height));
            }
        }

    }
}
