namespace ComsolCli {
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Drawing;
    using System.Collections.Generic;
    using System.Windows.Forms;

    public sealed partial class Terminal {
        // The hub owns the link. Local destinations come only from the local pane.
        public Func<string,string,string,string> EditLocal {get;set;}
        public string TransferFolder {get;set;}
        string browseToken,browseError;
        string[] browseRows;
        public void SetPeerFolders(string token,string[] rows,string error){
            lock(sync){
                if(String.IsNullOrEmpty(token)||token!=browseToken)return;
                browseRows=rows??new string[0];browseError=error;
            }
        }
        string transferId, transferStage, transferNote, transferResult;
        int transferMask, transferPercent;
        double transferSpeed;
        long transferSequence;
        bool transferSuccess;

        public void SetTransferState(string id, int mask, string stage, string note, int percent,
                                     long sequence, bool success, string result, double bytesPerSecond=0) {
            lock(sync) {
                if(transferSpeed!=bytesPerSecond || transferId!=id || transferMask!=mask || transferStage!=stage || transferNote!=note ||
                    transferPercent!=percent || transferSequence!=sequence || transferSuccess!=success ||
                    transferResult!=result) dirty=true;
                transferSpeed=bytesPerSecond; transferId=id; transferMask=mask; transferStage=stage; transferNote=note;
                transferPercent=percent; transferSequence=sequence;
                transferSuccess=success; transferResult=result;
            }
        }

        internal sealed class TransferPage : UserControl {
            const string Computer="磁盘";
            sealed class Tab {
                public string Location, Selected;
                public int SortColumn;
                public bool Descending;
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
                public string Target;
                public ListViewItem Row;
                public bool Waiting=true;
            }
            sealed class Entry {
                public string Path;
                public bool Folder;
                public long Size;
                public DateTime Modified;
            }

            // Tab and row glyphs use the same optical size and palette at every DPI.
            static void FileGlyph(Graphics g,int x,int center,int size,bool folder) {
                var state=g.Save();
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TranslateTransform(x,center-size*.5f);
                g.ScaleTransform(size/20f,size/20f);
                if(folder) {
                    using(var back=new SolidBrush(Ocean))
                        g.FillPolygon(back,new[]{new Point(1,4),new Point(2,3),new Point(8,3),new Point(10,5),
                            new Point(18,5),new Point(19,6),new Point(19,16),new Point(1,16)});
                    DrawSurface(g,OnAccent,2,6,17,6,1,Color.Empty);
                    DrawSurface(g,AccentHover,1,8,19,10,2,Color.Empty);
                } else {
                    using(var pen=new Pen(Slate,1.25f)) {
                        g.DrawPolygon(pen,new[]{new Point(4,2),new Point(12,2),new Point(16,6),new Point(16,18),new Point(4,18)});
                        g.DrawLines(pen,new[]{new Point(12,2),new Point(12,6),new Point(16,6)});
                        g.DrawLine(pen,7,10,13,10);g.DrawLine(pen,7,13,11,13);
                    }
                }
                g.Restore(state);
            }
            [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
            struct ShellInfo {
                public IntPtr Icon;
                public int Index,Attributes;
                [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
                [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)] public string Type;
            }
            [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
            static extern IntPtr SHGetFileInfo(string name,uint attributes,out ShellInfo info,uint size,uint flags);
            [DllImport("user32.dll")]
            static extern bool DestroyIcon(IntPtr icon);
            readonly Dictionary<string,Bitmap> icons=new Dictionary<string,Bitmap>();
            Bitmap ShellIcon(string ext){
                Bitmap image;
                if(icons.TryGetValue(ext,out image))return image;
                if(icons.Count>=256)return null;
                ShellInfo info;
                // SHGFI_USEFILEATTRIBUTES. Never ask Shell to open a peer's actual path.
                SHGetFileInfo("sample"+ext,0x80,out info,(uint)Marshal.SizeOf(typeof(ShellInfo)),0x110);
                if(info.Icon!=IntPtr.Zero)try{
                    if(info.Index!=0)image=Icon.FromHandle(info.Icon).ToBitmap();
                }catch(ArgumentException){}finally{DestroyIcon(info.Icon);}
                icons[ext]=image;
                return image;
            }
            void DrawType(Graphics g,string name,int x,int y,int size,bool folder){
                if(!folder){
                    int dot=name.LastIndexOf('.');
                    if(dot>=0 && name.Length-dot<=16){
                        string ext=name.Substring(dot).ToLowerInvariant();
                        if(System.Text.RegularExpressions.Regex.IsMatch(ext,@"^\.[a-z0-9_]+$")){
                            var image=ShellIcon(ext==".scv"?".csv":ext);
                            var rect=new Rectangle(x,y-size/2,size,size);
                            if(image!=null){g.DrawImage(image,rect);return;}
                            if(ext==".mph" && FindForm()!=null && FindForm().Icon!=null){g.DrawIcon(FindForm().Icon,rect);return;}
                            if(ext==".csv"||ext==".scv"||ext==".xlsx"||ext==".xls"){
                                DrawSurface(g,Jade,x+1,rect.Top+1,size-2,size-2,3,Color.Empty);
                                using(var pen=new Pen(Snow)) {
                                    g.DrawRectangle(pen,x+4,y-size/4,size-8,size/2);
                                    g.DrawLine(pen,x+4,y,x+size-4,y);
                                    g.DrawLine(pen,x+size/2,y-size/4,x+size/2,y+size/4);
                                }
                                return;
                            }
                        }
                    }
                }
                FileGlyph(g,x,y,size,folder);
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
                    g.Clear(Parent is TransferPage?Snow:Parent.BackColor);
                    int h=Height,w=Width;
                    if(TabTitle || CloseTab) {
                        if(Selected || hover || (Partner!=null && Partner.hover)) DrawSurface(g,Selected?Snow:Paper,
                            CloseTab?-10:0,0,w+10,h+10,8,Color.Transparent);
                        if(!Selected && CloseTab) using(var rule=new Pen(Stroke))g.DrawLine(rule,w-1,h/4,w-1,h*3/4);
                        if(Selected && TabTitle) using(var mark=new SolidBrush(Ocean))
                            g.FillRectangle(mark,h/3,h-2,Math.Max(1,w-h/3),2);
                    }
                    if(hover && Enabled && !TabTitle)
                        DrawSurface(g,Ice,2,3,w-4,h-6,5,Color.Transparent);
                    int size=(int)(h*.52);
                    if(TabTitle) {
                        int y=(h-size)/2;
                        FileGlyph(g,y,h/2,size,true);
                        WriteLine(g,Text,Font,ForeColor,new Rectangle(y+size+7,0,Math.Max(1,w-size-y-8),h));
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
                    using(var pen=new Pen(Enabled?Slate:Stroke,1.35f)) {
                        pen.StartCap=pen.EndCap=System.Drawing.Drawing2D.LineCap.Round;
                        pen.LineJoin=System.Drawing.Drawing2D.LineJoin.Round;
                        switch(IconName) {
                            case "↑": g.DrawLine(pen,0,-7,0,7);g.DrawLine(pen,-6,-1,0,-7);g.DrawLine(pen,6,-1,0,-7);break;
                            case "mkdir":
                                g.DrawLines(pen,new[]{new Point(-8,6),new Point(-8,-6),new Point(-2,-6),new Point(0,-4),
                                    new Point(8,-4),new Point(8,6),new Point(-8,6)});
                                g.DrawLine(pen,-3,1,3,1);g.DrawLine(pen,0,-2,0,4);break;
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
                    BackColor=Stroke;
                    ForeColor=Ocean;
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
                readonly Button create,up;
                public readonly Button Reload;
                public readonly TextBox Address=new TextBox();
                public bool Ready;
                public Tabs Group;
                public Tab Current { get { return Group.Current; } }

                ExplorerButton Tool(Control parent,string text,string hint,Action action) {
                    var b=new ExplorerButton { IconName=parent==owner || (parent==crumbs && hint==Computer)?text:null, Text=text, AccessibleName=hint, FlatStyle=FlatStyle.Flat,
                        BackColor=Snow, ForeColor=Ocean, Cursor=Cursors.Hand,
                        UseMnemonic=false, AutoEllipsis=true, TabStop=false };
                    b.FlatAppearance.BorderSize=0;
                    b.FlatAppearance.MouseOverBackColor=Ice;
                    b.Click+=delegate { owner.active=this; action(); };
                    owner.tips.SetToolTip(b,hint);
                    parent.Controls.Add(b);
                    return b;
                }
                public Navigation(TransferPage owner,bool remote,ListView list) {
                    this.owner=owner; this.remote=remote; this.list=list;
                    owner.Controls.AddRange(new Control[]{tabs,crumbs,Address});
                    list.ColumnClick+=delegate(object sender,ColumnClickEventArgs e) {
                        if(Group==null || !Ready)return;
                        Current.Descending=Current.SortColumn==e.Column && !Current.Descending;
                        Current.SortColumn=e.Column; SortRows();
                    };
                    tabs.BackColor=MutedFill;
                    crumbs.BackColor=Paper; crumbs.ForeColor=Slate; crumbs.Click+=delegate { Edit(); };
                    create=Tool(owner,"mkdir","新建文件夹 (Ctrl+Shift+N)",delegate{ owner.NameItem(this,true); });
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
                public void SortRows(List<ListViewItem> rows=null) {
                    var tab=Current;
                    var comparer=new EntryComparer(tab);
                    if(rows!=null) rows.Sort((a,b)=>comparer.Compare(a,b));
                    else {
                        list.ListViewItemSorter=comparer;
                        list.ListViewItemSorter=null;
                    }
                    for(int i=0;i<list.Columns.Count;i++) {
                        string label=list.Columns[i].Text.Split(' ')[0];
                        list.Columns[i].Text=label+(i==tab.SortColumn?(tab.Descending?"  ↓":"  ↑"):"");
                    }
                }
                sealed class EntryComparer : System.Collections.IComparer {
                    readonly Tab tab;
                    public EntryComparer(Tab tab) {this.tab=tab;}
                    public int Compare(object a,object b) {
                        var first=(ListViewItem)a; var second=(ListViewItem)b;
                        var left=(Entry)first.Tag; var right=(Entry)second.Tag;
                        if(left.Folder!=right.Folder) return left.Folder?-1:1;
                        int order=tab.SortColumn==1?left.Size.CompareTo(right.Size):
                            tab.SortColumn==2?left.Modified.CompareTo(right.Modified):0;
                        if(order==0)order=StringComparer.CurrentCultureIgnoreCase.Compare(first.Text,second.Text);
                        return tab.Descending?-order:order;
                    }
                }
                int U(int value) { return owner.U(value); }
                public void Arrange(int x,int w,int y,int h) {
                    tabs.SetBounds(x,y,w,h);
                    y+=h+U(8);
                    int left=x+U(3);
                    foreach(Button b in new[]{up,create,Reload}) {
                        b.SetBounds(left,y,U(30),h-U(4)); left+=U(31);
                    }
                    crumbs.SetBounds(left+U(6),y,x+w-left-U(18),h-U(4));
                    Address.SetBounds(crumbs.Left,y+(crumbs.Height-Address.PreferredHeight)/2,crumbs.Width,Address.PreferredHeight);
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
                    ((SmoothDetails)list).StopMotion();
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
                    var menu=dropdown=new StudioMenu {ShowImageMargin=false,ShowCheckMargin=control==tabs,Font=owner.Font};
                    int chosen=-1;
                    for(int i=0;i<names.Count;i++) {
                        int index=i;
                        var item=menu.Items.Add(names[i].Replace("&","&&"),null,delegate { chosen=index; });
                        if(control==tabs && i==Group.Index) ((ToolStripMenuItem)item).Checked=true;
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
                    create.Enabled=Current.Location!=Computer&&(!remote||!owner.TeamFiles);
                    up.Enabled=Current.Location!=Computer;
                    Reset(tabs);
                    int visible=Math.Min(Group.Count,Math.Max(1,(tabs.Width-U(62))/U(105)));
                    int start=Math.Max(0,Group.Index-visible+1);
                    int width=Math.Min(U(178),(tabs.Width-U(62))/visible),x=0;
                    for(int i=start;i<start+visible;i++) {
                        int index=i;
                        string location=Group[i].Location;
                        var title=Tool(tabs,Title(location),location,delegate{ Switch(index); });
                        title.MouseUp+=delegate(object sender,MouseEventArgs e){ if(e.Button==MouseButtons.Middle) Close(index); };
                        title.TabTitle=true;
                        title.Selected=i==Group.Index;
                        title.ForeColor=title.Selected?Navy:Slate;
                        title.SetBounds(x+U(3),U(5),width-U(31),tabs.Height-U(5));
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
                    id,@"\A(local|legacy|[a-f0-9]{32})(-[a-f0-9]{32}-(center|[a-f0-9]{32}))?\z")) return null;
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
                string file=SelectionFile(selectionId);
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
                if(disposing) { generation++; Remember(); tips.Dispose(); foreach(var icon in icons.Values)if(icon!=null)icon.Dispose(); }
                base.Dispose(disposing);
            }
            readonly Dictionary<string,Selection> selections=new Dictionary<string,Selection>();
            readonly Terminal ui;
            readonly Action refresh;
            readonly Label host=new Label(), peer=new Label(), status=new Label(), scope=new Label(), count=new Label();
            readonly Label rate=new Label {TextAlign=ContentAlignment.MiddleRight,BackColor=Snow,ForeColor=Ocean,AutoEllipsis=true};
            ListViewItem summary;
            readonly ToolTip tips=new ToolTip();
            readonly Navigation left,right;
            Navigation active;
            readonly TextBox path;
            readonly ListView local=new SmoothDetails(), results=new SmoothDetails();
            readonly Button reload, send=new SoftButton(), expand=new Button(), pause=new Button();
            readonly TransferProgress progress=new TransferProgress();
            readonly ListView history=new SmoothDetails();
            Selection selection;
            string device, selectionId, error, pending, requested;
            int direction;
            long listSequence;
            bool reading, rebuilding, expanded, fromRight, authorized;
            volatile int generation;

            public TransferPage(Terminal ui, Action refresh) {
                this.ui=ui; this.refresh=refresh;
                DoubleBuffered=true;
                ResizeRedraw=true; BackColor=Paper;
                Font=new Font("Microsoft YaHei UI",14,GraphicsUnit.Pixel);
                foreach(Label label in new[]{host,peer,status,scope,count}) {
                    label.TextAlign=ContentAlignment.MiddleLeft;
                    label.AutoEllipsis=true; label.UseMnemonic=false;
                    Controls.Add(label);
                }
                foreach(var label in new[]{host,peer}) label.ForeColor=Navy;
                foreach(var label in new[]{count,scope,status}) { label.ForeColor=Slate; label.BackColor=Snow; }
                Controls.Add(rate); Controls.Add(progress);
                host.Text=Environment.MachineName;
                peer.TextAlign=ContentAlignment.MiddleRight;
                Setup(local,"文件名","大小","修改日期");
                Setup(results,"文件名","大小","修改日期");
                active=left=new Navigation(this,false,local);
                right=new Navigation(this,true,results);
                Menu(left);Menu(right);
                path=left.Address; reload=left.Reload;
                AddButton(forward,"复制到计算端",delegate{PickDestination();});
                forward.FlatAppearance.BorderSize=0;forward.BackColor=Snow;forward.FlatAppearance.MouseOverBackColor=Ice;
                forward.Padding=new Padding(20,0,0,0);
                forward.Paint+=delegate(object s,PaintEventArgs e){
                    using(var glyph=new Font("Segoe MDL2 Assets",U(15),GraphicsUnit.Pixel))
                        TextRenderer.DrawText(e.Graphics,"\uE8C8",glyph,new Rectangle(U(4),0,U(23),forward.Height),
                            forward.Enabled?Ocean:Slate,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                };
                tips.SetToolTip(forward,"选中右侧文件或文件夹，复制到另一台在线计算端");
                AddButton(send,"传输",delegate { Enqueue(); });
                send.Padding=new Padding(0,0,21,0);
                send.Paint+=delegate(object sender,PaintEventArgs e) {
                    var g=e.Graphics;
                    var state=g.Save();
                    g.TranslateTransform(send.Width/2+U(18),send.Height/2);
                    g.ScaleTransform(U(16)/16f,U(16)/16f);
                    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using(var p=new Pen(send.Enabled?OnAccent:Slate,1.6f)) {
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
                pause.BackColor=expand.BackColor=Snow;
                pause.FlatAppearance.BorderSize=expand.FlatAppearance.BorderSize=0;
                send.FlatAppearance.BorderSize=0;
                send.FlatAppearance.MouseOverBackColor=AccentHover;
                send.FlatAppearance.MouseDownBackColor=Ocean;
                pause.FlatAppearance.MouseOverBackColor=expand.FlatAppearance.MouseOverBackColor=Ice;
                Setup(history,"文件名","状态","大小","本机 / 目标路径","当前计算端路径","完成时间","操作");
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
                list.BackColor=Snow; list.ForeColor=Navy;
                list.View=System.Windows.Forms.View.Details;
                list.MultiSelect=list!=history; list.FullRowSelect=true; list.HideSelection=false;
                list.ShowItemToolTips=true; list.BorderStyle=BorderStyle.None;
                list.OwnerDraw=true;
                var sizing=new ImageList { ImageSize=new Size(1,Math.Max(32,list.Font.Height+12)) };
                list.SmallImageList=sizing;
                list.Disposed+=delegate { sizing.Dispose(); };
                list.DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs e) {
                    using(var brush=new SolidBrush(Paper)) e.Graphics.FillRectangle(brush,e.Bounds);
                    if(e.ColumnIndex<list.Columns.Count-1)
                        using(var p=new Pen(Stroke,Math.Max(1,U(1))))e.Graphics.DrawLine(p,e.Bounds.Right-1,e.Bounds.Top+U(4),e.Bounds.Right-1,e.Bounds.Bottom-U(4));
                    var bounds=e.Bounds; bounds.Inflate(-U(10),0);
                    WriteLine(e.Graphics,e.Header.Text,detailFont??Font,Slate,bounds,list!=history && e.ColumnIndex==1);
                };
                int hot=-1;
                Action<int> hover=delegate(int index) {
                    if(index==hot)return;
                    int old=hot;hot=index;
                    if(old!=index)list.Invalidate();
                };
                list.MouseMove+=delegate(object sender,MouseEventArgs e) {var item=list.GetItemAt(e.X,e.Y);hover(item==null?-1:item.Index);};
                list.MouseLeave+=delegate {hover(-1);};
                list.DrawItem+=delegate(object sender,DrawListViewItemEventArgs e) { };
                list.DrawSubItem+=delegate(object sender,DrawListViewSubItemEventArgs e) {
                    var r=e.Bounds;
                    if(e.ColumnIndex==0) r.Width=list.Columns[0].Width;
                    using(var brush=new SolidBrush(e.Item.Selected?Ice:hot==e.ItemIndex?Paper:Snow))
                        e.Graphics.FillRectangle(brush,r);
                    if(e.ColumnIndex<list.Columns.Count-1)
                        using(var p=new Pen(Stroke))e.Graphics.DrawLine(p,r.Right-1,r.Top,r.Right-1,r.Bottom);
                    if(e.ColumnIndex==0) {
                        if(e.Item.Selected) using(var mark=new SolidBrush(Ocean))
                            e.Graphics.FillRectangle(mark,r.X,r.Y+U(5),U(3),r.Height-U(10));
                        bool folder=list==history?e.Item.SubItems[2].Text=="文件夹":((Entry)e.Item.Tag).Folder;
                        DrawType(e.Graphics,e.Item.Text,r.X+U(9),r.Y+r.Height/2,U(19),folder);
                        r.X+=U(26); r.Width-=U(26);
                    }
                    r.Inflate(-U(10),0);
                    var color=list==history && e.ColumnIndex==6?Ocean:e.ColumnIndex==0?Navy:Slate;
                    if(list==history && e.ColumnIndex==1) {
                        if(e.SubItem.Text=="失败")color=Danger;
                        else if(e.SubItem.Text=="已完成" || e.SubItem.Text=="已移动")color=Jade;
                    }
                    WriteLine(e.Graphics,e.SubItem.Text,e.ColumnIndex==0?Font:detailFont??Font,color,r,list!=history && e.ColumnIndex==1);
                };
                list.HeaderStyle=list==history?ColumnHeaderStyle.Nonclickable:ColumnHeaderStyle.Clickable;
                foreach(string title in titles) list.Columns.Add(title);
                var viewport=new System.Windows.Forms.Panel {BackColor=Snow};
                list.Dock=DockStyle.Fill; viewport.Controls.Add(list); Controls.Add(viewport);
            }
            void AddButton(Button b,string caption,EventHandler click) {
                b.Text=caption; b.FlatStyle=FlatStyle.Flat; b.Cursor=Cursors.Hand;
                b.ForeColor=Ocean; b.FlatAppearance.BorderColor=Stroke;
                b.Click+=click; Controls.Add(b);
            }
            Font detailFont;
            float zoom=1;
            int U(int value) {return (int)Math.Round(zoom*value);}
            public void SetZoom(float value,Font body,Font title,Font detail=null) {
                zoom=value;
                Font=body; host.Font=peer.Font=title;
                detailFont=detail??body;
                rate.Font=count.Font=scope.Font=status.Font=pause.Font=expand.Font=detailFont;
                send.Padding=new Padding(0,0,U(24),0);
                forward.Font=detailFont;forward.Padding=new Padding(U(20),0,0,0);
                foreach(var list in new[]{local,results,history})
                    list.SmallImageList.ImageSize=new Size(1,Math.Max(U(35),body.Height+U(12)));
                Arrange();
            }
            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                if(left==null || local.Width<1)return;
                var g=e.Graphics;
                int h=send.Height;
                foreach(var list in new[]{local,results}) {
                    int x=list.Parent.Left-U(4), w=list.Width+U(8), top=h+U(10);
                    DrawSurface(g,Snow,x,top,w,list.Parent.Bottom-top+U(36),U(11),Stroke);
                    DrawSurface(g,MutedFill,x+1,top+1,w-2,h+U(12),U(11),Color.Empty);
                    using(var fill=new SolidBrush(Snow)) g.FillRectangle(fill,x+1,top+h+U(2),w-2,U(12));
                    using(var rule=new Pen(Stroke)) g.DrawLine(rule,x+1,list.Parent.Bottom,x+w-2,list.Parent.Bottom);
                }
                DrawSurface(g,Snow,0,status.Top-U(6),Width,h+U(15),U(10),Stroke);
                if(summary!=null)DrawType(g,summary.Text,U(15),status.Top+h/2,U(24),summary.SubItems[2].Text=="文件夹");
                else FileGlyph(g,U(15),status.Top+h/2,U(24),true);
                using(var rule=new Pen(Stroke))g.DrawLine(rule,expand.Left,status.Top+U(9),expand.Left,status.Bottom-U(9));
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using(var p=new Pen(Ocean,Math.Max(1.4f,1.5f*zoom))) {
                    int y=h/2-U(8);
                    g.DrawRectangle(p,U(5),y,U(19),U(13));
                    g.DrawLine(p,U(14),y+U(13),U(14),y+U(17));
                    g.DrawLine(p,U(9),y+U(17),U(19),y+U(17));
                    int x=Width-U(25);
                    for(int i=0;i<2;i++) {
                        g.DrawRectangle(p,x,y,U(19),U(7));
                        g.DrawLine(p,x+U(4),y+U(3),x+U(7),y+U(3)); y+=U(10);
                    }
                }
            }
            void Arrange() {
                int m=U(12),w=Math.Max(U(270),(Width-m)/2),x=w+m;
                int h=Math.Max(U(38),path.PreferredHeight+4);
                host.SetBounds(U(34),0,w-U(108),h);
                forward.SetBounds(x+U(56),0,U(139),h);
                peer.SetBounds(x+U(198),0,Math.Max(U(30),w-U(232)),h);
                send.SetBounds((Width-U(108))/2,0,U(108),h);
                int tabTop=h+U(12);
                left.Arrange(U(6),w-U(12),tabTop,h);
                right.Arrange(x+U(6),w-U(12),tabTop,h);
                int top=tabTop+2*h+U(13),full=2*w+m;
                int tail=expanded?Math.Max(0,Math.Min(Height/3,Height-top-U(168))):0;
                int bottom=Height-tail-h-U(61);
                local.Parent.SetBounds(U(4),top,w-U(8),bottom-top);
                results.Parent.SetBounds(x+U(4),top,w-U(8),bottom-top);
                foreach(var list in new[]{local,results}) {
                    list.Columns[1].Width=U(w<U(435)?90:99);
                    list.Columns[2].Width=U(106);
                    FitName(list);
                }
                count.SetBounds(U(15),bottom+U(3),w-U(30),U(29));
                scope.SetBounds(x+U(15),bottom+U(3),w-U(30),U(29));
                bottom+=U(51);
                int meter=String.IsNullOrEmpty(rate.Text)?0:U(144);
                status.SetBounds(U(50),bottom,full-U(294)-meter,h);
                rate.SetBounds(status.Right,bottom,meter,h);
                pause.SetBounds(full-U(232),bottom,U(86),h);
                expand.SetBounds(full-U(144),bottom,U(138),h);
                progress.SetBounds(U(12),bottom+h+1,full-U(24),U(3));
                Invalidate();
                history.Parent.Visible=expanded;
                history.Parent.SetBounds(0,Height-tail,full,tail);
                int space=Math.Max(U(100),(full-U(392))/3);
                int col=0;
                foreach(int size in new[]{space,U(80),U(88),space,space,U(138),U(66)})
                    history.Columns[col++].Width=size;
            }
            void FitName(ListView list) {
                list.Columns[0].Width=Math.Max(U(75),list.ClientSize.Width-list.Columns[1].Width-list.Columns[2].Width);
            }
            static ListViewItem Selected(ListView list) {
                return list.SelectedItems.Count==0?null:list.SelectedItems[0];
            }
            static string Bytes(long size) {
                string[] units={"B","KB","MB","GB","TB"};
                int i=0; double d=size;
                while(d>=1000 && i<4){d/=1000;i++;}
                return d.ToString("0.#")+" "+units[i];
            }
            // Only the selected device owns these paths. The clipboard never becomes a
            // persisted command, and a peer cannot choose a local file to edit.
            readonly List<ListViewItem> clipboard=new List<ListViewItem>();
            Navigation origin;
            bool cutting;
            ListView Pane(Navigation nav){return nav==left?local:results;}
            bool Available(Navigation nav){
                return nav.Group!=null && nav.Ready && nav.Current.Location!=Computer &&
                    (nav==left?!reading&&!ui.localFileEdit:authorized&&pending==null&&requested==null);
            }
            readonly Button forward=new SoftButton {AccessibleName="复制到计算端"};
            bool picking;
            bool TeamFiles { get {return ui.Active!=null&&!String.IsNullOrEmpty(ui.Active.FileScope)&&ui.Active.FileScope!="personal";} }
            static string Volume(string path){
                switch(path.ToUpperInvariant()){
                    case "T:\\":return "我的传输文件  (T:)";
                    case "J:\\":return "我的作业  (J:) · 只读";
                    case "I:\\":return "输入模型  (I:) · 只读";
                    case "S:\\":return "已求解模型  (S:) · 只读";
                    default:return path;
                }
            }
            bool CanTarget(DeviceInfo d,string scopeKey,bool folders){
                return d!=null&&d.Id!=device&&!d.Local&&d.Selectable&&(d.DiskAccess&3)==3&&
                    !String.IsNullOrEmpty(scopeKey)&&d.FileScope==scopeKey&&(!folders||d.FolderCopy);
            }
            void PickDestination(){
                if(picking||!Available(right)||results.SelectedItems.Count==0)return;
                var chosen=new List<ListViewItem>();
                bool folders=false;
                foreach(ListViewItem row in results.SelectedItems){chosen.Add(row);folders|=((Entry)row.Tag).Folder;}
                string owner=device,key;
                DeviceInfo[] targets;
                lock(ui.sync){
                    if((Mask&5)!=5||ui.Active==null||folders&&!ui.Active.FolderCopy){status.Text=error="请检查源端读取权限和文件夹传输版本";return;}
                    key=ui.Active.FileScope;
                    targets=Array.FindAll(ui.devices,d=>CanTarget(d,key,folders));
                }
                if(targets.Length==0){
                    status.Text=error=TeamFiles?"没有同一团队、同一成员可写的其他在线计算端":"请连接另一台已授权浏览和新增文件的计算端";
                    tips.SetToolTip(status,error);return;
                }
                picking=true;
                try{
                    using(var dialog=new StudioDialog{Text="复制到计算端",Font=Font,AutoScaleMode=AutoScaleMode.None,BackColor=Snow,
                        ShowInTaskbar=false,StartPosition=FormStartPosition.CenterParent,MaximizeBox=false,MinimizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog})
                    using(var timer=new Timer{Interval=100}){
                        var area=Screen.FromControl(this).WorkingArea;
                        int w=Math.Min(U(496),area.Width-U(40)),h=Math.Min(U(452),area.Height-U(72));
                        dialog.ClientSize=new Size(w,h);dialog.AutoScroll=true;h=Math.Max(h,U(330));
                        var title=new Label{Text="目标计算端",ForeColor=Navy,TextAlign=ContentAlignment.MiddleLeft};
                        var combo=new StudioChoice{AccessibleName="目标计算端",DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat};
                        combo.Font=Font;combo.ItemHeight=Math.Max(U(27),Font.Height+U(5));
                        foreach(var d in targets)combo.Items.Add(d.Name);
                        var address=new Label{ForeColor=Navy,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false};
                        var back=Terminal.Tool("↑",delegate{}); back.AccessibleName="上一级";
                        var reloadTarget=Terminal.Tool("刷新",delegate{});
                        foreach(var b in new[]{back,reloadTarget}) { b.TabStop=true; b.ForeColor=Ocean; }
                        var dirs=new ListBox{AccessibleName="目标子目录",BorderStyle=BorderStyle.None,BackColor=Paper,IntegralHeight=false,
                            DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=Math.Max(Font.Height+U(10),U(34))};
                        var hint=new Label{AutoEllipsis=true,UseMnemonic=false,ForeColor=Slate,Font=detailFont??Font,TextAlign=ContentAlignment.MiddleLeft};
                        var ok=Terminal.Tool("复制到此处",delegate{},true);
                        var cancel=Terminal.Tool("取消",delegate{});
                        ok.Enabled=false;
                        cancel.DialogResult=DialogResult.Cancel;
                        ok.TabStop=cancel.TabStop=true;
                        title.SetBounds(U(20),U(14),U(109),U(38));combo.SetBounds(U(134),U(20),w-U(155),U(32));
                        back.SetBounds(U(13),U(60),U(40),U(34));address.SetBounds(U(60),U(60),w-U(158),U(34));
                        reloadTarget.SetBounds(w-U(83),U(60),U(68),U(34));dirs.SetBounds(U(21),U(101),w-U(42),h-U(207));
                        hint.SetBounds(U(21),h-U(101),w-U(42),U(39));
                        CenterActions(w,h-U(55),U(36),U(12),cancel,U(121),ok,U(121));
                        dialog.Controls.AddRange(new Control[]{title,combo,back,address,reloadTarget,dirs,hint,cancel,ok});
                        dialog.CancelButton=cancel;dialog.AcceptButton=ok;
                        string path="",token=null;bool waiting=false,loaded=false;
                        DateTime deadline=DateTime.MinValue;
                        Action<string> navigate=delegate(string next){
                            path=next;token=Guid.NewGuid().ToString("N");waiting=true;loaded=false;
                            deadline=DateTime.UtcNow.AddSeconds(25);dirs.Items.Clear();ok.Enabled=false;
                            back.Enabled=path.Length>0&&(!TeamFiles||path.Length>3);
                            address.Text=path==""?"磁盘":TeamFiles&&path.Length==3?Volume(path):path;
                            tips.SetToolTip(address,address.Text);hint.ForeColor=Slate;hint.Text="正在读取目录…";
                        };
                        dirs.DrawItem+=delegate(object sender,DrawItemEventArgs e){
                            if(e.Index<0||e.Index>=dirs.Items.Count)return;
                            var box=e.Bounds;bool hot=(e.State&DrawItemState.Selected)!=0;
                            using(var brush=new SolidBrush(hot?Ice:Paper))e.Graphics.FillRectangle(brush,box);
                            if(hot)DrawSurface(e.Graphics,Ocean,box.Left,box.Top+U(5),U(3),box.Height-U(10),1,Color.Empty);
                            FileGlyph(e.Graphics,U(10),box.Top+box.Height/2,U(17),true);
                            TextRenderer.DrawText(e.Graphics,(string)dirs.Items[e.Index],Font,new Rectangle(U(38),box.Top,box.Width-U(45),box.Height),
                                Navy,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);
                        };
                        Action open=delegate{
                            var leaf=dirs.SelectedItem as string;
                            if(loaded&&leaf!=null)navigate(path==""?leaf:Path.Combine(path,leaf));
                        };
                        dirs.DoubleClick+=delegate{open();};
                        dirs.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;open();}};
                        back.Click+=delegate{navigate(Path.GetDirectoryName(path)??"");};
                        reloadTarget.Click+=delegate{navigate(path);};
                        combo.SelectedIndexChanged+=delegate{tips.SetToolTip(combo,targets[combo.SelectedIndex].Name);navigate(TeamFiles?@"T:\":"");};
                        combo.SelectedIndex=0;
                        timer.Tick+=delegate{
                            var target=targets[combo.SelectedIndex];
                            lock(ui.sync){
                                if(owner!=ui.activeId||ui.Active==null||key!=ui.Active.FileScope||(Mask&5)!=5||
                                    !CanTarget(ui.FindDevice(target.Id),key,folders)){
                                    ok.Enabled=false;hint.ForeColor=Danger;hint.Text="连接或授权已变化，请重新选择计算端";return;
                                }
                                if(token==null)return;
                                if(DateTime.UtcNow>deadline){hint.ForeColor=Danger;hint.Text="读取超时，请刷新重试";token=null;return;}
                                if(waiting&&!ui.busy){
                                    waiting=false;ui.browseToken=token;ui.browseRows=null;
                                    ui.Send(new UiCommand{Kind="PeerBrowse",DeviceId=owner,PeerId=target.Id,FileScope=key,Name=path,BrowseToken=token});
                                }
                                if(waiting||ui.browseToken!=token||ui.browseRows==null)return;
                                token=null;
                                if(!String.IsNullOrEmpty(ui.browseError)){hint.ForeColor=Danger;hint.Text=ui.browseError;return;}
                                var names=new List<string>();
                                foreach(string row in ui.browseRows){
                                    string[] p=row.Split('\t');
                                    if(p.Length!=3||p[1]!="-1")continue;
                                    if(path==""?!System.Text.RegularExpressions.Regex.IsMatch(p[0],@"\A[A-Za-z]:\\\z"):
                                        p[0]==""||p[0]=="."||p[0]==".."||p[0].IndexOfAny(Path.GetInvalidFileNameChars())>=0)continue;
                                    names.Add(p[0]);
                                }
                                names.Sort(StringComparer.CurrentCultureIgnoreCase);
                                dirs.BeginUpdate();try{dirs.Items.AddRange(names.ToArray());}finally{dirs.EndUpdate();}
                                loaded=true;ok.Enabled=path!="";
                                hint.Text=path==""?"双击打开目标磁盘":chosen.Count+" 项  ·  "+(names.Count==0?"无子目录":"双击进入子目录")+"  ·  同名自动编号";
                            }
                        };
                        ok.Click+=delegate{
                            var target=targets[combo.SelectedIndex];
                            lock(ui.sync){
                                if(!loaded||path==""||owner!=ui.activeId||key!=ui.Active.FileScope||(Mask&5)!=5||
                                    !CanTarget(ui.FindDevice(target.Id),key,folders))return;
                                foreach(var row in chosen){
                                    var entry=(Entry)row.Tag;
                                    var cmd=new UiCommand{Kind="PeerCopy",DeviceId=owner,PeerId=target.Id,FileScope=key,
                                        JobDir=entry.Path,Name=path,Policy=entry.Folder?"folder":null};
                                    var log=new ListViewItem(new[]{"→ "+row.Text,"排队中",entry.Folder?"文件夹":row.SubItems[1].Text,
                                        target.Name+" · "+path,ui.Active.Name+" · "+entry.Path,"","取消"});
                                    var t=new Transfer{Command=cmd,Row=log,Target=target.Name};
                                    log.Tag=t;log.ToolTipText=log.SubItems[4].Text+"\n→ "+log.SubItems[3].Text;
                                    selection.History.Add(t);history.Items.Insert(0,log);
                                }
                                dialog.DialogResult=DialogResult.OK;
                            }
                        };
                        timer.Start();dialog.ShowDialog(FindForm());
                        tips.SetToolTip(address,null);tips.SetToolTip(combo,null);
                    }
                }finally{
                    picking=false;lock(ui.sync){ui.browseToken=null;ui.browseRows=null;}
                    error=null;Sync();refresh();
                }
            }
            void Menu(Navigation nav){
                var list=Pane(nav);
                var menu=new StudioMenu {ShowImageMargin=false,Font=Font};
                var copy=menu.Items.Add("复制",null,delegate{CaptureFiles(nav,false);}) as ToolStripMenuItem;
                var cut=menu.Items.Add("剪切",null,delegate{CaptureFiles(nav,true);}) as ToolStripMenuItem;
                ToolStripItem toPeer=null;
                if(nav==right)toPeer=menu.Items.Add("复制到计算端…",null,delegate{PickDestination();});
                var paste=menu.Items.Add("粘贴",null,delegate{Paste(nav);}) as ToolStripMenuItem;
                menu.Items.Add(new ToolStripSeparator());
                var rename=menu.Items.Add("重命名",null,delegate{NameItem(nav,false);}) as ToolStripMenuItem;
                var create=menu.Items.Add("新建文件夹",null,delegate{NameItem(nav,true);}) as ToolStripMenuItem;
                copy.ShortcutKeyDisplayString="Ctrl+C";cut.ShortcutKeyDisplayString="Ctrl+X";
                paste.ShortcutKeyDisplayString="Ctrl+V";rename.ShortcutKeyDisplayString="F2";
                create.ShortcutKeyDisplayString="Ctrl+Shift+N";
                menu.Opening+=delegate {
                    active=nav;
                    bool ready=Available(nav);
                    copy.Enabled=cut.Enabled=ready&&list.SelectedItems.Count>0;
                    rename.Enabled=ready&&list.SelectedItems.Count==1;
                    paste.Enabled=ready&&clipboard.Count>0;
                    create.Enabled=ready;
                    if(toPeer!=null)toPeer.Enabled=ready&&(Mask&5)==5&&list.SelectedItems.Count>0;
                    if(TeamFiles){
                        if(nav==right){
                            cut.Enabled=rename.Enabled=create.Enabled=false;
                            paste.Enabled=paste.Enabled&&origin==left&&!cutting&&nav.Current.Location.StartsWith("T:",StringComparison.OrdinalIgnoreCase);
                        }else if(origin==right&&cutting)paste.Enabled=false;
                    }
                };
                list.ContextMenuStrip=menu;
                list.Disposed+=delegate{menu.Dispose();};
            }
            void CaptureFiles(Navigation nav,bool cut){
                var list=Pane(nav);
                if(!Available(nav)||list.SelectedItems.Count==0)return;
                if(nav==right&&TeamFiles&&cut){status.Text=error="团队文件仅支持复制";return;}
                clipboard.Clear();origin=nav;cutting=cut;
                foreach(ListViewItem row in list.SelectedItems)clipboard.Add(row);
                status.Text=(cut?"已剪切":"已复制")+"  "+clipboard.Count+" 项"+(cut?"，跨设备移动后源端备份至 .hub-recovery":"，进入目标目录后粘贴");
            }
            void Paste(Navigation nav){
                if(!Available(nav)||clipboard.Count==0)return;
                string destination=nav.Current.Location;
                if(TeamFiles&&nav==right&&(origin==nav||cutting||!destination.StartsWith("T:",StringComparison.OrdinalIgnoreCase))){
                    status.Text=error="请复制到「我的传输文件」";return;
                }
                if(origin!=nav){

                    if(!authorized||(Mask&(origin==right?4:2))==0){status.Text=error="未授权此传输方向";return;}
                    foreach(var row in clipboard)QueueFile(row,origin==right,cutting);
                    if(cutting)clipboard.Clear();
                    error=null; Sync();refresh();
                }else{
                    var work=new List<UiCommand>();
                    foreach(var row in clipboard){
                        var entry=(Entry)row.Tag;
                        if(cutting&&String.Equals(Path.GetDirectoryName(entry.Path),destination,StringComparison.OrdinalIgnoreCase))continue;
                        work.Add(EditCommand(cutting?"move":"copy",entry.Path,destination));
                    }
                    if(work.Count>0)ApplyEdits(nav,work);
                    if(cutting)clipboard.Clear();
                }
            }
            UiCommand EditCommand(string action,string source,string value){
                return new UiCommand {DeviceId=device,Kind="DiskPut",Policy=action,JobDir=source,Name=value};
            }
            void NameItem(Navigation nav,bool create){
                if(!Available(nav)||nav==right&&TeamFiles)return;
                var list=Pane(nav);
                if(!create&&list.SelectedItems.Count!=1)return;
                var row=create?null:Selected(list);
                string source=create?nav.Current.Location:((Entry)row.Tag).Path;
                string initial=create?"新建文件夹":row.Text;
                string owner=device;
                using(var dialog=new StudioDialog {Text=create?"新建文件夹":"重命名",Font=Font,StartPosition=FormStartPosition.CenterParent,
                    FormBorderStyle=FormBorderStyle.FixedDialog,ShowInTaskbar=false,MaximizeBox=false,MinimizeBox=false,
                    BackColor=Snow,ClientSize=new Size(U(386),U(124))}){
                    var field=new TextBox {Text=initial,AccessibleName="名称"};
                    field.SetBounds(U(20),U(20),U(346),U(32));
                    var ok=Terminal.Tool(create?"创建":"确定",delegate{},true);
                    var cancel=Terminal.Tool("取消",delegate{});
                    ok.TabStop=cancel.TabStop=true;
                    ok.DialogResult=DialogResult.OK; cancel.DialogResult=DialogResult.Cancel;
                    CenterActions(dialog.ClientSize.Width,U(70),U(34),U(12),ok,U(112),cancel,U(112));
                    dialog.Controls.AddRange(new Control[]{field,ok,cancel});
                    dialog.AcceptButton=ok; dialog.CancelButton=cancel;
                    dialog.Shown+=delegate{field.Select(0,create||((Entry)row.Tag).Folder||initial.LastIndexOf('.')<=0?initial.Length:initial.LastIndexOf('.'));};
                    if(dialog.ShowDialog(FindForm())!=DialogResult.OK||owner!=device||!Available(nav))return;
                    string name=field.Text.Trim();
                    if(!create&&name==initial)return;
                    if(name.Length==0||name=="."||name.EndsWith(".")||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0){
                        status.Text=error="名称无效，请检查特殊字符";return;
                    }
                    ApplyEdits(nav,new List<UiCommand>{EditCommand(create?"mkdir":"rename",source,name)});
                }
            }
            void ApplyEdits(Navigation nav,List<UiCommand> work){
                error=null;
                if(nav==right){
                    foreach(var cmd in work){
                        string title=cmd.Policy=="mkdir"||cmd.Policy=="rename"?cmd.Name:Path.GetFileName(cmd.JobDir);
                        var item=new ListViewItem(new[]{title,"排队中",cmd.Policy=="mkdir"||DirectoryLabel(cmd.JobDir)?"文件夹":"","",cmd.JobDir,"","取消"});
                        var transfer=new Transfer {Command=cmd,Row=item};
                        item.Tag=transfer;item.ToolTipText=cmd.JobDir+Environment.NewLine+cmd.Name;
                        selection.History.Add(transfer);history.Items.Insert(0,item);
                    }
                    Sync();refresh();return;
                }
                var action=ui.EditLocal;
                if(action==null){status.Text=error="文件操作服务不可用";return;}
                lock(ui.sync){
                    if(ui.installing||ui.localFileEdit){status.Text=error="正在更新或整理文件，请稍后重试";return;}
                    ui.localFileEdit=true;
                }
                status.Text="正在处理 "+work.Count+" 项…";
                System.Threading.ThreadPool.QueueUserWorkItem(delegate{
                    string failure=null,last=null;
                    try{foreach(var cmd in work)last=action(cmd.Policy,cmd.JobDir,cmd.Name);}
                    catch(Exception ex){failure=ex.Message;}
                    finally{ui.localFileEdit=false;}
                    try{
                        BeginInvoke((Action)delegate{
                            if(IsDisposed||device!=work[0].DeviceId)return;
                            if(last!=null)left.Current.Selected=last;
                            if(!reading)ReadFolder(left.Current.Location,0);
                            if(failure!=null)status.Text=error=failure;
                        });
                    }catch(InvalidOperationException){}
                });
            }
            bool DirectoryLabel(string source){
                foreach(ListViewItem item in results.Items)if(((Entry)item.Tag).Path==source)return ((Entry)item.Tag).Folder;
                foreach(var item in clipboard)if(((Entry)item.Tag).Path==source)return ((Entry)item.Tag).Folder;
                return false;
            }
            internal bool HandleShortcut(Keys data) {
                if(selection==null) return false;
                if(!left.Address.Focused&&!right.Address.Focused&&!history.Focused){
                    if(data==(Keys.Control|Keys.C)||data==(Keys.Control|Keys.X)){CaptureFiles(active,data==(Keys.Control|Keys.X));return true;}
                    if(data==(Keys.Control|Keys.V)){Paste(active);return true;}
                    if(data==Keys.F2||data==(Keys.Control|Keys.Shift|Keys.N)){NameItem(active,data!=Keys.F2);return true;}
                    if(data==(Keys.Control|Keys.A)){foreach(ListViewItem item in Pane(active).Items)item.Selected=true;return true;}
                }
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
                return new ListViewItem(new[]{title,folder?"":Bytes(size),
                    date==DateTime.MinValue?"":date.ToString("yyyy-MM-dd")}) {
                    Tag=new Entry {Path=path,Folder=folder,Size=size,Modified=date}, ToolTipText=path };
            }
            void Populate(Navigation nav,ListView list,List<ListViewItem> rows) {
                rebuilding=true;
                ((SmoothDetails)list).StopMotion();
                list.BeginUpdate();
                if(nav.Group!=null)nav.SortRows(rows);
                list.Items.Clear(); list.Items.AddRange(rows.ToArray());
                foreach(var row in rows) if(((Entry)row.Tag).Path==nav.Current.Selected) row.Selected=true;
                list.EndUpdate();
                FitName(list);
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
                        rows.Add(Row(dest,TeamFiles&&location==Computer?Volume(name):name,location==Computer||entry.Directory,entry.Size,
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
                    forward.Enabled=authorized&&(Mask&5)==5&&Available(right)&&results.SelectedIndices.Count>0;
                    send.Enabled=(!TeamFiles||fromRight||target.Current.Location.StartsWith("T:",StringComparison.OrdinalIgnoreCase))&&authorized && (Mask&(fromRight?4:2))!=0 && left.Ready && right.Ready &&
                        !reading && pending==null && requested==null && !left.Address.Visible && !right.Address.Visible &&
                        target.Current.Location!=Computer && files>0;
                    if(send.Enabled) foreach(ListViewItem chosen in source.SelectedItems) {
                        var entry=(Entry)chosen.Tag;
                        if(entry.Folder && Path.GetPathRoot(entry.Path)==entry.Path) { send.Enabled=false; break; }
                    }
                    string label=files>1?files+" 项":files==1 && ((Entry)source.SelectedItems[0].Tag).Folder?"文件夹":"文件";
                    string hint=fromRight?"接收"+label+"到本机":"发送"+label+"到计算端";
                    if(send.AccessibleName!=hint) {send.AccessibleName=hint; tips.SetToolTip(send,hint);}
                    send.BackColor=send.Enabled?Ocean:MutedFill;
                    send.ForeColor=send.Enabled?OnAccent:Slate;
                    pause.Visible=selection.Paused || selection.History.Exists(t=>t.Waiting) || selection.Running!=null;
                    progress.Visible=selection.Running!=null;
                    pause.Text=selection.Paused?"继续队列":"暂停队列";
                    expand.Text="传输记录  "+selection.History.Count+(expanded?"  ▾":"  ▴");
                }
            }
            void Enqueue() {
                SyncButtons();
                if(!send.Enabled) return;
                history.BeginUpdate();
                try {
                    foreach(ListViewItem item in (fromRight?results:local).SelectedItems) QueueFile(item,fromRight,false);
                } finally { history.EndUpdate(); }
                error=null; Sync(); refresh();
            }
            void QueueFile(ListViewItem item,bool fromRight,bool cut) {
                var entry=(Entry)item.Tag;
                var source=entry.Path;
                var cmd=new UiCommand {DeviceId=device,Kind=fromRight?"DiskGet":"DiskPut", Policy=cut?"cut":entry.Folder?"folder":null,
                    Name=fromRight?left.Current.Location:source, JobDir=fromRight?source:right.Current.Location};
                var row=new ListViewItem(new[]{(fromRight?"← ":"→ ")+item.Text,"排队中",entry.Folder?"文件夹":item.SubItems[1].Text,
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
                        if(running.Command.Kind=="PeerCopy"){
                            running.Row.SubItems[1].Text="已复制";
                            if((ui.transferResult??"").StartsWith("已保存到计算端：",StringComparison.Ordinal))
                                running.Row.SubItems[3].Text=running.Target+" · "+ui.transferResult.Substring("已保存到计算端：".Length);
                            Remember();return;
                        }
                        bool receiving=running.Command.Kind=="DiskGet";
                        string prefix=receiving?"已保存到本机：":"已保存到计算端：";
                        if((ui.transferResult??"").StartsWith(prefix,StringComparison.Ordinal))
                            running.Row.SubItems[receiving?3:4].Text=ui.transferResult.Substring(prefix.Length);
                        if(running.Command.Policy=="cut"){
                            if(!reading)ReadFolder(left.Current.Location,0);
                            if(requested==null && pending==null){pending=right.Current.Location;direction=0;}
                            running.Row.SubItems[1].Text="已移动";
                            running.Row.ToolTipText+="\n原件保存在源目录的 .hub-recovery";
                        } else if(running.Command.Kind=="DiskGet") {
                            if(!reading && left.Current.Location==running.Command.Name)
                                ReadFolder(left.Current.Location,0);
                        } else if(requested==null && pending==null && (right.Current.Location==running.Command.JobDir || (running.Command.Policy!=null && running.Command.Policy!="folder"))) {
                            pending=right.Current.Location; direction=0;
                        }
                    } else error=ui.transferResult;
                    Remember();
                }
                if(picking||!Idle || selection.Running!=null || requested!=null || !authorized ||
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
                if(next.Command.Kind=="PeerCopy"){
                    var target=ui.FindDevice(next.Command.PeerId);
                    if(target!=null&&target.FileBusy){error="目标计算端忙，等待空闲";return;}
                    error=null;
                    if(ui.Active.FileScope!=next.Command.FileScope||!CanTarget(target,next.Command.FileScope,next.Command.Policy=="folder")){
                        selection.Paused=true;error="目标离线或权限变化，已暂停";return;
                    }
                }
                if((Mask&(next.Command.Kind=="DiskGet"||next.Command.Kind=="PeerCopy"?4:2))==0) {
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
                    string key=ui.activeId;
                    if(TeamFiles)key+="-"+ui.Active.FileScope.Replace('/','-');
                    if(device==ui.activeId&&ui.remote&&(Mask&1)==0&&selectionId!=null)key=selectionId;
                    if(device!=ui.activeId||key!=selectionId) {
                        clipboard.Clear();error=null;
                        if(selection!=null) Remember();
                        device=ui.activeId;
                        selectionId=key;
                        if(!selections.TryGetValue(key,out selection)) selections[key]=selection=Restore(key);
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
                    if(tips.GetToolTip(peer)!=peer.Text)tips.SetToolTip(peer,peer.Text);
                    if((Mask&1)==0) {
                        if(authorized) {
                            clipboard.Clear();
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
                        scope.Text=(TeamFiles?(right.Current.Location==Computer?"仅本人目录":Volume(Path.GetPathRoot(right.Current.Location)))+"   ·   ":"")+results.Items.Count+" 项"+((Mask&6)==6?"":(Mask&2)!=0?"   仅允许发送":(Mask&4)!=0?"   仅允许接收":"   仅允许浏览");
                    ((SmoothDetails)local).DescribeEmpty(reading?"正在读取本机目录":left.Ready?"文件夹为空":"无法读取本机目录",
                        reading?"":left.Ready?"可选择此处作为接收目录。":"请检查路径和访问权限。");
                    bool loading=pending!=null||requested!=null;
                    ((SmoothDetails)results).DescribeEmpty(!authorized||loading?scope.Text:right.Ready?"文件夹为空":"未读取到目录",
                        !authorized||loading?"":!right.Ready?"检查连接后重新打开目录。":(Mask&2)!=0?"可从本机传入文件。":"此目录没有可浏览的文件。");
                    ((SmoothDetails)history).DescribeEmpty("暂无传输记录","传输任务会显示在这里。");
                    int pct=selection.Running==null?-1:ui.transferPercent;
                    int waiting=selection.History.FindAll(t=>t.Waiting).Count;
                    string line=selection.Running!=null?selection.Running.Row.Text+"   "+(pct<0?"传输中":pct+"%"):
                        error??(waiting>0?(selection.Paused?"已暂停":"等待传输")+"   "+waiting+" 项":
                        history.Items.Count>0?history.Items[0].SubItems[1].Text+"   "+history.Items[0].Text:
                        "选择文件或文件夹，传输到另一侧当前目录");
                    if(selection.Running!=null && waiting>0)
                        line+="   ·   "+waiting+" 个等待"+(selection.Paused?"（队列已暂停）":"");
                    var latest=selection.Running!=null?selection.Running.Row:history.Items.Count==0?null:history.Items[0];
                    if(summary!=latest){summary=latest;Invalidate(new Rectangle(0,status.Top,U(48),status.Height));}
                    string speed=selection.Running!=null && pct>=0?
                        (ui.transferSpeed/1e6).ToString("0.00")+" MB/s":"";
                    bool resize=String.IsNullOrEmpty(rate.Text)!=String.IsNullOrEmpty(speed);
                    rate.Text=speed;
                    if(resize){
                        int meter=speed.Length==0?0:U(144);
                        status.Width=pause.Left-status.Left-U(12)-meter;
                        rate.SetBounds(status.Right,status.Top,meter,status.Height);
                    }
                    status.ForeColor=selection.Running==null && !String.IsNullOrEmpty(error)?Danger:Slate;
                    if(status.Text!=line){status.Text=line;tips.SetToolTip(status,line);}
                    progress.Value=Math.Max(0,Math.Min(100,pct));
                    SyncButtons();
                }
            }
        }
    }
}
