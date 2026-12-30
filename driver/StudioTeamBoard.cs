namespace ComsolCli {
    using System.Collections.Generic;
    using System.Linq;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Windows.Forms;
    using ComsolCli.Workflows;
    using Map=System.Collections.Generic.Dictionary<string,object>;

    public sealed partial class Terminal {
        sealed partial class Window {
            // Keep the navigation and commands alive across telemetry refreshes.
            sealed class TeamButton : Button {
                public bool Selected,Tab,GuideItem;
                public string Symbol;
                public TeamButton(){
                    DoubleBuffered=true;ResizeRedraw=true;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
                    Cursor=Cursors.Hand;Margin=Padding.Empty;UseMnemonic=false;
                }
                bool hot;
                protected override void OnMouseEnter(EventArgs e){hot=true;Invalidate();base.OnMouseEnter(e);}
                protected override void OnMouseLeave(EventArgs e){hot=false;Invalidate();base.OnMouseLeave(e);}
                protected override void OnPaint(PaintEventArgs e){
                    var g=e.Graphics;
                    bool danger=Text=="取消作业"||Text=="删除原件"||Text=="解散团队"||Text=="解除绑定";
                    var ink=!Enabled?Slate:danger?Danger:Selected||hot?Ocean:Navy;
                    bool primary=Selected&&!Tab&&!GuideItem&&Symbol=="\uE710";
                    g.Clear(Parent.BackColor);
                    if(primary||hot||Selected){
                        DrawSurface(g,primary?(hot?AccentHover:Ocean):Ice,1,1,Width-2,Height-2,6,Color.Empty);
                        if(primary)ink=OnAccent;
                    }
                    int size=(int)(Font.GetHeight(g)*.79f),pad=Math.Max(5,size/2);
                    int x=pad;
                    if(!String.IsNullOrEmpty(Symbol)){
                        DrawTeamIcon(g,Symbol,Text==""?(Width-size)/2:pad,(Height-size)/2,size,ink);
                        x+=size+pad;
                    }
                    WriteLine(g,Text,Font,ink,new Rectangle(x,0,Width-x,Height));
                    if(Tab)using(var p=new Pen(Stroke))g.DrawLine(p,0,Height-1,Width,Height-1);
                    if(Selected&&Tab)using(var b=new SolidBrush(Ocean))g.FillRectangle(b,pad,Height-3,Width-2*pad,3);
                    if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
                }
            }
            static void DrawTeamIcon(Graphics g,string glyph,int x,int y,int size,Color color){
                using(var icon=new Font("Segoe MDL2 Assets",size,FontStyle.Regular,GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g,glyph,icon,new Rectangle(x-2,y-2,size+4,size+4),color,
                        TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
            }
            static string TeamSymbol(string name){
                switch(name){
                    case "设备与可见性":return "\uE7F8";
                    case "排队与加急":return "\uE945";
                    case "资源保护":return "\uEA18";
                    case "权限管理":return "\uE72E";
                    case "团队概览":return "\uE9D2";
                    case "成员用量":case "全部":return "\uE716";
                    case "算力存储":return "\uE7F8";
                    case "调度中心":return "\uE8FD";
                    case "设置":return "\uE713";
                    case "新增成员":case "创建":return "\uE710";
                    case "编辑成员":case "目录":case "处理器组":return "\uE70F";
                    case "绑定控制端":case "接入":case "更换中心":return "\uE71B";
                    case "加入团队":return "\uE716";
                    case "备份":return "\uE74E";
                    case "我的":return "\uE77B";
                    case "上一页":return "\uE76B";
                    case "下一页":return "\uE76C";
                    case "加急":return "\uE945";
                    case "换组":return "\uE8AB";
                    case "撤回":return "\uE7A7";
                    case "取消":case "删除原件":return "\uE711";
                    case "定位":return "\uE838";
                    case "配额":return "\uE9D9";
                    case "下载":return "\uE896";
                    case "恢复隐藏":return "\uE7B3";
                    case "隐藏":return "\uED1A";
                    case "批准":case "保留":return "\uE73E";
                    case "置顶":return "\uE74A";
                    case "置底":return "\uE74B";
                    case "暂停":case "暂停复制":return "\uE769";
                    case "恢复":return "\uE768";
                    default:return "\uE712";
                }
            }
            sealed class TeamCanvas : Panel {
                public TeamCanvas(){DoubleBuffered=true;ResizeRedraw=true;}
            }
            // A switch owns its entire surface. ButtonBase can paint native checkbox
            // fragments underneath a partial invalidation at fractional scaling.
            sealed class TeamToggle : Control {
                bool value;
                public bool Checked {
                    get{return value;}
                    set{if(this.value==value)return;this.value=value;Invalidate();}
                }
                public TeamToggle(){
                    SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
                        ControlStyles.ResizeRedraw|ControlStyles.Opaque|ControlStyles.Selectable,true);
                    BackColor=Snow;Cursor=Cursors.Hand;TabStop=true;AccessibleRole=AccessibleRole.CheckButton;
                }
                protected override void OnClick(EventArgs e){
                    Checked=!Checked;base.OnClick(e);
                    AccessibilityNotifyClients(AccessibleEvents.StateChange,-1);
                }
                protected override void OnKeyDown(KeyEventArgs e){
                    if(e.KeyCode==Keys.Space){e.SuppressKeyPress=true;OnClick(EventArgs.Empty);return;}
                    base.OnKeyDown(e);
                }
                protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
                protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
                protected override void OnPaint(PaintEventArgs e){
                    var g=e.Graphics;
                    g.Clear(BackColor);
                    int h=Height*2/3,w=2*h,top=(Height-h)/2;
                    if(h<6)return;
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    var ink=Enabled&&Checked?Ocean:Slate;
                    DrawSurface(g,ink,0,top,w,h,h/2,Color.Empty);
                    int pad=Math.Max(2,h/9);
                    using(var thumb=new SolidBrush(OnAccent))g.FillEllipse(thumb,(Checked?h:0)+pad,top+pad,h-pad*2-1,h-pad*2-1);
                    WriteLine(g,Checked?"开启":"关闭",Font,ink,new Rectangle(w+h/2,0,Width-w-h/2,Height));
                    if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
                }
            }
            readonly TeamCanvas onboarding=new TeamCanvas{BackColor=Snow};
            readonly TeamButton createTeam=new TeamButton{Text="创建团队",Symbol="\uE710"};
            readonly TeamButton joinTeam=new TeamButton{Text="加入团队",Symbol="\uE716"};
            readonly TeamButton enrollWorker=new TeamButton{Text="接入管理中控",Symbol="\uE71B",Selected=true};
            readonly TeamButton workerHelp=new TeamButton{Text="接入管理中控",Symbol="\uE7F8"};
            void InitWelcome(){
                onboarding.Paint+=PaintWelcome;
                onboarding.Controls.AddRange(new Control[]{createTeam,joinTeam,enrollWorker});
                createTeam.Click+=delegate{TeamAction("创建");};
                joinTeam.Click+=delegate{TeamAction("加入团队");};
                enrollWorker.Click+=delegate{TeamAction("接入管理中控");};
                workerHelp.Click+=delegate{TeamAction("接入管理中控");};
                teamHints.SetToolTip(createTeam,"在这台电脑建立管理中控");
                teamHints.SetToolTip(joinTeam,"使用成员邀请，连接团队计算端");
                teamHints.SetToolTip(enrollWorker,"使用计算端邀请接入");
                teamHints.SetToolTip(workerHelp,"将本机接入管理中控");
            }
            void LayoutWelcome(){
                bool local=ui.activeId=="local",managed=Yes(TV,"Managed");
                int w=onboarding.Width;
                createTeam.Visible=joinTeam.Visible=local&&!managed;
                enrollWorker.Visible=local;
                createTeam.Font=joinTeam.Font=enrollWorker.Font=bodyFont;
                createTeam.SetBounds(w-U(166),U(24),U(148),U(42));
                joinTeam.SetBounds(w-U(166),U(112),U(148),U(42));
                enrollWorker.SetBounds(w-U(166),U(managed?24:200),U(148),U(42));
                onboarding.Invalidate();
            }
            void PaintWelcome(object sender,PaintEventArgs e){
                int w=onboarding.Width,h=onboarding.Height;
                if(w<300||h<U(80))return;
                bool local=ui.activeId=="local",managed=Yes(TV,"Managed");
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                DrawSurface(g,Snow,0,0,w,h,U(6),Stroke);
                Action<int,string,string,string> row=delegate(int index,string icon,string title,string note){
                    int y=U(index*88);
                    if(index>0)using(var p=new Pen(Stroke))g.DrawLine(p,U(22),y,w-U(22),y);
                    DrawTeamIcon(g,icon,U(24),y+U(32),U(24),Ocean);
                    WriteLine(g,title,sectionFont,Navy,new Rectangle(U(68),y+U(12),w-U(242),U(32)));
                    WriteLine(g,note,metaFont,Slate,new Rectangle(U(68),y+U(44),w-U(242),U(30)));
                };
                if(!local){row(0,"\uE7F8","请先切换到本机","选择左侧的本机工作站，再打开团队模式。");return;}
                if(managed){
                    row(0,"\uE7F8","本机作为计算端","选择空目录，粘贴计算端邀请。");
                    return;
                }
                row(0,"\uE716","管理员电脑","创建团队后本机默认为管理中控，负责邀请和授权。");
                row(1,"\uE77B","成员控制端","使用成员邀请，连接团队的计算端并提交作业。");
                row(2,"\uE7F8","计算端","使用计算端邀请，为团队提供算力。");
            }
            readonly TeamCanvas activity=new TeamCanvas();
            readonly TeamButton gear=new TeamButton{Symbol="\uE713",AccessibleName="团队设置"};
            readonly ToolTip teamHints=new ToolTip();
            readonly TeamGrid disks=new TeamGrid();
            readonly Label diskTitle=Caption("磁盘与成员存储",Navy);
            readonly Label teamSection=Caption("",Navy);
            readonly TeamCanvas tabsTeam=new TeamCanvas(),cmdTeam=new TeamCanvas();
            string activityStamp="";
            void TeamBar(Panel bar,string labels,string selected,Action<string> click){
                bool tabs=bar==tabsTeam;
                string key=labels+"|"+scale;
                if((string)bar.Tag!=key){
                    bar.Tag=key;
                    bar.SuspendLayout();
                    while(bar.Controls.Count>0)bar.Controls[0].Dispose();
                    foreach(string name in labels.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries)){
                        string title=name;
                        var b=new TeamButton{Text=CommandLabel(name),Symbol=TeamSymbol(name),Tab=tabs,
                            AccessibleName=name,Tag=name,Font=tabs?bodyFont:metaFont};
                        b.Click+=delegate{click(title);};
                        bar.Controls.Add(b);
                        teamHints.SetToolTip(b,b.Text);
                    }
                    bar.ResumeLayout(false);
                }
                foreach(TeamButton b in bar.Controls){
                    bool on=(string)b.Tag==selected;
                    if(b.Selected!=on){b.Selected=on;b.Invalidate();}
                }
                ArrangeTeamBar(bar);
            }
            static string CommandLabel(string key){
                switch(key){
                case "取消":return "取消作业";
                case "全部":return "全部作业";
                case "我的":return "我的作业";
                case "上一页":return "向前翻页";
                case "下一页":return "向后翻页";
                case "目录":return "设置目录";
                default:return key;
                }
            }
            void ArrangeTeamBar(Panel bar){
                if(bar.Controls.Count==0)return;
                var items=bar.Controls.Cast<TeamButton>().ToArray();
                var widths=items.Select(b=>TextRenderer.MeasureText(CommandLabel((string)b.Tag),b.Font,Size.Empty,
                    TextFormatFlags.NoPadding).Width+U(48)).ToArray();
                int total=widths.Sum();
                bool compact=total>bar.Width&&bar==cmdTeam;
                int x=bar==storageTools?Math.Max(0,bar.Width-total):0;
                for(int i=0;i<items.Length;i++){
                    var b=items[i];
                    int n=compact?U(39):widths[i];
                    if(bar==tabsTeam&&bar.Width>0&&total>bar.Width)n=bar.Width/items.Length;
                    string label=compact?"":CommandLabel((string)b.Tag);
                    if(b.Text!=label)b.Text=label;
                    b.SetBounds(x,0,n,bar.Height);x+=n;
                }
            }
            // The audit feed is owned by the overview. Expanding it keeps the device list
            // and live totals in place, reclaiming the space used by the trend chart.
            readonly TeamGrid historyGrid=new TeamGrid{ColumnHeadersVisible=false,MultiSelect=false,AccessibleName="操作记录"};
            readonly Label historyTitle=Caption("操作记录",Navy);
            readonly TeamButton historyToggle=new TeamButton{AccessibleName="展开操作记录"};
            readonly TextBox historyFind=new TextBox{AccessibleName="搜索操作记录",BorderStyle=BorderStyle.FixedSingle};
            bool showHistory,historyExpanded;
            string[] historySource;
            void InitTeamHistory(){
                teamPane.Controls.AddRange(new Control[]{historyTitle,historyGrid,historyToggle,historyFind});
                TeamColumns(historyGrid,"时间|操作记录",100);
                var time=historyGrid.Columns[0];
                time.AutoSizeMode=DataGridViewAutoSizeColumnMode.None;
                time.DefaultCellStyle.ForeColor=Slate;
                historyToggle.Click+=delegate{ExpandHistory(!historyExpanded);};
                historyFind.TextChanged+=delegate{if(!bindingRows)FilterHistory();};
                historyFind.KeyDown+=delegate(object sender,KeyEventArgs e){
                    if(e.KeyCode!=Keys.Escape)return;
                    e.SuppressKeyPress=true;
                    if(historyFind.Text!="")historyFind.Clear();else ExpandHistory(false);
                };
                historyGrid.KeyDown+=delegate(object sender,KeyEventArgs e){
                    if(e.KeyCode==Keys.Escape&&historyExpanded){e.SuppressKeyPress=true;ExpandHistory(false);}
                };
                teamHints.SetToolTip(historyFind,"输入日期或关键词筛选，Esc 清除搜索或收起");
            }
            void ExpandHistory(bool expand){
                historyExpanded=expand;
                if(!expand){
                    historyFind.Clear();
                    if(historyGrid.Rows.Count>0)historyGrid.FirstDisplayedScrollingRowIndex=0;
                }
                FilterHistory();LayoutTeam();
                if(expand)historyFind.Focus();else historyToggle.Focus();
            }
            void LayoutTeamHistory(int width,int height){
                int y=tg.Bottom+U(8),line=U(32);
                historyTitle.Font=sectionFont;
                historyToggle.Font=historyGrid.Font=historyFind.Font=metaFont;
                historyTitle.SetBounds(0,y,width-U(368),line);
                historyToggle.Text=historyExpanded?"收起记录":"展开记录";
                historyToggle.AccessibleName=historyToggle.Text;
                historyToggle.Symbol=historyExpanded?"\uE70E":"\uE70D";
                historyToggle.SetBounds(width-U(106),y,U(106),line);
                historyFind.Visible=historyExpanded;
                historyFind.SetBounds(width-U(348),y+U(3),U(230),line);
                historyGrid.Columns[0].Width=U(168);
                historyGrid.DefaultCellStyle.Font=metaFont;
                historyGrid.RowTemplate.Height=line;
                int space=height-y-line-U(6);
                int rows=historyExpanded?Math.Max(3,historyGrid.Rows.Count):Math.Max(1,Math.Min(3,historyGrid.Rows.Count));
                int visible=Math.Max(1,Math.Min(rows,(space-1)/line));
                historyGrid.SetBounds(0,y+line+U(3),width,visible*line+1);
            }
            void BindTeamHistory(Map view){
                object raw;
                var entries=view.TryGetValue("Log",out raw)?raw as System.Collections.IEnumerable:null;
                var source=entries==null?new string[0]:entries.Cast<object>().Take(100).Select(x=>Convert.ToString(x)).ToArray();
                if(historySource!=null&&historySource.SequenceEqual(source))return;
                historySource=source;
                FilterHistory();
            }
            void FilterHistory(){
                var source=historySource??new string[0];
                string query=historyFind.Text.Trim();
                int count=0;
                foreach(string line in source){
                    if(query!=""&&line.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
                    if(count==historyGrid.Rows.Count)historyGrid.Rows.Add();
                    var row=historyGrid.Rows[count++];
                    row.Cells[0].Value=line.Length>=19?line.Substring(0,19):"";
                    row.Cells[1].Value=line.Length>=19?line.Substring(19).Trim():line;
                    row.Cells[1].ToolTipText=line;
                }
                while(historyGrid.Rows.Count>count)historyGrid.Rows.RemoveAt(historyGrid.Rows.Count-1);
                if(count>0)historyGrid.Describe("","","");
                else historyGrid.Describe(query==""?"暂无操作记录":"未找到匹配记录",
                    query==""?"成员、设备和配置变更会显示在这里。":"按 Esc 清除搜索。","\uE81C");
                historyTitle.Text=historyExpanded?"操作记录    "+count+" / "+source.Length:"操作记录";
                historyToggle.Enabled=source.Length>0||historyExpanded;
                LayoutTeamHistory(teamPane.Width,teamPane.Height);
            }
            void PaintActivity(object sender,PaintEventArgs e){
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                int w=activity.Width,h=activity.Height;
                if(w<U(460)||h<U(80))return;
                var hosts=ui.teamData.Rows("Devices").ToArray();
                var online=hosts.Where(d=>Yes(d,"Online")).ToArray();
                var groups=online.SelectMany(d=>d.Rows("Groups")).ToArray();
                int running=(int)online.Sum(d=>Num(d,"Running")),pending=(int)online.Sum(d=>Num(d,"Pending"));
                int total=(int)groups.Sum(d=>Num(d,"Slots")),busy=(int)groups.Sum(d=>Math.Min(Num(d,"Busy"),Num(d,"Slots")));
                int over=(int)groups.Sum(d=>Math.Max(0,Num(d,"Busy")-Num(d,"Slots")));
                bool restricted=online.Length>0&&online.All(d=>d.Text("ShareActivity")=="False");
                int today=(int)online.Sum(d=>Num(d,"Today"));
                int bar=U(82),gap=U(14),top=bar+gap;
                Action<int,int,int,int> surface=(x,y,width,height)=>{
                    DrawSurface(g,Snow,x,y,width,height,U(6),Stroke);
                };
                surface(0,0,w,bar);
                string[] labels={"计算端在线","运行中","等待队列","今日完成"};
                string[] nums={online.Length+" / "+hosts.Length,running.ToString(),pending.ToString(),restricted?"—":today.ToString()};
                string[] icons={"\uE7F8","\uE768","\uE823","\uE930"};
                Color[] tones={Ocean,Jade,Warning,Ocean};
                for(int i=0;i<4;i++){
                    int x=w*i/4;
                    if(i>0)using(var p=new Pen(Stroke))g.DrawLine(p,x,U(18),x,bar-U(18));
                    int edge=U(w<U(840)?12:22);
                    using(var b=new SolidBrush(Color.FromArgb(21,tones[i])))g.FillEllipse(b,x+edge,U(20),U(42),U(42));
                    DrawTeamIcon(g,icons[i],x+edge+U(11),U(31),U(20),tones[i]);
                    x+=edge+U(54);
                    WriteLine(g,labels[i],metaFont,Slate,new Rectangle(x,U(9),w/4-U(72),U(24)));
                    WriteLine(g,nums[i],Face(25,FontStyle.Bold),Navy,new Rectangle(x,U(32),w/4-U(72),U(38)));
                }
                if(h<=bar+gap)return;
                int left=(int)(w*.62),right=left+gap,rw=w-right;
                surface(0,top,left,h-top-U(3));surface(right,top,rw,h-top-U(3));
                WriteLine(g,"作业趋势",sectionFont,Navy,new Rectangle(U(18),top+U(10),left/2,U(28)));
                WriteLine(g,"并行容量",sectionFont,Navy,new Rectangle(right+U(18),top+U(10),rw-U(24),U(28)));
                int ly=top+U(25);
                // Pattern distinguishes failed work even when the palette is monochrome.
                Action<int,Brush,string> legend=(x,brush,label)=>{
                    g.FillRectangle(brush,x,ly-U(5),U(10),U(10));
                    WriteLine(g,label,metaFont,Slate,new Rectangle(x+U(14),ly-U(12),U(92),U(24)));
                };
                var days=online.SelectMany(d=>d.Rows("Activity")).ToArray();
                int[] ok=new int[7],fail=new int[7];int max=0;
                for(int i=0;i<7;i++){
                    string day=DateTime.Today.AddDays(i-6).ToString("yyyy-MM-dd");
                    foreach(var a in days.Where(d=>d.Text("Day")==day)){ok[i]+=(int)Num(a,"Done");fail[i]+=(int)Num(a,"Failed");}
                    max=Math.Max(max,ok[i]+fail[i]);
                }
                int low=h-U(35),high=top+U(61),range=low-high,step=(left-U(48))/7;
                if(range<U(23))return;
                int unit=Math.Max(1,(int)Math.Ceiling(max/2d));
                for(int i=0;i<3;i++){
                    int y=low-i*range/2;
                    using(var p=new Pen(i==0?Stroke:Paper))g.DrawLine(p,U(40),y,left-U(14),y);
                    WriteLine(g,(i*unit).ToString(),metaFont,Slate,new Rectangle(0,y-U(10),U(33),U(20)),true);
                }
                using(var completed=new SolidBrush(Ocean))
                using(var failed=new HatchBrush(HatchStyle.LightDownwardDiagonal,OnAccent,Danger)){
                    legend(left-U(134),completed,"完成");legend(left-U(72),failed,"失败");
                    for(int i=0;i<7;i++){
                        int cx=U(37)+step*i+step/2,bw=Math.Min(step/2,U(32));
                        int y=low-(int)(range*(ok[i]+fail[i])/(2d*unit)),cut=low-(int)(range*ok[i]/(2d*unit));
                        g.FillRectangle(completed,cx-bw/2,cut,bw,low-cut);
                        g.FillRectangle(failed,cx-bw/2,y,bw,cut-y);
                        var flags=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding;
                        if(ok[i]+fail[i]>0)TextRenderer.DrawText(g,(ok[i]+fail[i]).ToString(),metaFont,PlotLabel(cx,y-U(20),step),Navy,flags);
                        TextRenderer.DrawText(g,i==6?"今天":DateTime.Today.AddDays(i-6).ToString("MM/dd"),metaFont,PlotLabel(cx,low+U(5),step),i==6?Ocean:Slate,flags);
                    }
                }
                if(max==0)TextRenderer.DrawText(g,restricted?"作业趋势仅管理员可见":online.Length==0?"暂无在线计算端":"近七天暂无完成或失败记录",bodyFont,
                    new Rectangle(U(44),high,left-U(64),range),Slate,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                int size=Math.Min(Math.Min((int)(rw*.41),h-top-U(74)),U(142));
                int mid=top+(h-top+U(31))/2;
                var ring=new Rectangle(right+U(24),mid-size/2,size,size);
                using(var p=new Pen(Stroke,U(12)))g.DrawEllipse(p,ring);
                if(busy>0)using(var p=new Pen(Jade,U(12))){g.DrawArc(p,ring,-90,360f*busy/Math.Max(1,total));}
                TextRenderer.DrawText(g,total==0?"—":(100d*busy/total).ToString("0")+"%",Face(size<U(112)?19:24,FontStyle.Bold),
                    ring,Navy,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
                int tx=ring.Right+U(25);
                string[] lines={"已用  "+busy,"空闲  "+(total-busy),over>0?"超额  +"+over:"总计  "+total};
                for(int i=0;i<3;i++){
                    int y=mid+(i-1)*U(31);
                    using(var b=new SolidBrush(i==0?Jade:i==1?Stroke:over>0?Warning:Ocean))g.FillRectangle(b,tx,y-U(4),U(8),U(8));
                    WriteLine(g,lines[i],bodyFont,Navy,new Rectangle(tx+U(15),y-U(13),w-tx-U(16),U(26)));
                }
            }
            Rectangle PlotLabel(int cx,int top,int width){return new Rectangle(cx-width/2,top,width,U(20));}
        }
    }
}
