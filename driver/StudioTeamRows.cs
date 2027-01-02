namespace ComsolCli {
    using System.Collections.Generic;
    using System.Drawing;
    using System.Linq;
    using System.Windows.Forms;
    using ComsolCli.Workflows;
    using Map=System.Collections.Generic.Dictionary<string,object>;

    public sealed partial class Terminal {
        sealed partial class Window {
            const int TeamRowHeight=40;
            int lastEditorRow=-1;
            readonly TeamCanvas teamMetrics=new TeamCanvas();
            string[] metricValues=new string[0];
            static readonly string[] UsageLabels={"已接入成员","累计作业","累计核时","成功率"},
                AccessLabels={"在线计算端","已接入成员","已绑定控制端","待绑定设备"};
            static readonly string[] UsageIcons={"\uE716","\uE8FD","\uE823","\uE73E"},
                AccessIcons={"\uE7F8","\uE71B","\uE72E","\uE8C7"};
            int GridHeight(TeamGrid grid,int available){
                if(grid.Rows.Count==0)return Math.Min(available,U(189));
                int extra=grid==tg&&Editing?U(shownTab==AccessTab?120:51)-U(TeamRowHeight):0;
                int scroll=grid.Columns.GetColumnsWidth(DataGridViewElementStates.Visible)+(grid.RowHeadersVisible?grid.RowHeadersWidth:0)>teamPane.Width
                    ?SystemInformation.HorizontalScrollBarHeight:0;
                return Math.Min(available,U(35)+grid.Rows.Count*U(TeamRowHeight)+extra+scroll+1);
            }
            void SetMetrics(params string[] values){
                if(!values.SequenceEqual(metricValues)){metricValues=values;teamMetrics.Invalidate();}
            }
            static IEnumerable<Map> TeamPeople(Map view){
                return view.Rows("Members").Where(m=>m.Text("Role")!="负责人");
            }
            static string CenterMember(Map view){
                return Yes(view,"Center")?view.Text("Me"):view.Child("CenterAccess").Text("Member");
            }
            static HashSet<string> JoinedMembers(Map view){
                var ids=new HashSet<string>(view.Rows("Access").Select(a=>a.Text("Member")));
                ids.Add(CenterMember(view));
                object value;
                if(view.TryGetValue("Joined",out value)&&value is System.Collections.IEnumerable)
                    foreach(var id in (System.Collections.IEnumerable)value)if(id is string)ids.Add((string)id);
                ids.Remove("");
                return ids;
            }
            static string JoinedCount(Map view){
                var people=TeamPeople(view).ToArray();
                var joined=JoinedMembers(view);
                return people.Count(p=>Yes(p,"Enabled")&&joined.Contains(p.Text("Id")))+" / "+people.Length;
            }
            static bool IsOwner(Map view,Map person){
                string owner=view.Text("OwnerId");
                return person!=null&&person.Text("Id")!=""&&person.Text("Id")== (owner==""?CenterMember(view):owner);
            }
            void UpdateUsage(Map view){
                var stats=view.Rows("Stats").ToArray();
                double ok=stats.Sum(s=>Num(s,"Done")),finished=ok+stats.Sum(s=>Num(s,"Failed"));
                SetMetrics(JoinedCount(view),
                    stats.Sum(s=>Num(s,"Count")).ToString("N0"),stats.Sum(s=>Num(s,"Cores")).ToString("N1"),
                    finished==0?"—":(ok/finished).ToString("0%"));
            }
            void PaintTeamMetrics(object sender,PaintEventArgs e){
                if(metricValues.Length!=4)return;
                var g=e.Graphics;int w=teamMetrics.Width,h=teamMetrics.Height;
                var labels=shownTab==MembersTab?UsageLabels:AccessLabels;
                var icons=shownTab==MembersTab?UsageIcons:AccessIcons;
                for(int i=0;i<4;i++){
                    int x=i*(w+U(10))/4,width=(i+1)*(w+U(10))/4-x-U(10);
                    DrawSurface(g,Snow,x,0,width,h-1,U(8),Stroke);
                    int pad=U(14),inset=pad+U(32);
                    DrawTeamIcon(g,icons[i],x+pad,(h-U(20))/2,U(20),Ocean);
                    WriteLine(g,labels[i],metaFont,Slate,new Rectangle(x+inset,U(5),width-inset-pad,U(24)));
                    WriteLine(g,metricValues[i],Face(20,FontStyle.Bold),Navy,new Rectangle(x+inset,U(27),width-inset-pad,U(34)));
                }
            }
            readonly EmptyState emptyTeam=new EmptyState();
            readonly TeamCanvas storageTools=new TeamCanvas();
            readonly TeamButton clearSearch=new TeamButton{Symbol="\uE711",AccessibleName="清除搜索"};
            static readonly string[] NoTools=new string[0],AccessTools={"权限"},MemberTools={"邀请","权限"},
                InviteTools={"邀请"},EditTools={"编辑"},OpenTools={"打开"},LimitTools={"并行设置"},
                LocalTools={"配额","目录","定位"},QuotaTools={"配额"},LocateTools={"定位"};
            bool CanManage { get{return Yes(TV,"Admin")&&Yes(ui.teamData,"Online");} }
            bool PendingMember(Map row){return row.Text("PendingMember")!="";}
            string[] RowTools(TeamGrid grid,Map row){
                if(!CanManage||row==null||Yes(row,"Draft"))return NoTools;
                bool center=Yes(TV,"Center");
                if(shownTab==MembersTab){
                    if(!center||!Yes(row,"Enabled"))return AccessTools;
                    bool self=row.Text("Id")==CenterMember(TV);
                    if(!IsOwner(TV,row)&&JoinedMembers(TV).Contains(row.Text("Id")))
                        return self?new[]{"权限","转让"}:new[]{"邀请","权限","转让"};
                    return self?AccessTools:MemberTools;
                }
                if(shownTab==AccessTab){
                    if(!canEditRows)return NoTools;
                    if(Yes(row,"CenterGrant"))return center?EditTools:NoTools;
                    if(!PendingMember(row))return EditTools;
                    return center&&Yes(row,"Enabled")?InviteTools:NoTools;
                }
                if(shownTab!=ResourcesTab)return NoTools;
                if(center)return row.Text("Device")==""?NoTools:OpenTools;
                if(grid==tg)return LimitTools;
                bool local=ui.activeId=="local";
                if(row.Text("Id")=="")return local&&row.Text("Kind")=="成员"?LocateTools:NoTools;
                return local&&TV.Text("Migration")==""?LocalTools:QuotaTools;
            }
            void AddTools(TeamGrid grid,int width){
                var col=new DataGridViewTextBoxColumn{Name="actions",HeaderText="操作",ReadOnly=true,
                    SortMode=DataGridViewColumnSortMode.NotSortable,AutoSizeMode=DataGridViewAutoSizeColumnMode.None,
                    Width=U(width),Resizable=DataGridViewTriState.False};
                col.HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleCenter;
                grid.Columns.Add(col);
            }
            void RunTool(TeamGrid grid,Map row,string op){
                if(Editing||grid.CurrentRow==null)return;
                var current=grid.CurrentRow.Tag as Map;
                if(current==null||!RowTools(grid,current).Contains(op))return;
                if(row!=current){
                    // A snapshot can refresh while the user is choosing a menu item.
                    if(new[]{"Id","Target","Pair","Device","Name","Version"}.Any(k=>row.Text(k)!=current.Text(k)))return;
                    row=current;
                }
                switch(op){
                case "邀请":OfferDialog(true,row);break;
                case "转让":
                    var transfer=new Map{{"TeamId",TV.Text("TeamId")},{"OwnerId",TV.Text("OwnerId")},{"Id",row.Text("Id")},{"Version",teamVersion}};
                    if(Prompt(this,"将团队所有权转让给「"+row.Text("Name")+"」？原所有者将成为管理员。管理中控、作业和文件归属保持不变。","转让团队所有权",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.OK)
                        SendTeam("转让所有权",transfer);
                    break;
                case "权限":GoToAccess();break;
                case "编辑":BeginRow(false);break;
                case "打开":SwitchTarget(row.Text("Device"));break;
                case "并行设置":EditTeam("处理器组");break;
                default:TeamAction(op);break;
                }
            }
            void PaintTools(TeamGrid grid,Map row,DataGridViewCellPaintingEventArgs e){
                var tools=RowTools(grid,row);
                var box=e.CellBounds;
                e.PaintBackground(box,true);
                for(int i=0;i<tools.Length;i++){
                    var bounds=new Rectangle(box.Left+i*box.Width/tools.Length,box.Top,box.Width/tools.Length,box.Height);
                    TextRenderer.DrawText(e.Graphics,tools[i],metaFont,bounds,Ocean,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
                }
                if(grid.Focused&&grid.CurrentCell==grid.Rows[e.RowIndex].Cells[e.ColumnIndex])
                    ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(box,-3,-3),Ocean,Snow);
                e.Handled=true;
            }
            string ToolAt(TeamGrid grid,DataGridViewCellMouseEventArgs e){
                if(e.RowIndex<0||e.ColumnIndex<0||grid.Columns[e.ColumnIndex].Name!="actions"||Editing)return "";
                var tools=RowTools(grid,grid.Rows[e.RowIndex].Tag as Map);
                int i=e.X*tools.Length/grid.Columns[e.ColumnIndex].Width;
                return i>=0&&i<tools.Length?tools[i]:"";
            }
            void InitRowTools(TeamGrid grid){
                var menu=new StudioMenu();
                grid.ContextMenuStrip=menu;
                grid.Disposed+=delegate{menu.Dispose();};
                bool outside=false;
                grid.MouseDown+=delegate(object sender,MouseEventArgs e){
                    outside=e.Button==MouseButtons.Right&&grid.HitTest(e.X,e.Y).RowIndex<0;
                };
                grid.KeyDown+=delegate{outside=false;};
                grid.CellMouseDown+=delegate(object sender,DataGridViewCellMouseEventArgs e){
                    if(e.Button==MouseButtons.Right&&e.RowIndex>=0&&e.ColumnIndex>=0&&!grid.MultiSelect)
                        grid.CurrentCell=grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
                };
                menu.Opening+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
                    while(menu.Items.Count>0)menu.Items[0].Dispose();
                    var row=grid.CurrentRow==null?null:grid.CurrentRow.Tag as Map;
                    menu.Font=bodyFont;
                    foreach(string op in RowTools(grid,row)){
                        string command=op;
                        menu.Items.Add(command,null,delegate{RunTool(grid,row,command);});
                    }
                    e.Cancel=outside||Editing||menu.Items.Count==0;
                    outside=false;
                };
                grid.CellMouseMove+=delegate(object sender,DataGridViewCellMouseEventArgs e){
                    var command=ToolAt(grid,e);
                    bool pencil=grid==tg&&NameTool(e);
                    grid.Cursor=pencil||command!=""?Cursors.Hand:Cursors.Default;
                    string hint=pencil?"修改成员名称":command;
                    if(hint==""&&shownTab==MembersTab&&e.ColumnIndex==0&&e.RowIndex>=0)
                        hint=Convert.ToString(grid.Rows[e.RowIndex].Cells[0].Value);
                    if(teamHints.GetToolTip(grid)!=hint)teamHints.SetToolTip(grid,hint);
                };
                grid.MouseLeave+=delegate{teamHints.SetToolTip(grid,"");};
                grid.CellMouseClick+=delegate(object sender,DataGridViewCellMouseEventArgs e){
                    if(e.Button!=MouseButtons.Left||Editing||e.Clicks!=1)return;
                    var op=ToolAt(grid,e);
                    if(op!="")RunTool(grid,grid.Rows[e.RowIndex].Tag as Map,op);
                    else if(grid==tg&&NameTool(e))BeginRow(false);
                };
            }

            // Actual device grants and unpaired people have different keys and commands.
            // An invitation must never be sent as a binding for a fabricated device.
            void BindAccess(Map view,Action<TeamGrid,Map,string[]> add){
                var people=TeamPeople(view).ToArray();
                var byId=people.ToLookup(m=>m.Text("Id"));
                var seen=new HashSet<string>();
                var pairs=view.Rows("Access").Where(a=>a.Text("Pair")!="").OrderBy(a=>a.Text("Host")).ThenBy(a=>a.Text("Name"));
                int total=0,bound=0;
                string localId=CenterMember(view);
                var local=byId[localId].FirstOrDefault();
                if(local!=null){
                    seen.Add(localId);
                    var grant=new Map(view.Child("CenterAccess")??new Map());
                    grant["CenterGrant"]=true;grant["Member"]=grant["Owner"]=localId;
                    grant["Name"]=Yes(view,"Center")?"本机 · 管理中控":"管理中控";
                    grant["Version"]=view.Text("Version");grant["TeamId"]=view.Text("TeamId");
                    add(tg,grant,new[]{Yes(view,"Center")?"全部计算端":view.Text("Host"),grant.Text("Name"),
                        local.Text("Name"),RightsText(grant,false),RightsText(grant,true)});
                }
                foreach(var a in pairs){
                    total++;
                    string id=a.Text("Member");
                    var person=byId[id].FirstOrDefault();
                    if(id!=""){seen.Add(id);bound++;}
                    string label=id==""?"未绑定":person==null?"成员待同步":person.Text("Name")+(Yes(person,"Enabled")?"":"（已停用）");
                    add(tg,a,new[]{a.Text("Host"),a.Text("Name"),label,RightsText(a,false),RightsText(a,true)});
                }
                if(Yes(view,"Admin")&&!Yes(view,"SelfAgent")){
                    var joined=JoinedMembers(view);
                    foreach(var m in people){
                        string id=m.Text("Id");
                        if(id==""||seen.Contains(id)||m.Text("Role")=="负责人")continue;
                        var pending=new Map(m){{"PendingMember",id}};
                        add(tg,pending,new[]{"—",joined.Contains(id)?"计算端离线":"待接入",m.Text("Name"),
                            !Yes(m,"Enabled")?"已停用":"—","—"});
                    }
                }
                int online=ui.teamData.Rows("Devices").Count(d=>Yes(d,"Online"));
                SetMetrics(online.ToString(),JoinedCount(view),canEditRows?(bound+(local==null?0:1)).ToString():"—",
                    canEditRows?(total-bound).ToString():"—");
                string info=!Yes(ui.teamData,"Online")?"离线快照 · 重新连接后可编辑":
                    Yes(view,"SelfAgent")?"仅可调整本控制端的 Agent 权限，实际权限受设备配对限制":
                    !canEditRows?"仅管理中控、所有者或计算端本机可调整授权":
                    Yes(view,"Center")&&online==0?"本机已接入 · 暂无在线计算端，可先设置本机权限":
                    Num(view,"CenterPending")>0?"部分计算端尚未确认中控权限，请等待同步或升级计算端":
                    local!=null?"中控权限由管理中控统一设置 · 实际权限还受设备配对限制":
                    total==0?"尚未收到控制端配对 · 请确认成员已使用邀请接入":
                    "仅统计在线计算端  ·  选择「编辑」绑定成员或调整权限";
                teamInfo.Text=info;
            }
            void ShowTeamEmpty(int tab,int count,int diskCount,string query){
                bool filtered=query!="";
                if(count>0&&tg.EmptyTitle!="")tg.Describe("","","");
                if(diskCount>0&&disks.EmptyTitle!="")disks.Describe("","","");
                if(tab==ResourcesTab&&diskCount==0)disks.Describe(filtered?"未找到存储位置":"暂无存储统计",
                    filtered?"清除搜索或更换关键词。":"计算端在线并完成扫描后，将显示磁盘与成员用量。","\uE7F1");
                if(count>0||tab<0)return;
                if(filtered){tg.Describe("未找到匹配项","清除搜索或尝试其他关键词。","\uE721");return;}
                bool center=Yes(TV,"Center");
                switch(tab){
                case OverviewTab:tg.Describe("暂无计算设备",center?"点击右上角「接入计算端」生成邀请。":"请确认计算端已接入并在线。","\uE7F8");break;
                case MembersTab:tg.Describe("暂无成员",center?"点击「新增成员」填写姓名与角色。":"等待管理中控同步成员。","\uE716");break;
                case ResourcesTab:tg.Describe("暂无处理器组","请检查计算端连接与处理器组设置。","\uE7F8");break;
                case ScheduleTab:tg.Describe("暂无作业",ownerFilter!=""?"切换至全部作业查看其他记录。":"提交作业后，可在这里跟踪调度。","\uE823");break;
                case AccessTab:tg.Describe("暂无设备授权",center?"在成员用量中邀请成员，并保持计算端在线。":"在本机完成配对后，由管理员绑定成员。","\uE72E");break;
                }
            }
        }
    }
}
