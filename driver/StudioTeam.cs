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
        public string TakeTeam(){lock(sync){var value=teamCommand;teamCommand="";return value;}}
        sealed partial class Window {
            sealed class TeamGrid : DataGridView {
                public int Marker=-1;
                public TeamGrid(){
                    DoubleBuffered=true;ReadOnly=true;BorderStyle=BorderStyle.None;RowHeadersVisible=false;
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
            readonly Panel teamPane=new Panel{BackColor=Paper};
            readonly TeamGrid tg=new TeamGrid();
            readonly FlowLayoutPanel tabsTeam=new FlowLayoutPanel(),cmdTeam=new FlowLayoutPanel();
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
            readonly string[] teamTabs={"团队概览","成员管理","计算资源","调度中心","存储管理","使用统计","操作记录","团队设置"};
            int teamTab,shownTab=-1;
            string teamBuilt="",ownerFilter="",teamVersion="";
            bool teamOpen,teamDrag,teamDialog;
            Point dragAt;
            Map TV {get{return ui.teamData.Child("View")??new Map();}}
            static bool Yes(Map m,string key){return m.Text(key)=="True";}
            static double Num(Map m,string key){double n;Double.TryParse(m.Text(key),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out n);return n;}
            bool TeamProgress(){return ui.teamData.Text("Device")==ui.activeId&&TV.Text("Name")!=""&&!Yes(TV,"Center");}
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
                tg.CellDoubleClick+=delegate(object s,DataGridViewCellEventArgs e){
                    if(e.RowIndex<0)return;
                    if(shownTab==0&&SelectedTeam.Text("Id")!="")SwitchTarget(SelectedTeam.Text("Id"));
                    if(shownTab==1)EditTeam("编辑成员");
                    if(shownTab==2)EditTeam("处理器组");
                };
                tg.CellPainting+=delegate(object s,DataGridViewCellPaintingEventArgs e){
                    if(e.RowIndex<0||e.ColumnIndex!=2||shownTab!=4)return;
                    var r=tg.Rows[e.RowIndex].Tag as Map;
                    e.PaintBackground(e.CellBounds,true);
                    double f=Math.Min(1,Num(r,"Used")/Math.Max(1,Num(r,"Total")));
                    int w=e.CellBounds.Width-18,y=e.CellBounds.Top+e.CellBounds.Height/2-4;
                    using(var b=new SolidBrush(Stroke))e.Graphics.FillRectangle(b,e.CellBounds.Left+8,y,w,8);
                    using(var b=new SolidBrush(f>.9?Color.DarkOrange:Jade))e.Graphics.FillRectangle(b,e.CellBounds.Left+8,y,(int)(w*f),8);
                    e.Handled=true;
                };
                tg.AllowDrop=true;
                tg.MouseDown+=delegate(object s,MouseEventArgs e){dragAt=e.Location;};
                tg.MouseMove+=delegate(object s,MouseEventArgs e){
                    if(shownTab!=3||e.Button!=MouseButtons.Left||teamDrag||!Yes(TV,"Admin")||Math.Abs(e.Y-dragAt.Y)<6||SelectedTeam.Text("Status")!="pending")return;
                    teamDrag=true;
                    try{tg.DoDragDrop("HubTeamOrder",DragDropEffects.Move);}
                    finally{teamDrag=false;tg.Marker=-1;tg.Invalidate();}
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
            void LayoutTeam(){
                int w=teamPane.Width,h=teamPane.Height;
                if(w<100||h<100)return;
                teamHeading.Font=headingFont;teamSearch.Font=bodyFont;teamInfo.Font=teamDetail.Font=tg.Font=teamFind.Font=bodyFont;
                teamHeading.SetBounds(0,0,w-U(248),U(40));teamSearch.SetBounds(w-U(236),U(4),U(44),U(30));teamFind.SetBounds(w-U(191),U(6),U(189),U(30));
                tabsTeam.SetBounds(0,U(44),w,U(49));
                teamInfo.SetBounds(0,U(94),w,U(34));
                int bottom=h-U(104);
                tg.SetBounds(0,U(133),w,Math.Max(U(85),bottom-U(142)));
                teamDetail.SetBounds(0,bottom,w,U(42));cmdTeam.SetBounds(0,bottom+U(51),w,U(51));
                tg.ColumnHeadersHeight=U(39);tg.RowTemplate.Height=U(42);
            }
            void ApplyTeamFilter(){
                if(Yes(ui.teamData,"Online"))SendTeam("筛选",new Map{{"Owner",ownerFilter},{"Search",teamFind.Text.Trim()}});
            }
            void SendTeam(string op,Map fields=null){
                var m=fields??new Map();m["Op"]=op;m["Device"]=ui.activeId;m["Version"]=teamVersion;m["Rev"]=teamRevision;
                lock(ui.sync){if(ui.teamCommand!=""){status.Text="请等待上一项操作完成";return;}
                ui.teamCommand=Data.Encode(m);}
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
                    teamDetail.Text=label+r.Text("Name")+"    "+r.Text("Stage")+"    "+r.Text("Rule")+"    "+Timing(r)+(r.Text("Dof")=="—"?"":"    自由度 "+r.Text("Dof"));
                }else teamDetail.Text=TV.Text("Note")!=""?TV.Text("Note"):r.Text("Info")!=""?r.Text("Info"):shownTab==0?"双击设备切换目标，查看作业进度。":"双击行或选择下方操作。";
            }
            static string Timing(Map r){
                if(r.Text("Status")!="running"&&r.Text("Status")!="pending")return r.Text("When");
                double sec=Num(r,"Eta");
                if(sec<0||sec>31536000)return "暂无法估算";
                DateTime at=DateTime.Now.AddSeconds(sec);
                string more=Yes(r,"Plus")?" + 导出":"";
                return Math.Ceiling(sec/60)+" min"+more+"  ·  "+at.ToString(at.Date==DateTime.Today?"HH:mm":"MM-dd HH:mm")+more;
            }
            void TeamButtons(FlowLayoutPanel strip,IEnumerable<string> labels,Action<string> action,string chosen){
                while(strip.Controls.Count>0)strip.Controls[0].Dispose();
                strip.WrapContents=false;strip.AutoScroll=true;
                foreach(string item in labels){
                    string title=item;
                    var b=Tool(title,delegate{action(title);},title==chosen);
                    b.Font=bodyFont;b.Width=TextRenderer.MeasureText(title,b.Font).Width+U(22);b.Height=U(32);b.Margin=new Padding(0,2,U(7),0);
                    strip.Controls.Add(b);
                }
            }
            void BindTeam(bool progress){
                if(teamDrag||teamDialog)return;
                Map v=TV;
                bool local=ui.activeId=="local",admin=Yes(v,"Admin"),center=Yes(v,"Center"),blank=v.Text("Name")=="";
                int tab=progress?3:teamTab;
                if(!admin&&!blank&&tab!=3)tab=0;
                if(blank)tab=-1;
                string built=tab+"|"+progress+"|"+ui.activeId+"|"+admin+"|"+center+"|"+v.Text("Migration")+"|"+scale;
                teamHeading.Text=(progress?"作业进度":blank?"团队模式":v.Text("Name"))+(blank?"":"    /    "+v.Text("Host"));
                teamInfo.Text=blank?(local?"创建团队，或将这台电脑接入已有管理中心。":"此设备尚未提供团队信息，请切换到本机或已接入的计算端。"):
                    (!Yes(ui.teamData,"Online")?"离线    "+v.Text("Time")+"    ":"")+v.Text("Role")+"     运行 "+v.Text("Running")+"     排队 "+v.Text("Pending")+"     今日完成 "+v.Text("Today")+"     "+
                    String.Join("      ",v.Rows("Groups").Select(g=>"G"+g.Text("Id")+"   "+g.Text("Busy")+" / "+g.Text("Slots")+(Num(g,"Busy")>Num(g,"Slots")?"  加急并行":"")));
                if(teamBuilt!=built){
                    teamBuilt=built;shownTab=tab;ownerFilter="";tg.Columns.Clear();
                    var labels=progress?new[]{"全部","我的","上一页","下一页","恢复隐藏"}:blank?new string[0]:admin?teamTabs:new[]{"团队概览","调度中心"};
                    TeamButtons(tabsTeam,labels,delegate(string x){
                        if(progress){
                            if(x=="上一页"||x=="下一页"){int i=(int)Num(TV,"Page")+(x=="上一页"?-1:1);if(i>=0&&(i==0||i*80<Num(TV,"Total")))SendTeam("翻页",new Map{{"Page",i}});}
                            else if(x=="恢复隐藏"){teamHidden.Clear();SaveTeamHidden();}
                            else {ownerFilter=x=="我的"?"#mine":"";ApplyTeamFilter();}
                        }else teamTab=Array.IndexOf(teamTabs,x);
                        RefreshPage();
                    },progress?"全部":blank?"":teamTabs[tab]);
                    string columns,actions;
                    switch(tab){
                    case 1: columns="成员|角色|状态|成员 ID";actions=center?"新增成员 编辑成员":"绑定控制端";break;
                    case 2: columns="处理器组|逻辑处理器|物理核|运行中|常规上限|额外加急";actions=center?"":"处理器组 设置";break;
                    case 3: columns="顺序|成员|模型|组|状态|自由度|预计时间|调度";
                        actions="加急 撤回 换组 取消 "+(local?"":"下载 ")+"隐藏"+(admin?" 批准 暂停 恢复 置顶 置底":"");break;
                    case 4: columns="存储|已使用|占比|明细";actions=center?"":!local?"配额":v.Text("Migration")=="confirm"?"保留 删除原件":v.Text("Migration")=="copy"?"暂停复制":"目录 配额 定位";break;
                    case 5: columns="成员|作业数|小时|核时|平均等待 (min)|成功率";actions="";break;
                    case 6: columns="最近操作";actions="";break;
                    case 7: columns="设置项|当前值";actions=local?(center?"设置 备份 启动":"设置 备份 启动 更换中心"):"设置";break;
                    default:columns=blank?"控制端|配对标识":"计算端|连接|运行|排队|处理器组";actions=blank&&local?"创建 接入":"";break;
                    }
                    foreach(string col in columns.Split('|'))tg.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=col,SortMode=DataGridViewColumnSortMode.NotSortable,
                        MinimumWidth=U(col=="组"?48:col=="顺序"?58:74),FillWeight=col=="模型"||col=="明细"?220:col=="预计时间"?205:col=="组"||col=="顺序"?55:100});
                    TeamButtons(cmdTeam,actions.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries),TeamAction,actions.Split(' ')[0]);
                    LayoutTeam();
                }
                teamRevision=v.Text("Rev");teamVersion=v.Text("Version");
                int count=0;
                string query=teamFind.Text.Trim();
                Action<Map,string[]> add=delegate(Map row,string[] cells){
                    if(query!=""&&(String.Join(" ",cells)+" "+row.Text("When")+" "+row.Text("Created")+" "+row.Text("Status")+" "+v.Text("Host")).IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)return;
                    if(tg.Rows.Count==count)tg.Rows.Add();
                    var target=tg.Rows[count++];target.Tag=row;
                    for(int i=0;i<cells.Length;i++)if(!Object.Equals(target.Cells[i].Value,cells[i]))target.Cells[i].Value=cells[i];
                };
                switch(tab){
                case -1:foreach(var r in v.Rows("Pairs"))add(r,new[]{r.Text("Name"),r.Text("Id")});break;
                case 0:
                    foreach(var r in ui.teamData.Rows("Devices"))add(r,new[]{r.Text("Name"),Yes(r,"Online")?"在线":"离线",r.Text("Running"),r.Text("Pending"),String.Join("  ",r.Rows("Groups").Select(g=>"G"+g.Text("Id")+"  "+g.Text("Busy")+"/"+g.Text("Slots")))});
                    if(local&&!center)add(v,new[]{v.Text("Host"),"本机",v.Text("Running"),v.Text("Pending"),v.Rows("Groups").Count().ToString()});
                    break;
                case 1:foreach(var r in v.Rows("Members"))add(r,new[]{r.Text("Name"),r.Text("Role"),Yes(r,"Enabled")?"正常":"已停用",r.Text("Id")});break;
                case 2:foreach(var r in v.Rows("Groups"))add(r,new[]{"G"+r.Text("Id"),r.Text("Logical"),r.Text("Physical"),r.Text("Busy"),r.Text("Slots"),r.Text("Extra")});break;
                case 3:foreach(var r in v.Rows("Jobs")){
                    if(teamHidden.Contains(r.Text("Key"))||(ownerFilter=="#mine"?!Yes(r,"Mine"):ownerFilter!=""&&ownerFilter!=r.Text("OwnerId")))continue;
                    add(r,new[]{Num(r,"Position")==0?"—":r.Text("Position"),r.Text("Owner"),r.Text("Name"),Num(r,"Group")<0?"自动":"G"+r.Text("Group"),
                        r.Text("Stage")+(r.Text("Status")=="running"&&Num(r,"Pct")>=0?" "+r.Text("Pct")+"%":""),r.Text("Dof").Split(' ')[0],Timing(r).Replace(" + 导出  ·  ","  ·  "),r.Text("Rule")});
                    if(count>0&&tg.Rows[count-1].Tag==r){
                        var cells=tg.Rows[count-1].Cells;
                        cells[7].Style.ForeColor=Color.FromArgb(160,83,8);
                        cells[7].ToolTipText=r.Text("Reason");
                        cells[5].ToolTipText=r.Text("Dof");
                    }
                }break;
                case 4:foreach(var r in v.Rows("Storage"))add(r,new[]{r.Text("Name"),(Num(r,"Used")/1073741824).ToString("N2")+" GB","",r.Text("Info")});break;
                case 5:foreach(var r in v.Rows("Stats"))add(r,new[]{r.Text("Name"),r.Text("Count"),r.Text("Hours"),r.Text("Cores"),r.Text("Wait"),r.Text("Rate")});break;
                case 6:if(v.ContainsKey("Log"))foreach(var s in (System.Collections.IEnumerable)v["Log"])add(new Map(),new[]{Convert.ToString(s)});break;
                case 7:
                    add(v,new[]{"计算端",v.Text("Host")});add(v,new[]{"可见范围",new[]{"全员可见","隐藏模型名称","仅本人"}[(int)Num(v,"Visibility")]});
                    add(v,new[]{"加急",!Yes(v,"AllowRush")?"已关闭":Yes(v,"Approval")?"需审批":"无需审批"});
                    add(v,new[]{"等待保护",v.Text("Protect")+" 小时"});add(v,new[]{"离线授权",v.Text("Hours")+" 小时"});break;
                }
                while(tg.Rows.Count>count)tg.Rows.RemoveAt(tg.Rows.Count-1);
                TeamDetail();
                if(count==0&&v.Text("Note")=="")teamDetail.Text=blank?"请先在设备管理中配对。":tab==0?"连接计算端后，资源概况将在这里显示。":"暂无匹配记录";
            }
            void TeamAction(string op){
                var r=SelectedTeam;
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
                teamDialog=true;
                try{
                    var v=TV;var row=SelectedTeam;var m=new Map();
                    var read=new List<Action>();
                    using(var d=new Form{Text=op,StartPosition=FormStartPosition.CenterParent,BackColor=Snow,Font=bodyFont,MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false}){
                        var body=new Panel{Dock=DockStyle.Fill,AutoScroll=true};
                        var footer=new Panel{Dock=DockStyle.Bottom,Height=U(58),BackColor=Paper};
                        d.Controls.Add(body);d.Controls.Add(footer);
                        int y=U(18);
                        Action<string,Control> add=delegate(string title,Control input){
                            var label=Caption(title,Navy);label.SetBounds(U(18),y,U(198),U(31));
                            input.SetBounds(U(220),y,U(255),U(31));body.Controls.AddRange(new[]{label,input});y+=U(43);
                        };
                        Action<string,string,string> field=delegate(string key,string title,string value){
                            var input=new TextBox{Text=value};add(title,input);read.Add(()=>m[key]=input.Text.Trim());
                        };
                        Action<string,string,bool> check=delegate(string key,string title,bool value){
                            var input=new CheckBox{Checked=value};add(title,input);read.Add(()=>m[key]=input.Checked);
                        };
                        Action<string,string,string[],string[],string> choice=delegate(string key,string title,string[] options,string[] values,string current){
                            var box=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
                            box.Items.AddRange(options);if(values.Length>0)box.SelectedIndex=Math.Max(0,Array.IndexOf(values,current));
                            add(title,box);read.Add(()=>m[key]=box.SelectedIndex<0?"":values[box.SelectedIndex]);
                        };
                        var members=v.Rows("Members").Where(o=>o.Text("Role")!="负责人").ToList();
                        var peers=v.Rows("Pairs").ToList();
                        switch(op){
                        case "计算选项":
                            var modes=new[]{"指定设备","团队自动","独占组"};
                            choice("Mode","本次使用",modes,modes,ui.TeamMode);field("Cores","核数，0 为自动",ui.TeamCores.ToString());break;
                        case "创建":field("Name","团队名称","");field("Owner","管理员姓名",Environment.UserName);break;
                        case "更换中心":
                            if(peers.Count==0){MessageBox.Show(this,"请先配对新的管理电脑");return;}
                            choice("Pair","新的管理中心",peers.Select(p=>p.Text("Name")+" · "+p.Text("Id").Substring(0,6)).ToArray(),peers.Select(p=>p.Text("Id")).ToArray(),"");break;
                        case "接入":
                            field("Name","团队名称","课题组");
                            choice("Pair","信任的管理中心",peers.Select(p=>p.Text("Name")).ToArray(),peers.Select(p=>p.Text("Id")).ToArray(),row.Text("Id"));break;
                        case "新增成员":case "编辑成员":
                            if(op=="新增成员")row=null;
                            field("Name","姓名",row.Text("Name"));m["Id"]=row.Text("Id");
                            if(row!=null){
                                var roles=new[]{"成员","管理员"};choice("Role","角色",roles,roles,row.Text("Role"));check("Enabled","启用",Yes(row,"Enabled"));
                            }op="成员";break;
                        case "绑定控制端":
                            choice("Pair","控制端",peers.Select(p=>p.Text("Name")+" · "+p.Text("Id").Substring(0,6)).ToArray(),peers.Select(p=>p.Text("Id")).ToArray(),"");
                            choice("Member","绑定成员",members.Select(a=>a.Text("Name")).Concat(new[]{"解除绑定"}).ToArray(),members.Select(a=>a.Text("Id")).Concat(new[]{""}).ToArray(),row.Text("Id"));
                            field("Name","统一设备名","");check("Inspect","查看",true);check("Submit","提交",true);check("Download","下载本人结果",true);
                            check("AgentWork","允许 Agent 作业",false);check("Update","允许远程更新",false);op="绑定";break;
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
                        case "启动":check("Enabled","登录后启动管理中心",true);break;
                        case "设置":
                            if(Yes(v,"Center")){field("Name","团队名称",v.Text("Name"));field("Hours","离线授权（小时）",v.Text("Hours"));}
                            field("Host","设备名称",v.Text("Host"));
                            choice("Visibility","可见范围",new[]{"全员可见","隐藏模型名","仅本人"},new[]{"0","1","2"},v.Text("Visibility"));
                            check("Maintenance","暂停接单与启动",Yes(v,"Maintenance"));check("AllowRush","允许加急",Yes(v,"AllowRush"));
                            check("Approval","加急需要审批",Yes(v,"Approval"));check("Notify","作业通知",Yes(v,"Notify"));
                            field("RushLimit","每人加急上限",v.Text("RushLimit"));field("Burst","连续加急上限",v.Text("Burst"));field("Protect","等待保护（小时）",v.Text("Protect"));
                            field("Licenses","许可证并发，0 不限",v.Text("Licenses"));field("MinMemoryMB","内存下限 (MB)",v.Text("MinMemoryMB"));field("MinDiskMB","磁盘下限 (MB)",v.Text("MinDiskMB"));break;
                        }
                        d.ClientSize=new Size(U(520),Math.Min(Screen.FromControl(this).WorkingArea.Height-U(90),y+U(68)));
                        var ok=Tool("确定",delegate{d.DialogResult=DialogResult.OK;},true);
                        var no=Tool("取消",delegate{d.DialogResult=DialogResult.Cancel;});
                        ok.SetBounds(U(387),U(12),U(100),U(34));no.SetBounds(U(274),U(12),U(100),U(34));footer.Controls.AddRange(new Control[]{ok,no});
                        d.AcceptButton=ok;d.CancelButton=no;
                        if(d.ShowDialog(this)!=DialogResult.OK)return;
                        foreach(var readValue in read)readValue();
                        if(op=="更换中心"&&MessageBox.Show(this,"将撤销原中心的管理权限。请确认新电脑已恢复原团队备份并核对配对身份。继续？","更换管理中心",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                        if(op=="绑定"){
                            m["Mask"]=(Yes(m,"Inspect")?1:0)+(Yes(m,"Submit")?2:0)+(Yes(m,"Download")?4:0);
                            m["Agent"]=(Yes(m,"AgentWork")?15:0)+(Yes(m,"Update")?16:0);
                        }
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
