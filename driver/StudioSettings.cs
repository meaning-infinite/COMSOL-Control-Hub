namespace ComsolCli
{
    using System.Drawing;
    using System.Windows.Forms;

    public sealed partial class Terminal
    {
        public string ModelsPath { get; private set; }
        public string OutputPath { get; private set; }
        public string RecipesPath { get; private set; }
        string directoryRoot;
        public void SetDirectories(string root,string models,string output,string recipes) {
            directoryRoot=root;
            ModelsPath=models;
            OutputPath=output;
            RecipesPath=recipes;
        }

        internal sealed class SettingsPage : UserControl
        {
            readonly Terminal ui;
            readonly Action refresh;
            sealed class SwitchButton : Button {
                public SwitchButton() {DoubleBuffered=ResizeRedraw=true;Cursor=Cursors.Hand;AccessibleRole=AccessibleRole.CheckButton;}
                protected override void OnPaint(PaintEventArgs e) {
                    bool on=Text=="开";
                    var g=e.Graphics;
                    g.Clear(Parent.BackColor);
                    int h=Height*2/3,w=2*h,y=(Height-h)/2,x=(Width-w)/2;
                    DrawSurface(g,Enabled?(on?Ocean:Slate):Stroke,x,y,w,h,h/2,Color.Empty);
                    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    int pad=Math.Max(3,h/8);
                    using(var knob=new SolidBrush(on?OnAccent:Snow))
                        g.FillEllipse(knob,x+pad+(on?h:0),y+pad,h-2*pad-1,h-2*pad-1);
                    if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,ClientRectangle);
                }
            }
            // Use native editing, with a shared focus ring and consistent padding.
            static TextBox Input(Control card,string name,string value,Rectangle bounds) {
                var wrap=new StudioPanel {Bounds=bounds,BackColor=Snow,Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right};
                var field=new TextBox {Text=value,AccessibleName=name,ForeColor=Navy,BackColor=Snow,BorderStyle=BorderStyle.None};
                Action layout=delegate {
                    int pad=Math.Max(6,wrap.Height/3);
                    field.SetBounds(pad,(wrap.Height-field.PreferredHeight)/2,Math.Max(1,wrap.Width-2*pad),field.PreferredHeight);
                };
                wrap.Paint+=delegate(object sender,PaintEventArgs e) {
                    DrawSurface(e.Graphics,Snow,0,0,wrap.Width,wrap.Height,7,field.Focused?Ocean:Stroke);
                };
                wrap.Resize+=delegate {layout();};
                field.FontChanged+=delegate {layout();};
                field.GotFocus+=delegate {wrap.Invalidate();};
                field.LostFocus+=delegate {wrap.Invalidate();};
                wrap.Click+=delegate {field.Focus();};
                wrap.Controls.Add(field); card.Controls.Add(wrap); layout();
                return field;
            }
            static readonly string[] Sections={"介绍","工作目录","常规","快捷键","更新日志","赞赏"};
            readonly Button[] tabs=new Button[Sections.Length], toggles=new Button[5];
            readonly TextBox[] fields=new TextBox[4];
            readonly System.Windows.Forms.Panel[] pages=new System.Windows.Forms.Panel[Sections.Length];
            readonly Label directoryHelp;
            Label updateInfo;
            const string DirectoryHelp="重启后生效。已有文件留在原处。";
            readonly Button save;
            Button check,install;
            bool saving;
            static readonly string[] names={"models","output","recipes"};

            public SettingsPage(Terminal ui, Action refresh) {
                this.ui=ui;
                this.refresh=refresh;
                AutoScaleMode=AutoScaleMode.None;
                Font=new Font("Microsoft YaHei UI",14,FontStyle.Regular,GraphicsUnit.Pixel);
                BackColor=Snow;
                ForeColor=Navy;
                Size=new Size(860,600);
                var menu=new StudioPanel {Dock=DockStyle.Top,Height=64,BackColor=Snow,Width=860};
                var content=new System.Windows.Forms.Panel {Dock=DockStyle.Fill,BackColor=Paper,Padding=new Padding(22,16,22,16)};
                Controls.Add(content);
                Controls.Add(menu);
                RightButton(menu,"提交反馈",14,104,delegate {if(Feedback!=null) Feedback();});
                for(int i=0;i<Sections.Length;i++) {
                    int index=i;
                    tabs[i]=MakeButton(menu,Sections[i],18+98*i,14,94,delegate { SelectSection(index); });
                    tabs[i].Font=new Font(Font,FontStyle.Bold);
                    pages[i]=new SmoothPanel {Dock=DockStyle.Fill,AutoScroll=true,Visible=false,Size=new Size(816,504)};
                    content.Controls.Add(pages[i]);
                }


                menu.Paint+=delegate(object sender,PaintEventArgs e){
                    using(var edge=new Pen(Stroke)) e.Graphics.DrawLine(edge,0,menu.Height-1,menu.Width,menu.Height-1);
                };
                var list=new SmoothDetails {Dock=DockStyle.Fill,View=System.Windows.Forms.View.Details,FullRowSelect=true,
                    HeaderStyle=ColumnHeaderStyle.None,BorderStyle=BorderStyle.None,BackColor=Snow,ForeColor=Navy,HideSelection=false};
                list.Columns.Add("按键"); list.Columns.Add("功能");
                var heights=new ImageList();
                list.SmallImageList=heights;
                list.Disposed+=delegate {heights.Dispose();};
                Action fit=delegate {
                    if(list.Width<120) return;
                    foreach(ListViewItem item in list.Items)
                        if(item.Tag!=null) item.Font=tabs[0].Font;
                    int height=Math.Min(250,(int)(40*zoom));
                    if(heights.ImageSize.Height!=height) heights.ImageSize=new Size(1,height);
                    list.Columns[0].Width=(int)(list.Width*.39);
                    list.Columns[1].Width=list.Width-list.Columns[0].Width-SystemInformation.VerticalScrollBarWidth-6;
                };
                list.Resize+=delegate {fit();};
                list.VisibleChanged+=delegate {fit();};
                list.ShowGroups=false;
                foreach(string pair in new[]{
                        "#导航与窗口","Ctrl + /    ·    F1|查看快捷键","Ctrl + ,|设置","N    /    P    /    G|工作区及刷新   /   作业进度   /   模型归档",
                        "F11|最大化或还原","Ctrl + D|设备管理","#文件传输","Ctrl + C / X / V|复制、剪切、粘贴","F2 / Ctrl + Shift + N|重命名、新建文件夹","Ctrl + T / Ctrl + W|传输页新建或关闭标签",
                        "Ctrl + Tab|下一个标签","Ctrl + Shift + Tab|上一个标签","Alt + ← / → / ↑|后退、前进或上一级",
                        "Ctrl + L / Alt + D|编辑当前栏地址","Ctrl / Shift + 单击|切换单项或连续多选",
                        "#设备管理","F3|添加设备","F4|网络连接","F6|Agent 权限",
                        "#工作区","M    /    Shift + M|切换模式","Tab    /    Shift + Tab|切换分区","方向键    /    W、S|移动光标",
                        "Home、End    /    PgUp、PgDn|首尾   /   翻页","空格    /    A|多选   /   全选","数字、逗号、退格|输入编号、分隔、修正",
                        "Enter    /    Ctrl + Enter|提交并查看进度   /   连续提交","F5|重新读取列表","#作业与归档","H|切换作业历史",
                        "D    /    O|下载远程结果   /   打开目录","Del    /    U|移除记录   /   撤销移除","K|终止选中作业",
                        "R|归档、恢复或设备改名","Y    /    Esc|确认   /   取消或返回","Q|退出窗口，后台继续计算"})
                {
                    if(pair.StartsWith("#")) {
                        var heading=new ListViewItem(new[]{"    "+pair.Substring(1),""}) {BackColor=Ice,ForeColor=Navy};
                        heading.Tag="group"; list.Items.Add(heading); continue;
                    }
                    var row=new ListViewItem(("    "+pair).Split('|')) {UseItemStyleForSubItems=false,ForeColor=Ocean};
                    row.SubItems[1].ForeColor=Navy;
                    row.BackColor=row.SubItems[1].BackColor=list.Items.Count%2==0?Snow:MutedFill;
                    list.Items.Add(row);
                }
                BuildShortcuts(list);
                var folders=new SmoothPanel {Dock=DockStyle.Fill,AutoScroll=true,Size=new Size(816,452)};
                var footer=new System.Windows.Forms.Panel {Dock=DockStyle.Bottom,Size=new Size(816,50)};
                pages[1].AutoScroll=false;
                pages[1].Controls.Add(folders);
                pages[1].Controls.Add(footer);
                var paths=Card(folders,0,266);
                Caption(paths,"本机工作目录",8,true).Width-=150;
                RightButton(paths,"使用默认结构",8,138,ResetFields);
                string[] titles={"根目录","模型","输出","配方"};
                string[] values={ui.directoryRoot,ui.ModelsPath,ui.OutputPath,ui.RecipesPath};
                for(int i=0;i<4;i++) {
                    int index=i, y=52+i*44;
                    var label=Caption(paths,titles[i],y,false);
                    label.Anchor=AnchorStyles.Top|AnchorStyles.Left;
                    label.Width=60;
                    fields[i]=Input(paths,titles[i],values[i],new Rectangle(88,y,paths.ClientSize.Width-200,36));
                    RightButton(paths,"选择",y,78,delegate { Browse(index); });
                }
                fields[0].TextChanged+=delegate { ResetFields(); };
                Caption(paths,"修改根目录后，下方三个路径会随之更新。也可以分别选择目录。",220,false);

                var structure=Card(folders,278,174);
                Caption(structure,"默认结构",5,true);
                var tree=new TreeView {Bounds=new Rectangle(20,40,structure.ClientSize.Width-40,126),
                    Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right,BorderStyle=BorderStyle.None,
                    BackColor=Snow,ForeColor=Slate,ItemHeight=20,LineColor=Stroke,Indent=30,ShowRootLines=false,ShowPlusMinus=false,TabStop=false};
                var root=tree.Nodes.Add("根目录");
                var models=root.Nodes.Add("models    源模型  ·  .mph");
                models.Nodes.Add("solved    已求解模型");
                models.Nodes.Add("archive    已归档源模型");
                root.Nodes.Add("output    作业结果、日志与远程收件");
                root.Nodes.Add("recipes    自定义配方  ·  .psd1");
                root.ForeColor=models.ForeColor=Ocean;
                tree.ForeColorChanged+=delegate {root.ForeColor=models.ForeColor=Ocean;};
                tree.ExpandAll();
                tree.VisibleChanged+=delegate { if(tree.Visible) tree.ExpandAll(); };
                structure.Controls.Add(tree);
                directoryHelp=Caption(footer,DirectoryHelp,12,false);
                directoryHelp.Width-=140;
                save=RightButton(footer,"保存目录",12,116,SavePaths);
                save.ForeColor=OnAccent;
                save.FlatAppearance.MouseOverBackColor=AccentHover;

                BuildGeneral();
                BuildChanges();
                pages[5].Controls.Add(new Thanks(ui.installation));
                SelectSection(1);
                Sync();
            }

            static void Preview(Control card,string title,string value,int y) {
                var label=Caption(card,title,y,false);
                label.Width-=200;
                var current=Caption(card,value,y,false);
                current.SetBounds(card.Width-194,y,176,36);
                current.TextAlign=ContentAlignment.MiddleRight;
                current.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            }
            // Leave selection, arrow keys and screen-reader support to the native control.
            sealed class AppearanceChoice : ComboBox {
                public bool ShowPalette;
                public AppearanceChoice() {
                    DrawMode=DrawMode.OwnerDrawFixed;
                    ItemHeight=Font.Height+6;
                }
                protected override void OnFontChanged(EventArgs e) {
                    base.OnFontChanged(e);
                    ItemHeight=Font.Height+6;
                }
                protected override void OnDrawItem(DrawItemEventArgs e) {
                    if(e.Index<0 || e.Index>=Items.Count)return;
                    bool field=(e.State&DrawItemState.ComboBoxEdit)!=0;
                    bool selected=(e.State&DrawItemState.Selected)!=0;
                    var r=e.Bounds;
                    using(var fill=new SolidBrush(field?MutedFill:selected?Ice:Snow))e.Graphics.FillRectangle(fill,r);
                    int inset=Math.Max(5,r.Height/3);
                    r.X+=inset; r.Width-=2*inset;
                    if(ShowPalette) {
                        var preview=Appearance.Preview(e.Index);
                        int size=Math.Max(8,r.Height/2);
                        DrawSurface(e.Graphics,preview[Role.Ocean],r.X,r.Y+(r.Height-size)/2,size,size,3,Color.Empty);
                        r.X+=size+inset; r.Width-=size+inset;
                    }
                    WriteLine(e.Graphics,GetItemText(Items[e.Index]),Font,Navy,r);
                    if((e.State&DrawItemState.Focus)!=0)e.DrawFocusRectangle();
                }
                // The native arrow and 3D frame ignore the control's dark palette.
                // Keep the combo's input and popup, replacing only that chrome.
                protected override void WndProc(ref Message m) {
                    base.WndProc(ref m);
                    if(!IsHandleCreated || Width<24 || Height<8 || SystemInformation.HighContrast)return;
                    if(m.Msg==0x000F) {
                        using(var g=CreateGraphics())PaintFrame(g);
                    } else if((m.Msg==0x0317 || m.Msg==0x0318) && m.WParam!=IntPtr.Zero) {
                        using(var g=Graphics.FromHdc(m.WParam))PaintFrame(g);
                    }
                }
                void PaintFrame(Graphics g) {
                    int width=SystemInformation.VerticalScrollBarWidth+4;
                    using(var fill=new SolidBrush(MutedFill)) {
                        g.FillRectangle(fill,Width-width,0,width,Height);
                        using(var edge=new Pen(fill,3))g.DrawRectangle(edge,1,1,Width-3,Height-3);
                    }
                    using(var border=new Pen(Focused?Ocean:Stroke))g.DrawRectangle(border,0,0,Width-1,Height-1);
                    int x=Width-width/2-2,y=Height/2;
                    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using(var arrow=new Pen(Navy,1.5f))
                        g.DrawLines(arrow,new[]{new Point(x-4,y-2),new Point(x,y+2),new Point(x+4,y-2)});
                }
                protected override bool ProcessCmdKey(ref Message msg,Keys key) {
                    if(key==Keys.Escape && DroppedDown) {
                        DroppedDown=false;
                        return true;
                    }
                    return base.ProcessCmdKey(ref msg,key);
                }
            }
            static ComboBox Choice(Control card,string id,string title,string[] values,int current,int y) {
                var label=Caption(card,title,y,false);
                label.Width-=200;
                var box=new AppearanceChoice {
                    Name=id,ShowPalette=id=="appearanceStyle",AccessibleName=title,DropDownStyle=ComboBoxStyle.DropDownList,
                    FlatStyle=FlatStyle.Flat,BackColor=MutedFill,ForeColor=Navy,
                    Anchor=AnchorStyles.Top|AnchorStyles.Right,Width=176,Left=card.Width-194
                };
                card.Controls.Add(box);
                box.Top=y+(label.Height-box.Height)/2;
                box.Items.AddRange(values);
                box.SelectedIndex=current;
                label.Click+=delegate {box.Focus();};
                return box;
            }
            static void BuildAppearance(Control card) {
                Caption(card,"外观与语言",6,true);
                var style=Choice(card,"appearanceStyle","界面风格",Appearance.Names,Appearance.StyleIndex,43);
                var mode=Choice(card,"appearanceMode","颜色模式",Appearance.Modes,Appearance.ModeIndex,82);
                Preview(card,"界面语言","简体中文",121);
                Preview(card,"界面缩放","跟随系统",160);
                bool restoring=false;
                EventHandler apply=delegate {
                    if(restoring || style.SelectedIndex<0 || mode.SelectedIndex<0) return;
                    if(Appearance.Select(style.SelectedIndex,mode.SelectedIndex)) return;
                    restoring=true;
                    try {
                        style.SelectedIndex=Appearance.StyleIndex;
                        mode.SelectedIndex=Appearance.ModeIndex;
                    } finally {restoring=false;}
                    MessageBox.Show(card,"无法保存外观偏好，请检查本机状态目录的写入权限。","COMSOL Hub");
                };
                style.SelectedIndexChanged+=apply;
                mode.SelectedIndexChanged+=apply;
            }
            void BuildGeneral() {
                var closing=Card(pages[2],0,58);
                Caption(closing,"关闭主窗口时",12,true).Width-=406;
                var modes=new Button[3];
                Action showMode=delegate {
                    var selected=ui.ReadCloseMode();
                    for(int i=0;i<modes.Length;i++) {
                        bool current=(CloseMode)i==selected;
                        modes[i].BackColor=current?Ocean:Ice;
                        modes[i].ForeColor=current?OnAccent:Ocean;
                        modes[i].FlatAppearance.MouseOverBackColor=current?AccentHover:MutedFill;
                        modes[i].AccessibleDescription=current?"已选择":"";
                    }
                };
                int right=18;
                string[] labels={"询问我","直接关闭","自动关闭到系统托盘"};
                for(int i=modes.Length-1;i>=0;i--) {
                    int index=i, width=i==2?164:94;
                    var button=MakeButton(closing,labels[i],closing.Width-right-width,13,width,delegate {
                        if(!ui.SaveCloseMode((CloseMode)index))
                            MessageBox.Show(this,"无法保存关闭偏好，请检查本机状态目录的写入权限。","COMSOL Hub");
                        showMode();
                    });
                    button.Name="closeMode"+i;
                    button.Anchor=AnchorStyles.Top|AnchorStyles.Right;
                    modes[i]=button;
                    right+=width+6;
                }
                closing.VisibleChanged+=delegate {if(closing.Visible)showMode();};
                showMode();
                BuildAppearance(Card(pages[2],70,207));
                var jobs=Card(pages[2],289,62);
                Option(jobs,AutoArchive,13);
                var updates=Card(pages[2],363,218);
                Caption(updates,"更新偏好",8,true);
                for(int id=0;id<=Route;id++) Option(updates,id,43+id*41);
                var release=Card(pages[2],593,122);
                Caption(release,"当前版本   "+ui.version,9,true).Width-=360;
                updateInfo=Caption(release,"",45,false);
                updateInfo.Height=40;
                var hint=Caption(release,"更新中台不会中断 COMSOL Batch 正在进行的求解，可放心让 Agent 远程更新。",84,false);
                hint.ForeColor=Ocean;
                hint.Height=32;
                check=RightButton(release,"检查更新",14,120,delegate { SetOption(Check); });
                install=RightButton(release,"安装并重启",14,208,delegate { SetOption(Install); });
                install.Left-=132;
                install.BackColor=Ocean;
                install.ForeColor=OnAccent;
                install.FlatAppearance.MouseOverBackColor=AccentHover;
            }
            void BuildShortcuts(SmoothDetails list) {
                var filter=new StudioPanel {BackColor=Snow,Dock=DockStyle.Top,Height=60,Width=816};
                var title=Caption(filter,"查找快捷键",12,true);
                title.Width=115;title.Anchor=AnchorStyles.Left|AnchorStyles.Top;
                var search=Input(filter,"搜索操作或按键","",new Rectangle(140,12,558,36));
                search.Name="shortcutSearch";
                RightButton(filter,"清除",12,86,delegate {search.Clear();search.Focus();});
                var all=new System.Collections.Generic.List<ListViewItem>();
                foreach(ListViewItem item in list.Items) all.Add(item);
                search.TextChanged+=delegate {
                    string query=search.Text.Trim().Replace(" ","");
                    list.BeginUpdate();
                    try {
                        list.StopMotion(); list.Items.Clear();
                        ListViewItem header=null;
                        bool shown=false;
                        foreach(var item in all) {
                            if(item.Tag!=null){header=item;shown=false;continue;}
                            string row=header.Text+item.Text+item.SubItems[1].Text;
                            if(row.Replace(" ","").IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
                            if(!shown){list.Items.Add(header);shown=true;}
                            list.Items.Add(item);
                        }
                        if(list.Items.Count==0) list.Items.Add(new ListViewItem(new[]{"    没有匹配的快捷键","试试操作名称或按键"}));
                    } finally {list.EndUpdate();}
                };
                list.OwnerDraw=true;
                list.DrawItem+=delegate {};
                list.DrawSubItem+=delegate(object sender,DrawListViewSubItemEventArgs e) {
                    bool group=e.Item.Tag!=null;
                    var r=e.Bounds;
                    if(e.ColumnIndex==0)r.Width=list.Columns[0].Width;
                    using(var fill=new SolidBrush(group?Paper:e.Item.Selected?Ice:Snow))e.Graphics.FillRectangle(fill,r);
                    int pad=(int)(18*zoom);
                    r.Inflate(-pad,0);
                    string value=e.SubItem.Text.Trim();
                    if(!group && e.ColumnIndex==0) {
                        int width=Math.Min(r.Width,TextRenderer.MeasureText(value,Font).Width+pad);
                        DrawSurface(e.Graphics,MutedFill,r.X,r.Y+r.Height/6,width,r.Height*2/3,6,Stroke);
                        r.X+=pad/2; r.Width-=pad;
                    }
                    WriteLine(e.Graphics,value,group?tabs[0].Font:Font,group?Ocean:Navy,r);
                };
                pages[3].Controls.Add(list);
                pages[3].Controls.Add(filter);
            }
            public Action Feedback {get;set;}
            ChangeLog changes;
            void BuildChanges() {
                var page=pages[4];
                page.AutoScroll=false;
                var header=new StudioPanel {BackColor=Snow,Dock=DockStyle.Top,Height=58,Width=816};
                var prompt=Caption(header,"搜索更新",11,true);
                prompt.Width=88;prompt.Anchor=AnchorStyles.Left|AnchorStyles.Top;
                var query=Input(header,"版本号、日期或更新内容","",new Rectangle(112,11,430,36));
                query.Name="changeSearch";
                var count=Caption(header,"",11,false);
                count.TextAlign=ContentAlignment.MiddleRight;
                count.SetBounds(572,11,220,36);
                count.Anchor=AnchorStyles.Right|AnchorStyles.Top;
                changes=new ChangeLog(ui.installation,ui.version,query,count);
                page.Controls.Add(changes);
                page.Controls.Add(header);
            }
            public void OpenChanges() {
                SelectSection(4);
                changes.ResetView();
            }
            public void OpenUpdates(){SelectSection(2);check.Focus();}
            public void OpenKeys() { SelectSection(3); }
            public void OpenIntro() { SelectSection(0); }
            public void OpenFolders() { SelectSection(1); }
            float zoom=1;
            public void SetZoom(float value) {
                if(zoom==value) return;
                float ratio=value/zoom;
                zoom=value;
                SuspendLayout();
                try {
                    Scale(new SizeF(ratio,ratio));
                    Font=new Font("Microsoft YaHei UI",Math.Max(12,(int)Math.Round(14*value)),GraphicsUnit.Pixel);
                    foreach(var tab in tabs) tab.Font=new Font(Font,FontStyle.Bold);
                    ScaleHeadings(this,value);
                } finally { ResumeLayout(true); }
            }
            static void ScaleHeadings(Control root,float value) {
                foreach(Control child in root.Controls) {
                    if(child is Guide) { ((Guide)child).SetZoom(value); continue; }
                    if(child is Label && child.Font.Bold)
                        child.Font=new Font("Microsoft YaHei UI",(int)Math.Round(17*value),FontStyle.Bold,GraphicsUnit.Pixel);
                    var tree=child as TreeView;
                    if(tree!=null) { tree.ItemHeight=(int)Math.Round(20*value); tree.ExpandAll(); }
                    if(child.HasChildren) ScaleHeadings(child,value);
                }
            }
            static Control Card(Control page,int y,int height) {
                var card=new StudioPanel {BackColor=Snow,Bounds=new Rectangle(0,y,page.ClientSize.Width,height),
                    Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right};
                Action round=delegate {
                    if(card.Width<3 || card.Height<3)return;
                    var previous=card.Region;
                    using(var shape=RoundPath(0,0,card.Width,card.Height,12)) card.Region=new Region(shape);
                    if(previous!=null)previous.Dispose();
                };
                card.Paint+=delegate(object sender,PaintEventArgs e) {
                    DrawSurface(e.Graphics,Snow,0,0,card.Width,card.Height,12,Stroke);
                };
                card.Resize+=delegate {round();};
                card.BackColorChanged+=delegate {round();};
                round();
                page.Controls.Add(card);
                return card;
            }
            void Option(Control card,int id,int y) {
                var name=Caption(card,options[id],y,false);name.ForeColor=Navy; name.Width-=152;
                if(id==Route) {
                    toggles[id]=RightButton(card,"",y,140,delegate {SetOption(id);});
                    return;
                }
                var button=new SwitchButton {AccessibleName=options[id],Bounds=new Rectangle(card.Width-77,y,62,36),
                    Anchor=AnchorStyles.Right|AnchorStyles.Top};
                button.Click+=delegate { SetOption(id); };
                name.Cursor=Cursors.Hand;
                name.Click+=delegate {button.PerformClick();};
                card.Controls.Add(button);
                toggles[id]=button;
            }
            void SelectSection(int index) {
                if(index==4) changes.LoadEntries();
                if(index==0 && pages[0].Controls.Count==0) pages[0].Controls.Add(new Guide(ui.installation,zoom));
                for(int i=0;i<pages.Length;i++) {
                    pages[i].Visible=i==index;
                    tabs[i].BackColor=i==index?Ice:Snow;
                    tabs[i].ForeColor=i==index?Ocean:Slate;
                    tabs[i].FlatAppearance.MouseOverBackColor=i==index?Ice:Paper;
                }
            }
            static Label Caption(Control parent,string text,int y,bool title) {
                var label=new Label {Text=text,UseMnemonic=false,AutoEllipsis=true,ForeColor=title?Navy:Slate,
                    Bounds=new Rectangle(18,y,parent.ClientSize.Width-36,36),TextAlign=ContentAlignment.MiddleLeft,
                    Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right};
                if(title) label.Font=new Font("Microsoft YaHei UI",17,FontStyle.Bold,GraphicsUnit.Pixel);
                parent.Controls.Add(label);
                return label;
            }
            static Button MakeButton(Control parent,string text,int x,int y,int width,Action action) {
                var button=new SoftButton {Text=text,FlatStyle=FlatStyle.Flat,Bounds=new Rectangle(x,y,width,36),
                    BackColor=Ice,ForeColor=Ocean,UseVisualStyleBackColor=false,Cursor=Cursors.Hand};
                button.FlatAppearance.BorderSize=0;
                button.FlatAppearance.MouseOverBackColor=MutedFill;
                button.Click+=delegate { action(); };
                parent.Controls.Add(button);
                return button;
            }
            static Button RightButton(Control parent,string text,int y,int width,Action action) {
                var button=MakeButton(parent,text,parent.ClientSize.Width-width-18,y,width,action);
                button.Anchor=AnchorStyles.Top|AnchorStyles.Right;
                button.BringToFront();
                return button;
            }
            void Run(Action action) {
                lock(ui.sync) { if(ui.busy || ui.installing) return; action(); }
                refresh();
            }
            void SetOption(int id) {
                Run(delegate { ui.setting=id; ui.SettingAction(); });
            }
            void Browse(int index) {
                using(var dialog=new FolderBrowserDialog {SelectedPath=fields[index].Text,Description="选择本机目录"}) {
                    if(dialog.ShowDialog(this)==DialogResult.OK) fields[index].Text=dialog.SelectedPath;
                }
            }
            void ResetFields() {
                string root=fields[0].Text.Trim().TrimEnd('\\','/');
                for(int i=0;i<names.Length;i++) fields[i+1].Text=root+"\\"+names[i];
            }
            void SavePaths() {
                Run(delegate {
                    if(ui.remote) return;
                    saving=true;
                    ui.Send(new UiCommand {Kind="SavePaths",WorkRoot=fields[0].Text,Name=fields[1].Text,JobDir=fields[2].Text,Policy=fields[3].Text});
                });
            }
            public void Sync() {
                lock(ui.sync) {
                    bool ready=!ui.busy&&!ui.installing;
                    save.Enabled=ready&&!ui.remote&&!String.IsNullOrWhiteSpace(fields[0].Text);
                    save.BackColor=save.Enabled?Ocean:Ice;
                    directoryHelp.Text=ui.remote?"请切换回本机后保存目录。":DirectoryHelp;
                    if(saving) {
                        if(ui.notice.Length>0) directoryHelp.Text=ui.notice;
                        if(ready && ui.notice.Length==0) saving=false;
                    }
                    for(int i=0;i<toggles.Length;i++) {
                        toggles[i].Text=ui.SettingValue(i);
                        toggles[i].Enabled=ready;
                        toggles[i].AccessibleDescription=ui.SettingValue(i);
                    }
                    check.Enabled=ready&&!ui.checking;
                    check.Text=ui.checking?"检查中…":"检查更新";
                    install.Visible=ui.updateVersion.Length>0;
                    install.Enabled=ready&&!ui.checking;
                    install.Text=ui.installing?"正在安装…":"安装 v"+ui.updateVersion+" 并重启";
                    updateInfo.Text=String.IsNullOrWhiteSpace(ui.updateMessage)?"通过 GitHub 或本地离线包获取更新。":ui.updateMessage;
                }
            }
        }
    }
}
