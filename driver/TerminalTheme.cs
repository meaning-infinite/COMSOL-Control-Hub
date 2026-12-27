// Native desktop controls. No terminal rows, ANSI formatting or console hit testing.
namespace ComsolCli
{
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Windows.Forms;

    public sealed partial class Terminal
    {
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
                g.TranslateTransform(19*scale,13*scale);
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
                int offset=(int)(51*scale);
                WriteLine(g,Text,Font,ink,new Rectangle(offset,0,Width-offset-4,Height));
            }
        }

        sealed class PickList : ListBox
        {
            readonly ToolTip tip=new ToolTip { InitialDelay=400, AutoPopDelay=16000 };
            int hover=-1;
            public ChoiceList Data;
            public bool CurrentPane;
            public Action<int> Pick;
            public PickList() {
                BorderStyle=BorderStyle.None; DrawMode=DrawMode.OwnerDrawFixed;
                IntegralHeight=false; TabStop=false; BackColor=Snow; SelectionMode=SelectionMode.None;
                Cursor=Cursors.Hand;
            }
            protected override void Dispose(bool disposing) { if(disposing) tip.Dispose(); base.Dispose(disposing); }
            protected override void OnMouseMove(MouseEventArgs e) {
                int index=IndexFromPoint(e.Location);
                if(index!=hover) {
                    hover=index;
                    tip.SetToolTip(this,index<0?"":Items[index].ToString());
                    Invalidate();
                }
                base.OnMouseMove(e);
            }
            protected override void OnMouseLeave(EventArgs e) { hover=-1; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnMouseDown(MouseEventArgs e) {
                int i=IndexFromPoint(e.Location);
                if(e.Button==MouseButtons.Left && e.Clicks==1 && i>=0) Pick(i);
                base.OnMouseDown(e);
            }
            int indexShown=-1;
            string marks="";
            public void Bind(ChoiceList list,bool current) {
                bool reset=Data!=list;
                if(reset) {
                    BeginUpdate();
                    try {
                        Data=list; hover=-1; indexShown=-1; Items.Clear(); Items.AddRange(list.Items);
                    } finally { EndUpdate(); }
                }
                string stamp=String.Join(",",list.Selected());
                if(!reset && CurrentPane==current && indexShown==list.Index && stamp==marks) return;
                CurrentPane=current;
                if(indexShown!=list.Index) {
                    int n=Math.Max(1,ClientSize.Height/ItemHeight);
                    if(list.Index<TopIndex || list.Index>=TopIndex+n) TopIndex=Math.Max(0,list.Index-n/2);
                }
                indexShown=list.Index; marks=stamp; Invalidate();
            }
            protected override void OnDrawItem(DrawItemEventArgs e) {
                if(e.Index<0 || Data==null || e.Index>=Data.Items.Length) return;
                var r=e.Bounds;
                bool selected=Data.Marked(e.Index), focus=CurrentPane && Data.Index==e.Index;
                using(var b=new SolidBrush(focus?Ice:e.Index==hover?Paper:Snow)) e.Graphics.FillRectangle(b,r);
                int side=ItemHeight*4/10, x=ItemHeight/3, y=r.Top+(r.Height-side)/2;
                if(selected) {
                    using(var b=new SolidBrush(Ocean)) e.Graphics.FillRectangle(b,x,y,side,side);
                    using(var p=new Pen(Snow,Math.Max(1.5f,side/8f)))
                        e.Graphics.DrawLines(p,new[]{new Point(x+side/5,y+side/2),new Point(x+side*2/5,y+side*3/4),new Point(x+side*4/5,y+side/4)});
                } else using(var p=new Pen(Stroke)) e.Graphics.DrawRectangle(p,x,y,side,side);
                int left=x+side+x;
                WriteLine(e.Graphics,(e.Index+1).ToString(),Font,Slate,new Rectangle(left,r.Top,ItemHeight,r.Height));
                left+=ItemHeight;
                WriteLine(e.Graphics,Data.Items[e.Index],Font,selected?Ocean:Navy,new Rectangle(left,r.Top,r.Width-left-8,r.Height));
            }
        }
    }
}
