namespace ComsolCli {
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.IO;
    using System.Windows.Forms;

    public sealed partial class Terminal {
        // Prepare a draft in the user's browser. No tokens, background uploads or automatic posting.
        sealed class FeedbackDialog : Form {
            const string Issues="https://github.com/meaning-infinite/COMSOL-Control-Hub/issues/new";
            static readonly string[] Categories={"产品建议","界面设计","Bug 反馈","网络连接","文件传输","其他"};
            static readonly string[] Impact={"轻微","影响使用","阻断工作"};
            readonly string version;
            readonly float zoom;
            readonly TextBox description=new TextBox {Multiline=true,AcceptsReturn=true,ScrollBars=ScrollBars.Vertical,
                MaxLength=16000,BorderStyle=BorderStyle.FixedSingle,AccessibleName="反馈内容"};
            readonly TextBox contact=new TextBox {MaxLength=120,BorderStyle=BorderStyle.FixedSingle,AccessibleName="联系方式（可选）"};
            readonly ListBox files=new ListBox {BorderStyle=BorderStyle.None,IntegralHeight=false,HorizontalScrollbar=true};
            readonly Label impactLabel=Caption("影响程度",Slate), hint=Caption("",Slate);
            readonly Button[] tags=new Button[Categories.Length],levels=new Button[Impact.Length];
            readonly Button launch,remove,copyFiles,drop,copyText;
            readonly Label desc=Caption("反馈内容",Slate),attach=Caption("图片或视频（可选）",Slate),address=Caption("联系方式（可选，随议题公开）",Slate);
            int category,severity=-1;
            int U(int value) {return (int)Math.Round(value*zoom);}
            public FeedbackDialog(string version,float scale) {
                this.version=version; zoom=scale;
                Text="提交反馈"; StartPosition=FormStartPosition.CenterParent; BackColor=Snow; ForeColor=Navy;
                AutoScaleMode=AutoScaleMode.None; FormBorderStyle=FormBorderStyle.FixedDialog;
                MaximizeBox=MinimizeBox=ShowInTaskbar=false; KeyPreview=true;
                Font=new Font("Microsoft YaHei UI",U(15),GraphicsUnit.Pixel);
                var area=Screen.FromPoint(Cursor.Position).WorkingArea;
                ClientSize=new Size(Math.Min(U(740),area.Width-36),Math.Min(U(610),area.Height-72));
                AutoScroll=true; AutoScrollMinSize=new Size(U(685),U(568));
                int w=ClientSize.Width-U(66);
                var product=Caption("COMSOL 控制中台    "+version,Navy);
                product.Font=new Font(Font,FontStyle.Bold);
                product.SetBounds(U(26),U(12),w,U(34)); Controls.Add(product);
                var type=Caption("反馈类型",Slate); type.SetBounds(U(26),U(49),w,U(25)); Controls.Add(type);
                for(int i=0;i<tags.Length;i++) {
                    int index=i;
                    tags[i]=Tool(Categories[i],delegate {category=index; Arrange();});
                    tags[i].SetBounds(U(26)+i*(w+U(6))/6,U(79),(w+U(6))/6-U(6),U(35)); Controls.Add(tags[i]);
                }
                impactLabel.SetBounds(U(26),U(123),U(90),U(33));
                for(int i=0;i<levels.Length;i++) {
                    int index=i;
                    levels[i]=Tool(Impact[i],delegate {severity=index; Arrange();});
                    levels[i].SetBounds(U(120+116*i),U(123),U(110),U(33)); Controls.Add(levels[i]);
                }
                drop=Tool("",Pick); drop.AllowDrop=true; drop.AccessibleName="选择图片或视频"; drop.FlatAppearance.BorderSize=0;
                drop.Paint+=delegate(object sender,PaintEventArgs e) {
                    using(var p=new Pen(Slate,Math.Max(1,zoom))) {
                        p.DashStyle=DashStyle.Dash;
                        e.Graphics.DrawRectangle(p,1,1,drop.Width-3,drop.Height-3);
                        p.DashStyle=DashStyle.Solid; p.Width=U(3);
                        int x=drop.Width/2,y=drop.Height/2;
                        e.Graphics.DrawLine(p,x-U(10),y,x+U(10),y);
                        e.Graphics.DrawLine(p,x,y-U(10),x,y+U(10));
                    }
                };
                drop.DragEnter+=delegate(object sender,DragEventArgs e) {if(e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect=DragDropEffects.Copy;};
                drop.DragDrop+=delegate(object sender,DragEventArgs e) {Append(e.Data.GetData(DataFormats.FileDrop) as string[]);};
                files.Format+=delegate(object sender,ListControlConvertEventArgs e) {e.Value=Path.GetFileName((string)e.ListItem);};
                files.FormattingEnabled=true;
                remove=Tool("移除",delegate {if(files.SelectedIndex>=0) files.Items.RemoveAt(files.SelectedIndex); Arrange();});
                copyFiles=Tool("复制附件",CopyFiles); copyText=Tool("复制正文",delegate {CopyBody();});
                launch=Tool("打开 GitHub 草稿 ↗",Launch,true);
                Controls.AddRange(new Control[]{impactLabel,desc,description,contact,address,files,drop,attach,remove,copyFiles,copyText,launch,hint});
                files.SelectedIndexChanged+=delegate {remove.Enabled=files.SelectedIndex>=0;};
                description.TextChanged+=delegate {CheckInput();};
                KeyDown+=delegate(object sender,KeyEventArgs e) {if(e.KeyCode==Keys.Escape) Close();};
                Arrange();
            }
            void CheckInput() {
                launch.Enabled=copyText.Enabled=description.Text.Trim().Length>0 && (category!=2 || severity>=0);
                launch.BackColor=launch.Enabled?Ocean:Ice;
            }
            static void Mark(Button b,bool selected) {
                b.BackColor=selected?Ocean:Snow; b.ForeColor=selected?Snow:Navy;
                b.FlatAppearance.MouseOverBackColor=selected?Ocean:Ice;
                b.FlatAppearance.BorderColor=selected?Ocean:Stroke;
            }
            void Arrange() {
                bool bug=category==2;
                for(int i=0;i<tags.Length;i++) Mark(tags[i],category==i);
                impactLabel.Visible=bug;
                for(int i=0;i<levels.Length;i++) {levels[i].Visible=bug;Mark(levels[i],severity==i);}
                int x=U(26),w=ClientSize.Width-U(66),bottom=Math.Max(U(550),ClientSize.Height-U(22));
                int top=U(bug?164:122),y=bottom-U(267);
                desc.SetBounds(x,top,w,U(26));
                description.SetBounds(x,top+U(30),w,y-top-U(36));
                attach.SetBounds(x,y,w,U(25));
                drop.SetBounds(x,y+U(30),U(76),U(76));
                files.SetBounds(x+U(90),y+U(30),w-U(203),U(76));
                remove.SetBounds(x+w-U(104),y+U(30),U(104),U(34));
                copyFiles.SetBounds(x+w-U(104),y+U(72),U(104),U(34));
                copyFiles.Enabled=files.Items.Count!=0; remove.Enabled=files.SelectedIndex>=0;
                address.SetBounds(x,y+U(112),w,U(26));
                contact.SetBounds(x,y+U(141),w,U(32));
                hint.SetBounds(x,y+U(174),w,U(48));
                hint.Text="议题将公开。请先移除敏感信息。可复制附件后粘贴到 GitHub 编辑器，再确认提交。";
                copyText.SetBounds(x+w-U(306),bottom-U(39),U(110),U(39));
                launch.SetBounds(x+w-U(184),bottom-U(39),U(184),U(39));
                CheckInput();
            }
            void Pick() {
                using(var dialog=new OpenFileDialog {Multiselect=true,Filter="图片或视频|*.jpg;*.jpeg;*.png;*.gif;*.webp;*.mp4;*.mov;*.webm"}) {
                    if(dialog.ShowDialog(this)==DialogResult.OK) Append(dialog.FileNames);
                }
            }
            void Append(string[] names) {
                if(names==null) return;
                foreach(string name in names) {
                    if(!File.Exists(name) || !System.Text.RegularExpressions.Regex.IsMatch(name,@"\.(jpe?g|png|gif|webp|mp4|mov|webm)$",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
                    if(!files.Items.Contains(name)) files.Items.Add(name);
                }
                Arrange();
            }
            void CopyFiles() {
                try {
                    var names=new System.Collections.Specialized.StringCollection();
                    foreach(string file in files.Items) if(File.Exists(file)) names.Add(file);
                    if(names.Count==0) {hint.Text="找不到附件，请重新选择。";return;}
                    Clipboard.SetFileDropList(names);
                    hint.Text="附件已复制。请在 GitHub 编辑器粘贴或拖入原文件，确认上传完成后再提交。";
                } catch(Exception ex) {hint.Text=ex.Message;}
            }
            string Body() {
                string value="版本　"+version+"\r\n类型　"+Categories[category];
                if(category==2 && severity>=0) value+="\r\n影响　"+Impact[severity];
                value+="\r\n\r\n"+description.Text.Trim();
                if(contact.Text.Trim()!="") value+="\r\n\r\n联系方式　"+contact.Text.Trim();
                if(files.Items.Count>0) value+="\r\n\r\n附件　请在此处粘贴 "+files.Items.Count+" 个文件";
                return value;
            }
            string Draft() {
                string line=description.Text.Trim().Split('\r','\n')[0];
                int length=Math.Min(58,line.Length);
                if(length>0 && Char.IsHighSurrogate(line[length-1])) length--;
                return Issues+"?title="+Uri.EscapeDataString("["+Categories[category]+"] "+line.Substring(0,length))+
                    "&body="+Uri.EscapeDataString(Body());
            }
            bool CopyBody() {
                try {Clipboard.SetText(Body()); hint.Text="正文已复制，请在 GitHub 粘贴。";return true;}
                catch(Exception ex) {hint.Text=ex.Message;return false;}
            }
            void Launch() {
                try {
                    string url=Draft();
                    if(url.Length>1900) {
                        if(!CopyBody()) return;
                        url=url.Substring(0,url.IndexOf("&body=",StringComparison.Ordinal));
                        MessageBox.Show(this,"正文较长，已复制到剪贴板。请在 GitHub 正文框中粘贴。",Text);
                    } else if(files.Items.Count>0) CopyFiles();
                    using(Process.Start(new ProcessStartInfo(url){UseShellExecute=true})) {}
                } catch(Exception ex) {hint.Text="无法打开浏览器，可复制正文。"+ex.Message;}
            }
        }
    }
}
