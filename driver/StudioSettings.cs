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
            static readonly Color Blue=Color.FromArgb(24,86,158), Pale=Color.FromArgb(235,244,255),
                Ink=Color.FromArgb(32,52,76), Grey=Color.FromArgb(83,105,130);
            readonly Terminal ui;
            readonly Action refresh;
            readonly Control marker=new Control {BackColor=Blue};
            readonly Button[] tabs=new Button[5], toggles=new Button[5];
            readonly TextBox[] fields=new TextBox[4];
            readonly System.Windows.Forms.Panel[] pages=new System.Windows.Forms.Panel[5];
            readonly Label directoryHelp, updateInfo;
            const string DirectoryHelp="下次启动时生效。保存会创建缺失目录，不移动已有文件。";
            readonly Button check, install, save;
            bool saving;
            static readonly string[] names={"models","output","recipes"};

            public SettingsPage(Terminal ui, Action refresh) {
                this.ui=ui;
                this.refresh=refresh;
                AutoScaleMode=AutoScaleMode.None;
                Font=new Font("Microsoft YaHei UI",14,FontStyle.Regular,GraphicsUnit.Pixel);
                BackColor=Color.White;
                ForeColor=Ink;
                Size=new Size(860,600);
                var menu=new System.Windows.Forms.Panel {Dock=DockStyle.Top,Height=64,BackColor=Color.White};
                var content=new System.Windows.Forms.Panel {Dock=DockStyle.Fill,BackColor=Color.FromArgb(244,248,254),Padding=new Padding(22,16,22,16)};
                Controls.Add(content);
                Controls.Add(menu);
                string[] sections={"介绍","工作目录","作业与更新","快捷键","赞赏"};
                RightButton(menu,"提交反馈",14,108,delegate {if(Feedback!=null) Feedback();});
                for(int i=0;i<sections.Length;i++) {
                    int index=i;
                    tabs[i]=MakeButton(menu,sections[i],14+116*i,14,109,delegate { SelectSection(index); });
                    tabs[i].Font=new Font(Font,FontStyle.Bold);
                    pages[i]=new System.Windows.Forms.Panel {Dock=DockStyle.Fill,AutoScroll=true,Visible=false,Size=new Size(816,504)};
                    content.Controls.Add(pages[i]);
                }

                menu.Controls.Add(marker);
                marker.BringToFront();
                menu.Paint+=delegate(object sender,PaintEventArgs e){
                    e.Graphics.DrawLine(Pens.Gainsboro,0,menu.Height-1,menu.Width,menu.Height-1);
                };
                var list=new ListView {Dock=DockStyle.Fill,View=System.Windows.Forms.View.Details,FullRowSelect=true,
                    HeaderStyle=ColumnHeaderStyle.None,BorderStyle=BorderStyle.None,ForeColor=Ink,HideSelection=false};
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
                        "#导航与窗口","Ctrl + /    ·    F1|查看快捷键","Ctrl + ,    ·    F2|设置","N    /    P    /    G|工作区及刷新   /   作业进度   /   模型归档",
                        "F11|最大化或还原","Ctrl + D|设备管理","#文件传输","Ctrl + T / Ctrl + W|传输页新建或关闭标签",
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
                        var heading=new ListViewItem(new[]{"    "+pair.Substring(1),""}) {BackColor=Color.FromArgb(224,235,249),ForeColor=Ink};
                        heading.Tag="group"; list.Items.Add(heading); continue;
                    }
                    var row=new ListViewItem(("    "+pair).Split('|')) {UseItemStyleForSubItems=false,ForeColor=Blue};
                    row.SubItems[1].ForeColor=Ink;
                    row.BackColor=row.SubItems[1].BackColor=list.Items.Count%2==0?Color.White:Color.FromArgb(245,248,252);
                    list.Items.Add(row);
                }
                pages[3].Controls.Add(list);
                var folders=new System.Windows.Forms.Panel {Dock=DockStyle.Fill,AutoScroll=true,Size=new Size(816,452)};
                var footer=new System.Windows.Forms.Panel {Dock=DockStyle.Bottom,Size=new Size(816,50)};
                pages[1].AutoScroll=false;
                pages[1].Controls.Add(folders);
                pages[1].Controls.Add(footer);
                var paths=Card(folders,0,262);
                Caption(paths,"本机工作目录",8,true).Width-=150;
                RightButton(paths,"使用默认结构",8,138,ResetFields);
                string[] titles={"根目录","模型","输出","配方"};
                string[] values={ui.directoryRoot,ui.ModelsPath,ui.OutputPath,ui.RecipesPath};
                for(int i=0;i<4;i++) {
                    int index=i, y=52+i*44;
                    var label=Caption(paths,titles[i],y,false);
                    label.Anchor=AnchorStyles.Top|AnchorStyles.Left;
                    label.Width=60;
                    fields[i]=new TextBox {BorderStyle=BorderStyle.FixedSingle,Text=values[i],Bounds=new Rectangle(88,y+6,paths.ClientSize.Width-204,28),
                        Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top};
                    paths.Controls.Add(fields[i]);
                    RightButton(paths,"浏览…",y,84,delegate { Browse(index); });
                }
                fields[0].TextChanged+=delegate { ResetFields(); };
                Caption(paths,"更改根目录会重填下方路径。各目录可单独修改，内置配方始终可用。",220,false);

                var structure=Card(folders,276,170);
                Caption(structure,"默认结构",4,true);
                var tree=new TreeView {Bounds=new Rectangle(20,40,structure.ClientSize.Width-40,126),
                    Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right,BorderStyle=BorderStyle.None,
                    ForeColor=Grey,ItemHeight=20,ShowRootLines=false,ShowPlusMinus=false,TabStop=false};
                var root=tree.Nodes.Add("根目录");
                var models=root.Nodes.Add("models    源模型  ·  .mph");
                models.Nodes.Add("solved    已求解模型");
                models.Nodes.Add("archive    已归档源模型");
                root.Nodes.Add("output    作业结果、日志与远程收件");
                root.Nodes.Add("recipes    自定义配方  ·  .psd1");
                tree.ExpandAll();
                tree.VisibleChanged+=delegate { if(tree.Visible) tree.ExpandAll(); };
                structure.Controls.Add(tree);
                directoryHelp=Caption(footer,DirectoryHelp,12,false);
                directoryHelp.Width-=140;
                save=RightButton(footer,"保存目录",12,116,SavePaths);
                save.ForeColor=Color.White;

                var jobs=Card(pages[2],0,98);
                Caption(jobs,"作业",6,true);
                Option(jobs,AutoArchive,48);
                var updates=Card(pages[2],112,386);
                Caption(updates,"软件更新",8,true);
                for(int id=0;id<=Route;id++) Option(updates,id,52+id*48);
                updateInfo=Caption(updates,"",246,false);
                updateInfo.Height=64;
                check=MakeButton(updates,"检查更新",18,326,120,delegate { SetOption(Check); });
                install=MakeButton(updates,"安装并重启",150,326,208,delegate { SetOption(Install); });
                install.BackColor=Blue;
                install.ForeColor=Color.White;
                pages[4].Controls.Add(new Thanks(ui.installation));
                SelectSection(1);
                Sync();
            }

            public Action Feedback {get;set;}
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
                var card=new System.Windows.Forms.Panel {BackColor=Color.White,Bounds=new Rectangle(0,y,page.ClientSize.Width,height),
                    Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right};
                page.Controls.Add(card);
                return card;
            }
            void Option(Control card,int id,int y) {
                Caption(card,options[id],y,false).Width-=150;
                toggles[id]=RightButton(card,"",y,124,delegate { SetOption(id); });
            }
            void SelectSection(int index) {
                if(index==0 && pages[0].Controls.Count==0) pages[0].Controls.Add(new Guide(ui.installation,zoom));
                for(int i=0;i<pages.Length;i++) {
                    pages[i].Visible=i==index;
                    tabs[i].BackColor=Color.White;
                    tabs[i].ForeColor=i==index?Blue:Grey;
                    tabs[i].FlatAppearance.MouseOverBackColor=i==index?Color.White:Pale;
                    if(i==index) {
                        var tab=tabs[i];
                        int width=TextRenderer.MeasureText(tab.Text,tab.Font).Width+(int)(14*zoom);
                        marker.SetBounds(tab.Left+(tab.Width-width)/2,tab.Bottom+(int)(10*zoom),width,(int)(3*zoom));
                    }
                }
            }
            static Label Caption(Control parent,string text,int y,bool title) {
                var label=new Label {Text=text,UseMnemonic=false,AutoEllipsis=true,ForeColor=title?Ink:Grey,
                    Bounds=new Rectangle(18,y,parent.ClientSize.Width-36,36),TextAlign=ContentAlignment.MiddleLeft,
                    Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right};
                if(title) label.Font=new Font("Microsoft YaHei UI",17,FontStyle.Bold,GraphicsUnit.Pixel);
                parent.Controls.Add(label);
                return label;
            }
            static Button MakeButton(Control parent,string text,int x,int y,int width,Action action) {
                var button=new SoftButton {Text=text,FlatStyle=FlatStyle.Flat,Bounds=new Rectangle(x,y,width,36),
                    BackColor=Pale,ForeColor=Blue,UseVisualStyleBackColor=false,Cursor=Cursors.Hand};
                button.FlatAppearance.BorderSize=0;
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
                    save.BackColor=save.Enabled?Blue:Pale;
                    directoryHelp.Text=ui.remote?"请切换回本机后保存目录。":DirectoryHelp;
                    if(saving) {
                        if(ui.notice.Length>0) directoryHelp.Text=ui.notice;
                        if(ready && ui.notice.Length==0) saving=false;
                    }
                    for(int i=0;i<toggles.Length;i++) {
                        toggles[i].Text=ui.SettingValue(i);
                        toggles[i].Enabled=ready;
                        toggles[i].BackColor=ui.switches[i]?Blue:Pale;
                        toggles[i].ForeColor=ui.switches[i]?Color.White:Blue;
                    }
                    check.Enabled=ready&&!ui.checking;
                    check.Text=ui.checking?"检查中…":"检查更新";
                    install.Visible=ui.updateVersion.Length>0;
                    install.Enabled=ready&&!ui.checking;
                    install.Text=ui.installing?"正在安装…":"安装 v"+ui.updateVersion+" 并重启";
                    updateInfo.Text="当前版本    "+ui.version+"     "+ui.repository+Environment.NewLine+ui.updateMessage;
                }
            }
        }
    }
}
