namespace ComsolCli {
    using System;
    using System.IO;
    using System.Drawing;
    using System.Collections.Generic;
    using System.Windows.Forms;

    public sealed partial class Terminal {
        // The hub owns the link. Never accept a remote path as a local destination.
        public string TransferFolder {get;set;}
        string transferId, transferStage, transferNote, transferResult;
        int transferMask, transferPercent;
        long transferSequence;
        bool transferSuccess;

        public void SetTransferState(string id, int mask, string stage, string note, int percent,
                                     long sequence, bool success, string result) {
            lock(sync) {
                if(transferId!=id || transferMask!=mask || transferStage!=stage || transferNote!=note ||
                    transferPercent!=percent || transferSequence!=sequence || transferSuccess!=success ||
                    transferResult!=result) dirty=true;
                transferId=id; transferMask=mask; transferStage=stage; transferNote=note;
                transferPercent=percent; transferSequence=sequence;
                transferSuccess=success; transferResult=result;
            }
        }

        internal sealed class TransferPage : UserControl {
            const string Computer="此电脑", Workspace="配对工作区", Output="配对工作区\\作业结果";
            sealed class Tab {
                public string Location, Selected, Query="";
                public Stack<string> Past=new Stack<string>(), Future=new Stack<string>();
                public Tab(string location) { Location=location; }
                public void Commit(string location,int direction) {
                    if(location==Location) return;
                    if(direction<0) { Past.Pop(); Future.Push(Location); }
                    else {
                        if(direction>0) Future.Pop(); else Future.Clear();
                        Past.Push(Location);
                    }
                    Location=location; Selected=null; Query="";
                }
            }
            sealed class Tabs : List<Tab> {
                public int Index;
                public Tab Current { get { return this[Index]; } }
                public Tabs(string initial) { Add(new Tab(initial)); }
            }
            sealed class Selection {
                public readonly Tabs Left=new Tabs(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
                public readonly Tabs Right=new Tabs(Output);
                public string Folder { get{return Left.Current.Location;} set{Left.Current.Location=value;} }
                public string File { get{return Left.Current.Selected;} set{Left.Current.Selected=value;} }
                public string Job { get{return Right.Current.Selected;} set{Right.Current.Selected=value;} }
                public long Sequence;
            }
            sealed class FileList : ListView {
                public FileList(){ DoubleBuffered=true; }
            }
            sealed class Strip : System.Windows.Forms.Panel {
                public Strip(){ DoubleBuffered=true; }
            }
            sealed class Navigation {
                readonly TransferPage owner;
                readonly bool remote;
                readonly ListView list;
                readonly Strip tabs=new Strip(), crumbs=new Strip();
                readonly Button back,forward,up,edit,clear;
                readonly Label find=new Label { Text="搜索",TextAlign=ContentAlignment.MiddleCenter };
                public readonly Button Reload;
                public readonly TextBox Address=new TextBox(), Search=new TextBox();
                public Tabs Group;
                public Tab Current { get { return Group.Current; } }
                bool updating;

                Button Tool(Control parent,string text,string hint,Action action) {
                    var b=new Button { Text=text, AccessibleName=hint, FlatStyle=FlatStyle.Flat,
                        BackColor=Color.White, ForeColor=owner.ink, Cursor=Cursors.Hand,
                        UseMnemonic=false, AutoEllipsis=true, TabStop=false };
                    b.FlatAppearance.BorderSize=0;
                    b.FlatAppearance.MouseOverBackColor=Color.FromArgb(219,235,255);
                    b.Click+=delegate { owner.active=this; action(); };
                    owner.tips.SetToolTip(b,hint);
                    parent.Controls.Add(b);
                    return b;
                }
                public Navigation(TransferPage owner,bool remote,ListView list) {
                    this.owner=owner; this.remote=remote; this.list=list;
                    owner.Controls.AddRange(new Control[]{tabs,crumbs,Address,Search,find});
                    tabs.BackColor=Color.FromArgb(226,236,249);
                    crumbs.Click+=delegate { Edit(); };
                    back=Tool(owner,"←","后退 (Alt+←)",delegate{ History(-1); });
                    forward=Tool(owner,"→","前进 (Alt+→)",delegate{ History(1); });
                    up=Tool(owner,"↑","上一级 (Alt+↑)",Parent);
                    Reload=Tool(owner,"↻","刷新 (F5)",ReloadView);
                    edit=Tool(owner,"编辑","编辑地址 (Ctrl+L)",Edit);
                    find.ForeColor=owner.ink;
                    find.Click+=delegate { Search.Focus(); };
                    clear=Tool(owner,"×","清除搜索",delegate{ Search.Clear(); Search.Focus(); });
                    Address.Visible=false;
                    Address.AccessibleName=remote?"工作区地址":"本机地址";
                    Address.BorderStyle=Search.BorderStyle=BorderStyle.FixedSingle;
                    Address.KeyDown+=delegate(object sender,KeyEventArgs e) {
                        if(e.KeyCode==Keys.Enter) { e.SuppressKeyPress=true; Go(Address.Text,0); }
                        if(e.KeyCode==Keys.Escape) { e.SuppressKeyPress=true; CancelEdit(); list.Focus(); }
                    };
                    Address.TextChanged+=delegate { if(owner.selection!=null) owner.SyncButtons(); };
                    Search.AccessibleName=remote?"搜索作业结果":"搜索当前目录";
                    Search.HandleCreated+=delegate { SendMessage(Search.Handle,0x1501,IntPtr.Zero,Search.AccessibleName); };
                    Search.TextChanged+=delegate {
                        clear.Enabled=Search.TextLength>0;
                        if(updating || Group==null) return;
                        Current.Query=Search.Text;
                        if(remote) owner.RefreshRemote(); else owner.FilterLocal();
                    };
                    Search.KeyDown+=delegate(object sender,KeyEventArgs e) {
                        if(e.KeyCode==Keys.Escape){ e.SuppressKeyPress=true; Search.Clear(); list.Focus(); }
                    };
                    foreach(Control c in new Control[]{Search,Address,list})
                        c.Enter+=delegate { owner.active=this; };
                    list.KeyDown+=delegate(object sender,KeyEventArgs e) {
                        if(e.KeyCode==Keys.Back){ e.SuppressKeyPress=true; History(-1); }
                    };
                    list.ItemActivate+=delegate {
                        var item=Selected(list);
                        if(item==null) return;
                        if(item.Tag is DirectoryInfo) Go(((DirectoryInfo)item.Tag).FullName,0);
                        else if(remote && item.Tag==null) Go(Output,0);
                    };
                }
                [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
                static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr flag,string text);
                int U(int value) { return owner.U(value); }
                public void Arrange(int x,int w,int y,int h) {
                    tabs.SetBounds(x,y,w,h);
                    y+=h+3;
                    int left=x;
                    foreach(Button b in new[]{back,forward,up,Reload}) { b.SetBounds(left,y,U(34),h); left+=U(35); }
                    find.SetBounds(left,y,U(44),h);
                    Search.SetBounds(left+U(44),y+(h-Search.PreferredHeight)/2,x+w-U(28)-left-U(44),Search.PreferredHeight);
                    clear.SetBounds(x+w-U(28),y,U(28),h);
                    y+=h+2;
                    crumbs.SetBounds(x,y,w-U(48),h);
                    Address.SetBounds(x,y+(h-Address.PreferredHeight)/2,w-U(48),Address.PreferredHeight);
                    edit.SetBounds(x+w-U(47),y,U(47),h);
                    if(Group!=null) Render();
                }
                public void Edit() {
                    if(Group==null) return;
                    owner.active=this;
                    Address.Visible=true; Address.BringToFront(); Address.Focus(); Address.SelectAll();
                }
                void CancelEdit() { Address.Text=Current.Location; Address.Visible=false; }
                public void History(int direction) {
                    if(Group==null) return;
                    var history=direction<0?Current.Past:Current.Future;
                    if(history.Count>0) Go(history.Peek(),direction);
                }
                public void Parent() {
                    if(Group==null || !up.Enabled) return;
                    if(remote) Go(Workspace,0);
                    else {
                        var parent=Directory.GetParent(Current.Location);
                        Go(parent==null?Computer:parent.FullName,0);
                    }
                }
                public void ReloadView() { if(Group!=null) Go(Address.Text,0); }
                public void Go(string value,int direction) {
                    if(Group==null) return;
                    value=value.Trim().Trim('"');
                    if(value.Length==0) { CancelEdit(); return; }
                    if(remote) {
                        value=value.Replace('/','\\').Trim('\\');
                        if(value=="作业结果") value=Output;
                        if(value!=Output && value!=Workspace) {
                            owner.error="地址仅支持配对工作区及其作业结果"; owner.status.Text=owner.error;
                            Edit(); return;
                        }
                        owner.error=null;
                        Current.Commit(value,direction); ShowLocation(); owner.RefreshRemote();
                    } else {
                        if(value.Length==2 && value[1]==':') value+="\\";
                        Address.Visible=false;
                        owner.ReadFolder(value,value==Current.Location?Current.Selected:null,direction);
                    }
                    list.Focus();
                }
                public void Switch(int index) {
                    if(Group==null) return;
                    Group.Index=(index+Group.Count)%Group.Count;
                    ShowLocation();
                    if(remote) owner.RefreshRemote();
                    else {
                        owner.rows.Clear(); owner.FilterLocal();
                        owner.ReadFolder(Current.Location,Current.Selected,0);
                    }
                    list.Focus();
                }
                public void AddTab() {
                    if(Group==null) return;
                    Group.Add(new Tab(Current.Location)); Switch(Group.Count-1);
                }
                public void Close(int index) {
                    if(Group==null || Group.Count==1) return;
                    Group.RemoveAt(index);
                    if(index<Group.Index) Group.Index--;
                    if(Group.Index>=Group.Count) Group.Index=Group.Count-1;
                    Switch(Group.Index);
                }
                public void ShowLocation(bool keepEditor=false) {
                    if(!keepEditor || !Address.Visible) CancelEdit();
                    updating=true; Search.Text=Current.Query; clear.Enabled=Search.TextLength>0; updating=false;
                    Render();
                }
                static string Title(string location) {
                    var s=location.TrimEnd('\\');
                    return s.Substring(s.LastIndexOf('\\')+1);
                }
                static void Reset(Strip strip) {
                    strip.SuspendLayout();
                    while(strip.Controls.Count>0) strip.Controls[0].Dispose();
                }
                void Menu(List<string> names,Action<int> select,Control control) {
                    var menu=new ContextMenuStrip();
                    for(int i=0;i<names.Count;i++) {
                        int index=i;
                        menu.Items.Add(names[i].Replace("&","&&"),null,delegate { select(index); });
                    }
                    menu.Closed+=delegate { menu.Dispose(); };
                    menu.Show(control,0,control.Height);
                }
                void Render() {
                    back.Enabled=Current.Past.Count!=0; forward.Enabled=Current.Future.Count!=0;
                    up.Enabled=Current.Location!=(remote?Workspace:Computer);
                    Reset(tabs);
                    int visible=Math.Min(Group.Count,Math.Max(1,(tabs.Width-U(62))/U(105)));
                    int start=Math.Max(0,Group.Index-visible+1);
                    int width=Math.Min(U(200),(tabs.Width-U(62))/visible),x=0;
                    for(int i=start;i<start+visible;i++) {
                        int index=i;
                        string location=Group[i].Location;
                        Button title=Tool(tabs,Title(location),location,delegate{ Switch(index); });
                        title.MouseUp+=delegate(object sender,MouseEventArgs e){ if(e.Button==MouseButtons.Middle) Close(index); };
                        bool many=Group.Count>1;
                        title.SetBounds(x,2,width-(many?U(26):2),tabs.Height-2);
                        title.BackColor=i==Group.Index?Color.White:tabs.BackColor;
                        title.TextAlign=ContentAlignment.MiddleLeft;
                        title.Padding=new Padding(25,0,0,0);
                        title.Paint+=delegate(object sender,PaintEventArgs e) {
                            int y=title.Height/2-6;
                            e.Graphics.FillRectangle(Brushes.Goldenrod,7,y,8,5);
                            e.Graphics.FillRectangle(Brushes.Goldenrod,7,y+2,16,10);
                            e.Graphics.FillRectangle(Brushes.Gold,7,y+4,16,8);
                        };
                        if(many) {
                            var close=Tool(tabs,"×","关闭标签页",delegate{ Close(index); });
                            close.SetBounds(x+width-U(26),2,U(24),tabs.Height-2); close.BackColor=title.BackColor;
                        }
                        x+=width;
                    }
                    Tool(tabs,"＋","新建标签页 (Ctrl+T)",AddTab).SetBounds(x,0,U(31),tabs.Height);
                    if(visible<Group.Count)
                        Tool(tabs,"⌄","所有标签页",delegate{ Menu(Group.ConvertAll(t=>t.Location),Switch,tabs); })
                            .SetBounds(x+U(31),0,U(31),tabs.Height);
                    tabs.ResumeLayout();
                    Reset(crumbs);
                    var paths=new List<string>();
                    paths.Add(remote?Workspace:Computer);
                    if(remote) { if(Current.Location==Output) paths.Add(Output); }
                    else if(Current.Location!=Computer) {
                        for(var dir=new DirectoryInfo(Current.Location);dir!=null;dir=dir.Parent)
                            paths.Insert(1,dir.FullName);
                    }
                    int available=crumbs.Width;
                    for(int i=paths.Count-1;i>=0;i--) {
                        string dest=paths[i],title=Title(dest);
                        int size=Math.Min(U(145),TextRenderer.MeasureText(title,owner.Font).Width+U(18));
                        if(available<size+(i>0?U(50):0) && i!=paths.Count-1) {
                            Tool(crumbs,"…","全部上级目录",delegate{ Menu(paths,n=>Go(paths[n],0),crumbs); })
                                .SetBounds(0,0,U(34),crumbs.Height);
                            break;
                        }
                        size=Math.Min(size,Math.Max(1,available-(i>0?U(36):0)));
                        available-=size;
                        Tool(crumbs,title,dest,delegate{ Go(dest,0); }).SetBounds(available,0,size,crumbs.Height);
                        if(i>0) {
                            available-=U(14);
                            crumbs.Controls.Add(new Label { Text="›",TextAlign=ContentAlignment.MiddleCenter,
                                Bounds=new Rectangle(available,0,U(14),crumbs.Height) });
                        }
                    }
                    if(available>0) {
                        int shift=available;
                        foreach(Control c in crumbs.Controls) if(c.Left==0) shift=Math.Max(0,available-c.Width);
                        foreach(Control c in crumbs.Controls) if(c.Left>0) c.Left-=shift;
                    }
                    crumbs.ResumeLayout();
                }
            }
            string SelectionFile(string id) {
                if(String.IsNullOrEmpty(ui.TransferFolder) || !System.Text.RegularExpressions.Regex.IsMatch(
                    id,@"\A(local|legacy|[a-f0-9]{32})\z")) return null;
                return Path.Combine(ui.TransferFolder,"transfer-"+id+".txt");
            }
            Selection Restore(string id) {
                var value=new Selection();
                string file=SelectionFile(id);
                if(file!=null && File.Exists(file)) {
                    try {
                        string[] lines=File.ReadAllLines(file);
                        if(lines.Length==3 && (lines[0]==Computer ||
                            System.Text.RegularExpressions.Regex.IsMatch(lines[0],@"^[a-zA-Z]:\\"))) {
                            value.Folder=lines[0]==Computer?Computer:new DirectoryInfo(lines[0]).FullName;
                            value.File=lines[1]; value.Job=lines[2];
                        }
                    } catch(IOException) {} catch(UnauthorizedAccessException) {}
                      catch(ArgumentException) {} catch(NotSupportedException) {}
                }
                return value;
            }
            void Remember() {
                string file=SelectionFile(device);
                if(file==null || reading || selection==null) return;
                string temp=Path.Combine(ui.TransferFolder,"TEMP_"+Guid.NewGuid().ToString("N"));
                try {
                    try {
                        File.WriteAllLines(temp,new[]{selection.Folder,selection.File??"",selection.Job??""});
                        if(File.Exists(file)) File.Replace(temp,file,null); else File.Move(temp,file);
                    } finally { File.Delete(temp); }
                } catch(IOException) { error="无法记住本次选择"; }
                  catch(UnauthorizedAccessException) { error="无法记住本次选择"; }
            }
            protected override void Dispose(bool disposing) {
                if(disposing) { generation++; Remember(); tips.Dispose(); }
                base.Dispose(disposing);
            }
            readonly Dictionary<string,Selection> selections=new Dictionary<string,Selection>();
            readonly Terminal ui;
            readonly Action refresh;
            readonly Color ink=Color.FromArgb(24,86,158);
            readonly Label host=new Label(), peer=new Label(), status=new Label(), scope=new Label(), count=new Label();
            readonly ToolTip tips=new ToolTip();
            readonly Navigation left,right;
            Navigation active;
            readonly TextBox path;
            readonly ListView local=new FileList(), results=new FileList();
            readonly Button reload, drives=new Button(), browse=new Button(), send=new Button(), request=new Button(), download=new Button();
            readonly ProgressBar progress=new ProgressBar();
            Selection selection;
            string device, signature, error;
            bool reading, rebuilding, folderReady;
            volatile int generation;

            public TransferPage(Terminal ui, Action refresh) {
                this.ui=ui; this.refresh=refresh;
                DoubleBuffered=true;
                BackColor=Color.FromArgb(242,246,252);
                Font=new Font("Microsoft YaHei UI",14,GraphicsUnit.Pixel);
                foreach(Label label in new[]{host,peer,status,scope,count}) {
                    label.ForeColor=ink; label.TextAlign=ContentAlignment.MiddleLeft;
                    label.AutoEllipsis=true; label.UseMnemonic=false;
                    Controls.Add(label);
                }
                host.Text="本地主机  ·  "+Environment.MachineName;
                Controls.Add(progress);
                host.Font=peer.Font=new Font(Font.FontFamily,17,FontStyle.Bold,GraphicsUnit.Pixel);
                scope.ForeColor=count.ForeColor=Color.FromArgb(77,99,126);
                Setup(local,"文件名","大小","修改日期");
                Setup(results,"作业结果","状态","提交时间");
                active=left=new Navigation(this,false,local);
                right=new Navigation(this,true,results);
                path=left.Address; reload=left.Reload;
                reload.AccessibleName="刷新本机目录";
                AddButton(drives,Computer,delegate { active=left; left.Go(Computer,0); });
                AddButton(browse,"浏览",delegate {
                    if(selection==null) return;
                    active=left;
                    using(var dialog=new FolderBrowserDialog()) {
                        if(selection.Folder!=Computer) dialog.SelectedPath=selection.Folder;
                        if(dialog.ShowDialog(FindForm())==DialogResult.OK) left.Go(dialog.SelectedPath,0);
                    }
                });
                AddButton(send,"发送至收件箱 →",delegate { Dispatch("SendFile"); });
                AddButton(request,"← 请对端选文件",delegate { Dispatch("ReceiveFile"); });
                AddButton(download,"← 下载结果",delegate { Dispatch("Download"); });
                send.BackColor=download.BackColor=ink;
                send.ForeColor=download.ForeColor=Color.White;
                request.BackColor=Color.White;
                local.SelectedIndexChanged+=delegate {
                    if(rebuilding||selection==null) return;
                    var item=Selected(local);
                    selection.File=item==null?null:((FileSystemInfo)item.Tag).FullName;
                    Remember();
                    SyncButtons();
                };
                results.SelectedIndexChanged+=delegate {
                    if(rebuilding||selection==null) return;
                    var item=Selected(results);
                    selection.Job=item==null?null:(string)item.Tag;
                    Remember();
                    SyncButtons();
                };
                Resize+=delegate { Arrange(); };
                Arrange();
            }
            void Setup(ListView list, string first, string second, string third) {
                list.View=System.Windows.Forms.View.Details;
                list.MultiSelect=false; list.FullRowSelect=true; list.HideSelection=false;
                list.ShowItemToolTips=true; list.BorderStyle=BorderStyle.None;
                list.OwnerDraw=true;
                var sizing=new ImageList { ImageSize=new Size(1,Math.Max(32,list.Font.Height+12)) };
                list.SmallImageList=sizing;
                list.Disposed+=delegate { sizing.Dispose(); };
                list.DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs e) {
                    using(var brush=new SolidBrush(Color.FromArgb(235,241,248))) e.Graphics.FillRectangle(brush,e.Bounds);
                    var bounds=e.Bounds; bounds.Inflate(-8,0);
                    TextRenderer.DrawText(e.Graphics,e.Header.Text,Font,bounds,ink,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
                };
                list.DrawItem+=delegate(object sender,DrawListViewItemEventArgs e) { };
                list.DrawSubItem+=delegate(object sender,DrawListViewSubItemEventArgs e) {
                    Rectangle r=e.Bounds;
                    if(e.ColumnIndex==0) r.Width=list.Columns[0].Width;
                    using(var brush=new SolidBrush(e.Item.Selected?Color.FromArgb(218,235,255):Color.White))
                        e.Graphics.FillRectangle(brush,r);
                    e.Graphics.DrawLine(Pens.AliceBlue,r.Left,r.Bottom-1,r.Right,r.Bottom-1);
                    if(e.ColumnIndex==0) {
                        int x=r.X+9,y=r.Y+r.Height/2;
                        if(e.Item.Tag is DirectoryInfo || e.Item.Tag==null) {
                            e.Graphics.FillRectangle(Brushes.Goldenrod,x,y-6,8,4);
                            e.Graphics.FillRectangle(Brushes.SandyBrown,x,y-4,17,11);
                        } else if(list==results) {
                            e.Graphics.FillRectangle(Brushes.Teal,x,y+1,3,6);
                            e.Graphics.FillRectangle(Brushes.Teal,x+6,y-6,3,13);
                            e.Graphics.FillRectangle(Brushes.Teal,x+12,y-3,3,10);
                        } else {
                            e.Graphics.DrawRectangle(Pens.SteelBlue,x,y-7,11,14);
                            e.Graphics.DrawLine(Pens.SteelBlue,x+3,y-2,x+8,y-2);
                            e.Graphics.DrawLine(Pens.SteelBlue,x+3,y+2,x+8,y+2);
                        }
                        r.X+=24; r.Width-=24;
                    }
                    r.Inflate(-6,0);
                    TextRenderer.DrawText(e.Graphics,e.SubItem.Text,Font,r,Color.FromArgb(29,54,84),
                        TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
                };
                list.HeaderStyle=ColumnHeaderStyle.Nonclickable;
                list.Columns.Add(first); list.Columns.Add(second); list.Columns.Add(third);
                Controls.Add(list);
            }
            void AddButton(Button b,string caption,EventHandler click) {
                b.Text=caption; b.FlatStyle=FlatStyle.Flat; b.Cursor=Cursors.Hand;
                b.ForeColor=ink; b.FlatAppearance.BorderColor=Color.FromArgb(191,211,231);
                b.Click+=click; Controls.Add(b);
            }
            float zoom=1;
            int U(int value) {return (int)Math.Round(zoom*value);}
            public void SetZoom(float value,Font body,Font title) {
                zoom=value;
                Font=body; host.Font=peer.Font=title;
                foreach(var list in new[]{local,results})
                    list.SmallImageList.ImageSize=new Size(1,Math.Max(U(32),body.Height+U(12)));
                Arrange();
            }
            void Arrange() {
                int w=Math.Max(U(300),(Width-U(42))/2), x=w+U(28), bottom=Math.Max(U(305),Height-U(100));
                int h=Math.Max(U(30),path.PreferredHeight+4);
                host.SetBounds(U(14),3,w-U(126),h);
                drives.SetBounds(w-U(108),3,U(68),h-2);
                browse.SetBounds(w-U(36),3,U(50),h-2);
                peer.SetBounds(x,3,w,h);
                left.Arrange(U(14),w,h+6,h);
                right.Arrange(x,w,h+6,h);
                int top=4*h+U(16);
                local.SetBounds(U(14),top,w,bottom-top-U(27));
                results.SetBounds(x,top,w,bottom-top-U(27));
                foreach(var list in new[]{local,results}) {
                    list.Columns[0].Width=w-U(206);
                    list.Columns[1].Width=U(76);
                    list.Columns[2].Width=U(106);
                }
                count.SetBounds(U(14),bottom-U(27),w,U(26)); scope.SetBounds(x,bottom-U(27),w,U(26));
                send.SetBounds(U(14),bottom+2,w,U(35));
                request.SetBounds(x,bottom+2,w/2-4,U(35));
                download.SetBounds(x+w/2+4,bottom+2,w-w/2-4,U(35));
                status.SetBounds(U(14),bottom+U(41),2*w+U(14),U(33));
                progress.SetBounds(U(14),bottom+U(78),2*w+U(14),U(12));
            }
            static ListViewItem Selected(ListView list) {
                return list.SelectedItems.Count==0?null:list.SelectedItems[0];
            }
            static string Bytes(long size) {
                string[] units={"B","KB","MB","GB","TB"};
                int i=0; double d=size;
                while(d>=1024 && i<4){d/=1024;i++;}
                return d.ToString("0.#")+" "+units[i];
            }
            internal bool HandleShortcut(Keys data) {
                if(selection==null) return false;
                if(data==(Keys.Control|Keys.L) || data==(Keys.Alt|Keys.D) || data==Keys.F4) active.Edit();
                else if(data==(Keys.Control|Keys.F) || data==(Keys.Control|Keys.E)) {
                    active.Search.Focus(); active.Search.SelectAll();
                }
                else if(data==(Keys.Alt|Keys.Left)) active.History(-1);
                else if(data==(Keys.Alt|Keys.Right)) active.History(1);
                else if(data==(Keys.Alt|Keys.Up)) active.Parent();
                else if(data==(Keys.Control|Keys.T)) active.AddTab();
                else if(data==(Keys.Control|Keys.W)) active.Close(active.Group.Index);
                else if(data==(Keys.Control|Keys.Tab)) active.Switch(active.Group.Index+1);
                else if(data==(Keys.Control|Keys.Shift|Keys.Tab)) active.Switch(active.Group.Index-1);
                else if(data==Keys.F5) active.ReloadView();
                else return false;
                return true;
            }
            List<ListViewItem> rows=new List<ListViewItem>();
            static bool Matches(string name,string query) {
                return String.IsNullOrWhiteSpace(query) || (name??"").IndexOf(query.Trim(),StringComparison.CurrentCultureIgnoreCase)>=0;
            }
            void FilterLocal() {
                rebuilding=true;
                local.BeginUpdate();
                local.Items.Clear();
                var filtered=rows.FindAll(row=>Matches(row.Text,left.Current.Query));
                local.Items.AddRange(filtered.ToArray());
                ListViewItem chosen=null;
                foreach(var row in filtered) {
                    row.Selected=selection.File==((FileSystemInfo)row.Tag).FullName;
                    if(row.Selected) chosen=row;
                }
                local.EndUpdate();
                if(chosen!=null) chosen.EnsureVisible();
                rebuilding=false;
                count.Text=filtered.Count+" / "+rows.Count+" 项  ·  双击进入文件夹";
                SyncButtons();
            }
            void RefreshRemote() { signature=null; Sync(); refresh(); }
            void ReadFolder(string value,string restore,int direction) {
                if(String.IsNullOrWhiteSpace(value)) {path.Text=selection.Folder; return;}
                int ticket=++generation;
                reading=true; folderReady=false; error=null; status.Text="正在读取本机目录…"; count.Text="正在读取…"; SyncButtons();
                System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                    string folder=null, failure=null;
                    var rows=new List<ListViewItem>();
                    try {
                        if(value==Computer) {
                            foreach(string drive in Environment.GetLogicalDrives())
                                rows.Add(new ListViewItem(new[]{drive,"磁盘",""}) { Tag=new DirectoryInfo(drive) });
                            folder=Computer;
                        } else {
                            var directory=new DirectoryInfo(value.Trim().Trim('"'));
                            foreach(var f in directory.EnumerateFileSystemInfos()) {
                                if(ticket!=generation) return;
                                if((f.Attributes & (FileAttributes.Hidden|FileAttributes.System))!=0) continue;
                                var file=f as FileInfo;
                                var row=new ListViewItem(new[]{f.Name,file==null?"文件夹":Bytes(file.Length),
                                    f.LastWriteTime.ToString("yyyy-MM-dd")});
                                row.Tag=f; row.ToolTipText=f.FullName;
                                if(file==null) row.ForeColor=ink;
                                rows.Add(row);
                            }
                            rows.Sort(delegate(ListViewItem a,ListViewItem b) {
                                int order=(a.Tag is FileInfo).CompareTo(b.Tag is FileInfo);
                                return order!=0?order:StringComparer.CurrentCultureIgnoreCase.Compare(a.Text,b.Text);
                            });
                            folder=directory.FullName;
                            if(folder.Length>Path.GetPathRoot(folder).Length) folder=folder.TrimEnd('\\');
                        }
                    } catch(Exception ex) { failure=ex.Message; }
                    try {
                        BeginInvoke((Action)delegate {
                            if(ticket!=generation||IsDisposed) return;
                            reading=false;
                            if(failure==null) {
                                left.Current.Commit(folder,direction);
                                selection.File=rows.Exists(row=>((FileSystemInfo)row.Tag).FullName==restore)?restore:null;
                                folderReady=true;
                                left.ShowLocation(true);
                                this.rows=rows; FilterLocal(); Remember();
                            } else {
                                error=failure; left.ShowLocation(true); FilterLocal();
                            }
                            SyncButtons();
                            refresh();
                        });
                    } catch(InvalidOperationException) { }
                });
            }
            int Mask {
                get {
                    return device==ui.activeId && device==ui.transferId && ui.remote &&
                        ui.Active!=null && ui.Active.Selectable ? ui.transferMask : 0;
                }
            }
            void SyncButtons() {
                lock(ui.sync) {
                    int mask=Mask;
                    bool ready=folderReady && !reading && !ui.busy && !ui.installing && ui.transferStage=="ready" &&
                        selection.Folder!=Computer && selection.Folder==path.Text && !String.IsNullOrEmpty(path.Text);
                    var item=Selected(local);
                    send.Enabled=ready && ui.fileTransfer && (mask&2)!=0 && item!=null && item.Tag is FileInfo;
                    request.Enabled=ready && ui.fileTransfer && (mask&4)!=0;
                    download.Enabled=ready && (mask&4)!=0 && right.Address.Text==Output &&
                        Selected(results)!=null && Selected(results).Tag is string;
                    Color inactive=Color.FromArgb(225,233,243);
                    send.BackColor=send.Enabled?ink:inactive;
                    download.BackColor=download.Enabled?ink:inactive;
                    request.BackColor=request.Enabled?Color.White:inactive;
                }
            }
            void Dispatch(string kind) {
                lock(ui.sync) {
                    SyncButtons();
                    if(!(kind=="Download"?download:kind=="SendFile"?send:request).Enabled) return;
                    error=null;
                    ui.Send(new UiCommand { Kind=kind, DeviceId=device,
                        Name=kind=="SendFile"?selection.File:selection.Folder,
                        JobDir=kind=="Download"?selection.Job:null });
                }
                refresh();
            }
            public void Sync() {
                if(!IsHandleCreated || IsDisposed) return;
                int mask,pct;
                string name,message,stage,note,result;
                UiJob[] jobs;
                long sequence;
                bool success,files,remote,online;
                string activeId=ui.ActiveDeviceId;
                if(device!=activeId) {
                    device=activeId;
                    if(!selections.TryGetValue(device,out selection)) selections[device]=selection=Restore(device);
                    folderReady=false;
                    if(String.IsNullOrEmpty(selection.Folder)) selection.Folder=Environment.CurrentDirectory;
                    signature=null;
                    left.Group=selection.Left; right.Group=selection.Right;
                    left.ShowLocation(); right.ShowLocation();
                    rows.Clear(); FilterLocal();
                    ReadFolder(selection.Folder,selection.File,0);
                }
                lock(ui.sync) {
                    if(device!=ui.activeId) return;
                    mask=Mask; files=ui.fileTransfer;
                    remote=ui.remote; online=ui.Active!=null && ui.Active.Selectable;
                    name=remote && ui.Active!=null?ui.Active.Name:"未选择计算端";
                    jobs=ui.workspace.snapshot;
                    stage=ui.transferStage; note=ui.transferNote;
                    pct=remote && device==ui.transferId ? ui.transferPercent:-1;
                    sequence=ui.transferSequence; success=ui.transferSuccess;
                    message=ui.notice; result=device==ui.transferId?ui.transferResult:null;
                }
                if(mask!=0 && selection.Sequence!=sequence) {
                    selection.Sequence=sequence;
                    if(success && !reading) {
                        if(!path.Visible && path.Text==selection.Folder) ReadFolder(selection.Folder,selection.File,0);
                    }
                }
                peer.Text="远程主机  ·  "+name;
                scope.Text=!remote?"请选择已配对的计算端":!online?"设备离线":mask==0?"等待连接或计算端授权":
                    (mask&4)==0?"计算端未授权下载":!files?"仅支持作业结果下载":
                    (mask&2)==0?"仅允许下载，计算端未授权发送":"仅限配对收件箱和结果，其他文件由对端选择";
                var key=new System.Text.StringBuilder();
                if((mask&4)!=0) foreach(var j in jobs)
                    if(j.Status=="done" && !j.MonitorOnly) key.Append(j.Dir).Append(j.Name).Append(j.When);
                string revision=(mask&4)+"|"+key.ToString();
                if(signature!=revision) {
                    rebuilding=true;
                    results.BeginUpdate(); results.Items.Clear();
                    if((mask&4)!=0 && right.Current.Location==Workspace) {
                        if(Matches("作业结果",right.Current.Query))
                            results.Items.Add(new ListViewItem(new[]{"作业结果","文件夹",""}));
                    } else if((mask&4)!=0) foreach(var j in jobs) {
                        if(j.Status!="done" || j.MonitorOnly || !Matches(j.Name,right.Current.Query)) continue;
                        var row=new ListViewItem(new[]{j.Name,"已完成",j.When});
                        row.Tag=j.Dir; row.ToolTipText=j.Name+"  "+j.When;
                        results.Items.Add(row);
                        if(selection.Job==j.Dir) row.Selected=true;
                    }
                    results.EndUpdate();
                    if(Selected(results)!=null) Selected(results).EnsureVisible();
                    rebuilding=false; signature=revision;
                }
                if((mask&4)!=0 && results.Items.Count==0 && right.Current.Query.Length>0) scope.Text="没有匹配项目";
                else if(files && (mask&6)==6 && results.Items.Count==0) scope.Text="暂无可下载结果，其他文件需对端现场选择";
                bool active=mask!=0 && stage=="busy";
                string line=active?(pct>=0?pct+"%  ":"正在处理  ")+note:
                    error??(!String.IsNullOrEmpty(message)?message:!String.IsNullOrEmpty(result)?result:
                    "接收至左侧当前目录  ·  同名文件自动改名");
                status.Text=line;
                progress.Visible=active || (success && !String.IsNullOrEmpty(result));
                progress.Style=active && pct<0?ProgressBarStyle.Marquee:ProgressBarStyle.Continuous;
                progress.Value=Math.Max(0,Math.Min(100,active?pct:success && !String.IsNullOrEmpty(result)?100:0));
                SyncButtons();
            }
        }
    }
}
