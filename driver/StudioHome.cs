namespace ComsolCli
{
    using System.Collections.Generic;
    using System.Linq;
    using ComsolCli.Workflows;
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
            int first,visible,hover=-1,pan;
            readonly WheelMotion motion;
            int StepWidth {get{return Math.Max(1,(Width+12)/Math.Max(1,visible));}}
            int Pan(int delta) {
                int step=StepWidth,old=first*step+pan;
                int next=Math.Max(0,Math.Min((Count-visible)*step,old+delta));
                first=next/step;pan=next%step;hover=-1;Invalidate();
                return next-old;
            }
            public int Capacity { get { return Math.Max(1,Math.Min(5,Width/Math.Max(1,Height*5/2))); } }
            public ProjectStrip() { motion=new WheelMotion(this,Pan); DoubleBuffered=true; ResizeRedraw=true; BackColor=Paper; }
            public int Count { get { return projects.Count; } }
            public void Bind(Terminal ui) {
                var next=new List<Project>();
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
                    if(next.Count==start) next.Add(new Project {Device=d.Name,Id=d.Id,Online=d.Online,Percent=-1,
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
                bool changed=projects.Count!=next.Count;
                for(int i=0;i<next.Count;i++) {
                    var n=next[i];
                    if(i>=projects.Count) { values.Add(Math.Max(0,n.Percent)); changed=true; continue; }
                    var old=projects[i];
                    if(old.Id!=n.Id || old.Dir!=n.Dir) { values[i]=Math.Max(0,n.Percent); changed=true; }
                    if(n.Online!=old.Online || n.Device!=old.Device || n.Percent!=old.Percent || n.Status!=old.Status || n.Name!=old.Name) changed=true;
                }
                if(values.Count>next.Count) values.RemoveRange(next.Count,values.Count-next.Count);
                projects.Clear(); projects.AddRange(next);
                if(changed) Invalidate();
            }
            public void Animate() {
                bool changed=false;
                for(int i=first;i<Math.Min(first+visible+1,values.Count);i++) {
                    float delta=Math.Max(0,projects[i].Percent)-values[i];
                    if(delta==0) continue;
                    values[i]+=!Appearance.Motion || Math.Abs(delta)<.3f?delta:delta*Math.Min(1f,42f/Appearance.Transition);
                    changed=true;
                }
                if(changed) Invalidate();
            }
            public void ScrollBy(int step) {motion.Add(step*StepWidth);}
            protected override void OnMouseWheel(MouseEventArgs e) {motion.Add(-e.Delta*StepWidth/120d);}
            int Slot(int x) { return first+(x+pan)/StepWidth; }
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
                int step=StepWidth;
                if(first+visible>=Count || pan>=step)pan=0;
                for(int i=first;i<Math.Min(first+visible+1,Count);i++) {
                    var p=projects[i];
                    int x=(i-first)*step-pan,w=step-12;
                    Color accent=p.Percent>=0?Ocean:p.Online?Jade:Slate;
                    DrawSurface(e.Graphics,Snow,x,0,w,h,11,hover==i?Ocean:Stroke);
                    // A hollow mark keeps offline devices distinct without hue.
                    if(p.Online) {
                        using(var b=new SolidBrush(accent))e.Graphics.FillEllipse(b,x+pad,h/4-4,8,8);
                    } else using(var ring=new Pen(accent,1.5f))e.Graphics.DrawEllipse(ring,x+pad,h/4-4,8,8);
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

        // Sampling updates only the meter values. The checked group lives in DeviceView.
        sealed class CpuStrip : Control {
            public Action<int> Choose;
            int[] ids=new int[0], loads=new int[0], cores=new int[0];
            int selected,first,hover=-1,pan;
            readonly WheelMotion motion;
            int Pan(int delta) {
                int old=first*Cell+pan;
                int next=Math.Max(0,Math.Min((ids.Length-VisibleGroups)*Cell,old+delta));
                first=next/Cell;pan=next%Cell;hover=-1;Invalidate();
                return next-old;
            }
            public int Selected {get{return selected;}}
            public int Capacity {get{return Math.Max(1,Width/Math.Max(1,Font.Height*5)-1);}}
            bool Paged {get{return ids.Length>Capacity;}}
            int VisibleGroups {get{return Math.Max(1,Math.Min(ids.Length,Capacity));}}
            int Arrow {get{return Paged?Font.Height+6:0;}}
            int Cell {get{return Math.Max(1,(Width-2*Arrow)/(VisibleGroups+1));}}
            public CpuStrip() {
                motion=new WheelMotion(this,Pan);
                BackColor=Paper; DoubleBuffered=ResizeRedraw=true; Cursor=Cursors.Hand;
                AccessibleName="CPU 处理器组"; AccessibleRole=AccessibleRole.Grouping;
                Resize+=delegate { Reveal(); };
            }
            void Reveal() {
                motion.Stop();pan=0;
                if(selected>0) first=Math.Max(selected-VisibleGroups,Math.Min(first,selected-1));
                first=Math.Max(0,Math.Min(first,ids.Length-VisibleGroups));
            }
            public void Bind(Terminal ui) {
                var layout=ui.workspace.layout;
                int index=ui.workspace.cpu;
                bool reset=ids.Length!=layout.Length,changed=reset || selected!=index;
                if(reset) {
                    ids=new int[layout.Length]; cores=new int[ids.Length]; loads=new int[ids.Length+1];
                }
                if(loads.Length==0) loads=new int[1];
                for(int i=0;i<=ids.Length;i++) {
                    if(i>0) {
                        var group=layout[i-1];
                        if(ids[i-1]!=group.Id || cores[i-1]!=group.Count) changed=true;
                        ids[i-1]=group.Id; cores[i-1]=group.Count;
                    }
                    int load=ui.Load(i==0?-1:ids[i-1]);
                    if(loads[i]!=load) { loads[i]=load; changed=true; }
                }
                if(selected!=index || reset) { selected=index; Reveal(); }
                if(changed) Invalidate();
            }
            int Hit(int x) {
                if(x<Arrow) return -2;
                if(x>=Width-Arrow) return -3;
                return x<Arrow+Cell?0:Math.Min(ids.Length,first+(x-Arrow+pan)/Cell);
            }
            protected override void OnMouseMove(MouseEventArgs e) {
                int i=Hit(e.X);
                if(i!=hover) {hover=i; Invalidate();}
            }
            protected override void OnMouseLeave(EventArgs e) {hover=-1; Invalidate();}
            void Scroll(int direction) {motion.Add(direction*Cell);}
            protected override void OnMouseWheel(MouseEventArgs e) {motion.Add(-e.Delta*Cell/120d);}
            protected override void OnMouseClick(MouseEventArgs e) {
                if(e.Button!=MouseButtons.Left) return;
                int index=Hit(e.X);
                if(index<0) Scroll(index==-2?-1:1);
                else if(index<=ids.Length) Choose(index);
            }
            protected override void OnPaint(PaintEventArgs e) {
                if(loads.Length==0) return;
                var g=e.Graphics;
                if(Paged) {
                    WriteLine(g,"‹",Font,Ocean,new Rectangle(2,0,Arrow,Height));
                    WriteLine(g,"›",Font,Ocean,new Rectangle(Width-Arrow+4,0,Arrow-4,Height));
                }
                var state=g.Save();
                for(int i=0;i<=Math.Min(ids.Length-first,VisibleGroups+1);i++) {
                    if(i==1)g.IntersectClip(new Rectangle(Arrow+Cell,0,Width-2*Arrow-Cell,Height));
                    int k=i==0?0:first+i, x=Arrow+i*Cell-(i==0?0:pan);
                    int w=Cell-5, pad=Math.Max(6,Font.Height/3);
                    bool on=selected==k;
                    DrawSurface(g,on?Ocean:hover==k?Ice:Snow,x,0,w,Height,9,on?Ocean:Stroke);
                    string name=k==0?"自动":"G"+ids[k-1];
                    string value=loads[k]<0?"—":loads[k]+"%";
                    var line=new Rectangle(x+pad,1,w-2*pad,Height/2-2);
                    WriteLine(g,name,Font,on?OnAccent:Navy,line);
                    WriteLine(g,value,Font,on?OnAccent:loads[k]>=90?Warning:Slate,line,true);
                    int y=Height/2-2;
                    int length=w-2*pad,track=Math.Max(3,Font.Height/5);
                    using(var b=new SolidBrush(on?Color.FromArgb(72,OnAccent):Stroke)) g.FillRectangle(b,x+pad,y,length,track);
                    if(loads[k]>0) using(var b=new SolidBrush(on?OnAccent:loads[k]>=90?Warning:Jade))
                        g.FillRectangle(b,x+pad,y,length*loads[k]/100,track);
                    WriteLine(g,k==0?"整机负载":cores[k-1]+" 逻辑核",Font,on?OnAccent:Slate,
                        new Rectangle(x+pad,y+track,w-2*pad,Height-y-track-1));
                }
                g.Restore(state);
            }
        }

        sealed partial class Window
        {
            readonly StudioPanel home=new StudioPanel();
            readonly ProjectStrip strip=new ProjectStrip();
            readonly PickList[] picks={new PickList(),new PickList()};
            readonly Label[] totals={Caption("",Ocean),Caption("",Ocean)};
            readonly Label[] missing={Caption("拖入 .mph 添加模型",Slate),Caption("拖入 .psd1 添加配方",Slate)};
            readonly Button[] modes=new Button[3], all=new Button[2];
            readonly Label projects=Caption("计算概览",Navy), cpuTitle=Caption("CPU 分配",Navy);
            readonly Label summary=Caption("",Slate);
            readonly CpuStrip cpu=new CpuStrip();
            Button previous,next,submit,again,archive,solver,recipeMenu;
            void ManageRecipes(){
                var menu=new StudioMenu{Font=bodyFont,BackColor=Snow,ForeColor=Navy,ShowImageMargin=false};
                string root=ui.RecipesPath;
                Action<string,string> folder=(title,path)=>{
                    var item=new ToolStripMenuItem(title){Padding=new Padding(U(6))};
                    item.Click+=delegate {
                        try{
                            System.IO.Directory.CreateDirectory(path);
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path){UseShellExecute=true});
                        }catch(Exception ex){Modify(delegate{ui.notice=ex.GetBaseException().Message;});}
                    };
                    menu.Items.Add(item);
                };
                folder("打开本机配方目录",root);
                Action<string,string> library=(title,path)=>{
                    menu.Items.Add(new ToolStripSeparator());
                    folder("打开"+title+"目录",path);
                    var list=ui.workspace.recipes;
                    var selected=list.Selected();
                    if(ui.remote||list.Files==null||selected.Length==0)return;
                    var files=selected.Select(i=>list.Files[i]).ToArray();
                    if(files.Any(f=>String.IsNullOrEmpty(f.Path)||String.Equals(System.IO.Path.GetDirectoryName(f.Path),path,StringComparison.OrdinalIgnoreCase)))return;
                    var copy=new ToolStripMenuItem("将选中的 "+files.Length+" 份复制到"+title){Padding=new Padding(U(6))};
                    copy.Click+=delegate {
                        int count=0;
                        try{
                            if(CatalogFile.Changed(files))throw new InvalidOperationException("配方已变化，请重新选择");
                            System.IO.Directory.CreateDirectory(path);
                            foreach(var f in files){
                                string dest=System.IO.Path.Combine(path,System.IO.Path.GetFileName(f.Path));
                                if(System.IO.File.Exists(dest))continue;
                                System.IO.File.Copy(f.Path,dest,false);count++;
                            }
                            Modify(delegate{ui.notice="已复制 "+count+" 份，同名跳过 "+(files.Length-count)+" 份";});
                        }catch(Exception ex){Modify(delegate{ui.notice="已复制 "+count+" 份 · "+ex.GetBaseException().Message;});}
                    };
                    menu.Items.Add(copy);
                };
                if(!Yes(ui.teamData,"RecipeWorker")){
                    library("个人同步",System.IO.Path.Combine(root,"个人同步"));
                    string team=ui.teamData.Text("RecipePublisher");
                    if(System.Text.RegularExpressions.Regex.IsMatch(team,@"\A[a-f0-9]{32}\z"))
                        library("团队共享",System.IO.Path.Combine(root,"团队共享",team));
                }
                menu.Closed+=delegate{if(IsHandleCreated)BeginInvoke(new Action(menu.Dispose));else menu.Dispose();};
                menu.Show(recipeMenu,new Point(0,recipeMenu.Height));
            }
            string[] SolverOptions(){
                if(ui.teamData.Text("Device")!=ui.activeId)return new string[0];
                return ui.teamData.Text(ui.TeamMode=="团队自动"?"Pool":"Solvers").Split('|')
                    .Where(x=>System.Text.RegularExpressions.Regex.IsMatch(x,@"\A[1-9][0-9]?\.[0-9]{1,2}\z")).Distinct().ToArray();
            }
            ContextMenuStrip SolverMenu(){
                var target=ui.workspace;
                var menu=new StudioMenu{Font=bodyFont,BackColor=Snow,ForeColor=Navy,ShowImageMargin=false,ShowCheckMargin=true};
                string current=ui.TeamMode=="团队自动"?"":ui.teamData.Text("DefaultSolver");
                foreach(var value in new[]{""}.Concat(SolverOptions())){
                    string release=value;
                    var item=new ToolStripMenuItem(release!=""?"COMSOL "+release:"计算端默认"+(current==""?"":"  "+current)){
                        Checked=target.comsolVersion==release,Padding=new Padding(U(6))};
                    item.Click+=delegate{
                        Modify(delegate{if(ui.workspace==target)target.comsolVersion=release;});
                    };
                    menu.Items.Add(item);
                }
                return menu;
            }
            void ChooseSolver(){
                var menu=SolverMenu();
                menu.Closed+=delegate{if(IsHandleCreated)BeginInvoke(new Action(menu.Dispose));else menu.Dispose();};
                menu.Show(solver,new Point(0,0),ToolStripDropDownDirection.AboveRight);
            }
            void BindSolver(){
                var options=SolverOptions();
                var release=ui.workspace.comsolVersion;
                bool missing=release!=""&&!options.Contains(release);
                string current=ui.TeamMode=="团队自动"?"":ui.teamData.Text("DefaultSolver");
                solver.Visible=options.Length>0||release!="";
                solver.Text="COMSOL "+(release!=""?release:options.Contains(current)?current:"默认")+"  ▾";
                solver.ForeColor=missing?Danger:Navy;
                solver.Font=metaFont;
                string hint=missing?"该版本不可用，请重新选择":release!=""?"作业将使用 COMSOL "+release:"跟随计算端默认版本，点击指定版本";
                if(teamHints.GetToolTip(solver)!=hint)teamHints.SetToolTip(solver,hint);
            }
            void BuildHome() {
                home.BackColor=Paper;
                previous=Tool("‹",delegate {strip.ScrollBy(-1);});
                next=Tool("›",delegate {strip.ScrollBy(1);});
                archive=Tool("归档模型",delegate {Modify(delegate { ui.workspace.pane=0; ui.Key(ConsoleKey.R,'\0',false,false); });});
                recipeMenu=Tool("配方 ▾",ManageRecipes);
                recipeMenu.AccessibleName="管理配方";
                home.Controls.Add(recipeMenu);
                totals[1].Visible=false;
                solver=Tool("COMSOL 默认",ChooseSolver);solver.AccessibleName="选择 COMSOL 版本";
                home.Controls.Add(solver);
                submit=Tool("提交作业",delegate {Run(ConsoleKey.Enter);},true);
                again=Tool("连续提交",delegate {Run(ConsoleKey.Enter,true);});
                home.Controls.Add(teamMode);
                home.Controls.AddRange(new Control[]{projects,previous,next,strip,cpu,cpuTitle,summary,submit,again,archive});
                strip.Open=OpenProject;
                cpu.Choose=delegate(int index) {
                    Modify(delegate {
                        if(index<0 || index>ui.workspace.layout.Length || !ui.workspace.ready) return;
                        ui.Current.CommitNumbers();
                        ui.workspace.cpu=index; ui.workspace.pane=2;
                    });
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
                        ui.Current.CommitNumbers(); ui.workspace.pane=pane;
                        if(ui.Current.Count==ui.Current.Items.Length) ui.Current.ClearSelection();
                        else ui.Current.All();
                    });});
                    var pick=picks[i];
                    pick.Route=ProcessCmdKey;
                    pick.Choose=delegate(int index,bool ctrl,bool shift) {
                        Modify(delegate {
                            var list=pick.Data;
                            if(list!=(pane==0?ui.Models:ui.workspace.recipes) || index<0 || index>=list.Items.Length) return;
                            ui.Current.CommitNumbers();
                            ui.workspace.invalidNumber=false; ui.workspace.pane=pane;
                            list.Select(pick.Order,index,pick.AnchorIndex,ctrl,shift);
                            if(!shift) pick.AnchorIndex=index;
                        });
                    };
                    pick.Pick=delegate(int index) { pick.Choose(index,true,false); };
                    home.Controls.AddRange(new Control[]{totals[i],all[i],pick,missing[i]});
                    foreach(Control zone in new Control[]{pick,missing[i]}) {
                        zone.AllowDrop=true;
                        zone.DragEnter+=delegate(object sender,DragEventArgs e) {
                            if(DropFiles(e,pane)!=null) e.Effect=DragDropEffects.Link;
                        };
                        zone.DragDrop+=delegate(object sender,DragEventArgs e) {
                            var paths=DropFiles(e,pane);
                            if(paths==null) return;
                            int count=0;
                            try {
                                foreach(var file in paths) {
                                    AddShortcut(pane==0?ui.ModelsPath:ui.RecipesPath,file);
                                    count++;
                                }
                                Modify(delegate { ui.notice="已添加 "+count+" 个快捷方式"; });
                            } catch(Exception ex) { Modify(delegate { ui.notice="已添加 "+count+" 个，添加失败  "+ex.GetBaseException().Message; }); }
                        };
                    }
                }
            }
            string[] DropFiles(DragEventArgs e,int pane) {
                if(ui.remote || ui.busy || (e.AllowedEffect&DragDropEffects.Link)==0) return null;
                var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(paths==null || paths.Length==0) return null;
                foreach(string path in paths)
                    if(!String.Equals(System.IO.Path.GetExtension(path),pane==0?".mph":".psd1",StringComparison.OrdinalIgnoreCase)) return null;
                return paths;
            }
            static void AddShortcut(string dir,string file) {
                if(!System.IO.File.Exists(file)) throw new System.IO.FileNotFoundException(file);
                System.IO.Directory.CreateDirectory(dir);
                if(String.Equals(System.IO.Path.GetDirectoryName(file),dir.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("文件已在当前目录");
                string stem=System.IO.Path.Combine(dir,System.IO.Path.GetFileNameWithoutExtension(file));
                string dest=stem+".lnk";
                for(int i=2;System.IO.File.Exists(dest) || System.IO.File.Exists(System.IO.Path.ChangeExtension(dest,System.IO.Path.GetExtension(file)));i++)
                    dest=stem+" ("+i+").lnk";
                var type=Type.GetTypeFromProgID("WScript.Shell",true);
                object shell=Activator.CreateInstance(type),link=null;
                string temp=System.IO.Path.Combine(dir,"TEMP_"+Guid.NewGuid().ToString("N")+".lnk");
                try {
                    link=type.InvokeMember("CreateShortcut",System.Reflection.BindingFlags.InvokeMethod,null,shell,new object[]{temp});
                    link.GetType().InvokeMember("TargetPath",System.Reflection.BindingFlags.SetProperty,null,link,new object[]{file});
                    link.GetType().InvokeMember("Save",System.Reflection.BindingFlags.InvokeMethod,null,link,null);
                    System.IO.File.Move(temp,dest);
                } finally {
                    if(link!=null) System.Runtime.InteropServices.Marshal.ReleaseComObject(link);
                    System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
                    if(System.IO.File.Exists(temp)) System.IO.File.Delete(temp);
                }
            }
            bool HomeKey(Keys data) {
                if(page==home && data==Keys.F5) { Run(ConsoleKey.N); return true; }
                if(page==home && ui.workspace.pane==2 && (data==Keys.Left || data==Keys.Right)) {
                    Run(data==Keys.Left?ConsoleKey.UpArrow:ConsoleKey.DownArrow); return true;
                }
                if(page!=home || ui.workspace.pane>1) return false;
                Keys key=data&Keys.KeyCode;
                var pick=picks[ui.workspace.pane];
                if(pick.Data==null || pick.Order.Length==0) return false;
                bool ctrl=(data&Keys.Control)!=0,shift=(data&Keys.Shift)!=0;
                if(ctrl && key==Keys.A) {
                    Modify(delegate {
                        if(pick.Data!=ui.Current) return;
                        ui.Current.Numbers="";
                        if(ui.Current.Count!=pick.Order.Length) ui.Current.All();
                    });
                    return true;
                }
                int row=Array.IndexOf(pick.Order,pick.Data.Index);
                int step=Math.Max(1,pick.DisplayedRowCount(false));
                switch(key) {
                    case Keys.Up: case Keys.W: row--; break;
                    case Keys.Down: case Keys.S: row++; break;
                    case Keys.PageUp: row-=step; break;
                    case Keys.PageDown: row+=step; break;
                    case Keys.Home: row=0; break;
                    case Keys.End: row=pick.Order.Length-1; break;
                    default: return false;
                }
                pick.Choose(pick.Order[Math.Max(0,Math.Min(pick.Order.Length-1,row))],ctrl,shift);
                return true;
            }
            void LayoutHome() {
                int w=home.ClientSize.Width,h=home.ClientSize.Height;
                if(w<1 || h<1) return;
                int line=U(32),gap=U(12),y=0;
                projects.SetBounds(0,y,w-2*line,line);
                previous.SetBounds(w-2*line-4,y,line,line); next.SetBounds(w-line,y,line,line);
                y+=line+U(5);
                strip.SetBounds(0,y,w,h<U(420)?U(60):h<U(580)?U(78):U(99));
                previous.Visible=next.Visible=strip.Count>strip.Capacity;
                y+=strip.Height+gap;
                int half=(w-gap)/2,bottom=h-U(82);
                int right=half+gap,mw=Math.Min(U(104),(w-right-U(161))/3);
                int space=mw>=U(86)?U(3):0;
                int longMode=mw+U(16),shortMode=mw-U(8)-space;
                int start=w-U(69)-3*mw;
                modes[0].SetBounds(start,y,longMode,line);
                for(int i=1;i<3;i++) modes[i].SetBounds(start+longMode+space+(shortMode+space)*(i-1),y,shortMode,line);
                recipeMenu.SetBounds(right,y,start-right-U(2),line);
                archive.SetBounds(half-U(168),y,U(98),line);
                for(int i=0;i<2;i++) {
                    int x=i==0?0:right, width=i==0?half:w-x;
                    totals[i].SetBounds(x,y,i==0?width-U(170):start-x,line);
                    all[i].SetBounds(x+width-U(60),y,U(60),line);
                    int top=y+line+U(9);
                    picks[i].SetBounds(x,top,width,Math.Max(20,bottom-top));
                    picks[i].Fit(U(100),bodyFont,metaFont);
                    missing[i].SetBounds(x+gap,top+U(34),width-gap*2,line);
                    missing[i].BackColor=Snow;
                    missing[i].Visible=picks[i].RowCount==0;
                    if(missing[i].Visible) missing[i].BringToFront();
                }
                int cy=bottom+U(12),btn=U(w<U(850)?92:106),picker=solver.Visible?U(139)+gap:0,edge=w-btn*2-gap-picker;
                if(solver.Visible)solver.SetBounds(w-btn-picker,cy+U(31),picker-gap,U(37));
                cpuTitle.SetBounds(0,cy,U(94),U(30));
                teamMode.SetBounds(0,cy+U(31),U(91),U(35));
                cpu.SetBounds(U(96),cy,Math.Min(edge-U(110),Math.Max(U(428),(ui.workspace.layout.Length+1)*U(132))),U(68));
                summary.SetBounds(edge,cy,w-edge,U(25));
                again.SetBounds(edge,cy+U(31),btn,U(37));
                submit.SetBounds(w-btn,cy+U(31),btn,U(37));
            }
            void BindHome() {
                BindSolver();
                teamMode.Visible=TeamProgress()||ui.teamData.Rows("Devices").Any();
                strip.Bind(ui);
                projects.Font=cpuTitle.Font=totals[0].Font=totals[1].Font=sectionFont;
                for(int i=0;i<3;i++) {
                    bool current=ui.workspace.mode==i;
                    bool compact=home.Width<U(945);
                    modes[i].Font=compact?metaFont:bodyFont;
                    if(modes[i].Tag is bool && (bool)modes[i].Tag==current) continue;
                    modes[i].Tag=current;
                    modes[i].BackColor=current?Ocean:Snow;
                    modes[i].ForeColor=current?OnAccent:Navy;
                    modes[i].FlatAppearance.MouseOverBackColor=current?AccentHover:Ice;
                    modes[i].FlatAppearance.MouseDownBackColor=current?Ocean:Ice;
                    modes[i].FlatAppearance.BorderColor=current?Ocean:Stroke;
                }
                for(int i=0;i<2;i++) {
                    var list=i==0?ui.Models:ui.workspace.recipes;
                    bool enabled=i==0 || ui.workspace.mode!=1;
                    picks[i].Enabled=all[i].Enabled=enabled;
                    if(list.Items.Length==0){
                        picks[i].EmptyTitle=!ui.workspace.ready?"正在读取工作区":i==0?"暂无模型":"暂无配方";
                        picks[i].EmptyHint=!ui.workspace.ready?"":i==0?(ui.remote?"请检查计算端模型目录。":"拖入模型，或放入模型目录。"):"请检查配方目录。";
                    }
                    picks[i].Bind(list);
                    string title=i==0?"模型":"配方";
                    if(i==0 || home.Width>=U(1010)) title+="   "+list.Count+" / "+list.Items.Length;
                    totals[i].Text=list.Numbers.Length==0?title:"编号 "+list.Numbers;
                    if(i==1){
                        recipeMenu.Enabled=!String.IsNullOrEmpty(ui.RecipesPath);
                        recipeMenu.Text=(recipeMenu.Width<U(128)&&list.Numbers.Length==0?"配方":totals[i].Text)+" ▾";
                    }
                    totals[i].ForeColor=ui.workspace.pane==i?Ocean:Slate;
                    all[i].Text=list.Count>0 && list.Count==list.Items.Length?"清空":"全选";
                }
                cpu.Font=summary.Font=metaFont;
                cpu.Bind(ui);
                summary.TextAlign=ContentAlignment.MiddleCenter;
                summary.Text=ui.Models.Count+" 个模型"+(ui.workspace.mode==1?"":"   /   "+ui.workspace.recipes.Count+" 份配方");
                submit.Enabled=again.Enabled=ui.workspace.ready && ui.Active.Selectable && ui.Models.Count>0 &&
                    (ui.workspace.mode==1 || ui.workspace.recipes.Count>0);
                archive.Visible=!ui.remote;
                archive.Enabled=ui.Models.Count>0;
                ui.rows=Math.Max(1,picks[0].Height/Math.Max(1,picks[0].ItemHeight));
                ui.cpuPageSize=cpu.Capacity;
                LayoutHome();
            }
        }
    }
}
