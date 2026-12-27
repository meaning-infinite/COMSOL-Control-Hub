namespace ComsolCli {
    using System;
    using System.IO;
    using System.Drawing;
    using System.Collections.Generic;
    using System.Windows.Forms;

    public sealed partial class Terminal {
        // The hub owns the link. Never accept a remote path as a local destination.
        public string TransferFolder {get;set;}
        string transferId, transferStage, transferNote, transferResult;
        int transferMask, transferPercent;
        long transferSequence;
        bool transferSuccess;

        public void SetTransferState(string id, int mask, string stage, string note, int percent,
                                     long sequence, bool success, string result) {
            lock(sync) {
                if(transferId!=id || transferMask!=mask || transferStage!=stage || transferNote!=note ||
                    transferPercent!=percent || transferSequence!=sequence || transferSuccess!=success ||
                    transferResult!=result) dirty=true;
                transferId=id; transferMask=mask; transferStage=stage; transferNote=note;
                transferPercent=percent; transferSequence=sequence;
                transferSuccess=success; transferResult=result;
            }
        }

        internal sealed class TransferPage : UserControl {
            sealed class Selection {
                public string Folder=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                public string File, Job;
                public long Sequence;
            }
            string SelectionFile(string id) {
                if(String.IsNullOrEmpty(ui.TransferFolder) || !System.Text.RegularExpressions.Regex.IsMatch(
                    id,@"\A(local|legacy|[a-f0-9]{32})\z")) return null;
                return Path.Combine(ui.TransferFolder,"transfer-"+id+".txt");
            }
            Selection Restore(string id) {
                var value=new Selection();
                string file=SelectionFile(id);
                if(file!=null && File.Exists(file)) {
                    try {
                        string[] lines=File.ReadAllLines(file);
                        if(lines.Length==3 && System.Text.RegularExpressions.Regex.IsMatch(lines[0],@"^[a-zA-Z]:\\")) {
                            value.Folder=lines[0]; value.File=lines[1]; value.Job=lines[2];
                        }
                    } catch(IOException) {} catch(UnauthorizedAccessException) {}
                }
                return value;
            }
            void Remember() {
                string file=SelectionFile(device);
                if(file==null || reading || selection==null) return;
                string temp=Path.Combine(ui.TransferFolder,"TEMP_"+Guid.NewGuid().ToString("N"));
                try {
                    try {
                        File.WriteAllLines(temp,new[]{selection.Folder,selection.File??"",selection.Job??""});
                        if(File.Exists(file)) File.Replace(temp,file,null); else File.Move(temp,file);
                    } finally { File.Delete(temp); }
                } catch(IOException) { error="无法记住本次选择"; }
                  catch(UnauthorizedAccessException) { error="无法记住本次选择"; }
            }
            protected override void Dispose(bool disposing) {
                if(disposing) { generation++; Remember(); }
                base.Dispose(disposing);
            }
            readonly Dictionary<string,Selection> selections=new Dictionary<string,Selection>();
            readonly Terminal ui;
            readonly Action refresh;
            readonly Color ink=Color.FromArgb(24,86,158);
            readonly Label host=new Label(), peer=new Label(), status=new Label(), scope=new Label(), count=new Label();
            readonly TextBox path=new TextBox(), remotePath=new TextBox();
            readonly ListView local=new ListView(), results=new ListView();
            readonly Button up=new Button(), browse=new Button(), reload=new Button(), send=new Button(),
                request=new Button(), download=new Button();
            readonly ProgressBar progress=new ProgressBar();
            Selection selection;
            string device, signature, error;
            bool reading, rebuilding;
            volatile int generation;

            public TransferPage(Terminal ui, Action refresh) {
                this.ui=ui; this.refresh=refresh;
                BackColor=Color.White;
                Font=new Font("Microsoft YaHei UI",9);
                foreach(Label label in new[]{host,peer,status,scope,count}) {
                    label.ForeColor=ink; label.TextAlign=ContentAlignment.MiddleLeft;
                    label.AutoEllipsis=true; label.UseMnemonic=false;
                    Controls.Add(label);
                }
                host.Text="本地主机  ·  "+Environment.MachineName;
                Controls.AddRange(new Control[]{path,remotePath,progress});
                path.BorderStyle=remotePath.BorderStyle=BorderStyle.FixedSingle;
                remotePath.ReadOnly=true;
                remotePath.BackColor=Color.WhiteSmoke;
                Setup(local,"文件名","大小","修改日期");
                Setup(results,"作业结果","状态","提交时间");
                AddButton(up,"上级",delegate {
                    var parent=Directory.GetParent(selection.Folder);
                    if(parent!=null) ReadFolder(parent.FullName,null);
                });
                AddButton(browse,"浏览",delegate {
                    using(var dialog=new FolderBrowserDialog()) {
                        dialog.SelectedPath=selection.Folder;
                        if(dialog.ShowDialog(FindForm())==DialogResult.OK) ReadFolder(dialog.SelectedPath,null);
                    }
                });
                AddButton(reload,"刷新",delegate { ReadFolder(path.Text,selection.File); });
                AddButton(send,"发送至收件箱 →",delegate { Dispatch("SendFile"); });
                AddButton(request,"← 请对端选文件",delegate { Dispatch("ReceiveFile"); });
                AddButton(download,"← 下载结果",delegate { Dispatch("Download"); });
                path.KeyDown+=delegate(object sender,KeyEventArgs e) {
                    if(e.KeyCode==Keys.Enter) { e.SuppressKeyPress=true; ReadFolder(path.Text,null); }
                };
                path.TextChanged+=delegate { if(selection!=null) SyncButtons(); };
                local.DoubleClick+=delegate {
                    var item=Selected(local);
                    if(item!=null && item.Tag is DirectoryInfo) ReadFolder(((DirectoryInfo)item.Tag).FullName,null);
                };
                local.SelectedIndexChanged+=delegate {
                    if(rebuilding||selection==null) return;
                    var item=Selected(local);
                    selection.File=item==null?null:((FileSystemInfo)item.Tag).FullName;
                    Remember();
                    SyncButtons();
                };
                results.SelectedIndexChanged+=delegate {
                    if(rebuilding||selection==null) return;
                    var item=Selected(results);
                    selection.Job=item==null?null:(string)item.Tag;
                    Remember();
                    SyncButtons();
                };
                Resize+=delegate { Arrange(); };
                Arrange();
            }
            void Setup(ListView list, string first, string second, string third) {
                list.View=System.Windows.Forms.View.Details;
                list.MultiSelect=false; list.FullRowSelect=true; list.HideSelection=false;
                list.ShowItemToolTips=true; list.BorderStyle=BorderStyle.None;
                list.OwnerDraw=true;
                var sizing=new ImageList { ImageSize=new Size(1,Math.Max(32,list.Font.Height+12)) };
                list.SmallImageList=sizing;
                list.Disposed+=delegate { sizing.Dispose(); };
                list.DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs e) {
                    using(var brush=new SolidBrush(Color.FromArgb(235,241,248))) e.Graphics.FillRectangle(brush,e.Bounds);
                    var bounds=e.Bounds; bounds.Inflate(-8,0);
                    TextRenderer.DrawText(e.Graphics,e.Header.Text,Font,bounds,ink,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
                };
                list.DrawItem+=delegate(object sender,DrawListViewItemEventArgs e) { };
                list.DrawSubItem+=delegate(object sender,DrawListViewSubItemEventArgs e) {
                    Rectangle r=e.Bounds;
                    if(e.ColumnIndex==0) r.Width=list.Columns[0].Width;
                    using(var brush=new SolidBrush(e.Item.Selected?Color.FromArgb(218,235,255):Color.White))
                        e.Graphics.FillRectangle(brush,r);
                    e.Graphics.DrawLine(Pens.AliceBlue,r.Left,r.Bottom-1,r.Right,r.Bottom-1);
                    if(e.ColumnIndex==0) {
                        int x=r.X+9,y=r.Y+r.Height/2;
                        if(e.Item.Tag is DirectoryInfo) {
                            e.Graphics.FillRectangle(Brushes.Goldenrod,x,y-6,8,4);
                            e.Graphics.FillRectangle(Brushes.SandyBrown,x,y-4,17,11);
                        } else if(list==results) {
                            e.Graphics.FillRectangle(Brushes.Teal,x,y+1,3,6);
                            e.Graphics.FillRectangle(Brushes.Teal,x+6,y-6,3,13);
                            e.Graphics.FillRectangle(Brushes.Teal,x+12,y-3,3,10);
                        } else {
                            e.Graphics.DrawRectangle(Pens.SteelBlue,x,y-7,11,14);
                            e.Graphics.DrawLine(Pens.SteelBlue,x+3,y-2,x+8,y-2);
                            e.Graphics.DrawLine(Pens.SteelBlue,x+3,y+2,x+8,y+2);
                        }
                        r.X+=24; r.Width-=24;
                    }
                    r.Inflate(-6,0);
                    TextRenderer.DrawText(e.Graphics,e.SubItem.Text,Font,r,Color.FromArgb(29,54,84),
                        TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
                };
                list.HeaderStyle=ColumnHeaderStyle.Nonclickable;
                list.Columns.Add(first); list.Columns.Add(second); list.Columns.Add(third);
                Controls.Add(list);
            }
            void AddButton(Button b,string caption,EventHandler click) {
                b.Text=caption; b.FlatStyle=FlatStyle.Flat; b.Cursor=Cursors.Hand;
                b.ForeColor=ink; b.FlatAppearance.BorderColor=Color.FromArgb(191,211,231);
                b.Click+=click; Controls.Add(b);
            }
            void Arrange() {
                int w=Math.Max(300,(Width-42)/2), x=w+28, bottom=Math.Max(225,Height-112);
                int h=Math.Max(30,path.PreferredHeight+4);
                host.SetBounds(14,5,w-146,h);
                up.SetBounds(w-124,5,46,h);
                reload.SetBounds(w-74,5,44,h);
                browse.SetBounds(w-26,5,44,h);
                peer.SetBounds(x,5,w,h);
                path.SetBounds(14,h+11,w,path.PreferredHeight);
                remotePath.SetBounds(x,h+11,w,path.PreferredHeight);
                int top=2*h+14;
                local.SetBounds(14,top,w,bottom-top-27);
                results.SetBounds(x,top,w,bottom-top-27);
                foreach(var list in new[]{local,results}) {
                    list.Columns[0].Width=w-206;
                    list.Columns[1].Width=76;
                    list.Columns[2].Width=106;
                }
                count.SetBounds(14,bottom-27,w,26); scope.SetBounds(x,bottom-27,w,26);
                send.SetBounds(14,bottom+2,w,35);
                request.SetBounds(x,bottom+2,w/2-4,35);
                download.SetBounds(x+w/2+4,bottom+2,w-w/2-4,35);
                status.SetBounds(14,bottom+41,2*w+14,33);
                progress.SetBounds(14,bottom+78,2*w+14,12);
            }
            static ListViewItem Selected(ListView list) {
                return list.SelectedItems.Count==0?null:list.SelectedItems[0];
            }
            static string Bytes(long size) {
                string[] units={"B","KB","MB","GB","TB"};
                int i=0; double d=size;
                while(d>=1024 && i<4){d/=1024;i++;}
                return d.ToString("0.#")+" "+units[i];
            }
            void ReadFolder(string value,string restore) {
                if(String.IsNullOrWhiteSpace(value)) {path.Text=selection.Folder; return;}
                int ticket=++generation;
                reading=true; error=null; status.Text="正在读取本机目录…"; count.Text="正在读取…"; SyncButtons();
                System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                    string folder=null, failure=null;
                    var rows=new List<ListViewItem>();
                    try {
                        var directory=new DirectoryInfo(value.Trim().Trim('"'));
                        foreach(var f in directory.EnumerateFileSystemInfos()) {
                            if(ticket!=generation) return;
                            if((f.Attributes & (FileAttributes.Hidden|FileAttributes.System))!=0) continue;
                            var file=f as FileInfo;
                            var row=new ListViewItem(new[]{f.Name,file==null?"文件夹":Bytes(file.Length),
                                f.LastWriteTime.ToString("yyyy-MM-dd")});
                            row.Tag=f; row.ToolTipText=f.FullName;
                            if(file==null) row.ForeColor=ink;
                            rows.Add(row);
                        }
                        rows.Sort(delegate(ListViewItem a,ListViewItem b) {
                            int order=(a.Tag is FileInfo).CompareTo(b.Tag is FileInfo);
                            return order!=0?order:StringComparer.CurrentCultureIgnoreCase.Compare(a.Text,b.Text);
                        });
                        folder=directory.FullName;
                    } catch(Exception ex) { failure=ex.Message; }
                    try {
                        BeginInvoke((Action)delegate {
                            if(ticket!=generation||IsDisposed) return;
                            reading=false;
                            if(failure==null) {
                                selection.Folder=path.Text=folder;
                                selection.File=null;
                                rebuilding=true;
                                local.BeginUpdate(); local.Items.Clear(); local.Items.AddRange(rows.ToArray()); local.EndUpdate();
                                foreach(var row in rows) {
                                    var name=((FileSystemInfo)row.Tag).FullName;
                                    if(name==restore) { selection.File=name; row.Selected=true; row.EnsureVisible(); break; }
                                }
                                rebuilding=false; Remember();
                            } else { error=failure; path.Text=selection.Folder; }
                            count.Text=local.Items.Count+" 项  ·  双击进入文件夹";
                            SyncButtons();
                            refresh();
                        });
                    } catch(InvalidOperationException) { }
                });
            }
            int Mask {
                get {
                    return device==ui.activeId && device==ui.transferId && ui.remote &&
                        ui.Active!=null && ui.Active.Selectable ? ui.transferMask : 0;
                }
            }
            void SyncButtons() {
                lock(ui.sync) {
                    int mask=Mask;
                    bool ready=!reading && !ui.busy && !ui.installing && ui.transferStage=="ready" &&
                        selection.Folder==path.Text && !String.IsNullOrEmpty(path.Text);
                    var item=Selected(local);
                    send.Enabled=ready && ui.fileTransfer && (mask&2)!=0 && item!=null && item.Tag is FileInfo;
                    request.Enabled=ready && ui.fileTransfer && (mask&4)!=0;
                    download.Enabled=ready && (mask&4)!=0 && Selected(results)!=null;
                }
            }
            void Dispatch(string kind) {
                lock(ui.sync) {
                    SyncButtons();
                    if(!(kind=="Download"?download:kind=="SendFile"?send:request).Enabled) return;
                    error=null;
                    ui.Send(new UiCommand { Kind=kind, DeviceId=device,
                        Name=kind=="SendFile"?selection.File:selection.Folder,
                        JobDir=kind=="Download"?selection.Job:null });
                }
                refresh();
            }
            public void Sync() {
                if(!IsHandleCreated || IsDisposed) return;
                int mask,pct;
                string name,message,stage,note,result;
                UiJob[] jobs;
                long sequence;
                bool success,files,remote,online;
                string activeId=ui.ActiveDeviceId;
                if(device!=activeId) {
                    device=activeId;
                    if(!selections.TryGetValue(device,out selection)) selections[device]=selection=Restore(device);
                    if(String.IsNullOrEmpty(selection.Folder)) selection.Folder=Environment.CurrentDirectory;
                    signature=null;
                    rebuilding=true; local.Items.Clear(); rebuilding=false;
                    path.Text=selection.Folder;
                    ReadFolder(selection.Folder,selection.File);
                }
                lock(ui.sync) {
                    if(device!=ui.activeId) return;
                    mask=Mask; files=ui.fileTransfer;
                    remote=ui.remote; online=ui.Active!=null && ui.Active.Selectable;
                    name=remote && ui.Active!=null?ui.Active.Name:"未选择计算端";
                    jobs=ui.workspace.snapshot;
                    stage=ui.transferStage; note=ui.transferNote;
                    pct=remote && device==ui.transferId ? ui.transferPercent:-1;
                    sequence=ui.transferSequence; success=ui.transferSuccess;
                    message=ui.notice; result=device==ui.transferId?ui.transferResult:null;
                }
                if(mask!=0 && selection.Sequence!=sequence) {
                    selection.Sequence=sequence;
                    if(success && !reading) {
                        if(path.Text==selection.Folder) ReadFolder(selection.Folder,selection.File);
                    }
                }
                peer.Text="远程主机  ·  "+name;
                remotePath.Text=mask==0?"未连接或未开放工作区":"配对工作区  /  作业结果";
                scope.Text=!remote?"请选择已配对的计算端":!online?"设备离线":mask==0?"等待连接或计算端授权":
                    (mask&4)==0?"计算端未授权下载":!files?"仅支持作业结果下载":
                    (mask&2)==0?"仅允许下载，计算端未授权发送":"仅限配对收件箱和结果，其他文件由对端选择";
                var key=new System.Text.StringBuilder();
                if((mask&4)!=0) foreach(var j in jobs)
                    if(j.Status=="done" && !j.MonitorOnly) key.Append(j.Dir).Append(j.Name).Append(j.When);
                string revision=key.ToString();
                if(signature!=revision) {
                    rebuilding=true;
                    results.BeginUpdate(); results.Items.Clear();
                    if((mask&4)!=0) foreach(var j in jobs) {
                        if(j.Status!="done" || j.MonitorOnly) continue;
                        var row=new ListViewItem(new[]{j.Name,"已完成",j.When});
                        row.Tag=j.Dir; row.ToolTipText=j.Name+"  "+j.When;
                        results.Items.Add(row);
                        if(selection.Job==j.Dir) row.Selected=true;
                    }
                    results.EndUpdate();
                    if(Selected(results)!=null) Selected(results).EnsureVisible();
                    rebuilding=false; signature=revision;
                }
                if(files && (mask&6)==6 && results.Items.Count==0) scope.Text="暂无可下载结果，其他文件需对端现场选择";
                bool active=mask!=0 && stage=="busy";
                string line=active?(pct>=0?pct+"%  ":"正在处理  ")+note:
                    error??(!String.IsNullOrEmpty(message)?message:!String.IsNullOrEmpty(result)?result:
                    "接收至左侧当前目录  ·  同名文件自动改名");
                status.Text=line;
                progress.Visible=active || (success && !String.IsNullOrEmpty(result));
                progress.Style=active && pct<0?ProgressBarStyle.Marquee:ProgressBarStyle.Continuous;
                progress.Value=Math.Max(0,Math.Min(100,active?pct:success && !String.IsNullOrEmpty(result)?100:0));
                SyncButtons();
            }
        }
    }
}
