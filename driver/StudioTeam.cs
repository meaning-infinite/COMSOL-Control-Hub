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
        volatile string workerStatus="";
        public void SetWorkerStatus(string request,string state,string text){workerStatus=request+"|"+state+"|"+text;}
        public void SetTeamOffer(string code){teamOffer=code??"";}
        public string TakeTeam(){lock(sync){var value=teamCommand;teamCommand="";return value;}}
        sealed partial class Window {
            sealed class TeamGrid : DataGridView {
                public int Marker=-1;
                public string EmptyTitle { get;private set; }
                string emptyHint="",emptyIcon="";
                public void Describe(string title,string hint,string icon){
                    if(title==EmptyTitle&&hint==emptyHint&&icon==emptyIcon)return;
                    EmptyTitle=title;emptyHint=hint;emptyIcon=icon;
                    AccessibleDescription=title+" "+hint;
                    Invalidate();
                }
                public TeamGrid(){
                    DoubleBuffered=true;ReadOnly=true;BorderStyle=BorderStyle.None;RowHeadersVisible=false;
                    ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
                    AllowUserToAddRows=AllowUserToDeleteRows=AllowUserToResizeRows=false;
                    BackgroundColor=Snow;GridColor=Stroke;CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
                    EnableHeadersVisualStyles=false;SelectionMode=DataGridViewSelectionMode.FullRowSelect;
                    AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
                    ColumnHeadersDefaultCellStyle.BackColor=Ice;ColumnHeadersDefaultCellStyle.ForeColor=Navy;
                    ColumnHeadersDefaultCellStyle.SelectionBackColor=Ice;ColumnHeadersDefaultCellStyle.SelectionForeColor=Navy;
                    DefaultCellStyle.ForeColor=Navy;DefaultCellStyle.SelectionBackColor=Ice;
                    DefaultCellStyle.SelectionForeColor=Navy;DefaultCellStyle.Padding=new Padding(5,0,4,0);
                    ColumnHeadersDefaultCellStyle.WrapMode=DataGridViewTriState.False;
                }
                protected override void OnPaint(PaintEventArgs e){
                    base.OnPaint(e);
                    if(Rows.Count==0){
                        int top=ColumnHeadersVisible?ColumnHeadersHeight:0;
                        var area=new Rectangle(0,top,ClientSize.Width,ClientSize.Height-top);
                        EmptyState.PaintMessage(e.Graphics,area,Font,EmptyTitle,emptyHint,emptyIcon);
                    }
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
            const int OverviewTab=0,MembersTab=1,ResourcesTab=2,ScheduleTab=3,AccessTab=4;
            static readonly string[] teamTabs={"团队概览","成员用量","算力存储","调度中心","权限管理"};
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
                teamPane.Controls.AddRange(new Control[]{clearSearch,storageTools,teamMetrics});
                teamMetrics.Paint+=PaintTeamMetrics;
                clearSearch.Click+=delegate{teamFind.Clear();teamFind.Focus();};
                teamHints.SetToolTip(clearSearch,"清除搜索 (Esc)");
                teamFind.TextChanged+=delegate{if(bindingRows)return;if(shownTab==ScheduleTab&&teamFind.Text=="")ApplyTeamFilter();RefreshPage();};
                teamFind.KeyDown+=delegate(object sender,KeyEventArgs e){
                    if(e.KeyCode==Keys.Escape){teamFind.Clear();e.SuppressKeyPress=true;}
                    if(shownTab==ScheduleTab&&e.KeyCode==Keys.Enter){ApplyTeamFilter();e.SuppressKeyPress=true;}
                };
                teamFind.AccessibleName="按设备、姓名、日期、状态或模型搜索";
                teamDetail.BackColor=Snow;teamDetail.Padding=new Padding(10,0,4,0);
                tg.SelectionChanged+=delegate{TeamDetail();};
                tg.CellClick+=delegate(object s,DataGridViewCellEventArgs e){
                    if(shownTab==ScheduleTab&&e.ColumnIndex==1&&e.RowIndex>=0){string who=((Map)tg.Rows[e.RowIndex].Tag).Text("OwnerId");ownerFilter=ownerFilter==who?"":who;ApplyTeamFilter();RefreshPage();}
                };
                InitBoard();
                tg.AllowDrop=true;
                tg.MouseDown+=delegate(object s,MouseEventArgs e){
                    dragAt=e.Button==MouseButtons.Left&&tg.HitTest(e.X,e.Y).Type==DataGridViewHitTestType.Cell?(Point?)e.Location:null;
                };
                tg.MouseUp+=delegate{dragAt=null;};
                tg.MouseMove+=delegate(object s,MouseEventArgs e){
                    if(shownTab!=ScheduleTab||e.Button!=MouseButtons.Left||teamDrag||!Yes(TV,"Admin")||!dragAt.HasValue||Math.Abs(e.Y-dragAt.Value.Y)<6||SelectedTeam.Text("Status")!="pending")return;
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
                if(shownTab==OverviewTab){
                    if(item.Text("Id")=="local"||item.Text("Id")==ui.activeId)Navigate(1);
                    else if(item.Text("Id")!=""){
                        SwitchTarget(item.Text("Id"));
                        if(openingId==item.Text("Id"))returnPage=1;
                    }
                    return;
                }
                if(!Yes(TV,"Admin")||!Yes(ui.teamData,"Online"))return;
                if(shownTab==MembersTab&&!Yes(TV,"Center")){GoToAccess();return;}
                if(shownTab==AccessTab&&PendingMember(item)){
                    if(RowTools(grid,item).Contains("邀请"))RunTool(grid,item,"邀请");
                    return;
                }
                if(shownTab==MembersTab||shownTab==AccessTab){
                    BeginRow(false);
                }
                if(shownTab==ResourcesTab){
                    if(item.Text("Device")!=""){SwitchTarget(item.Text("Device"));return;}
                    if(Yes(TV,"Center"))return;
                    string op=RowTools(grid,item).FirstOrDefault();
                    if(op!=null)RunTool(grid,item,op);
                }
            }
            void PaintTeamCell(object sender,DataGridViewCellPaintingEventArgs e){
                var grid=(TeamGrid)sender;
                if(e.RowIndex<0){
                    if(e.ColumnIndex<0&&grid==tg&&shownTab==MembersTab){
                        using(var brush=new SolidBrush(MutedFill))e.Graphics.FillRectangle(brush,e.CellBounds);
                        TextRenderer.DrawText(e.Graphics,"序号",metaFont,e.CellBounds,Slate,
                            TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
                        e.Handled=true;
                    }
                    return;
                }
                if(e.ColumnIndex<0){
                    if(grid==tg&&shownTab==MembersTab){
                        using(var brush=new SolidBrush(grid.Rows[e.RowIndex].Selected?Ice:Snow))
                            e.Graphics.FillRectangle(brush,e.CellBounds);
                        TextRenderer.DrawText(e.Graphics,Convert.ToString(e.Value),metaFont,e.CellBounds,Slate,
                            TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
                        e.Handled=true;
                    }
                    return;
                }
                var r=grid.Rows[e.RowIndex].Tag as Map;
                if(r==null)return;
                if(grid.Columns[e.ColumnIndex].Name=="actions"){
                    PaintTools(grid,r,e);return;
                }
                if(grid==tg&&shownTab==MembersTab&&e.ColumnIndex==2){
                    e.PaintBackground(e.CellBounds,true);
                    var b=e.CellBounds;
                    var tone=!Yes(r,"Enabled")?Slate:Convert.ToString(e.Value)=="已接入"?Jade:Warning;
                    int h=U(24),w=Math.Min(U(62),b.Width-U(8));
                    DrawSurface(e.Graphics,Color.FromArgb(24,tone),b.Left+U(6),b.Top+(b.Height-h)/2,w,h,h/2,Color.Empty);
                    TextRenderer.DrawText(e.Graphics,Convert.ToString(e.Value),metaFont,
                        new Rectangle(b.Left+U(6),b.Top,w,b.Height),tone,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                    e.Handled=true;return;
                }
                if(grid==tg&&shownTab==ScheduleTab&&e.ColumnIndex==7)e.CellStyle.ForeColor=Warning;
                var box=e.CellBounds;
                var g=e.Graphics;
                if((grid==disks&&e.ColumnIndex==2)||(grid==tg&&shownTab==OverviewTab&&e.ColumnIndex==4)){
                    double den=Num(r,"Total"),n=Num(r,"Used"),f=den>0?Math.Min(1,n/den):0;
                    e.PaintBackground(box,true);
                    int end=box.Right-U(57),x=box.Left+U(10),y=box.Top+box.Height/2;
                    if(end>x&&den>0){
                        using(var b=new SolidBrush(Stroke))g.FillRectangle(b,x,y-U(3),end-x,U(6));
                        if(f>0)using(var b=new SolidBrush(f>.9&&grid==disks?Warning:Jade))g.FillRectangle(b,x,y-U(3),(int)((end-x)*f),U(6));
                    }
                    WriteLine(g,den>0?f.ToString("0%"):"—",metaFont,Navy,new Rectangle(end,box.Top,U(48),box.Height),true);
                    e.Handled=true;
                }else if(grid==tg&&e.ColumnIndex==0&&(shownTab==OverviewTab||shownTab==MembersTab)){
                    e.PaintBackground(box,true);
                    int x=box.Left+U(12),mid=box.Top+box.Height/2;
                    if(shownTab==MembersTab){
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
                InitTeamHistory();
                teamPane.Controls.AddRange(new Control[]{connectNode,updateNodes,workerHelp,teamGuide});
                teamGuide.Click+=delegate{ShowTeamGuide();};
                teamHints.SetToolTip(teamGuide,"校园网接入、校外组网与自动选路");
                connectNode.Click+=delegate{TeamAction(connectNode.Text);};
                updateNodes.Click+=delegate{TeamAction("更新全部");};
                teamHints.SetToolTip(connectNode,"为新计算端生成一次性邀请");
                teamHints.SetToolTip(updateNodes,"请在线计算端检查版本，在空闲时安装更新");
                gear.Click+=delegate{EditTeam("设置");};
                teamHeading.DoubleClick+=delegate{if(gear.Visible)EditTeam("设置");};
                teamHints.SetToolTip(teamHeading,"");
                InitWelcome();
                teamPane.Controls.Add(onboarding);
                teamHints.SetToolTip(gear,"团队设置");
                activity.Paint+=PaintActivity;
                tabsTeam.Paint+=delegate(object s,PaintEventArgs e){using(var p=new Pen(Stroke))e.Graphics.DrawLine(p,0,tabsTeam.Height-1,tabsTeam.Width,tabsTeam.Height-1);};
                teamPane.Controls.AddRange(new Control[]{gear,activity,teamSection,disks,diskTitle,emptyTeam});
                emptyTeam.BringToFront();
                foreach(var grid in new[]{tg,disks}){
                    InitRowTools(grid);
                    grid.CellDoubleClick+=delegate(object s,DataGridViewCellEventArgs e){
                        if(e.RowIndex>=0&&e.ColumnIndex>=0&&grid.Columns[e.ColumnIndex].Name!="actions")TeamOpenRow(grid);
                    };
                    grid.KeyDown+=delegate(object s,KeyEventArgs e){
                        if(e.KeyCode!=Keys.Enter||grid.CurrentCell==null)return;
                        e.Handled=e.SuppressKeyPress=true;
                        if(grid.CurrentCell.OwningColumn.Name=="actions"){
                            var row=grid.CurrentRow.Tag as Map;
                            var tools=RowTools(grid,row);
                            if(tools.Length==1)RunTool(grid,row,tools[0]);
                            else if(tools.Length>1)grid.ContextMenuStrip.Show(grid,grid.GetCellDisplayRectangle(grid.CurrentCell.ColumnIndex,grid.CurrentCell.RowIndex,true).Location);
                        }else TeamOpenRow(grid);
                    };
                    grid.CellPainting+=PaintTeamCell;
                    grid.ColumnHeadersDefaultCellStyle.BackColor=grid.ColumnHeadersDefaultCellStyle.SelectionBackColor=MutedFill;
                    grid.ColumnHeadersDefaultCellStyle.ForeColor=Slate;
                }
                teamPane.Disposed+=delegate{teamHints.Dispose();};
            }
            void LayoutTeam(){
                int w=teamPane.Width,h=teamPane.Height;
                if(w<100||h<100)return;
                bool overview=shownTab==OverviewTab,resources=shownTab==ResourcesTab,blank=shownTab<0;
                teamHeading.Font=headingFont;teamSearch.Font=teamInfo.Font=teamDetail.Font=metaFont;
                teamSection.Font=diskTitle.Font=sectionFont;teamFind.Font=clearSearch.Font=emptyTeam.Font=bodyFont;
                LayoutTeamTitle();
                teamSearch.SetBounds(w-U(228),U(4),U(42),U(30));teamFind.SetBounds(w-U(184),U(6),U(150),U(30));clearSearch.SetBounds(w-U(32),U(3),U(32),U(32));
                tabsTeam.SetBounds(0,U(44),w,U(42));
                teamInfo.SetBounds(0,U(92),w,U(31));
                int top=U(127),bottom=shownTab==ScheduleTab?h-U(85):h-U(3);
                bool summary=shownTab==MembersTab||shownTab==AccessTab;
                teamMetrics.Visible=summary;
                if(summary){
                    teamMetrics.SetBounds(0,U(96),w,U(68));
                    teamInfo.Top=teamMetrics.Bottom+U(6);
                    top=teamInfo.Bottom+U(6);
                }
                if(overview){
                    int height=Math.Max(U(233),Math.Min(U(325),h-U(304)));
                    if(showHistory)height=historyExpanded?U(82):Math.Max(U(224),Math.Min(U(294),h-U(423)));
                    top=U(99);
                    activity.SetBounds(0,top,w,height);
                    top+=height+U(10);
                    teamSection.SetBounds(0,top,U(142),U(36));
                    teamInfo.SetBounds(U(150),top,w-U(150),U(36));
                    top+=U(42);
                    if(showHistory)bottom=h-U(historyExpanded?204:94);
                    else bottom=h-U(2);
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
                addPerson.SetBounds(w-U(114),teamInfo.Top-U(2),U(114),U(34));addPerson.Font=bodyFont;
                if(shownTab==MembersTab&&canEditRows){
                    teamInfo.Width=w-U(118);
                }
                LayoutTeamActions();
                int heightGrid=Math.Max(U(82),bottom-top);
                if(resources){
                    heightGrid=Math.Max(U(78),Math.Min(heightGrid*45/100,U(36+TeamRowHeight*Math.Max(1,tg.Rows.Count))));
                    int sep=top+heightGrid+U(10);
                    diskTitle.SetBounds(0,sep,w-U(224),U(34));
                    storageTools.SetBounds(w-U(222),sep,U(222),U(34));
                    ArrangeTeamBar(storageTools);
                    disks.SetBounds(0,sep+U(40),w,Math.Max(U(70),bottom-sep-U(40)));
                }
                if(summary||resources||overview){
                    heightGrid=GridHeight(tg,heightGrid);
                    if(resources)disks.Height=GridHeight(disks,disks.Height);
                }
                tg.SetBounds(0,top,w,heightGrid);
                if(overview&&showHistory)LayoutTeamHistory(w,h);
                foreach(var grid in new[]{tg,disks}){
                    grid.Font=bodyFont;grid.ColumnHeadersDefaultCellStyle.Font=metaFont;
                    grid.ColumnHeadersHeight=U(35);grid.RowTemplate.Height=U(TeamRowHeight);
                }
                teamDetail.SetBounds(0,h-U(82),w,U(34));
                if(!blank)cmdTeam.SetBounds(0,h-U(43),w,U(41));
                else tg.SetBounds(0,top,w,Math.Max(U(70),h-top-U(6)));
                ArrangeTeamBar(tabsTeam);ArrangeTeamBar(cmdTeam);
            }
            void ApplyTeamFilter(){
                if(Yes(ui.teamData,"Online"))SendTeam("筛选",new Map{{"Owner",ownerFilter},{"Search",teamFind.Text.Trim()}});
            }
            string copiedOffer="";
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
                if(Prompt(this,"移动 "+keys.Length+" 个待办至 "+(before==null?"队尾":"“"+before.Text("Name")+"”之前")+"？\r\n队列将重新估算开始时间。","人工调度",MessageBoxButtons.OKCancel)==DialogResult.OK)
                    SendTeam("排序",new Map{{"Keys",keys},{"Before",before.Text("Key")}});
            }
            void TeamDetail(){
                var r=SelectedTeam;
                if(shownTab==ScheduleTab&&r!=null){
                    string label=r.Text("Status")=="pending"?"前面还有 "+r.Text("Ahead")+" 个模型    ":"";
                    teamDetail.Text=label+r.Text("Name")+(r.Text("ComsolVersion")==""?"":"    COMSOL "+r.Text("ComsolVersion"))+"    "+r.Text("Stage")+"    "+r.Text("Rule")+"    "+Timing(r)+(r.Text("Dof")=="—"?"":"    自由度 "+r.Text("Dof"));
                }else if(TV.Text("Note")!="")teamDetail.Text=TV.Text("Note");
                else teamDetail.Text="";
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
                    emptyTeam.Bounds=teamPane.ClientRectangle;
                    emptyTeam.Describe("正在读取团队信息","等待目标设备返回团队状态。");
                    emptyTeam.Visible=true;
                    return;
                }
                emptyTeam.Visible=false;
                var v=TV;
                bool local=ui.activeId=="local",admin=Yes(v,"Admin"),center=Yes(v,"Center"),blank=v.Text("Name")=="";
                bool controller=Yes(v,"Controller"),online=Yes(ui.teamData,"Online");
                int tab=progress?ScheduleTab:teamTab;
                if(blank)tab=-1;
                else if(controller||!admin&&tab!=ScheduleTab||center&&tab==ScheduleTab||tab>=teamTabs.Length)tab=OverviewTab;
                teamProgressPage=progress;
                var devices=ui.teamData.Rows("Devices").ToArray();
                string title=blank?"团队模式":progress?"作业进度":v.Text("Name");
                string role=(local?"本机":"远端")+" · "+(center?"管理中控":controller?"成员控制端":"计算端");
                var oldTitle=teamHeading.Text;
                teamHeading.Text=blank?title:role+"    /    "+title+(!center&&!controller?" · "+v.Text("Host"):"");
                string built=tab+"|"+progress+"|"+ui.activeId+"|"+admin+"|"+center+"|"+controller+"|"+online+"|"+v.Text("Migration")+"|"+scale+"|"+v.Text("Managed")+"|"+v.Text("ServiceReady")+"|"+v.Text("CanBind");
                string navigation=progress?"全部 我的 上一页 下一页 恢复隐藏":blank?"":String.Join(" ",
                    new[]{OverviewTab,MembersTab,AccessTab,ResourcesTab,ScheduleTab}.Where(i=>i==OverviewTab||!controller&&(i==ScheduleTab?!center:admin)).Select(i=>teamTabs[i]));
                bindingRows=true;
                bool showLog=tab==OverviewTab&&admin&&!controller;
                if(teamBuilt!=built){
                    showHistory=showLog;historyExpanded=false;
                    historyTitle.Visible=historyToggle.Visible=historyGrid.Visible=showHistory;
                    historyFind.Visible=false;
                    historyFind.Clear();historySource=null;
                    historyGrid.Rows.Clear();
                    EndRow(false);titleEditing=false;metricValues=new string[0];
                    teamPane.SuspendLayout();
                    teamBuilt=built;shownTab=tab;
                    teamFind.Text="";ownerFilter="";
                    gear.Visible=tab==OverviewTab&&admin&&online;
                    teamHints.SetToolTip(teamRename,center?"修改团队名称":"修改计算端名称");
                    teamHints.SetToolTip(teamHeading,gear.Visible?"双击标题打开设置":"");
                    teamHints.SetToolTip(gear,center?"团队设置":"计算端设置");
                    activity.Visible=tab==OverviewTab;teamSection.Visible=tab==OverviewTab||tab==ResourcesTab;
                    onboarding.Visible=blank;teamInfo.Visible=!blank;
                    tg.Visible=!blank||v.Rows("Pairs").Any();
                    teamSearch.Visible=teamFind.Visible=tab>0;
                    tabsTeam.Visible=!blank;
                    canEditRows=online&&admin&&((tab==MembersTab&&center)||(tab==AccessTab&&(Yes(v,"CanBind")||Yes(v,"SelfAgent"))));
                    addPerson.Visible=canEditRows&&tab==MembersTab;
                    teamDetail.Visible=tab==ScheduleTab;
                    storageTools.Visible=tab==ResourcesTab&&!center&&local&&CanManage;
                    TeamBar(storageTools,tab==ResourcesTab&&!center&&local&&CanManage?(v.Text("Migration")=="confirm"?"保留 删除原件":v.Text("Migration")=="copy"?"暂停复制":"目录"):"","",TeamAction);
                    tg.RowHeadersVisible=tab==MembersTab;
                    if(tab==MembersTab){
                        tg.RowHeadersWidthSizeMode=DataGridViewRowHeadersWidthSizeMode.DisableResizing;
                        tg.RowHeadersWidth=U(44);
                        tg.TopLeftHeaderCell.Value="序号";
                        tg.RowHeadersDefaultCellStyle.Font=metaFont;
                    }else tg.TopLeftHeaderCell.Value=null;
                    disks.Visible=diskTitle.Visible=tab==ResourcesTab;
                    string columns,actions="";
                    switch(tab){
                    case MembersTab:columns="成员|角色|状态|作业数|时长/h|核时|等待/分|成功率";break;
                    case AccessTab:columns="计算端|控制端|成员|作业权限|Agent 与更新";break;
                    case ResourcesTab:
                        columns=(center?"计算端|":"")+"组|逻辑核|物理核|运行中|常规上限|额外加急";
                        TeamColumns(disks,"存储位置|已使用|占比|明细",U(100));
                        if(CanManage)AddTools(disks,center||!local?68:150);
                        break;
                    case ScheduleTab:columns="顺序|成员|模型|组|状态|自由度|预计时间|调度";
                        actions="加急 撤回 换组 取消 "+(local?"":"下载 ")+"隐藏"+(admin?" 批准 暂停 恢复 置顶 置底":"");break;
                    case OverviewTab:columns="计算端|状态|运行中|排队|并行占用|"+(center?"COMSOL 版本|今日完成|Hub 版本":"运行 / 上限|今日完成");break;
                    default:columns="已配对的控制端";break;
                    }
                    tg.ShowCellToolTips=!canEditRows;
                    TeamColumns(tg,columns,U(100));
                    if(tab==MembersTab){
                        int[] min={126,86,84,56,68,55,78,60};
                        for(int i=0;i<min.Length;i++)tg.Columns[i].MinimumWidth=U(min[i]);
                        tg.Columns[0].FillWeight=195;
                        if(CanManage)AddTools(tg,center?138:64);
                    }
                    if(tab==ResourcesTab&&CanManage)AddTools(tg,center?68:90);
                    if(tab==AccessTab&&canEditRows)AddTools(tg,72);
                    if(tab==OverviewTab){
                        tg.Columns[4].FillWeight=166;
                        if(center){tg.Columns[5].FillWeight=184;tg.Columns[5].MinimumWidth=U(115);tg.Columns[7].FillWeight=131;}
                    }
                    if(tab==AccessTab){
                        tg.Columns[1].FillWeight=180;tg.Columns[3].FillWeight=212;tg.Columns[4].FillWeight=250;
                    }
                    tg.MultiSelect=tab==ScheduleTab;
                    TeamBar(cmdTeam,online?actions:tab==ScheduleTab?"隐藏":"","",TeamAction);
                    cmdTeam.Visible=cmdTeam.Controls.Count>0;
                    LayoutTeam();teamPane.ResumeLayout(false);
                }
                if(showHistory)BindTeamHistory(v);
                if(oldTitle!=teamHeading.Text)LayoutTeamTitle();
                TeamBar(tabsTeam,navigation,progress?(ownerFilter=="#mine"?"我的":"全部"):blank?"":teamTabs[tab],SelectTeamPage);
                teamRevision=v.Text("Rev");teamVersion=v.Text("Version");
                string connection=!online?"离线快照  "+v.Text("Time")+"    ":"";
                teamSection.Text=blank?"开始协作":tab==ResourcesTab?"处理器组":"计算设备";
                teamInfo.Text=connection+(blank?(local?"在管理电脑上创建团队，计算端通过配对接入。":"此设备尚未接入团队。"):
                    tab==OverviewTab?(center?"已接入成员 "+JoinedCount(v)+"    ·    ":"")+"在线计算端 "+devices.Count(d=>Yes(d,"Online"))+" 台    ·    双击查看作业进度":
                    tab==MembersTab?TeamPeople(v).Count()+" 位成员    ·    "+(center?"双击编辑成员    ·    等待时间按已启动作业计算":"本机累计用量    ·    双击查看设备授权"):
                    tab==AccessTab?"":
                    tab==ResourcesTab?(center?"在线计算端汇总    ·    双击切换设备":"按组调整并行数，按成员设置存储配额"):
                    "运行 "+v.Text("Running")+"     排队 "+v.Text("Pending")+"     今日完成 "+v.Text("Today")+"     "+
                    String.Join("      ",v.Rows("Groups").Select(g=>"G"+g.Text("Id")+"   "+g.Text("Busy")+" / "+g.Text("Slots")+(Num(g,"Busy")>Num(g,"Slots")?"  加急并行":""))));
                if(tab==OverviewTab&&center&&devices.Any(d=>Yes(d,"Online")&&Yes(d,"Limited")))teamInfo.Text="旧版计算端仅支持 24 小时离线授权，请更新计算端。";
                if(Yes(v,"Closing"))teamInfo.Text="正在解散团队，等待计算端联网确认撤权…";
                if(Yes(v,"Dissolved"))teamInfo.Text="团队已解散，请在齿轮中退出团队。";
                else if(tab==OverviewTab&&local&&Yes(v,"RootSelected")&&!Yes(v,"Bound"))teamInfo.Text="已配对，等待管理中控同步授权。";
                else if(tab==OverviewTab&&local&&Yes(v,"Worker")&&!Yes(v,"RootSelected"))teamInfo.Text="请在齿轮中设置团队根目录，完成后才能接单。";
                string query=teamFind.Text.Trim();
                clearSearch.Visible=tab>0&&query!="";
                int previousCount=tg.Rows.Count,previousDisks=disks.Rows.Count;
                int count=0,diskCount=0;
                string priorKey=canEditRows?EditorKey(SelectedTeam):"";
                Action<TeamGrid,Map,string[]> add=delegate(TeamGrid grid,Map row,string[] cells){
                    if(query!=""&&(String.Join(" ",cells)+" "+row.Text("When")+" "+row.Text("Created")+" "+row.Text("Status")+" "+v.Text("Host")).IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)return;
                    int n=grid==tg?count++:diskCount++;
                    if(grid.Rows.Count==n)grid.Rows.Add();
                    var target=grid.Rows[n];target.Tag=row;
                    if(tab==MembersTab){
                        string number=Yes(row,"Draft")?"+":(n+(addingMember?0:1)).ToString();
                        if(!Object.Equals(target.HeaderCell.Value,number))target.HeaderCell.Value=number;
                    }
                    if(grid==disks)target.Cells[3].ToolTipText=row.Text("Info");
                    if(grid.Columns.Contains("actions")){
                        string tools=String.Join("  ",RowTools(grid,row));
                        if(!Object.Equals(target.Cells["actions"].Value,tools))target.Cells["actions"].Value=tools;
                    }
                    for(int i=0;i<cells.Length;i++)if(!Object.Equals(target.Cells[i].Value,cells[i]))target.Cells[i].Value=cells[i];
                };
                switch(tab){
                case -1:foreach(var r in v.Rows("Pairs"))add(tg,r,new[]{r.Text("Name")});break;
                case OverviewTab:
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
                case MembersTab:
                    if(addingMember)add(tg,new Map{{"Draft",true}},new string[8]);
                    var usage=v.Rows("Stats").ToLookup(s=>s.Text("Id"));
                    var joined=JoinedMembers(v);
                    foreach(var r in TeamPeople(v)){
                        var stats=usage[r.Text("Id")];
                        double started=stats.Sum(s=>Num(s,"Started")),done=stats.Sum(s=>Num(s,"Done")),finished=done+stats.Sum(s=>Num(s,"Failed"));
                        string state=!Yes(r,"Enabled")?"已停用":joined.Contains(r.Text("Id"))?"已接入":"待接入";
                        add(tg,r,new[]{r.Text("Name"),IsOwner(v,r)?"所有者":r.Text("Role"),state,stats.Sum(s=>Num(s,"Count")).ToString("N0"),stats.Sum(s=>Num(s,"Hours")).ToString("N1"),
                            stats.Sum(s=>Num(s,"Cores")).ToString("N1"),started==0?"—":(stats.Sum(s=>Num(s,"WaitMinutes"))/started).ToString("N1"),finished==0?"—":(done/finished).ToString("0%")});
                    }break;
                case ResourcesTab:
                    foreach(var r in v.Rows("Groups")){
                        var fields=new[]{"G"+r.Text("Id"),r.Text("Logical"),r.Text("Physical"),r.Text("Busy"),r.Text("Slots"),r.Text("Extra")};
                        add(tg,r,center?new[]{r.Text("Host")}.Concat(fields).ToArray():fields);
                    }
                    foreach(var r in v.Rows("Storage"))add(disks,r,new[]{r.Text("Name"),(Num(r,"Used")/1073741824).ToString("N2")+" GB",r.Text("Used"),r.Text("Info")});
                    while(disks.Rows.Count>diskCount)disks.Rows.RemoveAt(disks.Rows.Count-1);
                    diskTitle.Text="磁盘与成员存储";
                    break;
                case ScheduleTab:foreach(var r in v.Rows("Jobs")){
                    if(teamHidden.Contains(r.Text("Key"))||(ownerFilter=="#mine"?!Yes(r,"Mine"):ownerFilter!=""&&ownerFilter!=r.Text("OwnerId")))continue;
                    add(tg,r,new[]{Num(r,"Position")==0?"—":r.Text("Position"),r.Text("Owner"),r.Text("Name"),Num(r,"Group")<0?"自动":"G"+r.Text("Group"),
                        r.Text("Stage")+(r.Text("Status")=="running"&&Num(r,"Pct")>=0?" "+r.Text("Pct")+"%":""),r.Text("Dof").Split(' ')[0],Timing(r).Replace(" + 导出  ·  ","  ·  "),r.Text("Rule")});
                    if(count>0&&tg.Rows[count-1].Tag==r){
                        var cells=tg.Rows[count-1].Cells;
                        cells[7].ToolTipText=r.Text("Reason");
                        cells[5].ToolTipText=r.Text("Dof");
                    }
                }break;
                case AccessTab:BindAccess(v,add);break;
                }
                while(tg.Rows.Count>count)tg.Rows.RemoveAt(tg.Rows.Count-1);

                if(canEditRows&&count>0){
                    var rows=tg.Rows.Cast<DataGridViewRow>();
                    var same=rows.FirstOrDefault(r=>EditorKey((Map)r.Tag)==priorKey);
                    if(!Editing&&same!=null&&same!=tg.CurrentRow)tg.CurrentCell=same.Cells[0];
                    if(tab==AccessTab&&accessFocus!=""&&!Editing&&priorKey=="/"){
                        var row=rows.FirstOrDefault(r=>((Map)r.Tag).Text("Member")==accessFocus)
                            ??rows.FirstOrDefault(r=>!PendingMember((Map)r.Tag)&&((Map)r.Tag).Text("Member")==""&&(((Map)r.Tag).Text("Owner")==""||((Map)r.Tag).Text("Owner")==accessFocus));
                        if(row==null)row=rows.FirstOrDefault(r=>((Map)r.Tag).Text("PendingMember")==accessFocus);
                        if(row!=null)tg.CurrentCell=row.Cells[0];
                    }
                }
                bindingRows=false;
                TrackEditor();
                if(blank)tg.Visible=count>0;
                if(tab==ResourcesTab){
                    if(v.Text("Note")!="")teamInfo.Text=v.Text("Note");
                    storageTools.Visible=local&&!center&&CanManage&&(v.Text("Migration")!=""||!v.Rows("Storage").Any(r=>r.Text("Id")!=""));
                }
                if(previousCount!=count||previousDisks!=diskCount||lastEditorRow!=editingRow){
                    lastEditorRow=editingRow;
                    LayoutTeam();
                }
                if(tab==MembersTab)UpdateUsage(v);
                ShowTeamEmpty(tab,count,diskCount,query);
                TeamDetail();
            }
            void TeamAction(string op){
                var r=SelectedTeam;
                if(op=="接入管理中控"||op=="接入"){
                    if(ui.activeId!="local"){status.Text="请先切换到本机工作站";return;}
                    ConnectWorker();return;
                }
                if(op=="退出团队"){
                    if(Prompt(this,"清除本机已失效的团队配置？历史文件保留。","退出团队",MessageBoxButtons.OKCancel)==DialogResult.OK)SendTeam(op);
                    return;
                }
                if(op=="接入计算端"){OfferDialog(false,null);return;}
                if(op=="更新全部"){
                    if(Prompt(this,"向本团队所有在线计算端发送更新请求？各设备将自行检查版本，获授权且空闲后安装并重启。","更新全部计算端",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)==DialogResult.OK)SendTeam(op);
                    return;
                }
                if(op=="定位"||op=="配额"){
                    if(disks.CurrentRow==null)return;
                    r=disks.CurrentRow.Tag as Map;
                }
                if(op=="处理器组"&&r==null)return;
                if(op=="定位"){SendTeam(op,new Map{{"Name",r.Text("Name")}});return;}
                if(op=="删除原件"&&Prompt(this,"仅删除复制后再次校验一致的原文件。继续删除？","保留原文件为默认选择",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                if(op=="删除原件"||op=="保留"||op=="暂停复制"){SendTeam(op);return;}
                if(op=="备份"){
                    using(var d=new SaveFileDialog{Filter="团队数据库|*.db",FileName="Team-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".db"})
                        if(d.ShowDialog(this)==DialogResult.OK)SendTeam(op,new Map{{"Path",d.FileName}});
                    return;
                }
                if(shownTab==ScheduleTab&&op!="换组"){
                    if(r==null)return;
                    if(op=="隐藏"){foreach(var k in SelectedKeys())if(k.Length==32)teamHidden.Add(k);SaveTeamHidden();RefreshPage();return;}
                    if(op=="置顶"||op=="置底"){MoveTeam(op=="置顶"?TV.Rows("Jobs").FirstOrDefault(t=>t.Text("Status")=="pending"&&!SelectedKeys().Contains(t.Text("Key"))):null);return;}
                    if(op=="下载"){if(Yes(r,"Mine"))SendTeam(op,new Map{{"Id",r.Text("Dir")}});return;}
                    if(op=="取消"&&Prompt(this,"确认取消所选作业？运行中的计算将终止。","取消作业",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                    SendTeam(op,new Map{{"Keys",SelectedKeys()}});return;
                }
                EditTeam(op);
            }
            void EditTeam(string op){
                if(teamDialog)return;
                if(op=="设置"&&Yes(TV,"Center")){TeamPreferences();return;}
                teamDialog=true;
                try{
                    var v=TV;var row=(op=="配额"||op=="目录")&&disks.CurrentRow!=null?disks.CurrentRow.Tag as Map:SelectedTeam;var m=new Map();
                    var read=new List<Action>();
                    using(var d=new StudioDialog{Text=op=="设置"?(Yes(v,"Center")?"团队设置":"计算端设置") : op,FormBorderStyle=FormBorderStyle.FixedDialog,AutoScaleMode=AutoScaleMode.None,StartPosition=FormStartPosition.CenterParent,BackColor=Snow,Font=bodyFont,MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false}){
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
                            var box=new StudioChoice{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,BackColor=Paper,AccessibleName=title};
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
                            DialogNote(body,ref y,"你将成为团队所有者，本机自动接入并担任管理中控。");
                            field("Name","团队名称","");field("Owner","所有者姓名",Environment.UserName);break;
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
                            if(peers.Count==0){Prompt(this,"请先配对新的管理电脑");return;}
                            choice("Pair","新的管理中心",peers.Select(p=>p.Text("Name")+" · "+p.Text("Id").Substring(0,6)).ToArray(),peers.Select(p=>p.Text("Id")).ToArray(),"");break;
                        case "换组":
                            m["Keys"]=SelectedKeys();choice("Group","处理器组",new[]{"自动"}.Concat(v.Rows("Groups").Select(g=>"G"+g.Text("Id"))).ToArray(),new[]{"-1"}.Concat(v.Rows("Groups").Select(g=>g.Text("Id"))).ToArray(),row.Text("Group"));break;
                        case "处理器组":
                            m["Group"]=row.Text("Id");field("Limit","G"+row.Text("Id")+" 常规并行数",row.Text("Slots"));field("Extra","额外加急位置",row.Text("Extra"));break;
                        case "配额":
                            if(row.Text("Id")==""){Prompt(this,"请先选择成员用量行");return;}
                            m["Id"]=row.Text("Id");
                            var quota=v.Rows("Quotas").FirstOrDefault(q=>q.Text("Id")==row.Text("Id"));
                            field("GB","提醒配额 GB，0 关闭",quota==null?"0":quota.Text("GB"));
                            field("Warn","提醒阈值 (%)",quota==null?"85":quota.Text("Warn"));break;
                        case "目录":
                            choice("Id","成员",members.Select(a=>a.Text("Name")).ToArray(),members.Select(a=>a.Text("Id")).ToArray(),row.Text("Id"));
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
                        var ok=Tool(op=="解散"?"解散团队":op=="设置"?"保存设置":op=="加入团队"?"加入团队":op=="创建"?"创建团队":"确定",delegate{d.DialogResult=DialogResult.OK;},true);
                        if(op=="解散"){
                            ok.BackColor=ok.FlatAppearance.BorderColor=Danger;ok.FlatAppearance.MouseOverBackColor=Danger;
                        }
                        var no=Tool("取消",delegate{d.DialogResult=DialogResult.Cancel;});
                        CenterActions(d.ClientSize.Width,U(12),U(34),U(12),no,U(112),ok,U(112));
                        footer.Controls.AddRange(new Control[]{no,ok});
                        d.AcceptButton=op=="解散"?no:ok;d.CancelButton=no;
                        if(d.ShowDialog(this)!=DialogResult.OK)return;
                        foreach(var readValue in read)readValue();
                        if(op=="解散"&&m.Text("Name")!=v.Text("Name")){Prompt(this,"团队名不匹配，未解散。");return;}
                        if(op=="更换中心"&&Prompt(this,"将撤销原中心的管理权限。请确认新电脑已恢复原团队备份并核对配对身份。继续？","更换管理中心",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                        if(op=="计算选项"){
                            int n;if(!Int32.TryParse(m.Text("Cores"),out n)||n<0||n>64){Prompt(this,"请输入 0–64 的整数");return;}
                            ui.TeamCores=n;ui.TeamMode=m.Text("Mode");teamMode.Text=ui.TeamMode;return;
                        }
                        SendTeam(op,m);
                    }
                } finally {teamDialog=false;}
            }
        }
    }
}
