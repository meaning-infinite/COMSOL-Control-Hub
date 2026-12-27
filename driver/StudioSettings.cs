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
            readonly Button[] tabs=new Button[3], toggles=new Button[5];
            readonly TextBox[] fields=new TextBox[3];
            readonly System.Windows.Forms.Panel[] pages=new System.Windows.Forms.Panel[3];
            readonly Label directoryHelp, updateInfo, target;
            const string DirectoryHelp="下次启动时生效。保存会创建模型和输出目录，不移动文件。";
            readonly Button check, install, save, send, receive;

            public SettingsPage(Terminal ui, Action refresh) {
                this.ui=ui;
                this.refresh=refresh;
                AutoScaleMode=AutoScaleMode.None;
                Font=new Font("Microsoft YaHei UI",14,FontStyle.Regular,GraphicsUnit.Pixel);
                BackColor=Color.White;
                ForeColor=Ink;
                Size=new Size(760,440);
                var menu=new System.Windows.Forms.Panel {Dock=DockStyle.Left,Width=140,BackColor=Color.FromArgb(247,250,254)};
                var content=new System.Windows.Forms.Panel {Dock=DockStyle.Fill,Padding=new Padding(22,10,22,6)};
                Controls.Add(content);
                Controls.Add(menu);
                string[] names={"工作目录","作业与更新","设备与连接"};
                for(int i=0;i<names.Length;i++) {
                    int index=i;
                    tabs[i]=MakeButton(menu,names[i],10,20+48*i,120,delegate { SelectSection(index); });
                    tabs[i].TextAlign=ContentAlignment.MiddleLeft;
                    tabs[i].Padding=new Padding(10,0,0,0);
                    pages[i]=new System.Windows.Forms.Panel {Dock=DockStyle.Fill,AutoScroll=true,Visible=false};
                    content.Controls.Add(pages[i]);
                    pages[i].BringToFront();
                    Caption(pages[i],names[i],0,true);
                }

                var folders=pages[0];
                directoryHelp=Caption(folders,DirectoryHelp,36,false);
                string[] titles={"模型","输出","配方"};
                string[] paths={ui.ModelsPath,ui.OutputPath,ui.RecipesPath};
                for(int i=0;i<3;i++) {
                    int index=i, y=77+i*42;
                    folders.Controls.Add(new Label {Text=titles[i],Bounds=new Rectangle(0,y,55,32),TextAlign=ContentAlignment.MiddleLeft});
                    fields[i]=new TextBox {BorderStyle=BorderStyle.FixedSingle,Text=paths[i],Bounds=new Rectangle(56,y+3,folders.ClientSize.Width-156,28),
                        Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top};
                    folders.Controls.Add(fields[i]);
                    RightButton(folders,"浏览",y,72,delegate { Browse(index); });
                }
                save=RightButton(folders,"保存目录",208,106,SavePaths);
                save.ForeColor=Color.White; save.BackColor=Blue;
                MakeButton(folders,"填入推荐目录",0,208,134,ResetFields);
                Caption(folders,"推荐结构    "+ui.directoryRoot,252,true);
                var tree=new TreeView {Bounds=new Rectangle(0,292,folders.ClientSize.Width-18,164),
                    Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right,BorderStyle=BorderStyle.None,
                    ForeColor=Grey,ItemHeight=25,ShowRootLines=true,ShowPlusMinus=false,TabStop=false};
                var models=tree.Nodes.Add("models    源模型  ·  .mph");
                models.Nodes.Add("solved    已求解模型");
                models.Nodes.Add("archive    已归档源模型");
                tree.Nodes.Add("output    作业结果、日志与远程收件");
                tree.Nodes.Add("script    程序").Nodes.Add("recipes    配方  ·  .psd1");
                tree.ExpandAll();
                folders.Controls.Add(tree);

                var updates=pages[1];
                int[] ids={AutoArchive,0,1,2,Route};
                for(int i=0;i<ids.Length;i++) {
                    int id=ids[i], y=48+i*44;
                    Caption(updates,options[id],y,false);
                    toggles[id]=RightButton(updates,"",y,124,delegate { SetOption(id); });
                }
                updateInfo=Caption(updates,"",278,false);
                updateInfo.Height=64;
                check=MakeButton(updates,"检查更新",0,350,120,delegate { SetOption(Check); });
                install=MakeButton(updates,"安装并重启",130,350,180,delegate { SetOption(Install); });

                var links=pages[2];
                target=Caption(links,"",40,false);
                MakeButton(links,"管理设备",0,90,130,delegate { Run(delegate { ui.OpenDevices(ui.activeId); }); });
                MakeButton(links,"添加设备",142,90,130,delegate { Run(delegate { ui.Manage(null,3); }); });
                Caption(links,"管理当前设备的权限。查看线路前，请选择已配对的设备。",152,false);
                MakeButton(links,"访问权限",0,198,130,delegate { Run(delegate { ui.Manage(ui.Active,5); }); });
                MakeButton(links,"连接线路",142,198,130,delegate { Run(delegate {
                    if(ui.Active.Local) ui.OpenDevices(ui.activeId);
                    else ui.Manage(ui.Active,4);
                }); });
                send=MakeButton(links,"发送文件",0,258,130,delegate { SetOption(SendFileSetting); });
                receive=MakeButton(links,"接收文件",142,258,130,delegate { SetOption(ReceiveFileSetting); });
                SelectSection(0);
                Sync();
            }

            void SelectSection(int index) {
                for(int i=0;i<pages.Length;i++) {
                    pages[i].Visible=i==index;
                    tabs[i].BackColor=i==index?Blue:Color.Transparent;
                    tabs[i].ForeColor=i==index?Color.White:Ink;
                }
            }
            static Label Caption(Control parent,string text,int y,bool title) {
                var label=new Label {Text=text,UseMnemonic=false,AutoEllipsis=true,ForeColor=title?Ink:Grey,
                    Bounds=new Rectangle(0,y,parent.ClientSize.Width-18,36),TextAlign=ContentAlignment.MiddleLeft,
                    Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right};
                if(title) label.Font=new Font("Microsoft YaHei UI",17,FontStyle.Bold,GraphicsUnit.Pixel);
                parent.Controls.Add(label);
                return label;
            }
            static Button MakeButton(Control parent,string text,int x,int y,int width,Action action) {
                var button=new Button {Text=text,FlatStyle=FlatStyle.Flat,Bounds=new Rectangle(x,y,width,36),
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
                string root=ui.directoryRoot??"";
                fields[0].Text=Path.Combine(root,"models");
                fields[1].Text=Path.Combine(root,"output");
                fields[2].Text=Path.Combine(root,"script","recipes");
            }
            void SavePaths() {
                Run(delegate {
                    if(!ui.remote) ui.Send(new UiCommand {Kind="SavePaths",Name=fields[0].Text,JobDir=fields[1].Text,Policy=fields[2].Text});
                });
            }
            public void Sync() {
                lock(ui.sync) {
                    bool ready=!ui.busy&&!ui.installing;
                    save.Enabled=ready&&!ui.remote;
                    directoryHelp.Text=ui.remote?"请切换回本机后保存目录。":DirectoryHelp;
                    target.Text="当前设备    "+ui.Active.Name;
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
                    send.Visible=receive.Visible=ui.fileTransfer;
                }
            }
        }
    }
}
