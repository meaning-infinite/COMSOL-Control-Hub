namespace ComsolCli {
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.IO;
    using System.Windows.Forms;

    public sealed partial class Terminal {
        // Publishing credentials stay on the maintainer-hosted relay.
        sealed class FeedbackDialog : Form {
            // Public HTTPS URL only. Never store a GitHub credential in the client.
            const string PublishedEndpoint="https://comsol-hub-feedback.onrender.com/issues";
            const string Mailbox="2311648@mail.nankai.edu.cn";
            readonly LinkLabel email=new LinkLabel {Text=Mailbox,AccessibleName="邮件反馈 "+Mailbox,
                TextAlign=ContentAlignment.MiddleLeft,LinkColor=Ocean,LinkBehavior=LinkBehavior.HoverUnderline};
            const string SetupGuide="https://github.com/meaning-infinite/COMSOL-Hub/tree/master/feedback";
            const string IssueBase="https://github.com/meaning-infinite/COMSOL-Hub/issues/";
            const string Issues=IssueBase+"new";
            static readonly string[] Categories={"产品建议","界面设计","Bug 反馈","网络连接","文件传输","其他"};
            static readonly string[] Impact={"轻微","影响使用","阻断工作"};
            readonly string version;
            readonly float zoom;
            readonly TextBox description=new TextBox {Multiline=true,AcceptsReturn=true,ScrollBars=ScrollBars.Vertical,
                MaxLength=16000,BorderStyle=BorderStyle.FixedSingle,AccessibleName="反馈内容"};
            readonly Button submit;
            bool posting,submitted;
            int issueNumber;
            readonly ListBox files=new SmoothBox {BorderStyle=BorderStyle.None,IntegralHeight=false,HorizontalScrollbar=true};
            readonly Label impactLabel=Caption("影响程度",Slate), hint=Caption("",Slate);
            readonly Button[] tags=new Button[Categories.Length],levels=new Button[Impact.Length];
            readonly Button launch,remove,copyFiles,drop,copyText;
            readonly Label desc=Caption("反馈内容",Slate),attach=Caption("图片或视频（可选）",Slate);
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
                var product=Caption("COMSOL Hub    "+version,Navy);
                var mail=Caption("邮件反馈",Slate);
                mail.SetBounds(U(26)+w-U(304),U(12),U(72),U(34));
                email.SetBounds(U(26)+w-U(232),U(12),U(232),U(34));
                Controls.Add(mail);
                product.Font=new Font(Font,FontStyle.Bold);
                product.SetBounds(U(26),U(12),w-U(306),U(34)); Controls.Add(product);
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
                        using(var path=RoundPath(2,2,drop.Width-5,drop.Height-5,U(9))) e.Graphics.DrawPath(p,path);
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
                email.LinkClicked+=delegate {OpenEmail();};
                Controls.Add(email);
                launch=Tool("使用我的 GitHub",Launch);
                submit=Tool(Endpoint()==null?"免登录配置指南":"免登录提交",Submit,true);
                Controls.AddRange(new Control[]{impactLabel,desc,description,submit,files,drop,attach,remove,copyFiles,copyText,launch,hint});
                files.SelectedIndexChanged+=delegate {remove.Enabled=files.SelectedIndex>=0;};
                description.TextChanged+=delegate {CheckInput();};
                Appearance.Attach(this);
                Arrange();
            }
            protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
                if(keyData!=Keys.Escape) return base.ProcessCmdKey(ref msg,keyData);
                // Consume the key before a focused editor can pass it back to the owner.
                DialogResult=DialogResult.Cancel;
                return true;
            }
            void CheckInput() {
                bool ready=!posting && description.Text.Trim().Length>0 && (category!=2 || severity>=0);
                launch.Enabled=copyText.Enabled=ready;
                submit.Enabled=submitted || Endpoint()==null || (ready && files.Items.Count==0);
                submit.BackColor=submit.Enabled?Ocean:Ice;
            }
            static void Mark(Button b,bool selected) {
                b.BackColor=selected?Ocean:Snow; b.ForeColor=selected?OnAccent:Navy;
                b.FlatAppearance.MouseOverBackColor=selected?AccentHover:Ice;
                b.FlatAppearance.BorderColor=selected?Ocean:Stroke;
            }
            void Arrange() {
                bool bug=category==2;
                for(int i=0;i<tags.Length;i++) Mark(tags[i],category==i);
                impactLabel.Visible=bug;
                for(int i=0;i<levels.Length;i++) {levels[i].Visible=bug;Mark(levels[i],severity==i);}
                int x=U(26),w=ClientSize.Width-U(66),bottom=Math.Max(U(550),ClientSize.Height-U(22));
                int top=U(bug?164:122),y=bottom-U(202);
                desc.SetBounds(x,top,w,U(26));
                description.SetBounds(x,top+U(30),w,y-top-U(36));
                attach.SetBounds(x,y,w,U(25));
                drop.SetBounds(x,y+U(30),U(76),U(76));
                files.SetBounds(x+U(90),y+U(30),w-U(203),U(76));
                remove.SetBounds(x+w-U(104),y+U(30),U(104),U(34));
                copyFiles.SetBounds(x+w-U(104),y+U(72),U(104),U(34));
                copyFiles.Enabled=files.Items.Count!=0; remove.Enabled=files.SelectedIndex>=0;
                hint.SetBounds(x,y+U(111),w,U(46));
                hint.Text=files.Items.Count==0?"GitHub 议题将公开，免登录仅提交文字。私下反馈请点击上方邮箱。":
                    "请在 GitHub 编辑器或邮件中手动添加附件。免登录仅支持文字。";
                copyText.SetBounds(x,bottom-U(39),U(110),U(39));
                launch.SetBounds(x+w-U(336),bottom-U(39),U(176),U(39));
                submit.SetBounds(x+w-U(148),bottom-U(39),U(148),U(39));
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
            string MailDraft() {
                string url="mailto:"+Mailbox+"?subject="+Uri.EscapeDataString("COMSOL Hub "+version+" · "+Categories[category]);
                string body=Uri.EscapeDataString(Body());
                return url.Length+body.Length>1850?url:url+"&body="+body;
            }
            void OpenEmail() {
                try {
                    string url=MailDraft();
                    if(!url.Contains("&body=")) {
                        Clipboard.SetText(Body());
                        hint.Text="正文已复制，请在邮件中粘贴。附件需手动添加。";
                    } else hint.Text="请在邮件应用中核对内容、添加附件并发送。";
                    using(Process.Start(new ProcessStartInfo(url){UseShellExecute=true})) {}
                } catch(Exception) {
                    try { Clipboard.SetText(Mailbox); hint.Text="无法打开邮件应用。邮箱地址已复制，请在常用邮箱中撰写。"; }
                    catch(Exception) {hint.Text="请发邮件至 "+Mailbox;}
                }
            }
            bool CopyBody() {
                try {Clipboard.SetText(Body()); hint.Text="正文已复制，请在 GitHub 粘贴。";return true;}
                catch(Exception ex) {hint.Text=ex.Message;return false;}
            }
            static Uri Endpoint() {
                string url=Environment.GetEnvironmentVariable("COMSOL_HUB_FEEDBACK_URL");
                if(String.IsNullOrWhiteSpace(url)) url=PublishedEndpoint;
                Uri target;
                if(!Uri.TryCreate(url,UriKind.Absolute,out target) || target.Scheme!="https" ||
                   target.UserInfo!="" || target.Query!="" || target.Fragment!="") return null;
                return target;
            }
            static string FailureMessage(int code) {
                switch(code) {
                    case 400: case 413: return "反馈格式或长度不符合要求，请检查内容后重试。";
                    case 429: return "提交次数已达上限，请稍后再试或使用自己的 GitHub 账号。";
                    case 503: return "免登录服务暂不可用。正文已保留，可使用自己的 GitHub 账号提交。";
                    default: return "未确认提交结果，请先查看 GitHub 议题列表，避免重复提交。";
                }
            }
            void Submit() {
                if(!submit.Enabled) return;
                if(submitted) {
                    try {Process.Start(IssueBase+issueNumber);}
                    catch(Exception) {hint.Text="请在 GitHub 查看 Issue #"+issueNumber;}
                    return;
                }
                var uri=Endpoint();
                if(uri==null) {
                    hint.Text="免登录通道尚未配置，内容已保留。可使用自己的 GitHub 账号或复制正文。";
                    try {Process.Start(SetupGuide);}
                    catch(Exception) {hint.Text=SetupGuide;}
                    return;
                }
                if(MessageBox.Show(this,"将反馈发送至 "+uri.Host+"，由维护者账号公开发布到 GitHub。确定提交？",
                    Text,MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK) return;
                string body=Body();
                posting=true; submit.Text="提交中…"; CheckInput();
                foreach(Control c in Controls) if(c!=hint) c.Enabled=false;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                    string result;
                    int created=0;
                    try {
                        var request=(System.Net.HttpWebRequest)System.Net.WebRequest.Create(uri);
                        request.Method="POST";request.ContentType="text/plain; charset=utf-8";
                        request.Timeout=request.ReadWriteTimeout=90000; request.AllowAutoRedirect=false;
                        request.Headers.Add("X-Hub-Feedback","1");
                        byte[] data=System.Text.Encoding.UTF8.GetBytes(body);
                        request.ContentLength=data.Length;
                        using(var stream=request.GetRequestStream()) stream.Write(data,0,data.Length);
                        using(var response=(System.Net.HttpWebResponse)request.GetResponse())
                        using(var reader=new StreamReader(response.GetResponseStream())) {
                            char[] buf=new char[16];
                            int count=reader.ReadBlock(buf,0,buf.Length),id;
                            if(response.StatusCode!=System.Net.HttpStatusCode.Created ||
                               !int.TryParse(new string(buf,0,count),out id) || id<1) throw new IOException();
                            result="已公开提交到 GitHub Issue #"+id;created=id;
                        }
                    } catch(System.Net.WebException ex) {
                        using(var reply=ex.Response as System.Net.HttpWebResponse)
                            result=FailureMessage(reply==null?0:(int)reply.StatusCode);
                    } catch(Exception) {result=FailureMessage(0);}
                    try {
                        BeginInvoke(new Action(delegate {
                            posting=false;issueNumber=created;submitted=created>0;
                            foreach(Control c in Controls)c.Enabled=true;
                            submit.Text=submitted?"查看议题":"免登录提交"; Arrange();hint.Text=result;
                            if(submitted) {
                                foreach(Control c in Controls) if(c!=submit && c!=hint && !(c is Label)) c.Enabled=false;
                            }
                        }));
                    } catch(InvalidOperationException) {}
                });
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
