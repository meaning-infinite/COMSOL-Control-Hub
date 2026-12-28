namespace ComsolCli {
    using System;
    using System.IO;
    using System.Drawing;
    using System.Collections.Generic;
    using System.Windows.Forms;

    public sealed partial class Terminal {
        // The hub owns the link. Local destinations come only from the local pane.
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
            const string Computer="磁盘";
            sealed class Tab {
                public string Location, Selected;
                public Stack<string> Past=new Stack<string>(), Future=new Stack<string>();
                public Tab(string location) { Location=location; }
                public void Commit(string location,int direction) {
                    if(location==Location) return;
                    if(direction<0) { Past.Pop(); Future.Push(Location); }
                    else {
                        if(direction>0) Future.Pop(); else Future.Clear();
                        Past.Push(Location);
                    }
                    Location=location; Selected=null;
                }
            }
            sealed class Tabs : List<Tab> {
                public int Index;
                public Tab Current { get { return this[Index]; } }
                public Tabs(string initial) { Add(new Tab(initial)); }
            }
            sealed class Selection {
                public readonly Tabs Left=new Tabs(Computer), Right=new Tabs(Computer);
                public readonly List<Transfer> History=new List<Transfer>();
                public bool Paused;
                public Transfer Running;
                public long Sequence;
            }
            sealed class Transfer {
                public UiCommand Command;
                public ListViewItem Row;
                public bool Waiting=true;
            }
            sealed class Entry {
                public string Path;
                public bool Folder;
            }
            // A details ListView scrolls in whole rows. Keep partial wheel deltas
            // and spread multi-row ticks over a few frames, without losing lines.
            sealed class FileList : ListView {
                [System.Runtime.InteropServices.DllImport("user32.dll")]
                static extern IntPtr SendMessage(IntPtr handle,int msg,IntPtr w,IntPtr l);
                readonly Timer motion=new Timer {Interval=16};
                int pending;
                public FileList(){
                    DoubleBuffered=true;
                    motion.Tick+=delegate {Step();};
                }
                public void StopMotion() { motion.Stop(); pending=0; }
                void Step() {
                    if(!Visible || Items.Count==0) {StopMotion();return;}
                    int rows=pending/120;
                    if(rows==0) {motion.Stop();return;}
                    int step=Math.Sign(rows)*Math.Max(1,Math.Abs(rows)/3);
                    pending-=step*120;
                    SendMessage(Handle,0x1014,IntPtr.Zero,(IntPtr)(step*GetItemRect(0).Height));
                }
                protected override void WndProc(ref Message m) {
                    if(m.Msg==0x20a && ModifierKeys==Keys.None && SystemInformation.MouseWheelScrollLines>0) {
                        int delta=(short)(m.WParam.ToInt64()>>16);
                        if(Math.Sign(delta)==Math.Sign(pending)) pending=0;
                        pending-=delta*SystemInformation.MouseWheelScrollLines;
                        if(!motion.Enabled) {Step(); if(Math.Abs(pending)>=120) motion.Start();}
                        return;
                    }
                    base.WndProc(ref m);
                }
                protected override void Dispose(bool disposing) {
                    if(disposing) motion.Dispose();
                    base.Dispose(disposing);
                }
            }
            sealed class ExplorerButton : Button {
                public bool TabTitle,CloseTab,Selected;
                public ExplorerButton Partner;
                public string IconName;
                bool hover;
                public ExplorerButton() { DoubleBuffered=ResizeRedraw=true; }
                protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e);hover=true;Invalidate();if(Partner!=null)Partner.Invalidate(); }
                protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e);hover=false;Invalidate();if(Partner!=null)Partner.Invalidate(); }
                protected override void OnPaint(PaintEventArgs e) {
                    var g=e.Graphics;
                    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(Parent.BackColor);
                    int h=Height,w=Width;
                    if(TabTitle || CloseTab) {
                        if(Selected || hover || (Partner!=null && Partner.hover)) DrawSurface(g,Selected?Color.White:Color.FromArgb(242,241,240),
                            CloseTab?-10:0,0,w+10,h+10,8,Color.Transparent);
                        if(!Selected && CloseTab) g.DrawLine(Pens.Silver,w-1,h/4,w-1,h*3/4);
                    }
                    if(hover && Enabled && !TabTitle)
                        DrawSurface(g,Color.FromArgb(230,233,236),2,3,w-4,h-6,5,Color.Transparent);
                    int size=(int)(h*.52);
                    if(TabTitle) {
                        int y=(h-size)/2;
                        g.FillRectangle(Brushes.Goldenrod,y,y+size/8,size/2,size/3);
                        g.FillRectangle(Brushes.Orange,y,y+size/4,size,size*2/3);
                        g.FillRectangle(Brushes.Gold,y,y+size/3,size,size*3/5);
                        WriteLine(g,Text,Font,ForeColor,new Rectangle(y+size+6,0,Math.Max(1,w-size-y-8),h));
                        return;
                    }
                    if(IconName==null) {
                        TextRenderer.DrawText(g,Text,Font,ClientRectangle,ForeColor,TextFormatFlags.VerticalCenter|
                            TextFormatFlags.HorizontalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);
                        return;
                    }
                    g.TranslateTransform(w/2f,h/2f);
                    float scale=Math.Min(w,h)/32f;
                    g.ScaleTransform(scale,scale);
                    using(var pen=new Pen(Enabled?Color.FromArgb(54,62,70):Color.FromArgb(166,171,176),1.35f)) {
                        pen.StartCap=pen.EndCap=System.Drawing.Drawing2D.LineCap.Round;
                        pen.LineJoin=System.Drawing.Drawing2D.LineJoin.Round;
                        switch(IconName) {
                            case "→": g.RotateTransform(180); goto case "←";
                            case "↑": g.RotateTransform(90); goto case "←";
                            case "←": g.DrawLine(pen,-7,0,7,0);g.DrawLine(pen,-7,0,-1,-6);g.DrawLine(pen,-7,0,-1,6);break;
                            case "↻": g.DrawArc(pen,-7,-7,14,14,11,305);g.DrawLine(pen,5,-5,5,-10);g.DrawLine(pen,5,-5,0,-5);break;
                            case "×": g.DrawLine(pen,-5,-5,5,5);g.DrawLine(pen,5,-5,-5,5);break;
                            case "＋": g.DrawLine(pen,0,-6,0,6);g.DrawLine(pen,-6,0,6,0);break;
                            case "⌄": g.DrawLine(pen,-5,-2,0,3);g.DrawLine(pen,0,3,5,-2);break;
                            case Computer: g.DrawRectangle(pen,-8,-7,16,12);g.DrawLine(pen,0,5,0,8);g.DrawLine(pen,-4,8,4,8);break;
                        }
                    }
                }
            }
            sealed class TransferProgress : Control {
                int value;
                public int Value {
                    get { return value; }
                    set { if(this.value!=value) {this.value=value; Invalidate();} }
                }
                public TransferProgress() {
                    DoubleBuffered=true;
                    BackColor=Color.FromArgb(218,231,247);
                    ForeColor=Color.FromArgb(32,116,212);
                    AccessibleName="当前传输进度";
                    AccessibleRole=AccessibleRole.ProgressBar;
                }
                protected override void OnPaint(PaintEventArgs e) {
                    using(var brush=new SolidBrush(ForeColor))
                        e.Graphics.FillRectangle(brush,0,0,Width*value/100,Height);
                }
            }
            sealed class Strip : System.Windows.Forms.Panel {
                public Strip(){ DoubleBuffered=true; }
            }
            sealed class Navigation {
                readonly TransferPage owner;
                readonly bool remote;
                readonly ListView list;
                readonly Strip tabs=new Strip(), crumbs=new Strip();
                readonly Button back,forward,up;
                public readonly Button Reload;
                public readonly TextBox Address=new TextBox();
                public bool Ready;
                public Tabs Group;
                public Tab Current { get { return Group.Current; } }

                ExplorerButton Tool(Control parent,string text,string hint,Action action) {
                    var b=new ExplorerButton { IconName=parent==owner || (parent==crumbs && hint==Computer)?text:null, Text=text, AccessibleName=hint, FlatStyle=FlatStyle.Flat,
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
                    owner.Controls.AddRange(new Control[]{tabs,crumbs,Address});
                    tabs.BackColor=Color.FromArgb(228,226,224);
                    crumbs.BackColor=Color.White; crumbs.Click+=delegate { Edit(); };
                    back=Tool(owner,"←","后退 (Alt+←)",delegate{ History(-1); });
                    forward=Tool(owner,"→","前进 (Alt+→)",delegate{ History(1); });
                    up=Tool(owner,"↑","上一级 (Alt+↑)",Parent);
                    Reload=Tool(owner,"↻","刷新 (F5)",ReloadView);
                    Address.Visible=false;
                    Address.AccessibleName=remote?"远端地址":"本机地址";
                    Address.BorderStyle=BorderStyle.FixedSingle;
                    Address.Leave+=delegate { if(Group!=null) CancelEdit(); };
                    Address.KeyDown+=delegate(object sender,KeyEventArgs e) {
                        if(e.KeyCode==Keys.Enter) { e.SuppressKeyPress=true; Go(Address.Text,0); }
                        if(e.KeyCode==Keys.Escape) { e.SuppressKeyPress=true; CancelEdit(); list.Focus(); }
                    };
                    Address.VisibleChanged+=delegate { if(owner.selection!=null && !owner.Disposing) owner.SyncButtons(); };
                    foreach(Control c in new Control[]{Address,list})
                        c.Enter+=delegate { owner.active=this; };
                    list.KeyDown+=delegate(object sender,KeyEventArgs e) {
                        if(e.KeyCode==Keys.Back){ e.SuppressKeyPress=true; History(-1); }
                    };
                    list.ItemActivate+=delegate {
                        var item=Selected(list);
                        if(item==null) return;
                        var entry=(Entry)item.Tag;
                        if(entry.Folder) Go(entry.Path,0);
                    };
                }
                int U(int value) { return owner.U(value); }
                public void Arrange(int x,int w,int y,int h) {
                    tabs.SetBounds(x,y,w,h);
                    y+=h+3;
                    int left=x;
                    foreach(Button b in new[]{back,forward,up,Reload}) {
                        b.SetBounds(left,y,U(34),h); left+=U(36);
                    }
                    crumbs.SetBounds(left,y,x+w-left,h);
                    Address.SetBounds(left,y+(h-Address.PreferredHeight)/2,crumbs.Width,Address.PreferredHeight);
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
                    var parent=Directory.GetParent(Current.Location);
                    Go(parent==null?Computer:parent.FullName,0);
                }
                public void ReloadView() { if(Group!=null) Go(Address.Text,0); }
                public void Go(string value,int direction) {
                    if(Group==null) return;
                    ((FileList)list).StopMotion();
                    value=value.Trim().Trim('"').Replace('/','\\');
                    if(value.Length==2 && value[1]==':') value+="\\";
                    if(value.Length==0) value=Computer;
                    if(value!=Computer) {
                        try {
                            if(!System.Text.RegularExpressions.Regex.IsMatch(value,@"^[a-zA-Z]:\\"))
                                throw new ArgumentException("请输入完整路径，例如 D:\\Data");
                            value=new DirectoryInfo(value).FullName;
                            if(value.Length>3) value=value.TrimEnd('\\');
                        } catch(Exception ex) { owner.status.Text=owner.error=ex.Message; return; }
                    }
                    Address.Visible=false;
                    if(remote) owner.RequestFolder(value,direction);
                    else owner.ReadFolder(value,direction);
                    list.Focus();
                }
                public void Switch(int index) {
                    if(Group==null) return;
                    Group.Index=(index+Group.Count)%Group.Count;
                    Ready=false;
                    owner.Populate(this,list,new List<ListViewItem>());
                    ShowLocation();
                    Go(Current.Location,0);
                    owner.Remember();
                }
                public void AddTab() {
                    if(Group==null) return;
                    Group.Add(new Tab(Computer)); Switch(Group.Count-1);
                }
                public void Close(int index) {
                    if(Group==null) return;
                    if(Group.Count==1) { Go(Computer,0); return; }
                    Group.RemoveAt(index);
                    if(index<Group.Index) Group.Index--;
                    if(Group.Index>=Group.Count) Group.Index=Group.Count-1;
                    Switch(Group.Index);
                }
                public void ShowLocation(bool keepEditor=false) {
                    if(!keepEditor || !Address.Visible) CancelEdit();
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
                ContextMenuStrip dropdown;
                void Menu(List<string> names,Action<int> select,Control control) {
                    var group=Group;
                    var source=Current;
                    if(dropdown!=null && !dropdown.IsDisposed) dropdown.Close();
                    var menu=dropdown=new ContextMenuStrip {ShowImageMargin=false,Font=owner.Font};
                    int chosen=-1;
                    for(int i=0;i<names.Count;i++) {
                        int index=i;
                        var item=menu.Items.Add(names[i].Replace("&","&&"),null,delegate { chosen=index; });
                        if(control==tabs && i==Group.Index) item.ForeColor=Ocean;
                    }
                    // Closed can precede the item's Click. Rebuild only after dispatch.
                    menu.Closed+=delegate {
                        if(owner.IsDisposed || !owner.IsHandleCreated) { menu.Dispose(); return; }
                        owner.BeginInvoke(new Action(delegate {
                            menu.Dispose();
                            if(dropdown==menu) dropdown=null;
                            if(chosen>=0 && !owner.IsDisposed && group==Group && source==Current &&
                               (control!=tabs || chosen<Group.Count)) select(chosen);
                        }));
                    };
                    menu.Show(control,0,control.Height);
                }
                void Render() {
                    back.Enabled=Current.Past.Count!=0; forward.Enabled=Current.Future.Count!=0;
                    up.Enabled=Current.Location!=Computer;
                    Reset(tabs);
                    int visible=Math.Min(Group.Count,Math.Max(1,(tabs.Width-U(62))/U(105)));
                    int start=Math.Max(0,Group.Index-visible+1);
                    int width=Math.Min(U(200),(tabs.Width-U(62))/visible),x=0;
                    for(int i=start;i<start+visible;i++) {
                        int index=i;
                        string location=Group[i].Location;
                        var title=Tool(tabs,Title(location),location,delegate{ Switch(index); });
                        title.MouseUp+=delegate(object sender,MouseEventArgs e){ if(e.Button==MouseButtons.Middle) Close(index); };
                        title.TabTitle=true;
                        title.Selected=i==Group.Index;
                        title.SetBounds(x+U(3),U(4),width-U(31),tabs.Height-U(4));
                        var close=Tool(tabs,"×","关闭标签页",delegate{ Close(index); });
                        close.Partner=title; title.Partner=close;
                        close.CloseTab=true;close.IconName="×";close.Selected=title.Selected;
                        close.SetBounds(title.Right,title.Top,U(28),title.Height);
                        x+=width;
                    }
                    var add=Tool(tabs,"＋","新建标签页 (Ctrl+T)",AddTab);
                    add.IconName="＋";add.SetBounds(x,0,U(31),tabs.Height);
                    if(visible<Group.Count) {
                        var more=Tool(tabs,"⌄","所有标签页",delegate{ Menu(Group.ConvertAll(t=>t.Location),Switch,tabs); });
                        more.IconName="⌄";more.SetBounds(x+U(31),0,U(31),tabs.Height);
                    }
                    tabs.ResumeLayout();
                    Reset(crumbs);
                    var paths=new List<string>();
                    paths.Add(Computer);
                    if(Current.Location!=Computer) {
                        for(var dir=new DirectoryInfo(Current.Location);dir!=null;dir=dir.Parent)
                            paths.Insert(1,dir.FullName);
                    }
                    int available=crumbs.Width-U(26);
                    for(int i=paths.Count-1;i>=0;i--) {
                        string dest=paths[i],title=Title(dest);
                        int size=i==0?U(33):Math.Min(U(145),TextRenderer.MeasureText(title,owner.Font).Width+U(18));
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
                        // v4.1 stored the local folder, selected file and result ID.
                        if(lines.Length==3 && System.Text.RegularExpressions.Regex.IsMatch(lines[0],@"^[a-zA-Z]:\\")) {
                            value.Left[0]=new Tab(new DirectoryInfo(lines[0]).FullName){Selected=lines[1]};
                            return value;
                        }
                        int index=0;
                        foreach(var group in new[]{value.Left,value.Right}) {
                            int selected=int.Parse(lines[index++]), n=int.Parse(lines[index++]);
                            if(n<1 || selected<0 || selected>=n) return new Selection();
                            group.Clear();
                            for(int i=0;i<n;i++) {
                                var path=lines[index++];
                                if(path!=Computer) {
                                    if(!System.Text.RegularExpressions.Regex.IsMatch(path,@"^[a-zA-Z]:\\"))
                                        return new Selection();
                                    path=new DirectoryInfo(path).FullName;
                                }
                                group.Add(new Tab(path){Selected=lines[index++]});
                            }
                            group.Index=selected;
                        }
                        // Saved history is display-only. Never restore executable commands.
                        for(;index<lines.Length && value.History.Count<100;index++) {
                            var fields=lines[index].Split('\t');
                            if(fields.Length!=7 || fields[6]!="移除") continue;
                            var row=new ListViewItem(fields);
                            row.ToolTipText=fields[3]+Environment.NewLine+fields[4];
                            var record=new Transfer {Row=row,Waiting=false};
                            row.Tag=record; value.History.Add(record);
                        }
                    } catch(FormatException) {return new Selection();}
                      catch(OverflowException) {return new Selection();}
                      catch(IndexOutOfRangeException) {return new Selection();}
                      catch(PathTooLongException) {return new Selection();}
                      catch(ArgumentException) {return new Selection();}
                      catch(NotSupportedException) {return new Selection();}
                      catch(IOException) {return new Selection();}
                      catch(UnauthorizedAccessException) {return new Selection();}
                }
                return value;
            }
            void Remember() {
                string file=SelectionFile(device);
                if(file==null || selection==null) return;
                string temp=Path.Combine(ui.TransferFolder,"TEMP_"+Guid.NewGuid().ToString("N"));
                try {
                    try {
                        var lines=new List<string>();
                        foreach(var group in new[]{selection.Left,selection.Right}) {
                            lines.Add(group.Index.ToString()); lines.Add(group.Count.ToString());
                            foreach(var tab in group) { lines.Add(tab.Location); lines.Add(tab.Selected??""); }
                        }
                        var recent=new List<string>();
                        for(int i=selection.History.Count-1;i>=0 && recent.Count<100;i--) {
                            var record=selection.History[i];
                            if(record.Waiting || record==selection.Running) continue;
                            var fields=new string[7];
                            for(int col=0;col<fields.Length;col++)
                                fields[col]=record.Row.SubItems[col].Text.Replace('\t',' ').Replace('\r',' ').Replace('\n',' ');
                            recent.Add(String.Join("\t",fields));
                        }
                        recent.Reverse(); lines.AddRange(recent);
                        File.WriteAllLines(temp,lines.ToArray());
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
            readonly Button reload, send=new SoftButton(), expand=new SoftButton(), pause=new SoftButton();
            readonly TransferProgress progress=new TransferProgress();
            readonly ListView history=new FileList();
            Selection selection;
            string device, error, pending, requested;
            int direction;
            long listSequence;
            bool reading, rebuilding, expanded, fromRight, authorized;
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
                Controls.Add(progress);
                host.Text=Environment.MachineName;
                peer.TextAlign=ContentAlignment.MiddleRight;
                Setup(local,"文件名","大小","修改日期");
                Setup(results,"文件名","大小","修改日期");
                active=left=new Navigation(this,false,local);
                right=new Navigation(this,true,results);
                path=left.Address; reload=left.Reload;
                AddButton(send,"传输",delegate { Enqueue(); });
                send.Padding=new Padding(0,0,21,0);
                send.Paint+=delegate(object sender,PaintEventArgs e) {
                    var g=e.Graphics;
                    var state=g.Save();
                    g.TranslateTransform(send.Width/2+U(18),send.Height/2);
                    g.ScaleTransform(U(16)/16f,U(16)/16f);
                    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using(var p=new Pen(send.Enabled?Snow:Slate,1.6f)) {
                        p.LineJoin=System.Drawing.Drawing2D.LineJoin.Round;
                        g.DrawArc(p,-7,-4,14,10,180,90); g.DrawLine(p,0,-4,6,-4);
                        g.DrawLines(p,new[]{new Point(3,-7),new Point(6,-4),new Point(3,-1)});
                        g.DrawArc(p,-7,-6,14,10,0,90); g.DrawLine(p,0,4,-6,4);
                        g.DrawLines(p,new[]{new Point(-3,1),new Point(-6,4),new Point(-3,7)});
                    }
                    g.Restore(state);
                };
                AddButton(expand,"传输记录",delegate { expanded=!expanded; Arrange(); SyncButtons(); });
                AddButton(pause,"暂停队列",delegate { selection.Paused=!selection.Paused; Sync(); });
                pause.BackColor=expand.BackColor=Color.White;
                Setup(history,"文件名","状态","大小","本机路径","远端路径","完成时间","操作");
                history.MouseClick+=delegate(object sender,MouseEventArgs e) {
                    var hit=history.HitTest(e.Location);
                    if(e.Button==MouseButtons.Left && hit.Item!=null && hit.SubItem==hit.Item.SubItems[6])
                        Remove((Transfer)hit.Item.Tag);
                };
                history.KeyDown+=delegate(object sender,KeyEventArgs e) {
                    if(e.KeyCode==Keys.Delete && Selected(history)!=null) Remove((Transfer)Selected(history).Tag);
                };
                local.SelectedIndexChanged+=delegate { Choose(left,local); };
                results.SelectedIndexChanged+=delegate { Choose(right,results); };
                Resize+=delegate { Arrange(); };
                Arrange();
            }
            void Choose(Navigation nav,ListView list) {
                if(rebuilding || selection==null) return;
                var item=Selected(list);
                nav.Current.Selected=item==null?null:((Entry)item.Tag).Path;
                if(item!=null) {
                    fromRight=nav==right;
                    var other=fromRight?local:results;
                    if(other.SelectedIndices.Count>0) other.SelectedIndices.Clear();
                }
                SyncButtons();
            }
            void Setup(ListView list, params string[] titles) {
                list.View=System.Windows.Forms.View.Details;
                list.MultiSelect=list!=history; list.FullRowSelect=true; list.HideSelection=false;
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
                    if(e.ColumnIndex==0 && list!=history) {
                        int x=r.X+9,y=r.Y+r.Height/2;
                        if(((Entry)e.Item.Tag).Folder) {
                            e.Graphics.FillRectangle(Brushes.Goldenrod,x,y-6,8,4);
                            e.Graphics.FillRectangle(Brushes.SandyBrown,x,y-4,17,11);
                        } else {
                            e.Graphics.DrawRectangle(Pens.SteelBlue,x,y-7,11,14);
                            e.Graphics.DrawLine(Pens.SteelBlue,x+3,y-2,x+8,y-2);
                            e.Graphics.DrawLine(Pens.SteelBlue,x+3,y+2,x+8,y+2);
                        }
                        r.X+=24; r.Width-=24;
                    }
                    r.Inflate(-6,0);
                    var color=list==history && e.ColumnIndex==6?Color.FromArgb(18,103,204):Color.FromArgb(29,54,84);
                    TextRenderer.DrawText(e.Graphics,e.SubItem.Text,Font,r,color,
                        TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
                };
                list.HeaderStyle=ColumnHeaderStyle.Nonclickable;
                foreach(string title in titles) list.Columns.Add(title);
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
                send.Padding=new Padding(0,0,U(24),0);
                foreach(var list in new[]{local,results,history})
                    list.SmallImageList.ImageSize=new Size(1,Math.Max(U(32),body.Height+U(12)));
                Arrange();
            }
            void Arrange() {
                int m=U(14), w=Math.Max(U(270),(Width-3*m)/2), x=w+2*m;
                int h=Math.Max(U(38),path.PreferredHeight+4);
                host.SetBounds(m,4,w-U(82),h);
                peer.SetBounds(x+U(82),4,w-U(82),h);
                send.SetBounds((Width-U(104))/2,2,U(104),h+3);
                left.Arrange(m,w,h+9,h);
                right.Arrange(x,w,h+9,h);
                int top=3*h+U(16), full=2*w+m;
                int tail=expanded?Math.Max(0,Math.Min(Height/3,Height-top-U(162))):0;
                int bottom=Height-tail-h-U(50);
                local.SetBounds(m,top,w,bottom-top);
                results.SetBounds(x,top,w,bottom-top);
                foreach(var list in new[]{local,results}) {
                    list.Columns[0].Width=w-U(239);
                    list.Columns[1].Width=U(102);
                    list.Columns[2].Width=U(116);
                }
                count.SetBounds(m,bottom,w,U(26)); scope.SetBounds(x,bottom,w,U(26));
                bottom+=U(28);
                status.SetBounds(m,bottom,full-U(222),h);
                pause.SetBounds(m+full-U(216),bottom,U(86),h);
                expand.SetBounds(m+full-U(124),bottom,U(124),h);
                progress.SetBounds(m,bottom+h+4,full,U(7));
                history.Visible=expanded;
                history.SetBounds(m,Height-tail,full,tail);
                int space=Math.Max(U(100),(full-U(392))/3);
                int col=0;
                foreach(int size in new[]{space,U(80),U(88),space,space,U(138),U(66)})
                    history.Columns[col++].Width=size;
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

            ListViewItem Row(string path,string title,bool folder,long size,DateTime date) {
                return new ListViewItem(new[]{title,folder?"文件夹":Bytes(size),
                    date==DateTime.MinValue?"":date.ToString("yyyy-MM-dd")}) {
                    Tag=new Entry {Path=path,Folder=folder}, ToolTipText=path };
            }
            void Populate(Navigation nav,ListView list,List<ListViewItem> rows) {
                rebuilding=true;
                rows.Sort(delegate(ListViewItem a,ListViewItem b) {
                    int order=((Entry)b.Tag).Folder.CompareTo(((Entry)a.Tag).Folder);
                    return order!=0?order:StringComparer.CurrentCultureIgnoreCase.Compare(a.Text,b.Text);
                });
                list.BeginUpdate(); list.Items.Clear(); list.Items.AddRange(rows.ToArray());
                foreach(var row in rows) if(((Entry)row.Tag).Path==nav.Current.Selected) row.Selected=true;
                list.EndUpdate();
                if(Selected(list)!=null) {
                    Selected(list).EnsureVisible();
                    var other=nav==left?results:local;
                    if(other.SelectedIndices.Count>0) other.SelectedIndices.Clear();
                    fromRight=nav==right;
                }
                rebuilding=false;
                (nav==left?count:scope).Text=rows.Count+" 项";
            }
            void ReadFolder(string value,int move) {
                int ticket=++generation;
                reading=true; error=null; count.Text="正在读取…"; SyncButtons();
                System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                    string failure=null;
                    var rows=new List<ListViewItem>();
                    try {
                        if(value==Computer) {
                            foreach(string drive in Environment.GetLogicalDrives())
                                rows.Add(Row(drive,drive,true,0,DateTime.MinValue));
                        } else {
                            foreach(var f in new DirectoryInfo(value).EnumerateFileSystemInfos()) {
                                if(ticket!=generation) return;
                                if((f.Attributes & (FileAttributes.Hidden|FileAttributes.System))!=0) continue;
                                var file=f as FileInfo;
                                rows.Add(Row(f.FullName,f.Name,file==null,file==null?0:file.Length,f.LastWriteTime));
                            }
                        }
                    } catch(Exception ex) { failure=ex.Message; }
                    try {
                        BeginInvoke((Action)delegate {
                            if(ticket!=generation||IsDisposed) return;
                            reading=false;
                            if(failure==null) {
                                left.Current.Commit(value,move); left.Ready=true;
                                Populate(left,local,rows); Remember();
                            } else count.Text=error=failure;
                            left.ShowLocation(true);
                            Sync(); refresh();
                        });
                    } catch(InvalidOperationException) { }
                });
            }
            int Mask {
                get {
                    return device==ui.activeId && device==ui.diskDevice && ui.remote &&
                        ui.Active!=null && ui.Active.Selectable ? ui.diskMask : 0;
                }
            }
            bool Idle {
                get { return !ui.busy && !ui.installing && ui.transferId==device && ui.transferStage=="ready"; }
            }
            void RequestFolder(string value,int move) {
                error=null; pending=value; direction=move;
                Sync();
            }
            void ReceiveFolder() {
                if(requested==null || ui.diskSequence==listSequence) return;
                string location=requested; requested=null;
                if(pending!=null) return;
                if(!String.Equals(ui.diskPath,location==Computer?"":location,StringComparison.OrdinalIgnoreCase)) {
                    error="目录已变化，请刷新"; return;
                }
                if(!String.IsNullOrEmpty(ui.diskError)) {
                    scope.Text=error=ui.diskError;
                } else {
                    var rows=new List<ListViewItem>();
                    foreach(var entry in ui.diskItems) {
                        string name=entry.Name;
                        if(location==Computer) {
                            if(name.Length==2) name+="\\";
                            if(!System.Text.RegularExpressions.Regex.IsMatch(name,@"^[A-Za-z]:\\$")) continue;
                        } else if(String.IsNullOrEmpty(name) || name=="." || name==".." ||
                            name.IndexOfAny(Path.GetInvalidFileNameChars())>=0) continue;
                        string dest=location==Computer?name:Path.Combine(location,name);
                        rows.Add(Row(dest,name,location==Computer||entry.Directory,entry.Size,
                            entry.UtcTicks<=0 || entry.UtcTicks>DateTime.MaxValue.Ticks?DateTime.MinValue:
                            new DateTime(entry.UtcTicks,DateTimeKind.Utc).ToLocalTime()));
                    }
                    right.Current.Commit(location,direction); right.Ready=true;
                    Populate(right,results,rows); Remember();
                }
                right.ShowLocation(true);
            }
            void SyncButtons() {
                if(selection==null) return;
                lock(ui.sync) {
                    var source=fromRight?results:local;
                    int files=source.SelectedIndices.Count;
                    var target=fromRight?left:right;
                    send.Enabled=authorized && (Mask&(fromRight?4:2))!=0 && left.Ready && right.Ready &&
                        !reading && pending==null && requested==null && !left.Address.Visible && !right.Address.Visible &&
                        target.Current.Location!=Computer && files>0;
                    if(send.Enabled) foreach(ListViewItem chosen in source.SelectedItems) {
                        if(((Entry)chosen.Tag).Folder) { send.Enabled=false; break; }
                    }
                    string label=files>1?files+" 个文件":"文件";
                    string hint=fromRight?"接收"+label+"到本机":"发送"+label+"到计算端";
                    if(send.AccessibleName!=hint) {send.AccessibleName=hint; tips.SetToolTip(send,hint);}
                    send.BackColor=send.Enabled?ink:Color.FromArgb(225,233,243);
                    send.ForeColor=send.Enabled?Color.White:ink;
                    pause.Text=selection.Paused?"继续队列":"暂停队列";
                    expand.Text="传输记录 ("+selection.History.Count+") "+(expanded?"▴":"▾");
                }
            }
            void Enqueue() {
                SyncButtons();
                if(!send.Enabled) return;
                history.BeginUpdate();
                try {
                    foreach(ListViewItem item in (fromRight?results:local).SelectedItems) QueueFile(item);
                } finally { history.EndUpdate(); }
                error=null; Sync(); refresh();
            }
            void QueueFile(ListViewItem item) {
                var source=((Entry)item.Tag).Path;
                var cmd=new UiCommand {DeviceId=device,Kind=fromRight?"DiskGet":"DiskPut",
                    Name=fromRight?left.Current.Location:source, JobDir=fromRight?source:right.Current.Location};
                var row=new ListViewItem(new[]{(fromRight?"← ":"→ ")+item.Text,"排队中",item.SubItems[1].Text,
                    cmd.Name,cmd.JobDir,"","取消"});
                var transfer=new Transfer {Command=cmd,Row=row};
                row.Tag=transfer; row.ToolTipText=cmd.Name+Environment.NewLine+cmd.JobDir;
                selection.History.Add(transfer); history.Items.Insert(0,row);
            }
            void Remove(Transfer transfer) {
                if(transfer==selection.Running) return;
                if(transfer.Waiting) Finish(transfer,"已取消");
                else { selection.History.Remove(transfer); history.Items.Remove(transfer.Row); }
                Remember(); Sync();
            }
            void Finish(Transfer transfer,string state) {
                transfer.Waiting=false;
                transfer.Row.SubItems[1].Text=state;
                transfer.Row.SubItems[5].Text=DateTime.Now.ToString("MM-dd HH:mm:ss");
                transfer.Row.SubItems[6].Text="移除";
            }
            void Pump() {
                var running=selection.Running;
                if(running!=null && ui.transferId==device && selection.Sequence!=ui.transferSequence) {
                    selection.Running=null;
                    Finish(running,ui.transferSuccess?"已完成":"失败");
                    running.Row.ToolTipText+=Environment.NewLine+ui.transferResult;
                    if(ui.transferSuccess) {
                        // Only display the reported save path. It must never be used as a command target.
                        bool receiving=running.Command.Kind=="DiskGet";
                        string prefix=receiving?"已保存到本机：":"已保存到计算端：";
                        if((ui.transferResult??"").StartsWith(prefix,StringComparison.Ordinal))
                            running.Row.SubItems[receiving?3:4].Text=ui.transferResult.Substring(prefix.Length);
                        if(running.Command.Kind=="DiskGet") {
                            if(!reading && left.Current.Location==running.Command.Name)
                                ReadFolder(left.Current.Location,0);
                        } else if(requested==null && pending==null && right.Current.Location==running.Command.JobDir) {
                            pending=right.Current.Location; direction=0;
                        }
                    } else error=ui.transferResult;
                    Remember();
                }
                if(!Idle || selection.Running!=null || requested!=null || !authorized ||
                    ui.pendingConfirmation!=null || ui.renaming || ui.restoringDevice) return;
                if(pending!=null) {
                    requested=pending; pending=null;
                    listSequence=ui.diskSequence;
                    ui.Send(new UiCommand {Kind="DiskList",DeviceId=device,JobDir=requested==Computer?"":requested});
                    return;
                }
                if(selection.Paused) return;
                var next=selection.History.Find(t=>t.Waiting);
                if(next==null) return;
                if((Mask&(next.Command.Kind=="DiskGet"?4:2))==0) {
                    selection.Paused=true; error="授权已变化，队列暂停"; return;
                }
                selection.Sequence=ui.transferSequence;
                selection.Running=next; next.Waiting=false;
                next.Row.SubItems[1].Text="传输中"; next.Row.SubItems[6].Text="";
                ui.Send(next.Command);
            }
            public bool NeedsSync {
                get {
                    lock(ui.sync) {
                        return selection!=null && device==ui.activeId && (selection.Running!=null ||
                            requested!=null || pending!=null || (!selection.Paused && selection.History.Exists(t=>t.Waiting)));
                    }
                }
            }
            public void Sync() {
                if(!IsHandleCreated || IsDisposed) return;
                lock(ui.sync) {
                    if(device!=ui.activeId) {
                        if(selection!=null) Remember();
                        device=ui.activeId;
                        if(!selections.TryGetValue(device,out selection)) selections[device]=selection=Restore(device);
                        left.Group=selection.Left; right.Group=selection.Right;
                        authorized=left.Ready=right.Ready=false;
                        pending=requested=null;
                        left.ShowLocation(); right.ShowLocation();
                        Populate(left,local,new List<ListViewItem>());
                        Populate(right,results,new List<ListViewItem>());
                        history.Items.Clear();
                        foreach(var t in selection.History) history.Items.Insert(0,t.Row);
                        ReadFolder(left.Current.Location,0);
                    }
                    peer.Text=ui.remote && ui.Active!=null?ui.Active.Name:"未选择计算端";
                    if((Mask&1)==0) {
                        if(authorized) {
                            Populate(right,results,new List<ListViewItem>());
                            if(selection.History.Exists(t=>t.Waiting)) selection.Paused=true;
                        }
                        authorized=right.Ready=false;
                        requested=pending=null;
                        scope.Text=!ui.remote?"请先选择计算端":ui.Active==null||!ui.Active.Selectable?"设备离线":
                            "请更新计算端并授权文件访问";
                    } else {
                        if(!authorized) {
                            authorized=true; pending=right.Current.Location; direction=0;
                        }
                        ReceiveFolder();
                    }
                    Pump();
                    if(pending!=null || requested!=null) scope.Text="正在读取远端目录…";
                    else if(authorized && right.Ready && String.IsNullOrEmpty(error))
                        scope.Text=results.Items.Count+" 项"+((Mask&6)==6?"":(Mask&2)!=0?"   仅允许发送":(Mask&4)!=0?"   仅允许接收":"   仅允许浏览");
                    int pct=selection.Running==null?-1:ui.transferPercent;
                    int waiting=selection.History.FindAll(t=>t.Waiting).Count;
                    string line=selection.Running!=null?selection.Running.Row.Text+"   "+(pct<0?"传输中":pct+"%"):
                        error??(waiting>0?(selection.Paused?"已暂停":"等待传输")+"   "+waiting+" 个文件":
                        history.Items.Count>0?history.Items[0].SubItems[1].Text+"   "+history.Items[0].Text:
                        "选择文件后，传输至另一侧当前目录");
                    if(selection.Running!=null && waiting>0)
                        line+="   ·   "+waiting+" 个等待"+(selection.Paused?"（队列已暂停）":"");
                    status.Text=line;
                    progress.Value=Math.Max(0,Math.Min(100,pct));
                    SyncButtons();
                }
            }
        }
    }
}
