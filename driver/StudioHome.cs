namespace ComsolCli
{
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    public sealed partial class Terminal
    {
        // Inactive peers have no visible catalogue. Keep their live activity independent
        // from the active device's job cursor and submission/permission context.
        readonly Dictionary<string,UiJob[]> dashboard=new Dictionary<string,UiJob[]>();
        public void SetDashboard(string id,UiJob[] items) {
            lock(sync) {
                dashboard[id]=items??new UiJob[0];
                dirty=true;
            }
        }
        public void SetLocalDashboard(UiJob[] jobs,int total,int ended) {
            lock(sync) {
                if(!remote) SetJobs(jobs,total,ended);
                SetDashboard("local",jobs==null?null:(UiJob[])jobs.Clone());
            }
        }

        sealed class ProjectStrip : System.Windows.Forms.Panel
        {
            public sealed class Project {
                public string Device,Id,Name,Dir,Status;
                public int Percent;
                public bool Online;
            }
            readonly List<Project> projects=new List<Project>();
            readonly List<float> values=new List<float>();
            public Action<string,string> Open;
            int first,visible,hover=-1;
            public int Capacity { get { return Math.Max(1,Math.Min(5,Width/Math.Max(1,Height*5/2))); } }
            public ProjectStrip() { DoubleBuffered=true; ResizeRedraw=true; BackColor=Paper; }
            public int Count { get { return projects.Count; } }
            public void Bind(Terminal ui) {
                var next=new List<Project>();
                var idle=new List<Project>();
                foreach(var d in ui.devices) {
                    if(!d.Local && (!d.Paired || !d.Controller)) continue;
                    UiJob[] jobs;
                    if(!ui.dashboard.TryGetValue(d.Id,out jobs)) jobs=d.Id==ui.activeId?ui.workspace.snapshot:null;
                    int start=next.Count;
                    if(d.Online && jobs!=null) foreach(var j in jobs) {
                        if(j==null || (j.Status!="running" && j.Status!="pending")) continue;
                        next.Add(new Project { Device=d.Name,Id=d.Id,Name=j.Name,Dir=j.Dir,Online=true,
                            Percent=j.Status=="pending"?-1:Math.Min(100,j.Pct),
                            Status=j.Status=="pending"?"排队":String.IsNullOrEmpty(j.Stage)?"运行中":j.Stage });
                    }
                    if(next.Count==start) idle.Add(new Project {Device=d.Name,Id=d.Id,Online=d.Online,Percent=-1,
                        Name=!d.Online?"等待重新连接":String.IsNullOrEmpty(d.Detail)?"暂无运行作业":d.Detail,Status=d.Status});
                }
                // Interleave devices, so one large batch cannot hide all other hosts.
                var grouped=new Dictionary<string,Queue<Project>>();
                foreach(var p in next) {
                    if(!grouped.ContainsKey(p.Id)) grouped[p.Id]=new Queue<Project>();
                    grouped[p.Id].Enqueue(p);
                }
                int left=next.Count;
                next.Clear();
                while(left>0) foreach(var d in ui.devices) {
                    Queue<Project> q;
                    if(grouped.TryGetValue(d.Id,out q) && q.Count>0) { next.Add(q.Dequeue()); left--; }
                }
                next.AddRange(idle);
                bool changed=projects.Count!=next.Count;
                for(int i=0;i<next.Count;i++) {
                    var n=next[i];
                    if(i>=projects.Count) { values.Add(Math.Max(0,n.Percent)); changed=true; continue; }
                    var old=projects[i];
                    if(old.Id!=n.Id || old.Dir!=n.Dir) { values[i]=Math.Max(0,n.Percent); changed=true; }
                    if(n.Device!=old.Device || n.Percent!=old.Percent || n.Status!=old.Status || n.Name!=old.Name) changed=true;
                }
                if(values.Count>next.Count) values.RemoveRange(next.Count,values.Count-next.Count);
                projects.Clear(); projects.AddRange(next);
                if(changed) Invalidate();
            }
            public void Animate() {
                bool changed=false;
                for(int i=first;i<Math.Min(first+visible,values.Count);i++) {
                    float delta=Math.Max(0,projects[i].Percent)-values[i];
                    if(delta==0) continue;
                    values[i]+=Math.Abs(delta)<.3f?delta:delta*.28f;
                    changed=true;
                }
                if(changed) Invalidate();
            }
            public void ScrollBy(int step) {
                first=Math.Max(0,Math.Min(first+step,projects.Count-visible)); Invalidate();
            }
            protected override void OnMouseWheel(MouseEventArgs e) { ScrollBy(e.Delta<0?1:-1); }
            int Slot(int x) { return first+x/Math.Max(1,(Width+12)/Math.Max(1,visible)); }
            protected override void OnMouseMove(MouseEventArgs e) {
                int index=Slot(e.X);
                if(hover==index) return;
                hover=index; Cursor=index<Count && projects[index].Online?Cursors.Hand:Cursors.Default; Invalidate();
            }
            protected override void OnMouseLeave(EventArgs e) { hover=-1; Invalidate(); }
            protected override void OnMouseClick(MouseEventArgs e) {
                int i=Slot(e.X);
                if(e.Button==MouseButtons.Left && i<Count && projects[i].Online) Open(projects[i].Id,projects[i].Dir);
            }
            protected override void OnPaint(PaintEventArgs e) {
                int h=Height, pad=Math.Max(8,h/7);
                visible=Math.Max(1,Math.Min(Count,Capacity));
                first=Math.Max(0,Math.Min(first,Count-visible));
                int step=(Width+12)/visible;
                for(int i=first;i<Math.Min(first+visible,Count);i++) {
                    var p=projects[i];
                    int x=(i-first)*step,w=step-12;
                    Color accent=p.Percent>=0?Ocean:p.Online?Jade:Slate;
                    e.Graphics.FillRectangle(Brushes.White,x,0,w,h);
                    using(var pen=new Pen(hover==i?Ocean:Stroke)) e.Graphics.DrawRectangle(pen,x,0,w-1,h-1);
                    using(var b=new SolidBrush(accent)) e.Graphics.FillEllipse(b,x+pad,h/4-4,8,8);
                    WriteLine(e.Graphics,p.Device,Font,Slate,new Rectangle(x+pad+14,1,w-2*pad-98,h/2));
                    WriteLine(e.Graphics,p.Status,Font,accent,new Rectangle(x+w-pad-85,1,85,h/2),true);
                    WriteLine(e.Graphics,p.Name,Font,Navy,new Rectangle(x+pad,h*4/10,w-2*pad-48,h*4/10));
                    if(p.Percent>=0) {
                        WriteLine(e.Graphics,p.Percent+"%",Font,Ocean,new Rectangle(x+w-pad-50,h*4/10,50,h*4/10),true);
                        using(var b=new SolidBrush(Stroke)) e.Graphics.FillRectangle(b,x+pad,h-pad, w-pad*2,4);
                        using(var b=new SolidBrush(Ocean)) e.Graphics.FillRectangle(b,x+pad,h-pad,(w-2*pad)*values[i]/100f,4);
                    }
                }
            }
        }

        sealed partial class Window
        {
            readonly StudioPanel home=new StudioPanel();
            readonly ProjectStrip strip=new ProjectStrip();
            readonly PickList[] picks={new PickList(),new PickList()};
            readonly Label[] totals={Caption("",Ocean),Caption("",Ocean)};
            readonly Label[] missing={Caption("没有模型，请检查设置中的模型目录",Slate),Caption("暂无配方",Slate)};
            readonly Button[] modes=new Button[3], all=new Button[2];
            readonly Label projects=Caption("计算概览",Navy), cpuTitle=Caption("CPU 分配",Navy);
            readonly Label summary=Caption("",Slate);
            readonly ComboBox cpu=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat};
            Button previous,next,submit,again,reload,archive;
            bool binding;
            void BuildHome() {
                home.BackColor=Paper;
                previous=Tool("‹",delegate {strip.ScrollBy(-1);});
                next=Tool("›",delegate {strip.ScrollBy(1);});
                reload=Tool("刷新",delegate {Run(ConsoleKey.N);});
                archive=Tool("归档模型",delegate {Modify(delegate { ui.workspace.pane=0; ui.Key(ConsoleKey.R,'\0',false,false); });});
                submit=Tool("提交作业",delegate {Run(ConsoleKey.Enter);},true);
                again=Tool("连续提交",delegate {Run(ConsoleKey.Enter,true);});
                home.Controls.AddRange(new Control[]{projects,previous,next,strip,cpu,cpuTitle,summary,submit,again,reload,archive});
                strip.Open=OpenProject;
                cpu.SelectedIndexChanged+=delegate {
                    if(binding || cpu.SelectedIndex<0) return;
                    Modify(delegate { if(cpu.SelectedIndex<=ui.workspace.layout.Length) { ui.workspace.cpu=cpu.SelectedIndex; ui.workspace.pane=2; } });
                };
                for(int i=0;i<3;i++) {
                    int mode=i;
                    modes[i]=Tool(Modes[i],delegate { Modify(delegate {
                        ui.Current.CommitNumbers(); ui.workspace.mode=mode;
                        if(mode==1 && ui.workspace.pane==1) ui.workspace.pane=2;
                    }); });
                    home.Controls.Add(modes[i]);
                }
                for(int i=0;i<2;i++) {
                    int pane=i;
                    all[i]=Tool("全选",delegate {Modify(delegate {
                        ui.workspace.pane=pane;
                        if(ui.Current.Count==ui.Current.Items.Length) ui.Current.ClearSelection();
                        else ui.Current.All();
                    });});
                    picks[i].Pick=delegate(int index) {
                        Modify(delegate {
                            var list=picks[pane].Data;
                            if(list!=(pane==0?ui.Models:ui.workspace.recipes) || index>=list.Items.Length) return;
                            ui.Current.CommitNumbers();

                            if(!list.HasMarks && list.Count>0) list.Toggle(); // Pin the initial implicit selection.
                            ui.workspace.pane=pane; list.Index=index;
                            list.Toggle();
                        });
                    };
                    home.Controls.AddRange(new Control[]{totals[i],all[i],picks[i],missing[i]});
                }
            }
            void LayoutHome() {
                int w=home.ClientSize.Width,h=home.ClientSize.Height;
                if(w<1 || h<1) return;
                int line=U(32),gap=U(12),y=0;
                projects.SetBounds(0,y,w-2*line,line);
                previous.SetBounds(w-2*line-4,y,line,line); next.SetBounds(w-line,y,line,line);
                y+=line+U(7);
                strip.SetBounds(0,y,w,h<U(580)?U(78):U(99));
                previous.Visible=next.Visible=strip.Count>strip.Capacity;
                y+=strip.Height+U(17);
                int mw=U(109);
                for(int i=0;i<3;i++) modes[i].SetBounds(i*mw,y,mw,line);
                reload.SetBounds(w-U(75),y,U(75),line);
                archive.SetBounds(w-U(177),y,U(94),line);
                y+=line+gap;
                int half=ui.workspace.mode==1?w:(w-gap)*54/100;
                int bottom=h-U(56);
                for(int i=0;i<2;i++) {
                    int x=i==0?0:half+gap, width=i==0?half:w-x;
                    bool show=i==0 || ui.workspace.mode!=1;
                    totals[i].Visible=all[i].Visible=picks[i].Visible=show;
                    missing[i].Visible=show && picks[i].Items.Count==0;
                    if(!show) continue;
                    totals[i].SetBounds(x,y,width-U(78),line);
                    all[i].SetBounds(x+width-U(76),y,U(76),line);
                    picks[i].ItemHeight=U(36);
                    picks[i].SetBounds(x,y+line+6,width,Math.Max(20,bottom-y-line-6));
                    missing[i].SetBounds(x+gap,y+line+10,width-gap*2,line);
                    if(missing[i].Visible) missing[i].BringToFront();
                }
                int cy=bottom+U(17),btn=U(108);
                cpuTitle.SetBounds(0,cy,U(83),line);
                int cw=Math.Min(U(285),w/3);
                cpu.SetBounds(U(84),cy+2,cw,line);
                summary.SetBounds(U(96)+cw,cy,w-U(112)-cw-btn*2,line);
                again.SetBounds(w-btn*2-gap,cy,btn,line+3);
                submit.SetBounds(w-btn,cy,btn,line+3);
            }
            void BindHome() {
                strip.Bind(ui);
                projects.Text="计算概览";

                for(int i=0;i<3;i++) {
                    modes[i].BackColor=ui.workspace.mode==i?Ocean:Snow;
                    modes[i].ForeColor=ui.workspace.mode==i?Snow:Navy;
                }
                for(int i=0;i<2;i++) {
                    var list=i==0?ui.Models:ui.workspace.recipes;
                    picks[i].Bind(list,ui.workspace.pane==i);
                    totals[i].Text=(i==0?"模型":"导出配方")+"    "+list.Count+" / "+list.Items.Length+
                        (list.Numbers.Length==0?"":"    编号 "+list.Numbers);
                    totals[i].ForeColor=ui.workspace.pane==i?Ocean:Slate;
                    all[i].Text=list.Count>0 && list.Count==list.Items.Length?"清空":"全选";
                }
                binding=true;
                try {
                    var opts=new List<string>();
                    opts.Add("自动分配    ·    负载 "+ui.Usage(-1));
                    foreach(var group in ui.workspace.layout)
                        opts.Add("G"+group.Id+"    "+group.Count+" 核    ·    "+ui.Usage(group.Id));
                    if(!cpu.DroppedDown) {
                        if(cpu.Items.Count!=opts.Count) { cpu.Items.Clear(); cpu.Items.AddRange(opts.ToArray()); }
                        else for(int i=0;i<opts.Count;i++) if(!opts[i].Equals(cpu.Items[i])) cpu.Items[i]=opts[i];
                        cpu.SelectedIndex=ui.workspace.cpu;
                    }
                } finally { binding=false; }
                summary.Text=ui.Models.Count+" 个模型"+(ui.workspace.mode==1?"":"   /   "+ui.workspace.recipes.Count+" 份配方");
                submit.Enabled=again.Enabled=ui.workspace.ready && ui.Active.Selectable && ui.Models.Count>0 &&
                    (ui.workspace.mode==1 || ui.workspace.recipes.Count>0);
                archive.Visible=!ui.remote;
                archive.Enabled=ui.Models.Count>0;
                ui.rows=Math.Max(1,picks[0].Height/Math.Max(1,picks[0].ItemHeight));
                ui.cpuPageSize=Math.Max(1,ui.workspace.layout.Length);
                LayoutHome();
            }
        }
    }
}
