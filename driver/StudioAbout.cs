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
            readonly Font heading;
            public Guide(string root) {
                Dock=DockStyle.Fill; BackColor=Snow; DoubleBuffered=true; AutoScroll=true;
                Font=new Font("Microsoft YaHei UI",15,GraphicsUnit.Pixel);
                heading=new Font(Font.FontFamily,19,FontStyle.Bold,GraphicsUnit.Pixel);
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
                        string clean=Regex.Replace(line,@"\[(.*?)\]\([^)]+\)","$1").Trim('#',' ','|')
                            .Replace("**","").Replace("`","").Replace(" | ","    ·    ");
                        if(clean.StartsWith("- "))clean="•   "+clean.Substring(2);
                        if(clean!="") Add(clean,line.StartsWith("#"));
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
            void Add(string value,bool title) {
                var label=Caption(value,title?Ocean:Navy);
                label.Font=title?heading:Font;label.AutoEllipsis=false;
                Controls.Add(label); blocks.Add(label);
            }
            void Arrange() {
                if(!Visible || Width<100) return;
                int width=ClientSize.Width-64, y=18;
                SuspendLayout();
                try {
                    foreach(Control block in blocks) {
                        var pic=block as PictureBox;
                        int height=pic!=null?width*pic.Image.Height/pic.Image.Width:block is Button?40:
                            TextRenderer.MeasureText(block.Text,block.Font,new Size(width-5,0),
                            TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+10;
                        if(block.Font.Bold)y+=10;
                        block.SetBounds(28,y+AutoScrollPosition.Y,block is Button?250:width,height);
                        y+=height+6;
                    }
                    AutoScrollMinSize=new Size(0,y+20);
                } finally {ResumeLayout(true);}
            }
            protected override void Dispose(bool disposing) {
                if(disposing) { foreach(var bitmap in pictures) bitmap.Dispose();heading.Dispose(); }
                base.Dispose(disposing);
            }
        }
        static Bitmap Picture(string file) {
            using(var stream=new MemoryStream(File.ReadAllBytes(file)))
            using(var source=Image.FromStream(stream))return new Bitmap(source);
        }
        sealed class Thanks : System.Windows.Forms.Panel {
            readonly string root;
            public Thanks(string root) {
                this.root=root; Dock=DockStyle.Fill; BackColor=Snow; DoubleBuffered=ResizeRedraw=true;
                var show=Tool("支付宝赞赏",Open,true);
                Controls.Add(show);
                Resize+=delegate {show.SetBounds((Width-200)/2,Height/2+55,200,45);};
                Cursor=Cursors.Hand; Click+=delegate {Open();};
            }
            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                using(var wish=new Font("Microsoft YaHei UI",Math.Max(12,Math.Min(17,Width/32)),GraphicsUnit.Pixel))
                    TextRenderer.DrawText(e.Graphics,"祝您 SCI 天天有 一区，CNS 月月发 封面",wish,
                        new Rectangle(0,Height/2-18,Width,38),Slate,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
                using(var font=new Font("Microsoft YaHei UI",Math.Max(12,Math.Min(25,Width/26)),FontStyle.Italic,GraphicsUnit.Pixel))
                using(var struck=new Font(font,FontStyle.Italic|FontStyle.Strikeout)) {
                    string[] words={"赛博乞讨：buy me ","a coffee"," tokens"};
                    var fmt=TextFormatFlags.NoPadding|TextFormatFlags.SingleLine;
                    int w=TextRenderer.MeasureText(e.Graphics,String.Concat(words),font,Size.Empty,fmt).Width;
                    int x=(Width-w)/2;
                    for(int i=0;i<words.Length;i++) {
                        TextRenderer.DrawText(e.Graphics,words[i],i==1?struck:font,new Point(x,Height/2-75),Navy,fmt);
                        x+=TextRenderer.MeasureText(e.Graphics,words[i],font,Size.Empty,fmt).Width;
                    }
                }
            }
            void Open() {
                try { using(var f=Donation(root)) f.ShowDialog(FindForm()); }
                catch(IOException) { MessageBox.Show("未找到安装包中的支付宝二维码。"); }
            }
        }
        static Form Donation(string root) {
            var names=new[]{"alipay-5.jpg","alipay-9.90.jpg","alipay-19.90.jpg","alipay-50.jpg","alipay.jpg"};
            var pictures=new List<Bitmap>();
            try {
                foreach(var name in names) pictures.Add(Picture(Path.Combine(root,"assets",name)));
            } catch {
                foreach(var item in pictures)item.Dispose();
                throw;
            }
            var f=new Form {Text="支付宝赞赏",StartPosition=FormStartPosition.CenterParent,BackColor=Snow,
                MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.FixedDialog,
                Font=new Font("Microsoft YaHei UI",15,GraphicsUnit.Pixel),AutoScaleMode=AutoScaleMode.None,
                ClientSize=new Size(516,Math.Min(704,Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea.Height-68))};
            f.Disposed+=delegate {foreach(var image in pictures)image.Dispose();};
            var view=new PictureBox {Image=pictures[0],SizeMode=PictureBoxSizeMode.Zoom,BackColor=Snow};
            view.SetBounds(20,76,476,f.ClientSize.Height-148);
            var message=Caption("",Slate);
            message.TextAlign=ContentAlignment.MiddleCenter;
            message.SetBounds(10,f.ClientSize.Height-65,496,53);
            f.Controls.AddRange(new Control[]{view,message});
            var amounts=new[]{"￥5.00","￥9.90","￥19.90","￥50.00","自定义"};
            var buttons=new Button[5];
            Action<int> select=delegate(int i) {
                view.Image=pictures[i];
                view.AccessibleName=amounts[i]+" 支付宝收款码";
                message.Text=i==4?"请用支付宝扫码，自行输入赞赏金额。":"请用支付宝扫码，核对金额 "+amounts[i]+" 后确认。";
                for(int j=0;j<5;j++) {
                    buttons[j].BackColor=i==j?Ocean:Snow;buttons[j].ForeColor=i==j?Snow:Navy;
                    buttons[j].FlatAppearance.MouseOverBackColor=i==j?Ocean:Ice;
                }
            };
            for(int i=0;i<5;i++) {
                int index=i;
                var b=buttons[i]=Tool(amounts[i],delegate {select(index);});
                b.SetBounds(18+i*97,18,90,40);f.Controls.Add(b);
            }
            select(0);
            return f;
        }
    }
}
