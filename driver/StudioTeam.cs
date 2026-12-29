namespace ComsolCli {
    using System.Collections.Generic;
    using System.Linq;
    using System.Drawing;
    using System.Windows.Forms;
    using ComsolCli.Workflows;
    using Map=System.Collections.Generic.Dictionary<string,object>;

    public sealed partial class Terminal {
        Map teamData=new Map();
        string teamCommand="",lastTeamJson="";
        public string TeamMode="指定设备";
        public int TeamCores;
        public void SetTeam(string json){
            if(json==lastTeamJson)return;
            Map next=Data.Read(json);lastTeamJson=json;
            lock(sync){teamData=next;dirty=true;}
        }
        volatile string teamOffer="";
        public void SetTeamOffer(string code){teamOffer=code??"";}
        public string TakeTeam(){lock(sync){var value=teamCommand;teamCommand="";return value;}}
        sealed partial class Window {
            sealed class TeamGrid : DataGridView {
                public int Marker=-1;
                public TeamGrid(){
                    DoubleBuffered=true;ReadOnly=true;BorderStyle=BorderStyle.None;RowHeadersVisible=false;
                    ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
                    AllowUserToAddRows=AllowUserToDeleteRows=AllowUserToResizeRows=false;
                    BackgroundColor=Snow;GridColor=Stroke;CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
                    EnableHeadersVisualStyles=false;SelectionMode=DataGridViewSelectionMode.FullRowSelect;
                    AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
                    ColumnHeadersDefaultCellStyle.BackColor=Ice;ColumnHeadersDefaultCellStyle.ForeColor=Navy;
                    ColumnHeadersDefaultCellStyle.SelectionBackColor=Ice;ColumnHeadersDefaultCellStyle.SelectionForeColor=Navy;
                    DefaultCellStyle.ForeColor=Navy;DefaultCellStyle.SelectionBackColor=Color.FromArgb(212,235,255);
                    DefaultCellStyle.SelectionForeColor=Navy;DefaultCellStyle.Padding=new Padding(5,0,4,0);
                    ColumnHeadersDefaultCellStyle.WrapMode=DataGridViewTriState.False;
                }
                protected override void OnPaint(PaintEventArgs e){
                    base.OnPaint(e);
                    if(Marker>=0&&Marker<Rows.Count){
                        int y=GetRowDisplayRectangle(Marker,false).Top;
                        using(var p=new Pen(Jade,3))e.Graphics.DrawLine(p,0,y,Width,y);
                    }
                }
            }
            readonly Panel teamPane=new TeamCanvas{BackColor=Paper};
            readonly TeamGrid tg=new TeamGrid();
            readonly Label teamHeading=Caption("",Navy),teamInfo=Caption("",Slate),teamDetail=Caption("",Navy);
            readonly TextBox teamFind=new TextBox{BorderStyle=BorderStyle.FixedSingle};
            readonly Label teamSearch=Caption("搜索",Slate);
            readonly Button teamMode=Tool("计算选项",delegate{});
            readonly HashSet<string> teamHidden=new HashSet<string>();
            readonly string hiddenPath=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"comsol-export","state","hidden-team-jobs.txt");
            void SaveTeamHidden(){
                try{
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(hiddenPath));
                    System.IO.File.WriteAllLines(hiddenPath,teamHidden);
                }catch(Exception){status.Text="隐藏设置仅对本次打开有效";}
            }
            readonly string[] teamTabs={"团队概览","成员与用量","计算与存储","调度中心","操作记录","权限管理"};
            int teamTab,shownTab=-1;
            string teamBuilt="",ownerFilter="",teamVersion="";
            bool teamOpen,teamDrag,teamDialog;
            Point? dragAt;
            Map TV {get{return ui.teamData.Child("View")??new Map();}}
            static bool Yes(Map m,string key){return m.Text(key)=="True";}
            static double Num(Map m,string key){double n;Double.TryParse(m.Text(key),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out n);return n;}
            bool TeamProgress(){return ui.teamData.Text("Device")==ui.activeId&&TV.Text("Name")!=""&&!Yes(TV,"Center")&&!Yes(TV,"Controller");}
            Map SelectedTeam {get{return tg.CurrentRow==null?null:tg.CurrentRow.Tag as Map;}}
            void InitTeam(){
                try{
                    if(System.IO.File.Exists(hiddenPath))teamHidden.UnionWith(System.IO.File.ReadAllLines(hiddenPath));
                }catch(System.IO.IOException){}catch(UnauthorizedAccessException){}
                teamPane.Controls.AddRange(new Control[]{teamHeading,teamInfo,tabsTeam,tg,cmdTeam,teamFind,teamDetail,teamSearch});
                teamPane.Resize+=delegate{LayoutTeam();};
                teamMode.Click+=delegate{EditTeam("计算选项");};
                teamFind.MaxLength=128;
                teamFind.TextChanged+=delegate{if(shownTab==3&&teamFind.Text=="")ApplyTeamFilter();RefreshPage();};
                teamFind.KeyDown+=delegate(object sender,KeyEventArgs e){
                    if(shownTab==3&&e.KeyCode==Keys.Enter){ApplyTeamFilter();e.SuppressKeyPress=true;}
                };
                teamFind.AccessibleName="按设备、姓名、日期、状态或模型搜索";
                teamDetail.BackColor=Snow;teamDetail.Padding=new Padding(10,0,4,0);
                tg.SelectionChanged+=delegate{TeamDetail();};
                tg.CellClick+=delegate(object s,DataGridViewCellEventArgs e){
                    if(shownTab==3&&e.ColumnIndex==1&&e.RowIndex>=0){string who=((Map)tg.Rows[e.RowIndex].Tag).Text("OwnerId");ownerFilter=ownerFilter==who?"":who;ApplyTeamFilter();RefreshPage();}
                };
                InitBoard();
                tg.AllowDrop=true;
                tg.MouseDown+=delegate(object s,MouseEventArgs e){
                    dragAt=e.Button==MouseButtons.Left&&tg.HitTest(e.X,e.Y).Type==DataGridViewHitTestType.Cell?(Point?)e.Location:null;
                };
                tg.MouseUp+=delegate{dragAt=null;};
                tg.MouseMove+=delegate(object s,MouseEventArgs e){
                    if(shownTab!=3||e.Button!=MouseButtons.Left||teamDrag||!Yes(TV,"Admin")||!dragAt.HasValue||Math.Abs(e.Y-dragAt.Value.Y)<6||SelectedTeam.Text("Status")!="pending")return;
                    teamDrag=true;
                    try{tg.DoDragDrop("HubTeamOrder",DragDropEffects.Move);}
                    finally{dragAt=null;teamDrag=false;tg.Marker=-1;tg.Invalidate();}
                };
                tg.DragOver+=delegate(object s,DragEventArgs e){
                    if(!teamDrag)return;
                    Point p=tg.PointToClient(new Point(e.X,e.Y));
                    int i=tg.HitTest(p.X,p.Y).RowIndex;
                    if(i<0||((Map)tg.Rows[i].Tag).Text("Status")!="pending")i=-1;
                    if(tg.Marker!=i){tg.Marker=i;tg.Invalidate();}
                    e.Effect=i<0?DragDropEffects.None:DragDropEffects.Move;
                };
                tg.DragDrop+=delegate{if(teamDrag&&tg.Marker>=0)MoveTeam((Map)tg.Rows[tg.Marker].Tag);};
            }
            static void TeamColumns(TeamGrid grid,string columns,int unit){
                grid.Columns.Clear();
                foreach(string col in columns.Split('|')){
                    bool wide=col=="模型"||col=="明细"||col=="预计时间"||col=="计算端"||col=="存储位置"||col=="成员";
                    var c=new DataGridViewTextBoxColumn{HeaderText=col,SortMode=DataGridViewColumnSortMode.NotSortable,
                        MinimumWidth=Math.Max(32,unit*(col=="组"?46:col=="顺序"?52:wide?112:76)/100),
                        FillWeight=col=="明细"?300:wide?180:col=="组"||col=="顺序"?55:100};
                    grid.Columns.Add(c);
                }
            }
            void TeamOpenRow(TeamGrid grid){
                var item=grid.CurrentRow==null?null:grid.CurrentRow.Tag as Map;
                if(item==null)return;
                if(shownTab==0){
                    if(item.Text("Id")=="local"||item.Text("Id")==ui.activeId)Navigate(1);
                    else if(item.Text("Id")!=""){
                        SwitchTarget(item.Text("Id"));
                        if(openingId==item.Text("Id"))returnPage=1;
                    }
                    return;
                }
                if(!Yes(TV,"Admin")||!Yes(ui.teamData,"Online"))return;
                if(shownTab==1&&!Yes(TV,"Center")){GoToAccess();return;}
                if(shownTab==1||shownTab==5){
                    BeginRow(false);
                }
                if(shownTab==2){
                    if(item.Text("Device")!=""){SwitchTarget(item.Text("Device"));return;}
                    if(Yes(TV,"Center"))return;
                    if(grid==tg)EditTeam("处理器组");
                    else if(item.Text("Id")!="")EditTeam("配额");
                }
            }
            void PaintTeamCell(object sender,DataGridViewCellPaintingEventArgs e){
                if(e.RowIndex<0||e.ColumnIndex<0)return;
                var grid=(TeamGrid)sender;
                var r=grid.Rows[e.RowIndex].Tag as Map;
                if(r==null)return;
                if(grid==tg&&canEditRows&&e.ColumnIndex==tg.Columns.Count-1){
                    if(Editing&&editingRow==e.RowIndex){e.PaintBackground(e.CellBounds,true);e.Handled=true;}
                    else PaintRowTools(e);
                    return;
                }
                var box=e.CellBounds;
                var g=e.Graphics;
                if((grid==disks&&e.ColumnIndex==2)||(grid==tg&&shownTab==0&&e.ColumnIndex==4)){
                    double den=Num(r,"Total"),n=Num(r,"Used"),f=den>0?Math.Min(1,n/den):0;
                    e.PaintBackground(box,true);
                    int end=box.Right-U(57),x=box.Left+U(10),y=box.Top+box.Height/2;
                    if(end>x&&den>0){
                        using(var b=new SolidBrush(Stroke))g.FillRectangle(b,x,y-U(3),end-x,U(6));
                        if(f>0)using(var b=new SolidBrush(f>.9&&grid==disks?Color.DarkOrange:Jade))g.FillRectangle(b,x,y-U(3),(int)((end-x)*f),U(6));
                    }
                    WriteLine(g,den>0?f.ToString("0%"):"—",metaFont,Navy,new Rectangle(end,box.Top,U(48),box.Height),true);
                    e.Handled=true;
                }else if(grid==tg&&e.ColumnIndex==0&&(shownTab==0||shownTab==1)){
                    e.PaintBackground(box,true);
                    int x=box.Left+U(12),mid=box.Top+box.Height/2;
                    if(shownTab==1){
                        string name=r.Text("Name");
                        using(var b=new SolidBrush(Ice))g.FillEllipse(b,x,mid-U(14),U(28),U(28));
                        if(name!="")TextRenderer.DrawText(g,System.Globalization.StringInfo.GetNextTextElement(name),metaFont,new Rectangle(x,mid-U(14),U(28),U(28)),Ocean,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
                        x+=U(36);
                        if(canEditRows){
                            int pencil=box.Left+NamePencil(name,box.Width);
                            DrawTeamIcon(g,"\uE70F",pencil,mid-U(8),U(16),Ocean);
                            box.Width=pencil-box.Left-U(3);
                        }
                    }else{
                        DrawTeamIcon(g,"\uE7F8",x,mid-U(9),U(18),Ocean);x+=U(28);
                    }
                    WriteLine(g,r.Text("Name"),bodyFont,Navy,new Rectangle(x,box.Top,box.Right-x-U(4),box.Height));e.Handled=true;
                }
            }
            void InitBoard(){
                InitTeamEditors();
                teamPane.Controls.AddRange(new Control[]{connectNode,updateNodes,workerHelp});
                connectNode.Click+=delegate{TeamAction(connectNode.Text);};
                updateNodes.Click+=delegate{TeamAction("更新全部");};
                teamHints.SetToolTip(connectNode,"生成计算端邀请，供另一台已安装调度服务的电脑接入");
                teamHints.SetToolTip(updateNodes,"请在线计算端检查版本，在空闲时安装更新");
                gear.Click+=delegate{EditTeam("设置");};
                teamHeading.DoubleClick+=delegate{if(gear.Visible)EditTeam("设置");};
                teamHints.SetToolTip(teamHeading,"");
                InitWelcome();
                teamPane.Controls.Add(onboarding);
                teamHints.SetToolTip(gear,"团队设置");
                activity.Paint+=PaintActivity;
                tabsTeam.Paint+=delegate(object s,PaintEventArgs e){using(var p=new Pen(Stroke))e.Graphics.DrawLine(p,0,tabsTeam.Height-1,tabsTeam.Width,tabsTeam.Height-1);};
                emptyTeam.BackColor=Snow;emptyTeam.TextAlign=ContentAlignment.MiddleCenter;
                teamPane.Controls.AddRange(new Control[]{gear,activity,teamSection,disks,diskTitle,emptyTeam});
                emptyTeam.BringToFront();
                foreach(var grid in new[]{tg,disks}){
                    grid.CellDoubleClick+=delegate(object s,DataGridViewCellEventArgs e){if(e.RowIndex>=0)TeamOpenRow((TeamGrid)s);};
                    grid.KeyDown+=delegate(object s,KeyEventArgs e){if(e.KeyCode==Keys.Enter){e.Handled=e.SuppressKeyPress=true;TeamOpenRow((TeamGrid)s);}};
                    grid.CellPainting+=PaintTeamCell;
                    grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(231,238,246);
                    grid.ColumnHeadersDefaultCellStyle.ForeColor=Slate;
                    grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(227,239,253);
                    grid.GridColor=Color.FromArgb(234,239,245);
                }
                disks.SelectionChanged+=delegate{if(shownTab==2&&disks.CurrentRow!=null)teamDetail.Text=((Map)disks.CurrentRow.Tag).Text("Info");};
                teamPane.Disposed+=delegate{teamHints.Dispose();};
            }
            void LayoutTeam(){
                int w=teamPane.Width,h=teamPane.Height;
                if(w<100||h<100)return;
                bool overview=shownTab==0,resources=shownTab==2,blank=shownTab<0;
                teamHeading.Font=headingFont;teamSearch.Font=teamInfo.Font=teamDetail.Font=metaFont;
                teamSection.Font=diskTitle.Font=sectionFont;teamFind.Font=emptyTeam.Font=bodyFont;
                LayoutTeamTitle();
                teamSearch.SetBounds(w-U(228),U(4),U(42),U(30));teamFind.SetBounds(w-U(184),U(6),U(182),U(30));
                tabsTeam.SetBounds(0,U(44),w,U(42));
                teamInfo.SetBounds(0,U(92),w,U(31));
                int top=U(131),bottom=h-U(85);
                if(overview){
                    int height=Math.Max(U(233),Math.Min(U(325),h-U(304)));
                    top=U(99);
                    activity.SetBounds(0,top,w,height);
                    top+=height+U(10);
                    teamSection.SetBounds(0,top,U(142),U(36));
                    teamInfo.SetBounds(U(150),top,w-U(150),U(36));
                    top+=U(42);bottom=h-U(2);
                }else if(resources){
                    top=U(97);
                    teamSection.SetBounds(0,top,U(134),U(35));
                    teamInfo.SetBounds(U(142),top,w-U(142),U(35));
                    top+=U(39);
                }else if(blank){
                    top=U(117);
                    teamSection.SetBounds(0,U(52),w,U(34));
                    teamInfo.SetBounds(0,U(85),w,U(32));
                }
                if(blank){
                    bool roles=ui.activeId=="local"&&!Yes(TV,"Managed");
                    onboarding.SetBounds(0,U(58),w,U(roles?265:89));
                    LayoutWelcome();top=onboarding.Bottom+U(18);
                }
                addPerson.SetBounds(w-U(110),U(91),U(110),U(34));addPerson.Font=bodyFont;
                if(canEditRows){
                    bottom=h-U(3);teamInfo.Width=w-U(118);
                }
                LayoutTeamActions();
                int heightGrid=Math.Max(U(82),bottom-top);
                if(resources){
                    heightGrid=Math.Max(U(76),Math.Min(heightGrid*41/100,U(212)));
                    int sep=top+heightGrid+U(10);
                    diskTitle.SetBounds(0,sep,w,U(34));
                    disks.SetBounds(0,sep+U(40),w,Math.Max(U(70),bottom-sep-U(40)));
                }
                tg.SetBounds(0,top,w,heightGrid);
                foreach(var grid in new[]{tg,disks}){
                    grid.Font=bodyFont;grid.ColumnHeadersDefaultCellStyle.Font=metaFont;
                    grid.ColumnHeadersHeight=U(35);grid.RowTemplate.Height=U(44);
                }
                emptyTeam.SetBounds(0,top+U(35),w,Math.Max(U(30),heightGrid-U(35)));
                teamDetail.SetBounds(0,h-U(82),w,U(34));
                if(!blank)cmdTeam.SetBounds(0,h-U(43),w,U(41));
                else tg.SetBounds(0,top,w,Math.Max(U(70),h-top-U(6)));
                ArrangeTeamBar(tabsTeam);ArrangeTeamBar(cmdTeam);
            }
            void ApplyTeamFilter(){
                if(Yes(ui.teamData,"Online"))SendTeam("筛选",new Map{{"Owner",ownerFilter},{"Search",teamFind.Text.Trim()}});
            }
            bool SendTeam(string op,Map fields=null){
                var m=fields??new Map();m["Op"]=op;m["Device"]=ui.activeId;
                if(!m.ContainsKey("Version"))m["Version"]=teamVersion;
                m["Rev"]=teamRevision;
                lock(ui.sync){
                    if(ui.teamCommand!=""){status.Text="请等待上一项操作完成";return false;}
                    ui.teamCommand=Data.Encode(m);return true;
                }
            }
            string teamRevision="";
            string[] SelectedKeys(){return tg.SelectedRows.Cast<DataGridViewRow>().OrderBy(r=>r.Index).Select(r=>((Map)r.Tag).Text("Key")).ToArray();}
            void MoveTeam(Map before){
                var keys=SelectedKeys();
                if(keys.Length==0||keys.Contains(before.Text("Key")))return;
                if(MessageBox.Show(this,"移动 "+keys.Length+" 个待办至 "+(before==null?"队尾":"“"+before.Text("Name")+"”之前")+"？\r\n队列将重新估算开始时间。","人工调度",MessageBoxButtons.OKCancel)==DialogResult.OK)
                    SendTeam("排序",new Map{{"Keys",keys},{"Before",before.Text("Key")}});
            }
            void TeamDetail(){
                var r=SelectedTeam;
                if(shownTab==3&&r!=null){
                    string label=r.Text("Status")=="pending"?"前面还有 "+r.Text("Ahead")+" 个模型    ":"";
                    teamDetail.Text=label+r.Text("Name")+(r.Text("ComsolVersion")==""?"":"    COMSOL "+r.Text("ComsolVersion"))+"    "+r.Text("Stage")+"    "+r.Text("Rule")+"    "+Timing(r)+(r.Text("Dof")=="—"?"":"    自由度 "+r.Text("Dof"));
                }else if(TV.Text("Note")!="")teamDetail.Text=TV.Text("Note");
                else if(shownTab==2&&disks.CurrentRow!=null)teamDetail.Text=((Map)disks.CurrentRow.Tag).Text("Info");
                else teamDetail.Text=shownTab==1?"等待时间按已启动作业取平均。成功率只统计已完成或失败的作业。":
                    shownTab==4?r.Text("Detail"):shownTab<0?"在管理电脑上创建团队后，可在计算端选择信任的控制端。":"";
            }
            static string Timing(Map r){
                if(r.Text("Status")!="running"&&r.Text("Status")!="pending")return r.Text("When");
                double sec=Num(r,"Eta");
                if(sec<0||sec>31536000)return "暂无法估算";
                DateTime at=DateTime.Now.AddSeconds(sec);
                string more=Yes(r,"Plus")?" + 导出":"";
                return Math.Ceiling(sec/60)+" min"+more+"  ·  "+at.ToString(at.Date==DateTime.Today?"HH:mm":"MM-dd HH:mm")+more;
            }
            void SelectTeamPage(string name){
                if(teamProgressPage){
                    if(name=="上一页"||name=="下一页"){
                        int i=(int)Num(TV,"Page")+(name=="上一页"?-1:1);
                        if(i>=0&&(i==0||i*80<Num(TV,"Total")))SendTeam("翻页",new Map{{"Page",i}});
                    }else if(name=="恢复隐藏"){teamHidden.Clear();SaveTeamHidden();}
                    else {ownerFilter=name=="我的"?"#mine":"";ApplyTeamFilter();}
                }else {
                    var id=Array.IndexOf(teamTabs,name);
                    if(id<0||id==teamTab)return;
                    accessFocus="";teamTab=id;
                }
                RefreshPage();
            }
            bool teamProgressPage;
            void BindTeam(bool progress){
                if(teamDrag||teamDialog)return;
                if(ui.teamData.Text("Device")!=ui.activeId){
                    teamBuilt="";
                    foreach(Control child in teamPane.Controls)child.Visible=false;
                    return;
                }
                var v=TV;
                bool local=ui.activeId=="local",admin=Yes(v,"Admin"),center=Yes(v,"Center"),blank=v.Text("Name")=="";
                bool controller=Yes(v,"Controller"),online=Yes(ui.teamData,"Online");
                int tab=progress?3:teamTab;
                if(blank)tab=-1;
                else if(controller||!admin&&tab!=3||center&&tab==3||tab>5)tab=0;
                teamProgressPage=progress;
                var devices=ui.teamData.Rows("Devices").ToArray();
                string title=blank?"团队模式":progress?"作业进度":v.Text("Name");
                string role=center?"管理中控":controller?"控制端":local?"计算端":"";
                var oldTitle=teamHeading.Text;
                teamHeading.Text=title+(blank?"":center||controller?"    /    "+role:"    /    "+v.Text("Host"));
                string built=tab+"|"+progress+"|"+ui.activeId+"|"+admin+"|"+center+"|"+controller+"|"+online+"|"+v.Text("Migration")+"|"+scale+"|"+v.Text("Managed")+"|"+v.Text("ServiceReady")+"|"+v.Text("CanBind");
                string navigation=progress?"全部 我的 上一页 下一页 恢复隐藏":blank?"":controller?"团队概览":
                    center?"团队概览 成员与用量 权限管理 计算与存储 操作记录":admin?"团队概览 成员与用量 权限管理 计算与存储 调度中心 操作记录":"团队概览 调度中心";
                bindingRows=true;
                if(teamBuilt!=built){
                    EndRow(false);titleEditing=false;
                    teamPane.SuspendLayout();
                    teamBuilt=built;shownTab=tab;
                    teamFind.Text="";ownerFilter="";
                    gear.Visible=tab==0&&admin&&online;
                    teamHints.SetToolTip(teamRename,center?"修改团队名称":"修改计算端名称");
                    teamHints.SetToolTip(teamHeading,gear.Visible?"双击标题打开设置":"");
                    teamHints.SetToolTip(gear,center?"团队设置":"计算端设置");
                    activity.Visible=tab==0;teamSection.Visible=tab==0||tab==2;
                    onboarding.Visible=blank;teamInfo.Visible=!blank;
                    tg.Visible=!blank||v.Rows("Pairs").Any();
                    teamSearch.Visible=teamFind.Visible=tab>0;
                    tabsTeam.Visible=!blank;
                    canEditRows=online&&admin&&((tab==1&&center)||(tab==5&&Yes(v,"CanBind")));
                    addPerson.Visible=canEditRows&&tab==1;
                    teamDetail.Visible=tab>0&&!canEditRows;
                    disks.Visible=diskTitle.Visible=tab==2;
                    string columns,actions="";
                    switch(tab){
                    case 1:columns="成员|角色|状态|作业数|时长 (h)|核时|等待 (min)|成功率";actions=center?"":"权限管理";break;
                    case 5:columns="计算端|控制端|成员|作业权限|Agent 与更新";break;
                    case 2:
                        columns=(center?"计算端|":"")+"组|逻辑核|物理核|运行中|常规上限|额外加急";
                        actions=center?"":!local?"处理器组 配额":v.Text("Migration")=="confirm"?"保留 删除原件":v.Text("Migration")=="copy"?"暂停复制":"处理器组 目录 配额 定位";
                        TeamColumns(disks,"存储位置|已使用|占比|明细",U(100));break;
                    case 3:columns="顺序|成员|模型|组|状态|自由度|预计时间|调度";
                        actions="加急 撤回 换组 取消 "+(local?"":"下载 ")+"隐藏"+(admin?" 批准 暂停 恢复 置顶 置底":"");break;
                    case 4:columns="时间|操作记录";break;
                    case 0:columns="计算端|状态|运行中|排队|并行占用|"+(center?"COMSOL 版本|今日完成|Hub 版本":"运行 / 上限|今日完成");break;
                    default:columns="已配对的控制端";break;
                    }
                    tg.ShowCellToolTips=!canEditRows;
                    if(canEditRows)columns+="|操作";
                    TeamColumns(tg,columns,U(100));
                    if(canEditRows){
                        if(tab==1){
                            tg.Columns[0].MinimumWidth=U(140);tg.Columns[0].FillWeight=220;
                            tg.Columns[1].MinimumWidth=U(92);tg.Columns[2].MinimumWidth=U(90);
                            foreach(int i in new[]{3,5,7})tg.Columns[i].MinimumWidth=U(60);
                        }
                        var tools=tg.Columns[tg.Columns.Count-1];tools.AutoSizeMode=DataGridViewAutoSizeColumnMode.None;
                        tools.MinimumWidth=U(42);tools.Width=U(tab==1?84:56);tools.Resizable=DataGridViewTriState.False;
                        tools.HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleCenter;
                    }
                    if(tab==4){tg.Columns[0].FillWeight=25;tg.Columns[1].FillWeight=100;}
                    if(tab==0){
                        tg.Columns[4].FillWeight=166;
                        if(center){tg.Columns[5].FillWeight=184;tg.Columns[5].MinimumWidth=U(115);tg.Columns[7].FillWeight=131;}
                    }
                    if(tab==5){
                        tg.Columns[1].FillWeight=180;tg.Columns[3].FillWeight=212;tg.Columns[4].FillWeight=250;
                    }
                    tg.MultiSelect=tab==3;
                    TeamBar(cmdTeam,online?actions:tab==3?"隐藏":"","",TeamAction);
                    cmdTeam.Visible=cmdTeam.Controls.Count>0;
                    LayoutTeam();teamPane.ResumeLayout(false);
                }
                if(oldTitle!=teamHeading.Text)LayoutTeamTitle();
                TeamBar(tabsTeam,navigation,progress?(ownerFilter=="#mine"?"我的":"全部"):blank?"":teamTabs[tab],SelectTeamPage);
                teamRevision=v.Text("Rev");teamVersion=v.Text("Version");
                string connection=!online?"离线快照  "+v.Text("Time")+"    ":"";
                teamSection.Text=blank?"开始协作":tab==2?"处理器组":"计算设备";
                teamInfo.Text=connection+(blank?(local?"在管理电脑上创建团队，计算端通过配对接入。":"此设备尚未接入团队。"):
                    tab==0?"已连接 "+devices.Count(d=>Yes(d,"Online"))+" 台    ·    仅统计在线计算端    ·    双击查看作业进度":
                    tab==1?v.Rows("Members").Count()+" 位成员    ·    "+(center?"双击行内编辑    ·    点击信封邀请成员":"本机累计用量    ·    双击查看设备授权"):
                    tab==5?(Yes(v,"CanBind")?"双击设备行调整授权，权限受设备配对范围限制。":"请在管理中心或计算端本机管理授权。"):
                    tab==2?(center?"在线计算端汇总    ·    双击切换设备":"双击处理器组修改并行数，双击成员用量设置配额"):
                    tab==4?"最近 100 条管理记录":
                    "运行 "+v.Text("Running")+"     排队 "+v.Text("Pending")+"     今日完成 "+v.Text("Today")+"     "+
                    String.Join("      ",v.Rows("Groups").Select(g=>"G"+g.Text("Id")+"   "+g.Text("Busy")+" / "+g.Text("Slots")+(Num(g,"Busy")>Num(g,"Slots")?"  加急并行":""))));
                if(tab==0&&center&&devices.Any(d=>Yes(d,"Online")&&Yes(d,"Limited")))teamInfo.Text="旧版计算端仅支持 24 小时离线授权，请更新计算端。";
                if(Yes(v,"Closing"))teamInfo.Text="正在解散团队，等待计算端联网确认撤权…";
                if(Yes(v,"Dissolved"))teamInfo.Text="团队已解散，请在齿轮中退出团队。";
                else if(tab==0&&local&&Yes(v,"Worker")&&!Yes(v,"RootSelected"))teamInfo.Text="请在齿轮中设置团队根目录，完成后才能接单。";
                string query=teamFind.Text.Trim();
                int count=0,diskCount=0;
                string priorKey=canEditRows?EditorKey(SelectedTeam):"";
                Action<TeamGrid,Map,string[]> add=delegate(TeamGrid grid,Map row,string[] cells){
                    if(query!=""&&(String.Join(" ",cells)+" "+row.Text("When")+" "+row.Text("Created")+" "+row.Text("Status")+" "+v.Text("Host")).IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)return;
                    int n=grid==tg?count++:diskCount++;
                    if(grid.Rows.Count==n)grid.Rows.Add();
                    var target=grid.Rows[n];target.Tag=row;
                    for(int i=0;i<cells.Length;i++)if(!Object.Equals(target.Cells[i].Value,cells[i]))target.Cells[i].Value=cells[i];
                };
                switch(tab){
                case -1:foreach(var r in v.Rows("Pairs"))add(tg,r,new[]{r.Text("Name")});break;
                case 0:
                    var stamp=Data.Encode(new Map{{"devices",devices}});
                    if(activityStamp!=stamp){activityStamp=stamp;activity.Invalidate();}
                    foreach(var r in devices){
                        bool live=Yes(r,"Online");
                        int cap=(int)r.Rows("Groups").Sum(g=>Num(g,"Slots"));
                        int used=(int)r.Rows("Groups").Sum(g=>Math.Min(Num(g,"Busy"),Num(g,"Slots")));
                        var model=new Map(r){{"Total",live?cap:0},{"Used",used}};
                        var overviewRow=new[]{r.Text("Name"),!live?"离线":Yes(r,"Maintenance")?"维护中":"在线",live?r.Text("Running"):"—",live?r.Text("Pending"):"—",
                            used+"/"+cap,center?(r.Text("Solvers")==""?"—":r.Text("Solvers")):live?r.Text("Running")+" / "+cap:"—",live&&r.Text("Today")!=""?r.Text("Today"):"—"};
                        string release=r.Text("Update")!=""?r.Text("Update"):r.Text("Version");
                        add(tg,model,center?overviewRow.Concat(new[]{release==""?"—":release}).ToArray():overviewRow);
                        if(center&&count>0&&tg.Rows[count-1].Tag==model)tg.Rows[count-1].Cells[5].ToolTipText=r.Text("Solvers");
                        if(count>0&&tg.Rows[count-1].Tag==model)tg.Rows[count-1].Cells[0].ToolTipText=r.Text("Name")+"   "+r.Text("Version")+"   "+r.Text("Update");
                    }
                    break;
                case 1:
                    if(addingMember)add(tg,new Map{{"Draft",true}},new string[8]);
                    var usage=v.Rows("Stats").ToLookup(s=>s.Text("Id"));
                    foreach(var r in v.Rows("Members")){
                        var stats=usage[r.Text("Id")];
                        double started=stats.Sum(s=>Num(s,"Started")),done=stats.Sum(s=>Num(s,"Done")),finished=done+stats.Sum(s=>Num(s,"Failed"));
                        add(tg,r,new[]{r.Text("Name"),r.Text("Role"),Yes(r,"Enabled")?"正常":"已停用",stats.Sum(s=>Num(s,"Count")).ToString("N0"),stats.Sum(s=>Num(s,"Hours")).ToString("N1"),
                            stats.Sum(s=>Num(s,"Cores")).ToString("N1"),started==0?"—":(stats.Sum(s=>Num(s,"WaitMinutes"))/started).ToString("N1"),finished==0?"—":(done/finished).ToString("0%")});
                    }break;
                case 2:
                    foreach(var r in v.Rows("Groups")){
                        var fields=new[]{"G"+r.Text("Id"),r.Text("Logical"),r.Text("Physical"),r.Text("Busy"),r.Text("Slots"),r.Text("Extra")};
                        add(tg,r,center?new[]{r.Text("Host")}.Concat(fields).ToArray():fields);
                    }
                    foreach(var r in v.Rows("Storage"))add(disks,r,new[]{r.Text("Name"),(Num(r,"Used")/1073741824).ToString("N2")+" GB",r.Text("Used"),r.Text("Info")});
                    while(disks.Rows.Count>diskCount)disks.Rows.RemoveAt(disks.Rows.Count-1);
                    diskTitle.Text=diskCount==0?"磁盘与成员存储    ·    暂无统计":"磁盘与成员存储";
                    break;
                case 3:foreach(var r in v.Rows("Jobs")){
                    if(teamHidden.Contains(r.Text("Key"))||(ownerFilter=="#mine"?!Yes(r,"Mine"):ownerFilter!=""&&ownerFilter!=r.Text("OwnerId")))continue;
                    add(tg,r,new[]{Num(r,"Position")==0?"—":r.Text("Position"),r.Text("Owner"),r.Text("Name"),Num(r,"Group")<0?"自动":"G"+r.Text("Group"),
                        r.Text("Stage")+(r.Text("Status")=="running"&&Num(r,"Pct")>=0?" "+r.Text("Pct")+"%":""),r.Text("Dof").Split(' ')[0],Timing(r).Replace(" + 导出  ·  ","  ·  "),r.Text("Rule")});
                    if(count>0&&tg.Rows[count-1].Tag==r){
                        var cells=tg.Rows[count-1].Cells;
                        cells[7].Style.ForeColor=Color.FromArgb(160,83,8);
                        cells[7].ToolTipText=r.Text("Reason");
                        cells[5].ToolTipText=r.Text("Dof");
                    }
                }break;
                case 5:
                    foreach(var access in v.Rows("Access").OrderBy(a=>a.Text("Host")).ThenBy(a=>a.Text("Name"))){
                        var person=v.Rows("Members").FirstOrDefault(m=>m.Text("Id")==access.Text("Member"));
                        add(tg,access,new[]{access.Text("Host"),access.Text("Name"),person==null?"未绑定":person.Text("Name")+(Yes(person,"Enabled")?"":"（已停用）"),RightsText(access,false),RightsText(access,true)});
                    }
                    break;
                case 4:if(v.ContainsKey("Log"))foreach(var entry in (System.Collections.IEnumerable)v["Log"]){
                    string s=Convert.ToString(entry);
                    add(tg,new Map{{"Detail",s}},new[]{s.Length>=19?s.Substring(0,19):"",s.Length>=19?s.Substring(19).Trim():s});
                }break;
                }
                while(tg.Rows.Count>count)tg.Rows.RemoveAt(tg.Rows.Count-1);

                if(canEditRows&&count>0){
                    var rows=tg.Rows.Cast<DataGridViewRow>();
                    var same=rows.FirstOrDefault(r=>EditorKey((Map)r.Tag)==priorKey);
                    if(!Editing&&same!=null&&same!=tg.CurrentRow)tg.CurrentCell=same.Cells[0];
                    if(tab==5&&accessFocus!=""&&!Editing&&priorKey=="/"){
                        var row=rows.FirstOrDefault(r=>((Map)r.Tag).Text("Member")==accessFocus)
                            ??rows.FirstOrDefault(r=>((Map)r.Tag).Text("Member")==""&&(((Map)r.Tag).Text("Owner")==""||((Map)r.Tag).Text("Owner")==accessFocus));
                        tg.CurrentCell=row==null?null:row.Cells[0];
                    }
                }
                bindingRows=false;
                TrackEditor();
                if(blank)tg.Visible=count>0;
                emptyTeam.Visible=count==0&&!blank;
                if(count==0)emptyTeam.Text=blank?"请先在设备管理中配对。":tab==5?"暂无可管理的配对，请核对计算端连接及控制端配对。":tab==0||tab==2?"暂无已接入的计算端":"暂无匹配记录";
                TeamDetail();
            }
            void TeamAction(string op){
                var r=SelectedTeam;
                if(op=="接入管理中控"||op=="接入"){
                    if(ui.activeId!="local"){status.Text="请先切换到本机工作站";return;}
                    if(!Yes(TV,"Managed")||!Yes(TV,"ServiceReady")){WorkerGuide();return;}
                    EditTeam("接入");return;
                }
                if(op=="退出团队"){
                    if(MessageBox.Show(this,"清除本机已失效的团队配置？历史文件保留。","退出团队",MessageBoxButtons.OKCancel)==DialogResult.OK)SendTeam(op);
                    return;
                }
                if(op=="接入计算端"){OfferDialog(false,null);return;}
                if(op=="更新全部"){
                    if(MessageBox.Show(this,"向本团队所有在线计算端发送更新请求？各设备将自行检查版本，获授权且空闲后安装并重启。","更新全部计算端",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)==DialogResult.OK)SendTeam(op);
                    return;
                }
                if(op=="权限管理"){GoToAccess();return;}
                if(op=="定位"||op=="配额"){
                    if(disks.CurrentRow==null)return;
                    r=disks.CurrentRow.Tag as Map;
                }
                if(op=="处理器组"&&r==null)return;
                if(op=="定位"){SendTeam(op,new Map{{"Name",r.Text("Name")}});return;}
                if(op=="删除原件"&&MessageBox.Show(this,"仅删除复制后再次校验一致的原文件。继续删除？","保留原文件为默认选择",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                if(op=="删除原件"||op=="保留"||op=="暂停复制"){SendTeam(op);return;}
                if(op=="备份"){
                    using(var d=new SaveFileDialog{Filter="团队数据库|*.db",FileName="Team-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".db"})
                        if(d.ShowDialog(this)==DialogResult.OK)SendTeam(op,new Map{{"Path",d.FileName}});
                    return;
                }
                if(shownTab==3&&op!="换组"){
                    if(r==null)return;
                    if(op=="隐藏"){foreach(var k in SelectedKeys())if(k.Length==32)teamHidden.Add(k);SaveTeamHidden();RefreshPage();return;}
                    if(op=="置顶"||op=="置底"){MoveTeam(op=="置顶"?TV.Rows("Jobs").FirstOrDefault(t=>t.Text("Status")=="pending"&&!SelectedKeys().Contains(t.Text("Key"))):null);return;}
                    if(op=="下载"){if(Yes(r,"Mine"))SendTeam(op,new Map{{"Id",r.Text("Dir")}});return;}
                    if(op=="取消"&&MessageBox.Show(this,"确认取消所选作业？运行中的计算将终止。","取消作业",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                    SendTeam(op,new Map{{"Keys",SelectedKeys()}});return;
                }
                EditTeam(op);
            }
            void EditTeam(string op){
                if(teamDialog)return;
                if(op=="设置"&&Yes(TV,"Center")){TeamPreferences();return;}
                teamDialog=true;
                try{
                    var v=TV;var row=op=="配额"&&disks.CurrentRow!=null?disks.CurrentRow.Tag as Map:SelectedTeam;var m=new Map();
                    var read=new List<Action>();
                    using(var d=new Form{Text=op=="设置"?(Yes(v,"Center")?"团队设置":"计算端设置") : op=="接入"?"接入管理中控":op,FormBorderStyle=FormBorderStyle.FixedDialog,AutoScaleMode=AutoScaleMode.None,StartPosition=FormStartPosition.CenterParent,BackColor=Snow,Font=bodyFont,MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false}){
                        var body=new TeamCanvas{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Snow};
                        var footer=new TeamCanvas{Dock=DockStyle.Bottom,Height=U(58),BackColor=Paper};
                        d.Controls.Add(body);d.Controls.Add(footer);
                        int y=U(18);
                        string group="";
                        var sections=new Dictionary<string,List<Control>>();
                        Action<string,Control> add=delegate(string title,Control input){
                            var label=Caption(title,Navy);label.SetBounds(U(18),y,U(198),U(31));
                            input.SetBounds(U(220),y,U(255),U(31));body.Controls.AddRange(new[]{label,input});
                            if(group!="")sections[group].AddRange(new[]{label,input});
                            y+=U(43);
                        };
                        Action<string,string,string> field=delegate(string key,string title,string value){
                            var input=new TextBox{Text=value,AccessibleName=title,BorderStyle=BorderStyle.None,ForeColor=Navy,BackColor=Paper};
                            add(title,input);input.Left+=U(8);input.Width-=U(16);input.Top+=U(5);
                            body.Paint+=delegate(object sender,PaintEventArgs e){
                                if(!input.Visible)return;
                                var rect=input.Bounds;rect.Inflate(U(8),U(5));DrawSurface(e.Graphics,Paper,rect.X,rect.Y,rect.Width,rect.Height,U(5),input.Focused?Ocean:Stroke);
                            };
                            input.GotFocus+=delegate{body.Invalidate();};input.LostFocus+=delegate{body.Invalidate();};
                            read.Add(()=>m[key]=input.Text.Trim());
                        };
                        Action<string,string,bool> check=delegate(string key,string title,bool value){
                            var input=new TeamToggle{Checked=value,AccessibleName=title};add(title,input);input.Width=U(108);read.Add(()=>m[key]=input.Checked);
                        };
                        Action<string,string,string[],string[],string> choice=delegate(string key,string title,string[] options,string[] values,string current){
                            var box=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,BackColor=Paper,AccessibleName=title};
                            box.Items.AddRange(options);if(values.Length>0)box.SelectedIndex=Math.Max(0,Array.IndexOf(values,current));
                            add(title,box);read.Add(()=>m[key]=box.SelectedIndex<0?"":values[box.SelectedIndex]);
                        };
                        Action<string> section=delegate(string title){
                            group=title;sections[title]=new List<Control>();y=U(68);
                        };
                        var members=v.Rows("Members").Where(o=>o.Text("Role")!="负责人").ToList();
                        var peers=v.Rows("Pairs").ToList();
                        switch(op){
                        case "计算选项":
                            var modes=new[]{"指定设备","团队自动","独占组"};
                            choice("Mode","本次使用",modes,modes,ui.TeamMode);field("Cores","核数，0 为自动",ui.TeamCores.ToString());break;
                        case "创建":
                            DialogNote(body,ref y,"创建团队后本机默认为管理中控");
                            field("Name","团队名称","");field("Owner","管理员姓名",Environment.UserName);break;
                        case "加入团队":
                            DialogNote(body,ref y,"向管理员获取成员邀请。加入后将自动连接在线计算端。");
                            field("Code","成员邀请","");break;
                        case "设置根目录":
                            DialogNote(body,ref y,"新作业使用所选空目录，已有作业继续使用原路径。");
                            RootPicker(body,ref y,read,m);break;
                        case "解散":
                            DialogNote(body,ref y,"不限时授权需等计算端联网撤销。保留配对、文件和历史。");
                            field("Name","输入完整团队名确认","");break;
                        case "更换中心":
                            if(peers.Count==0){MessageBox.Show(this,"请先配对新的管理电脑");return;}
                            choice("Pair","新的管理中心",peers.Select(p=>p.Text("Name")+" · "+p.Text("Id").Substring(0,6)).ToArray(),peers.Select(p=>p.Text("Id")).ToArray(),"");break;
                        case "接入":
                            DialogNote(body,ref y,"先选择空目录，再粘贴中控生成的计算端邀请。");
                            RootPicker(body,ref y,read,m);
                            field("Name","计算端名称",Environment.MachineName);
                            field("Code","计算端邀请","");
                            if(peers.Count>0)choice("Pair","或使用已有配对",new[]{"使用上方邀请"}.Concat(peers.Select(p=>p.Text("Name"))).ToArray(),new[]{""}.Concat(peers.Select(p=>p.Text("Id"))).ToArray(),"");break;
                        case "换组":
                            m["Keys"]=SelectedKeys();choice("Group","处理器组",new[]{"自动"}.Concat(v.Rows("Groups").Select(g=>"G"+g.Text("Id"))).ToArray(),new[]{"-1"}.Concat(v.Rows("Groups").Select(g=>g.Text("Id"))).ToArray(),row.Text("Group"));break;
                        case "处理器组":
                            m["Group"]=row.Text("Id");field("Limit","G"+row.Text("Id")+" 常规并行数",row.Text("Slots"));field("Extra","额外加急位置",row.Text("Extra"));break;
                        case "配额":
                            if(row.Text("Id")==""){MessageBox.Show(this,"请先选择成员用量行");return;}
                            m["Id"]=row.Text("Id");
                            var quota=v.Rows("Quotas").FirstOrDefault(q=>q.Text("Id")==row.Text("Id"));
                            field("GB","提醒配额 GB，0 关闭",quota==null?"0":quota.Text("GB"));
                            field("Warn","提醒阈值 (%)",quota==null?"85":quota.Text("Warn"));break;
                        case "目录":
                            choice("Id","成员",members.Select(a=>a.Text("Name")).ToArray(),members.Select(a=>a.Text("Id")).ToArray(),"");
                            choice("Kind","目录类型",new[]{"成员目录","输入模型","已求解","导出结果"},new[]{"Root","Input","Solved","Output"},"Root");
                            field("Path","新目录（绝对路径）","");check("Migrate","同时复制并校验原文件",false);break;
                        case "设置":
                            m["Host"]=v.Text("Host"); // v5.0.1 requires the unchanged host name.
                            section("设备与可见性");
                            choice("Visibility","可见范围",new[]{"全员可见","隐藏模型名","仅本人"},new[]{"0","1","2"},v.Text("Visibility"));
                            check("Maintenance","暂停接单与启动",Yes(v,"Maintenance"));check("Notify","本人作业结束时提示",Yes(v,"Notify"));
                            section("排队与加急");
                            check("AllowRush","允许加急",Yes(v,"AllowRush"));
                            check("Approval","加急需要审批",Yes(v,"Approval"));
                            field("RushLimit","每人加急上限",v.Text("RushLimit"));field("Burst","连续加急上限",v.Text("Burst"));field("Protect","等待保护（小时）",v.Text("Protect"));
                            section("资源保护");
                            field("Licenses","许可证并发，0 不限",v.Text("Licenses"));field("MinMemoryMB","内存下限 (MB)",v.Text("MinMemoryMB"));field("MinDiskMB","磁盘下限 (MB)",v.Text("MinDiskMB"));break;
                        }
                        if(sections.Count!=0){
                            var categories=new TeamCanvas{BackColor=Paper};
                            categories.SetBounds(U(12),U(10),U(474),U(40));
                            body.Controls.Add(categories);
                            Action<string> show=delegate(string which){
                                body.SuspendLayout();
                                foreach(var part in sections)foreach(var input in part.Value)input.Visible=part.Key==which;
                                foreach(TeamButton button in categories.Controls){
                                    button.Tab=true;button.Selected=button.Text==which;button.Invalidate();
                                }
                                body.ResumeLayout(false);body.Invalidate();
                            };
                            TeamBar(categories,"设备与可见性 排队与加急 资源保护","设备与可见性",show);
                            show("设备与可见性");
                            y=U(68+43*5);
                            if(ui.activeId=="local"){
                                if(!Yes(v,"RootSelected"))DialogLink(body,ref y,"设置根目录","先为本机选择独立空目录",d);
                                else DialogNote(body,ref y,"团队根目录    "+v.Text("Root"));
                                if(Yes(v,"CanLeave"))DialogLink(body,ref y,"退出团队","保留已有作业和文件",d);
                                else DialogLink(body,ref y,"更换中心","仅在迁移管理中控时使用",d);
                            }
                        }
                        d.ClientSize=new Size(U(520),Math.Min(Screen.FromControl(this).WorkingArea.Height-U(90),y+U(68)));
                        var ok=Tool(op=="解散"?"解散团队":op=="设置"?"保存设置":op=="加入团队"?"加入团队":op=="接入"?"连接中控":op=="创建"?"创建团队":"确定",delegate{d.DialogResult=DialogResult.OK;},true);
                        if(op=="解散"){
                            ok.BackColor=ok.FlatAppearance.BorderColor=Color.Firebrick;ok.FlatAppearance.MouseOverBackColor=Color.DarkRed;
                        }
                        var no=Tool("取消",delegate{d.DialogResult=DialogResult.Cancel;});
                        ok.SetBounds(U(387),U(12),U(100),U(34));no.SetBounds(U(274),U(12),U(100),U(34));footer.Controls.AddRange(new Control[]{ok,no});
                        d.AcceptButton=op=="解散"?no:ok;d.CancelButton=no;
                        if(d.ShowDialog(this)!=DialogResult.OK)return;
                        foreach(var readValue in read)readValue();
                        if(op=="解散"&&m.Text("Name")!=v.Text("Name")){MessageBox.Show(this,"团队名不匹配，未解散。");return;}
                        if(op=="更换中心"&&MessageBox.Show(this,"将撤销原中心的管理权限。请确认新电脑已恢复原团队备份并核对配对身份。继续？","更换管理中心",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                        if(op=="计算选项"){
                            int n;if(!Int32.TryParse(m.Text("Cores"),out n)||n<0||n>64){MessageBox.Show(this,"请输入 0–64 的整数");return;}
                            ui.TeamCores=n;ui.TeamMode=m.Text("Mode");teamMode.Text=ui.TeamMode;return;
                        }
                        SendTeam(op,m);
                    }
                } finally {teamDialog=false;}
            }
        }
    }
}
