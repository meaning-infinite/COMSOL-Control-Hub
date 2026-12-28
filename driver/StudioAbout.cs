namespace ComsolCli {
    using System.Drawing;
    using System.IO;
    using System.Text.RegularExpressions;
    using System.Windows.Forms;
    using System.Collections.Generic;

    public sealed partial class Terminal {
        string installation="";
        // Render the packaged README locally. No HTML execution or network image requests.
        sealed class Guide : System.Windows.Forms.Panel {
            readonly List<Bitmap> pictures=new List<Bitmap>();
            readonly List<Control> blocks=new List<Control>();
            readonly Dictionary<Control,Label> bullets=new Dictionary<Control,Label>();
            Font heading,subheading;
            public void SetZoom(float value) {
                var before=Font; var oldTitle=heading;var oldSection=subheading;
                Font=new Font("Microsoft YaHei UI",17*value,GraphicsUnit.Pixel);
                heading=new Font(Font.FontFamily,23*value,FontStyle.Bold,GraphicsUnit.Pixel);
                subheading=new Font(Font.FontFamily,18*value,FontStyle.Bold,GraphicsUnit.Pixel);
                foreach(Control block in blocks) if(block is Label)
                    block.Font=Object.Equals(block.Tag,"section")?subheading:block.Font.Bold?heading:Font;
                if(oldTitle!=null) {before.Dispose();oldTitle.Dispose();oldSection.Dispose();}
                Arrange();
            }
            public Guide(string root,float zoom) {
                Dock=DockStyle.Fill; BackColor=Snow; DoubleBuffered=true; AutoScroll=true;
                SetZoom(zoom);
                Add("COMSOL 控制中台",true);
                try {
                    foreach(string raw in File.ReadAllLines(Path.Combine(root,"README.md"))) {
                        string line=raw.Trim();
                        if(line.Length==0 || line.StartsWith("<") || line.StartsWith("| ---"))continue;
                        var image=Regex.Match(line,@"^!\[.*?\]\(assets/([a-zA-Z0-9._-]+\.(png|jpg))\)");
                        if(image.Success) {
                            try {
                                var bitmap=Picture(Path.Combine(root,"assets",image.Groups[1].Value));
                                pictures.Add(bitmap);
                                var view=new PictureBox {SizeMode=PictureBoxSizeMode.Zoom,Image=bitmap};
                                Controls.Add(view);blocks.Add(view);
                            } catch(IOException) {}
                            continue;
                        }
                        bool question=line.StartsWith("- **") && line.EndsWith("**");
                        bool answer=raw.StartsWith("  ") && blocks.Count>0 && bullets.ContainsKey(blocks[blocks.Count-1]);
                        string clean=Regex.Replace(line,@"\[(.*?)\]\([^)]+\)","$1").Trim('#',' ','|')
                            .Replace("**","").Replace("`","").Replace(" | ","    ·    ");
                        if(clean!="") {
                            Add(clean,line.StartsWith("#"),question || line.StartsWith("###"));
                            if(answer)blocks[blocks.Count-1].Tag="answer";
                        }
                    }
                } catch(IOException) { Add("无法读取安装目录中的 README.md。",false); }
                var open=Tool("在 GitHub 阅读完整文档",delegate {
                    try {System.Diagnostics.Process.Start("https://github.com/meaning-infinite/COMSOL-Control-Hub#readme");}
                    catch(Exception ex) {MessageBox.Show(ex.Message);}
                });
                Controls.Add(open); blocks.Add(open);
                Resize+=delegate {Arrange();}; VisibleChanged+=delegate {if(Visible) Arrange();};
                Arrange();
            }
            void Add(string value,bool title,bool minor=false) {
                bool bullet=value.StartsWith("- ");
                var label=Caption(bullet?value.Substring(2):value,minor?Navy:title?Ocean:Color.FromArgb(48,66,87));
                if(bullet) {
                    var dot=Caption("•",Ocean);
                    dot.TextAlign=ContentAlignment.TopCenter;
                    dot.AutoEllipsis=false;
                    Controls.Add(dot); bullets.Add(label,dot);
                    label.TextAlign=ContentAlignment.TopLeft;
                }
                if(minor)label.Tag="section";
                label.Font=minor?subheading:title?heading:Font;label.AutoEllipsis=false;
                Controls.Add(label); blocks.Add(label);
            }
            void Arrange() {
                if(!Visible || Width<100) return;
                int width=Math.Min(ClientSize.Width-64,(int)(Font.Size*44)), y=12;
                SuspendLayout();
                try {
                    foreach(Control block in blocks) {
                        var pic=block as PictureBox;
                        Label dot;
                        bool answer=Object.Equals(block.Tag,"answer");
                        int indent=bullets.TryGetValue(block,out dot) || answer?Font.Height:0;
                        int left=(ClientSize.Width-width)/2;
                        if(block.Font.Bold)y+=block.Tag==null?12:9;
                        if(dot!=null)dot.SetBounds(left,y+AutoScrollPosition.Y,indent,Font.Height+4);
                        int height=pic!=null?width*pic.Image.Height/pic.Image.Width:block is Button?40:
                            TextRenderer.MeasureText(block.Text,block.Font,new Size(width-indent-5,0),
                            TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+10;
                        if(dot!=null && block.Font.Bold)height-=6;
                        block.SetBounds(left+indent,y+AutoScrollPosition.Y,block is Button?250:width-indent,height);
                        y+=height+(block.Tag==null?5:0);
                    }
                    AutoScrollMinSize=new Size(0,y+20);
                } finally {ResumeLayout(true);}
            }
            protected override void Dispose(bool disposing) {
                if(disposing) { foreach(var bitmap in pictures) bitmap.Dispose();heading.Dispose();subheading.Dispose();Font.Dispose(); }
                base.Dispose(disposing);
            }
        }
        static Bitmap Picture(string file) {
            using(var stream=new MemoryStream(File.ReadAllBytes(file)))
            using(var source=Image.FromStream(stream))return new Bitmap(source);
        }
        sealed class Thanks : System.Windows.Forms.Panel {
            readonly PictureBox view=new PictureBox {SizeMode=PictureBoxSizeMode.Zoom};
            readonly Label message=Caption("",Slate);
            readonly Button[] buttons=new Button[5];
            readonly string[] names={"alipay-5.jpg","alipay-9.90.jpg","alipay-19.90.jpg","alipay-50.jpg","alipay.jpg"};
            readonly string root;
            int selected;
            public Thanks(string root) {
                this.root=root; Dock=DockStyle.Fill; BackColor=Snow; DoubleBuffered=ResizeRedraw=true;
                var amounts=new[]{"￥5.00","￥9.90","￥19.90","￥50.00","自定义"};
                Controls.AddRange(new Control[]{view,message});
                for(int i=0;i<buttons.Length;i++) {
                    int index=i;
                    buttons[i]=Tool(amounts[i],delegate {SelectAmount(index);});
                    Controls.Add(buttons[i]);
                }
                VisibleChanged+=delegate {if(Visible && view.Image==null) SelectAmount(selected);};
                Resize+=delegate {
                    int gap=Math.Min(Width/32,Height/20), left=Width/2+gap, w=(Width-left-2*gap)/2, h=Height/11;
                    view.SetBounds(gap,gap,Width/2-gap*2,Height-2*gap);
                    for(int j=0;j<5;j++)
                        buttons[j].SetBounds(left+(j%2)*(w+gap/2),Height*4/10+(h+gap/2)*(j/2),j==4?2*w+gap/2:w,h);
                    message.SetBounds(left,buttons[4].Bottom+gap/3,2*w+gap/2,2*h);
                };
            }
            void SelectAmount(int index) {
                selected=index;
                var previous=view.Image;
                view.Image=null;
                if(previous!=null) previous.Dispose();
                string amount=buttons[index].Text;
                view.AccessibleName=amount+" 支付宝收款码";
                try {
                    view.Image=Picture(Path.Combine(root,"assets",names[index]));
                    message.Text=index==4?"请用支付宝扫码，自行输入赞赏金额。":"请用支付宝扫码，核对金额 "+amount+" 后确认。";
                } catch(IOException) { message.Text="未找到此金额的收款码。"; }
                for(int j=0;j<5;j++) {
                    buttons[j].BackColor=index==j?Ocean:Snow;
                    buttons[j].FlatAppearance.BorderColor=index==j?Ocean:Stroke;
                    buttons[j].ForeColor=index==j?Snow:Navy;
                    buttons[j].FlatAppearance.MouseOverBackColor=index==j?Ocean:Ice;
                }
            }
            protected override void Dispose(bool disposing) {
                if(disposing && view.Image!=null) view.Image.Dispose();
                base.Dispose(disposing);
            }
            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                int left=Width/2+Math.Min(Width/32,Height/20), y=Height/11;
                float basis=Math.Min(Width,Height*1.76f);
                using(var title=new Font("Microsoft YaHei UI",basis/36f,FontStyle.Bold,GraphicsUnit.Pixel))
                using(var font=new Font("Segoe UI",basis/34f,FontStyle.Italic,GraphicsUnit.Pixel))
                using(var wish=new Font("Microsoft YaHei UI",basis/54f,GraphicsUnit.Pixel))
                using(var pen=new Pen(Navy,Math.Max(2,basis/300f))) {
                    var fmt=TextFormatFlags.NoPadding|TextFormatFlags.SingleLine;
                    TextRenderer.DrawText(e.Graphics,"赛博乞讨：",title,new Point(left,y),Navy,fmt);
                    y+=title.Height+4;
                    int x=left;
                    foreach(string word in new[]{"buy me ","a coffee"," tokens"}) {
                        int width=TextRenderer.MeasureText(e.Graphics,word,font,Size.Empty,fmt).Width;
                        TextRenderer.DrawText(e.Graphics,word,font,new Point(x,y),Ocean,fmt);
                        if(word=="a coffee") e.Graphics.DrawLine(pen,x,y+font.Height*3/5,x+width,y+font.Height*3/5);
                        x+=width;
                    }
                    TextRenderer.DrawText(e.Graphics,"祝您：SCI 天天有 一区，CNS 月月发 封面",wish,
                        new Point(left,y+font.Height+Height/28),Slate,fmt);
                }
            }
        }
    }
}
