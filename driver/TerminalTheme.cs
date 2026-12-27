// Desktop drawing for the terminal's existing view state. Coordinates are based on the
// same rows and columns as Frame() and Mouse(). No second event loop or command model.
namespace ComsolCli
{
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Drawing.Text;
    using System.Text.RegularExpressions;

    public sealed partial class Terminal
    {
        public sealed partial class Grid : IDisposable
        {
            public readonly int CellWidth, CellHeight;
            readonly float scale;
            readonly Font body, strong, small, key, mono, monoBold, title, compactTitle, nav, versionFont;
            readonly StringFormat format;
            readonly Dictionary<int,SolidBrush> brushes = new Dictionary<int,SolidBrush>();
            static readonly Regex Sgr = new Regex(@"\x1b\[[0-9;]+m");
            const int Bg=0xf3f6fa, Card=0xffffff, Edge=0xd4dee9, Raised=0xeaf0f6, Active=0xe0edff;
            const int Text=0x122941, Soft=0x425b73, Dim=0x596f84, Sky=0x1257a5, Azure=0x2269c4;
            const int Mint=0x007766, Green=0xe0f5ed, Focus=0xc8eee6, Gold=0x92500a, Error=0xb5223c;
            internal static Color Background { get { return ColorOf(Bg); } }
            internal static Color Foreground { get { return ColorOf(Text); } }
            Bitmap mark;
            int previousPage = -1;
            string previousFooter;

            public Grid(int dpi, int availableWidth, int availableHeight) {
                double factor = Math.Min(Math.Max(1,dpi / 96.0),
                    Math.Min(availableWidth / (94.0 * 10),availableHeight / (22.0 * 30)));
                factor = Math.Max(.75,factor);
                CellWidth = (int)Math.Round(10*factor);
                CellHeight = (int)Math.Round(30*factor);
                scale = Math.Min(CellWidth/10f,CellHeight/30f);
                body = Face("Microsoft YaHei UI",16);
                strong = Face("Microsoft YaHei UI",16,true);
                small = Face("Microsoft YaHei UI",14.5f);
                nav = Face("Microsoft YaHei UI",17,true);
                mono = Face("Consolas",17.3f);
                monoBold = Face("Consolas",17.3f,true);
                key = Face("Consolas",15.5f,true);
                title = Face("Microsoft YaHei UI",21,true);
                compactTitle = Face("Microsoft YaHei UI",17,true);
                versionFont = Face("Consolas",16);
                format = (StringFormat)StringFormat.GenericTypographic.Clone();
                format.LineAlignment = StringAlignment.Center;
                format.FormatFlags |= StringFormatFlags.NoWrap;
                format.Trimming = StringTrimming.EllipsisCharacter;
            }
            Font Face(string family, float pixels, bool bold=false) {
                return new Font(family,pixels*scale,bold ? FontStyle.Bold : FontStyle.Regular,GraphicsUnit.Pixel);
            }
            public void Dispose() {
                foreach (var brush in brushes.Values) brush.Dispose();
                foreach (var font in new[]{body,strong,small,key,mono,monoBold,title,compactTitle,nav,versionFont}) font.Dispose();
                if (mark != null) mark.Dispose();
                format.Dispose();
            }
            static Color ColorOf(int c) { return Color.FromArgb(unchecked((int)0xff000000)|c); }
            SolidBrush Brush(int c) {
                SolidBrush b;
                if (!brushes.TryGetValue(c,out b)) brushes.Add(c,b=new SolidBrush(ColorOf(c)));
                return b;
            }
            int U(double n) { return (int)Math.Round(n*scale); }
            void Label(Graphics g,string text, Font font,int ink,int x,int y,int w,int h,
                       StringAlignment align=StringAlignment.Near) {
                if (string.IsNullOrEmpty(text) || w<1) return;
                format.Alignment = align;
                g.DrawString(text,font,Brush(ink),new Rectangle(x,y,w,h),format);
            }
            void Box(Graphics g,int x,int y,int w,int h,int radius,int fill,int edge=0) {
                if (w<1 || h<1) return;
                int d = Math.Min(2*radius,Math.Min(w,h)-1);
                if (d<2) { g.FillRectangle(Brush(fill),x,y,w,h); return; }
                using (var p = new GraphicsPath()) {
                    p.AddArc(x,y,d,d,180,90);
                    p.AddArc(x+w-d-1,y,d,d,270,90);
                    p.AddArc(x+w-d-1,y+h-d-1,d,d,0,90);
                    p.AddArc(x,y+h-d-1,d,d,90,90);
                    p.CloseFigure();
                    g.FillPath(Brush(fill),p);
                    if (edge != 0) using (var pen=new Pen(ColorOf(edge))) g.DrawPath(pen,p);
                }
            }
            void Line(Graphics g,int c,int x,int y,int w) {
                if (w>0) g.FillRectangle(Brush(c),x,y,w,1);
            }
            void Symbol(Graphics g,string shape,int color,int x,int cy,int size) {
                var state=g.Save();
                g.TranslateTransform(x,cy-size/2);
                g.ScaleTransform(size/20f,size/20f);
                using (var pen = new Pen(ColorOf(color),1.85f)) {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    pen.LineJoin=LineJoin.Round;
                    switch(shape) {
                        case "new":
                            g.DrawEllipse(pen,1.6f,1.6f,16.8f,16.8f);
                            g.DrawLine(pen,6.5f,10,13.5f,10);
                            g.DrawLine(pen,10,6.5f,10,13.5f);
                            break;
                        case "progress":
                            pen.Width=2.7f;
                            g.DrawLine(pen,3,16,3,10); g.DrawLine(pen,10,16,10,3); g.DrawLine(pen,17,16,17,7);
                            break;
                        case "archive":
                            g.DrawRectangle(pen,1,2,18,4);
                            g.DrawLines(pen,new[]{new Point(3,6),new Point(3,17),new Point(17,17),new Point(17,6)});
                            g.DrawLine(pen,8,10,12,10);
                            break;
                        case "check":
                            pen.Width=2.5f;
                            g.DrawLines(pen,new[]{new Point(2,10),new Point(8,16),new Point(18,4)});
                            break;
                        case "arrow":
                            pen.Width=2.6f;
                            g.DrawLines(pen,new[]{new Point(7,4),new Point(13,10),new Point(7,16)});
                            break;
                        case "model":
                            g.DrawPolygon(pen,new[]{new Point(10,1),new Point(18,5),new Point(18,15),new Point(10,19),new Point(2,15),new Point(2,5)});
                            g.DrawLines(pen,new[]{new Point(2,5),new Point(10,9),new Point(18,5)});
                            g.DrawLine(pen,10,9,10,19);
                            break;
                        case "recipe":
                            for(int i=0;i<3;i++) {
                                int yy=4+6*i;
                                g.DrawLine(pen,6,yy,18,yy);
                                g.FillEllipse(Brush(color),.5f,yy-1.5f,3,3);
                            }
                            break;
                        case "cpu":
                            g.DrawRectangle(pen,4,4,12,12);
                            g.FillRectangle(Brush(color),7,7,6,6);
                            for(int i=6;i<=14;i+=4) {
                                g.DrawLine(pen,i,1,i,3); g.DrawLine(pen,i,17,i,19);
                                g.DrawLine(pen,1,i,3,i); g.DrawLine(pen,17,i,19,i);
                            }
                            break;
                    }
                }
                g.Restore(state);
            }
            void Keycap(Graphics g,string text,int x,int cy,int w,bool active=false) {
                int h=U(24);
                Box(g,x,cy-h/2,w,h,U(5),active ? Sky : Card,active ? Sky : Edge);
                Label(g,text,text=="空格"?small:key,active ? Card : Soft,x,cy-h/2,w,h,StringAlignment.Center);
            }
            void Tab(Graphics g,Terminal ui,View tab,int x,int cy,int h) {
                bool current=!ui.deviceMenu && !ui.linkPage && !ui.settings && tab==ui.workspace.view;
                int w=ui.navWidth*CellWidth;
                if(current) {
                    Box(g,x,cy-h/2,w,h,U(7),Active);
                    Box(g,x+w/3,cy+h/2-U(3),w/3,U(3),U(1),Azure);
                }
                string name=ui.TabName(tab);
                bool showIcon=ui.navWidth>=16 && h>=U(34);
                bool showKey=h>=U(24);
                int gap=U(ui.navWidth<10?4:12);
                int labelWidth=Math.Min(U(name.Length*18+4), w-U(26)-gap);
                int start=x+(w-labelWidth-(showIcon?U(30):0)-(showKey?U(26)+gap:0))/2;
                if(showIcon) {
                    Symbol(g,tab==View.Archive?"archive":tab==View.Progress?"progress":"new",current?Sky:Soft,start,cy,U(20));
                    start+=U(30);
                }
                Label(g,name,ui.navWidth<10?small:nav,current?Sky:Soft,start,cy-h/2,labelWidth,h,StringAlignment.Center);
                if(showKey) Keycap(g,PageKeys[(int)tab],start+labelWidth+gap,cy,U(25),current);
            }
            void Header(Graphics g,Terminal ui,int x,int y,int w,int h) {
                g.FillRectangle(Brush(Card),0,y,ui.width*CellWidth,h);
                int cy=y+h/2;
                bool tall=ui.navHeight>1;
                int tx=x+ui.navX*CellWidth;
                int space=tx-x;
                if (tall && space>=U(222) && ui.iconData!=null) {
                    if (mark==null) using(var icon=ui.GetIcon(U(44))) mark=icon.ToBitmap();
                    int size=U(42);
                    g.DrawImage(mark,new Rectangle(x,cy-size/2,size,size));
                    x+=size+U(12); space=tx-x;
                }
                if(ui.inner>=53) {
                    Font face=space>=U(198) && tall ? title : space>=U(158) ? compactTitle : strong;
                    int left=(int)Math.Ceiling(g.MeasureString("COMSOL",face,300,format).Width)+U(6);
                    Label(g,"COMSOL",face,Text,x,y,left,h);
                    Label(g,"控制中台",face,Sky,x+left,y,space-left-U(3),h);
                }
                int stride=(ui.navWidth+ui.navGap)*CellWidth;
                int tabH=tall ? U(43) : h-U(4);
                int end=tx+2*stride+ui.navWidth*CellWidth;
                if(tall) Box(g,tx-U(4),cy-tabH/2-U(4),end-tx+U(8),tabH+U(8),U(10),Bg,Edge);
                for(int i=0;i<PageKeys.Length;i++) Tab(g,ui,(View)i,tx+i*stride,cy,tabH);
                int right=(ui.inset+ui.inner)*CellWidth;
                int bw=ui.deviceButtonWidth*CellWidth, bh=Math.Min(U(37),h-U(2));
                int bx=(ui.inset+ui.deviceButtonX)*CellWidth;
                bool alert=!ui.Active.Selectable;
                Box(g,bx,cy-bh/2,bw,bh,U(9),ui.deviceMenu?Active:Card,ui.deviceMenu?Azure:Edge);
                g.FillEllipse(Brush(alert?Gold:Mint),bx+U(9),cy-U(4),U(8),U(8));
                string suffix=ui.PendingBadge;
                int tail=ui.pendingCount>0?U(ui.deviceButtonWidth>=19?82:38):U(22);
                if(ui.pendingCount==0 && bw>=U(190)) {
                    Keycap(g,"Ctrl+D",bx+bw-tail-U(65),cy,U(62));
                    tail+=U(65);
                }
                string name=(ui.Active.Selectable?"":"离线 ")+ui.Active.Name;
                Label(g,name,bw<U(140)?small:strong,Text,bx+U(21),cy-bh/2,bw-U(21)-tail,bh,StringAlignment.Center);
                if(ui.pendingCount>0) {
                    Box(g,bx+bw-tail,cy-U(12),tail-U(6),U(24),U(7),0xffefd6);
                    Label(g,suffix.Trim(),small,Gold,bx+bw-tail,cy-bh/2,tail-U(6),bh,StringAlignment.Center);
                } else Label(g,suffix.Trim(),small,Sky,bx+bw-U(22),cy-bh/2,U(22),bh,StringAlignment.Center);
                if(right-bx-bw >= (ui.version.Length+1)*CellWidth)
                    Label(g,ui.version,versionFont,Soft,bx+bw,y,right-bx-bw,h,StringAlignment.Far);
                if(tall) Line(g,Edge,ui.inset*CellWidth,y+h-1,w);
            }

            void ModeBar(Graphics g,Terminal ui,int x,int y,int w) {
                int h=CellHeight;
                Keycap(g,"M",x,y+h/2,U(25));
                int xx=x+3*CellWidth;
                for (int i=0;i<Modes.Length;i++) {
                    int width=(Width(Modes[i])+2)*CellWidth;
                    bool selected=i==ui.workspace.mode;
                    Box(g,xx,y,width,h,U(6),selected?Active:Card,selected?Azure:Edge);
                    Label(g,Modes[i],selected?strong:body,selected?Sky:Soft,xx,y,width,h,StringAlignment.Center);
                    xx+=width+CellWidth;
                }
                string counts="已选  "+ui.Models.Count+" 个模型";
                if(ui.workspace.mode!=1) counts+="   /   "+ui.workspace.recipes.Count+" 个配方";
                if(x+w-xx>=TextSpan(g,counts,small)) Label(g,counts,small,Soft,xx,y,x+w-xx,h,StringAlignment.Far);
            }
            int TextSpan(Graphics g,string text,Font font) {
                if(string.IsNullOrEmpty(text)) return 0;
                return (int)Math.Ceiling(g.MeasureString(text,font,32767,format).Width)+U(3);
            }
            // Keep both the experiment prefix and run suffix in proportional fonts.
            string FitName(Graphics g,string name,Font font,int width) {
                if(string.IsNullOrEmpty(name) || width<=0) return "";
                if(TextSpan(g,name,font)<=width) return name;
                int lo=0, hi=name.Length;
                string result="…";
                while(lo+1<hi) {
                    int length=(lo+hi)/2, head=(length+1)/2, tail=name.Length-length/2;
                    if(char.IsHighSurrogate(name[head-1])) head--;
                    if(tail<name.Length && char.IsLowSurrogate(name[tail])) tail++;
                    string candidate=name.Substring(0,head)+"…"+name.Substring(tail);
                    if(TextSpan(g,candidate,font)<=width) { lo=length; result=candidate; }
                    else hi=length;
                }
                return result;
            }
            void Pane(Graphics g,Terminal ui,bool model,int x,int y,int w,int row) {
                ChoiceList list=ui.inArchive?ui.workspace.archived:model?ui.Models:ui.workspace.recipes;
                bool focus=ui.inArchive || ui.workspace.pane==(model?0:1);
                int count=list.Items.Length, h=CellHeight, cy=y+h/2;
                if(row<0) {
                    int color=focus?Sky:Soft;
                    Box(g,x,y,w,h,U(8),focus?Active:Raised);
                    g.FillRectangle(Brush(focus?Active:Raised),x,cy,w,y+h-cy);
                    if(focus) Line(g,Azure,x,y+h-1,w);
                    bool compact=w<U(215);
                    int start=x+U(compact?8:14), end=x+w-U(compact?8:14);
                    if(!compact) {
                        Symbol(g,ui.inArchive?"archive":model?"model":"recipe",color,start,cy,U(18));
                        start+=U(26);
                    }
                    string caption=ui.inArchive?"归档模型":model?"模型":"配方";
                    int titleWidth=TextSpan(g,caption,strong);
                    Label(g,caption,strong,focus?Text:Soft,start,y,titleWidth,h);
                    start+=titleWidth+U(10);
                    string range=(count==0?0:list.Index+1)+"/"+count;
                    int digits=TextSpan(g,range,key);
                    string note=list.Numbers;
                    if(note.Length==0 && (list.HasMarks || (count>0 && list.Count==0))) note="已选 "+list.Count;
                    if(note.Length>0 && TextSpan(g,note,small)+digits+U(12)>end-start)
                        Label(g,note,small,color,start,y,end-start,h,StringAlignment.Far);
                    else {
                        Label(g,note,small,color,start,y,end-start-digits-U(10),h);
                        Label(g,range,key,color,start,y,end-start,h,StringAlignment.Far);
                    }
                    return;
                }
                if(row==ui.rows-1) {
                    Box(g,x,y,w,h,U(8),Card);
                    g.FillRectangle(Brush(Card),x,y,w,h/2);
                } else g.FillRectangle(Brush(Card),x,y,w,h);
                int index=list.Top+row;
                if(index<count) {
                    bool here=focus && index==list.Index;
                    bool selected=(!focus || list.HasMarks) && list.Marked(index);
                    int tint=here?Sky:selected?Mint:Dim;
                    int num=U(10*Math.Max(2,count.ToString().Length));
                    int numberX=x+U(w<U(240)?9:22);
                    if(here || selected) {
                        int fill=selected?(here?Focus:Green):Active;
                        Box(g,x+U(4),y+1,w-U(8),h-2,U(4),fill,here?Azure:0);
                    }
                    if(here && w>=U(240)) Symbol(g,"arrow",Sky,x+U(6),cy,U(14));
                    Label(g,(index+1).ToString(),key,tint,numberX,y,num,h,StringAlignment.Far);
                    if(selected) Symbol(g,"check",Mint,numberX+num+U(5),cy,U(15));
                    int from=numberX+num+U(25), room=x+w-from-U(10);
                    Font face=here?strong:body;
                    Label(g,FitName(g,list.Items[index],face,room),face,Text,from,y,room,h);
                } else if(row==0) {
                    string empty=!ui.workspace.ready?"读取中…":ui.inArchive?"暂无归档模型":model?"暂无模型":"暂无配方";
                    Label(g,empty,small,Dim,x+U(10),y,w-U(20),h,StringAlignment.Center);
                }
                if(count>ui.rows) {
                    int thumb=Math.Max(1,ui.rows*ui.rows/count);
                    int start=(ui.rows-thumb)*list.Top/(count-ui.rows);
                    if(row>=start && row<start+thumb)
                        g.FillRectangle(Brush(focus?Azure:Dim),x+w-U(4),y,U(3),h);
                }
            }
            void Meter(Graphics g,int x,int cy,int w,int h,int pct,int color) {
                if(w<1) return;
                Box(g,x,cy-h/2,w,h,h/2,Edge);
                if(pct>0) Box(g,x,cy-h/2,Math.Min(w,Math.Max(U(3),(int)Math.Round(w*pct*.01))),h,h/2,color);
            }
            void CpuChoice(Graphics g,int x,int y,int w,bool chosen,bool focus) {
                Box(g,x,y+1,w,CellHeight-1,U(6),chosen?(focus?Focus:Green):Card,chosen?(focus?Azure:Mint):Edge);
                if(chosen) Symbol(g,focus?"arrow":"check",focus?Sky:Mint,x+U(6),y+CellHeight/2,U(14));
            }
            void Cpu(Graphics g,Terminal ui,int x,int y,int w) {
                int h=CellHeight,cy=y+h/2;
                bool single=ui.workspace.layout.Length==1, focus=!ui.monitor && ui.workspace.pane==2;
                int labelColor=focus?Sky:Soft;
                if(focus) Box(g,x,y,U(102),h,U(7),Active);
                Symbol(g,"cpu",labelColor,x+U(8),cy,U(18));
                Label(g,ui.monitor?"CPU":"CPU 组",strong,labelColor,x+U(34),y,U(70),h);
                if(!single) {
                    string page=ui.cpuLast-ui.cpuFirst<ui.workspace.layout.Length?
                        (ui.cpuFirst+1)+"–"+ui.cpuLast+" / "+ui.workspace.layout.Length+"     ":"";
                    string stamp=ui.SampleLabel.Length>0?ui.SampleLabel+"     ":"";
                    Label(g,page+stamp+"总占用  "+ui.Usage(-1),small,Soft,x+U(112),y,w-U(112),h,StringAlignment.Far);
                    y+=h; cy+=h;
                } else if(ui.SampleLabel.Length>0) Label(g,ui.SampleLabel,small,Soft,x,y,w,h,StringAlignment.Far);
                if(!ui.monitor) {
                    int auto=x+ui.cpuAuto*CellWidth, aw=ui.cpuAutoWidth*CellWidth;
                    bool chosen=ui.workspace.cpu==0;
                    CpuChoice(g,auto,y,aw,chosen,focus);
                    Label(g,"自动",strong,chosen?Mint:Soft,auto+(chosen?U(13):0),y,aw-(chosen?U(13):0),h,StringAlignment.Center);
                }
                int gap=(ui.inner>=66?2:1)*CellWidth;
                for(int i=ui.cpuFirst;i<ui.cpuLast;i++) {
                    int xx=x+(ui.cpuStart+(i-ui.cpuFirst)*ui.cpuWidth)*CellWidth;
                    int width=ui.cpuWidth*CellWidth-gap;
                    bool chosen=!ui.monitor && ui.workspace.cpu==i+1;
                    CpuChoice(g,xx,y,width,chosen,focus);
                    int pad=U(width<U(160)?7:12);
                    int start=xx+(chosen?U(23):pad), end=xx+width-pad;
                    string group="G"+ui.workspace.layout[i].Id;
                    int groupWidth=TextSpan(g,group,monoBold);
                    Label(g,group,monoBold,chosen?Mint:Text,start,y,groupWidth,h);
                    int pct=ui.Load(i), from=start+groupWidth+U(8), right=end-U(46);
                    string cores=ui.workspace.layout[i].Count+" 核";
                    int coreSpan=TextSpan(g,cores,small)+U(10);
                    if(right-from>=coreSpan) {
                        Label(g,cores,small,Soft,from,y,coreSpan,h);
                        from+=coreSpan;
                    }
                    if(right-from>=U(24)) Meter(g,from,cy,right-from,U(6),pct,pct>=90?Gold:Mint);
                    Label(g,ui.Usage(i),monoBold,pct>=90?Gold:Text,end-U(44),y,U(44),h,StringAlignment.Far);
                }
            }

            void Job(Graphics g,Terminal ui,UiJob j,bool here,bool archive,int x,int y,int w,int lines) {
                int h=CellHeight, cy=y+h/2;
                bool running=!archive && j.Status=="running";
                int color=j.Status=="failed"?Error:j.Status=="done" || j.Export?Mint:running?Sky:Soft;
                Box(g,x,y,w,h*lines,U(lines>1?8:5),here?Active:Card,here?Azure:Edge);
                if(here) Symbol(g,"arrow",Sky,x+U(6),cy,U(15));
                int left=x+U(25), end=x+w-U(14);
                int stage=Math.Min(w/3,Math.Max(U(w>=U(630)?98:74),TextSpan(g,j.Stage,strong)+U(12)));
                Label(g,j.Stage,strong,color,left,y,stage-U(6),h);
                string tail=running || j.Status=="pending"?ui.JobCpu(j):j.Elapsed<0?"":Duration(j.Elapsed);
                if(ui.inner>=(archive?60:78) && !string.IsNullOrEmpty(j.When)) tail=j.When+"    "+tail;
                var tailFont=running?small:mono;
                int span=TextSpan(g,tail,tailFont);
                Label(g,tail,tailFont,Soft,end-span,y,span,h,StringAlignment.Far);
                int space=end-left-stage-span-U(12);
                Font face=here || running?strong:body;
                Label(g,FitName(g,j.Name,face,space),face,Text,left+stage,y,space,h);
                if(!running) {
                    if(lines>1) Label(g,j.Detail,small,j.Status=="failed"?Error:Soft,left,y+h,end-left,h);
                    return;
                }
                Meter(g,left,cy+h,end-left-U(60),U(8),j.Pct,j.Export?Mint:Azure);
                Label(g,j.Pct<0?"--":j.Pct+"%",monoBold,color,end-U(55),y+h,U(55),h,StringAlignment.Far);
                string due="预计 "+Due(j.At,j.Eta).TrimStart('@');
                string clocks="已用 "+Duration(j.Elapsed)+(j.RoughEta?"     粗估剩余 ":"     剩余 ")+Duration(j.Eta);
                int dw=TextSpan(g,due,strong);
                if(TextSpan(g,clocks,small)>end-left-dw-U(22))
                    clocks="+"+Duration(j.Elapsed)+(j.RoughEta?"  粗估 ":"  ~")+Duration(j.Eta);
                int cw=TextSpan(g,clocks,small);
                int top=y+2*h-U(2);
                Label(g,due,strong,color,end-dw,top,dw,h,StringAlignment.Far);
                Label(g,clocks,small,Text,left,top,end-left-dw-U(22),h,StringAlignment.Far);
                Label(g,j.Detail,small,Soft,left,top,end-left-dw-cw-U(45),h);
            }
            void DeviceList(Graphics g,Terminal ui) {
                int h=CellHeight, x=(ui.inset+ui.deviceX)*CellWidth, w=ui.deviceWidth*CellWidth;
                int y=(ui.renaming?ui.renameY-2:ui.deviceY-1)*h;
                int label=U(ui.renaming?86:56);
                Label(g,ui.renaming?"重命名":"设备",nav,Text,x+U(6),y,label,h);
                Label(g,ui.renaming?ui.Focused.Name:"当前目标  "+ui.Active.Name,small,Soft,x+label,y,w-label-U(85),h);
                Label(g,(ui.deviceIndex+1)+" / "+ui.devices.Length,mono,Sky,x,y,w-U(10),h,StringAlignment.Far);
                if(ui.renaming) {
                    Label(g,"此名称仅在本机显示",small,Soft,x+U(10),y+h,w-U(20),h);
                    Box(g,x,y+2*h,w,h,U(5),Raised,Azure);
                    Label(g,ui.renameText,body,Text,x+U(10),y+2*h,w-U(20),h);
                    Label(g,ui.renameText.Length+" / 24      Ctrl+A  全选      Ctrl+V  粘贴",small,Soft,x+U(10),y+3*h,w-U(20),h);
                } else {
                    int step=ui.deviceStep*h, margin=ui.deviceStep==2?U(3):1;
                    bool latency=w>=U(560);
                    int statusX=x+w-U(latency?180:87), roleX=statusX-U(latency?83:65);
                    int versionX=roleX-U(latency?114:78);
                    for(int i=ui.deviceTop;i<ui.deviceTop+ui.deviceCount;i++) {
                        DeviceInfo d=ui.devices[i];
                        int row=ui.deviceY*h+(i-ui.deviceTop)*step, cy=row+step/2;
                        bool focus=i==ui.deviceIndex, current=d.Id==ui.activeId;
                        int ink=d.Pending||(!d.Local&&!d.Paired)?Gold:d.Online||d.Local?Mint:Soft;
                        Box(g,x,row+margin,w,step-2*margin,U(6),focus?Active:Card,focus?Azure:Edge);
                        if(current) Box(g,x+U(28),cy-U(11),U(24),U(22),U(6),Green);
                        if(focus) Symbol(g,"arrow",Sky,x+U(10),cy,U(14));
                        if(current) Symbol(g,"check",Mint,x+U(32),cy,U(16));
                        bool detail=ui.deviceStep==2&&!string.IsNullOrEmpty(d.Detail);
                        int labelX=x+U(58), area=versionX-labelX-U(10);
                        Label(g,d.Name,current||focus?strong:body,current?Mint:Text,labelX,row,area,detail?h:step);
                        if(detail) Label(g,d.Detail,small,Soft,labelX,row+h-U(3),area,h);
                        Label(g,ui.DeviceVersion(d),small,Soft,versionX,row,roleX-versionX-U(6),step);
                        Label(g,d.Role,small,d.Controller?Sky:Soft,roleX,row,statusX-roleX-U(4),step);
                        int badge=U(71), bh=Math.Min(step-2*margin-U(4),U(24));
                        Box(g,statusX,cy-bh/2,badge,bh,bh/2,ink==Mint?Green:Raised);
                        g.FillEllipse(Brush(ink),statusX+U(8),cy-U(3),U(6),U(6));
                        Label(g,d.Status,small,ink,statusX+U(16),row,badge-U(19),step,StringAlignment.Center);
                        if(latency&&d.Online) Label(g,d.Latency,mono,Soft,x+w-U(104),row,U(86),step,StringAlignment.Far);
                    }
                    ScrollThumb(g,x+w-U(6),ui.deviceY*h,step,ui.deviceCount,ui.devices.Length,ui.deviceTop);
                    Label(g,ui.DeviceDetail,small,Soft,x+U(9),(ui.deviceActionY-1)*h,w-U(18),h);
                }
                string[] actions=ui.DeviceActions;
                ConsoleKey[] keys=ui.DeviceActionKeys;
                for(int i=0;i<actions.Length;i++) {
                    int left=x+i*ui.deviceWidth/actions.Length*CellWidth;
                    int width=x+(i+1)*ui.deviceWidth/actions.Length*CellWidth-left;
                    int row=ui.deviceActionY*h;
                    bool primary=ui.renaming?i==0:keys[i]==ConsoleKey.F3;
                    Box(g,left+U(2),row+1,width-U(4),h-2,U(5),primary?Active:Card,primary?Azure:Edge);
                    string shortcut=keys[i]==ConsoleKey.Escape?"Esc":keys[i].ToString();
                    string action=ui.renaming?actions[i]:actions[i].Split(' ')[0];
                    int cap=U(14+9*shortcut.Length),content=U(40)+cap;
                    if(width>=content+U(8)){
                        int origin=left+(width-content)/2;
                        Label(g,action,small,primary?Sky:Text,origin,row,U(38),h);
                        Keycap(g,shortcut,origin+U(40),row+h/2,cap,primary);
                    }else Label(g,actions[i],small,primary?Sky:Text,left,row,width,h,StringAlignment.Center);
                }
            }
            void ScrollThumb(Graphics g,int x,int y,int step,int visible,int total,int top) {
                if(visible<=0 || total<=visible) return;
                int span=visible*step, thumb=Math.Max(U(12),span*visible/total);
                int offset=(span-thumb)*top/(total-visible);
                Box(g,x,y+offset,U(4),thumb,U(2),Azure);
            }
            void OptionSwitch(Graphics g,int right,int cy,bool on) {
                int h=U(20), w=U(36), gap=U(3), dot=h-2*gap;
                Box(g,right-w,cy-h/2,w,h,h/2,on?Mint:Soft);
                g.FillEllipse(Brush(Card),right-(on?h:w)+gap,cy-h/2+gap,dot,dot);
                Label(g,on?"开":"关",small,on?Mint:Soft,right-w-U(36),cy-h/2,U(26),h,StringAlignment.Far);
            }
            void OptionRow(Graphics g,int x,int y,int width,int height,bool selected) {
                int pad=height>CellHeight?U(3):1;
                Box(g,x,y+pad,width,height-2*pad,U(6),selected?Active:Card,selected?Azure:Edge);
                if(selected) Symbol(g,"arrow",Sky,x+U(10),y+height/2,U(16));
            }
            void RouteCards(Graphics g,Terminal ui,int x,int w){
                int h=CellHeight,half=w/2,top=(ui.linkY-3)*h;
                int count=Math.Max(ui.campusCount,ui.linkActions.Length-ui.campusCount);
                int step=h*ui.linkStep;
                for(int col=0;col<2;col++){
                    bool campus=col==0;
                    int first=campus?0:ui.campusCount,last=campus?ui.campusCount:ui.linkActions.Length;
                    int left=x+half*col+(campus?0:CellWidth),width=half-CellWidth;
                    int ink=campus?Sky:Mint;
                    bool active=ui.linkTitle.Contains(campus?"校园直连":"飞连");
                    Box(g,left,top,width,3*h+step*count+U(6),U(8),Card,active?ink:Edge);
                    Label(g,campus?"校园直连":"飞连 / VPN",nav,ink,left+U(16),top+U(4),width-U(24),h);
                    if(active){
                        int chip=U(70);
                        Box(g,left+width-chip-U(14),top+U(7),chip,U(24),U(12),campus?Active:Green);
                        Label(g,ui.linked?"已连接":"已选",small,ink,left+width-chip-U(14),top+U(7),chip,U(24),StringAlignment.Center);
                    }
                    Line(g,Edge,left+U(16),top+2*h+h/2,width-U(32));
                    string hint=campus?(ui.canRemote?"先在本机恢复，再在计算端恢复":"先让控制端恢复，再点下方恢复"):
                        (ui.canRemote?"先连飞连，再粘贴计算端线路":"先选网卡，再复制线路给控制端");
                    Label(g,hint,small,Soft,left+U(16),top+h+U(4),width-U(28),h);
                    for(int j=first;j<last;j++){
                        int yy=top+3*h+step*(j-first);
                        bool chosen=ui.linkChoice==j;
                        int margin=ui.linkStep==2?U(4):1;
                        Box(g,left+U(8),yy+margin,width-U(16),step-margin*2,U(8),
                            chosen?(campus?Active:Green):Raised,chosen?ink:0);
                        if(chosen)Symbol(g,"arrow",ink,left+U(15),yy+step/2,U(15));
                        string title=ui.linkActions[j];
                        int dot=title.IndexOf('·');
                        Label(g,dot<0?title:title.Substring(dot+1).Trim(),chosen?strong:body,chosen?ink:Text,
                            left+U(37),yy,width-U(52),step);
                    }
                }
            }
            void Preferences(Graphics g,Terminal ui,int x,int y) {
                x+=ui.settingsX*CellWidth;
                int w=ui.settingsWidth*CellWidth,h=CellHeight,end=x+w-U(20);
                int side=ui.settingsSide*CellWidth;
                if(side>0){
                    if(ui.settingY>ui.navHeight) Label(g,"设置",nav,Text,x+U(12),y,side,h);
                    int section=!ui.linkPage?0:ui.sideCount<4?1:ui.routeSection?2:ui.accessSection?3:1;
                    for(int k=0;k<ui.sideCount;k++){
                        bool selected=section==k;
                        int row=(ui.settingY+k*2)*h;
                        if(selected){
                            Box(g,x,row+U(3),side-U(20),2*h-U(6),U(6),Active);
                            Box(g,x,row+h-U(12),U(3),U(24),U(1),Sky);
                        }
                        string name=k==0?"常规与更新":k==1?"设备":k==2?"网络线路":"访问权限";
                        Label(g,name,strong,selected?Sky:Soft,x+U(12),row,side-U(32),2*h);
                        string shortcut=k==0?"F2":k==1?"Ctrl+D":k==2?"F4":"F6";
                        int keyWidth=U(k==1?68:34);
                        Keycap(g,shortcut,x+side-U(32)-keyWidth,row+h,keyWidth,selected);
                    }
                    x+=side;w-=side;
                }
                if(ui.linkPage){
                    string heading=ui.ManagedTitle;
                    int back=13*CellWidth;
                    Label(g,heading,nav,Text,x,y,w-back-U(10),h);
                    Box(g,x+w-back,y+1,back,h-2,U(7),Raised,Edge);
                    Label(g,"返回",small,Sky,x+w-back,y,back-U(42),h,StringAlignment.Center);
                    Keycap(g,"Esc",x+w-U(52),y+h/2,U(42));
                    int row=ui.settingY*h;
                    Label(g,ui.linkTitle,strong,Text,x+U(8),row,w-U(12),h);
                    Label(g,ui.linkNote,small,Soft,x+U(8),row+h,w-U(12),h);
                    if(ui.routeGrid){RouteCards(g,ui,x,w);return;}
                    row=ui.linkY*h;
                    for(int j=ui.linkTop;j<ui.linkTop+ui.linkCount;j++){
                        bool sel=j==ui.linkChoice;
                        int size=h*ui.linkStep;
                        OptionRow(g,x,row,w,size,sel);
                        string action=ui.linkActions[j];
                        bool toggle=ui.linkStage=="policy"&&(action.EndsWith("    开")||action.EndsWith("    关"));
                        bool folder=ui.linkStage=="browse"&&action.StartsWith("▸  ");
                        if(toggle){
                            OptionSwitch(g,end,row+size/2,action.EndsWith("开"));
                            action=action.Substring(0,action.Length-5);
                        }
                        if(folder){
                            int fx=x+U(34),fy=row+size/2;
                            Box(g,fx,fy-U(8),U(9),U(6),2,Gold);
                            Box(g,fx,fy-U(5),U(18),U(12),2,Gold);
                            action=action.Substring(3);
                        }
                        Label(g,action,sel?strong:body,sel?Sky:Text,x+U(folder?62:35),row,w-U(toggle?110:folder?78:48),size);
                        row+=size;
                    }
                    ScrollThumb(g,x+w-U(6),ui.linkY*h,h*ui.linkStep,ui.linkCount,ui.linkActions.Length,ui.linkTop);
                    if(ui.linkPct>=0){
                        int width=w-U(84);
                        Box(g,x,row+h/2-U(4),width,U(8),U(4),Edge);
                        if(ui.linkPct>0)Box(g,x,row+h/2-U(4),Math.Max(U(8),width*ui.linkPct/100),U(8),U(4),Mint);
                        Label(g,ui.linkPct+"%",strong,Mint,x,row,w,h,StringAlignment.Far);
                    }
                    for(int j=ui.linkOffset;j<Math.Min(ui.linkItems.Length,ui.linkOffset+ui.linkVisible);j++,row+=h)
                        Label(g,(j+1)+"    "+ui.linkItems[j],body,Text,x+U(10),row,w-U(14),h);
                    return;
                }
                if(ui.settingY>ui.navHeight) {
                    Label(g,side>0?"常规与更新":"设置",nav,Text,x,y,w,h);
                    Label(g,"GitHub     "+ui.repository,body,Soft,x+U(126),y,w-U(126),h,StringAlignment.Far);
                }
                y=ui.settingY*h;
                int step=h*ui.settingStep;
                foreach(int i in ui.SettingIds()) {
                    bool current=i==ui.setting;
                    int cy=y+step/2;
                    OptionRow(g,x,y,w,step,current);
                    int valueWidth=IsSwitch(i)?U(78):Math.Min(w/2,U(130));
                    Label(g,ui.SettingLabel(i),current?strong:body,current?Sky:Text,x+U(34),y,end-x-U(46)-valueWidth,step);
                    if(IsSwitch(i)) {
                        OptionSwitch(g,end,cy,ui.switches[i]);
                    } else if(i==Check && !ui.checking) Keycap(g,"Enter",end-U(60),cy,U(60),current);
                    else {
                        Label(g,ui.SettingValue(i),strong,i==Install?Gold:Sky,end-valueWidth,y,valueWidth,step,StringAlignment.Far);
                    }
                    y+=step;
                }
                if(y/h<ui.height-2) Label(g,ui.updateMessage,small,ui.updateVersion.Length>0?Gold:Soft,x,y,w,h,StringAlignment.Far);
            }
            // Frame computes hit targets and scroll offsets. Compare its rows in logical
            // groups, so a CPU sample never triggers a repaint of unchanged lists.
            public Rectangle PaintFrame(Terminal ui,Graphics g,int cols,int rows,ref string[] previous) {
                lock(ui.sync) {
                    string[] lines=ui.Frame(cols,rows);
                    int page=cols<42 || rows<12 ? -1 : ui.deviceMenu?6:ui.linkPage?5:ui.settings?3:ui.workspace.history?2:ui.inArchive?4:ui.monitor?1:0;
                    // Console clipping can hide keys that still fit in the desktop strip.
                    string footer=page<0?"":ui.pendingConfirmation!=null?"confirm":
                        String.Join("|",ui.footerHints)+"|"+ui.windowHint+"|"+ui.badgeText;
                    bool full=previous==null || lines.Length!=previous.Length || page!=previousPage;
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    if(full) { buttons.Clear(); g.Clear(ColorOf(Bg)); }
                    int h=CellHeight, x=ui.inset*CellWidth, w=ui.inner*CellWidth;
                    int first=rows,last=0;
                    int cpuTop=ui.cpuY-(ui.workspace.layout.Length==1?0:1);
                    for(int row=0,n;row<lines.Length;row+=n) {
                        n=1;
                        int idx=-1, offset=row-ui.jobY;
                        if(page>=0 && row==0) n=ui.navHeight;
                        else if((page==3||page==5||page==6) && row==ui.navHeight) n=rows-2-row;
                        else if((page==0 || page==1) && row==cpuTop) n=ui.cpuY-cpuTop+1;
                        else if(page==1 && offset>=0 && offset<ui.jobHits.Count) {
                            idx=ui.jobHits[offset];
                            while(idx>=0 && offset+n<ui.jobHits.Count && ui.jobHits[offset+n]==idx) n++;
                        }
                        if(!full && (row!=ui.badgeY || footer==previousFooter)) {
                            int i=row;
                            while(i<row+n && previous[i]==lines[i]) i++;
                            if(i==row+n) continue;
                        }
                        int y=row*h;
                        first=Math.Min(first,row);
                        last=row+n;
                        if(!full) g.FillRectangle(Brush(Bg),0,y,cols*CellWidth,n*h);
                        if(page<0) Label(g,Sgr.Replace(lines[row],""),body,Text,0,y,cols*CellWidth,h);
                        else if(row==0) Header(g,ui,x,y,w,n*h);
                        else if(row==ui.badgeY) Footer(g,ui,x,y,w);
                        else if(page==6 && row==ui.navHeight) DeviceList(g,ui);
                        else if(row==rows-2 && ui.linkPct>=0 && !ui.linkPage && !ui.deviceMenu && ui.pendingConfirmation==null && !ui.restoringDevice && ui.notice.Length==0){
                            int length=w/4,fill=length*ui.linkPct/100;
                            Box(g,x,y+h/2-U(4),length,U(8),U(4),Edge);
                            if(fill>0)Box(g,x,y+h/2-U(4),Math.Max(U(8),fill),U(8),U(4),Mint);
                            Label(g,ui.linkPct+"%",strong,Mint,x+length+U(14),y,U(60),h);
                            Label(g,ui.linkNote,small,Soft,x+length+U(76),y,w-length-U(78),h);
                        }
                        else if((page==3||page==5) && row==ui.navHeight) Preferences(g,ui,x,(ui.settingY-1)*h);
                        else if((page==0 || page==1) && row==cpuTop) Cpu(g,ui,x,y,w);
                        else if(page==0 && row==ui.modeY) ModeBar(g,ui,x,y,w);
                        else if(page==4 && row>=ui.panelY && row<ui.itemsY+ui.rows)
                            Pane(g,ui,true,x,y,w,row-ui.itemsY);
                        else if(page==0 && row>=ui.panelY && row<ui.itemsY+ui.rows) {
                            int left=ui.leftWidth*CellWidth, start=left+2*CellWidth;
                            Pane(g,ui,true,x,y,left,row-ui.itemsY);
                            if(ui.workspace.mode!=1) Pane(g,ui,false,x+start,y,w-start,row-ui.itemsY);
                        } else if(idx>=0) Job(g,ui,ui.workspace.jobs[idx],ui.workspace.job==idx,false,x,y,w,n);
                        else if(page==2 && row>=ui.recordY && row<ui.recordY+ui.recordCount &&
                            (idx=ui.workspace.record/ui.recordCount*ui.recordCount+row-ui.recordY)<ui.workspace.records.Length)
                            Job(g,ui,ui.workspace.records[idx],idx==ui.workspace.record,true,x,y,w,1);
                        else {
                            if((page==1 || page==2) && row==ui.summaryY) {
                                int right=Math.Max(U(65),Width(ui.summaryIndex)*CellWidth+U(12));
                                Label(g,ui.summaryTitle,strong,Sky,x,y,w-right,h);
                                Label(g,ui.summaryIndex,page==1?body:key,Soft,x,y,w,h,StringAlignment.Far);
                            } else {
                                string text=Sgr.Replace(lines[row],"").Trim();
                                if(text.Length==0) continue;
                                int color=row==rows-2? (ui.pendingConfirmation!=null && ui.pendingConfirmation.Kind=="Kill"?Error:Gold):
                                    page==0 && ui.confirmation.Length>0?Mint:Soft;
                                Label(g,text,color==Soft?small:strong,color,x+U(8),y,w-U(12),h);
                            }
                        }
                    }
                    previous=lines;
                    previousPage=page;
                    previousFooter=footer;
                    if(full) return new Rectangle(0,0,cols*CellWidth,rows*h);
                    return last>first?new Rectangle(0,first*h,cols*CellWidth,(last-first)*h):Rectangle.Empty;
                }
            }
            public Bitmap Snapshot(Terminal ui,int cols,int rows) {
                var bitmap=new Bitmap(cols*CellWidth,rows*CellHeight);
                string[] previous=null;
                using(var g=Graphics.FromImage(bitmap)) PaintFrame(ui,g,cols,rows,ref previous);
                return bitmap;
            }
        }
    }
}
