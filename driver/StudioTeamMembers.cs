namespace ComsolCli {
    using System.Collections.Generic;
    using System.Linq;
    using System.Drawing;
    using System.Windows.Forms;
    using ComsolCli.Workflows;
    using Map=System.Collections.Generic.Dictionary<string,object>;

    public sealed partial class Terminal {
        sealed partial class Window : IMessageFilter {
            readonly TeamButton teamRename=new TeamButton{Symbol="\uE70F",AccessibleName="改名"};
            readonly TeamButton renameOK=new TeamButton{Symbol="\uE73E",AccessibleName="保存名称"};
            readonly TeamButton renameCancel=new TeamButton{Symbol="\uE711",AccessibleName="取消改名"};
            readonly TextBox titleInput=new TextBox{AccessibleName="新名称",BorderStyle=BorderStyle.FixedSingle};
            bool titleEditing;
            string titleVersion;
            void BeginTeamRename(){
                if(!teamRename.Visible)return;
                titleVersion=teamVersion;
                titleInput.Text=TV.Text(Yes(TV,"Center")?"Name":"Host");
                titleEditing=true;LayoutTeamTitle();titleInput.Focus();titleInput.SelectAll();
            }
            void EndTeamRename(bool save){
                if(!titleEditing)return;
                if(save){
                    string name=titleInput.Text.Trim();
                    if(!ValidLabel(name)){titleInput.Focus();return;}
                    if(!SendTeam("改名",new Map{{"Version",titleVersion},{"Name",name}}))return;
                }
                titleEditing=false;LayoutTeamTitle();
            }
            bool ValidLabel(string value){
                if(value.Length!=0&&new System.Globalization.StringInfo(value).LengthInTextElements<=32)return true;
                status.Text="请输入 1 至 32 个可见字符";return false;
            }
            void LayoutTeamTitle(){
                int w=teamPane.Width;
                bool editable=shownTab==OverviewTab&&Yes(TV,"Admin")&&Yes(ui.teamData,"Online");
                if(!editable)titleEditing=false;
                titleInput.Visible=renameOK.Visible=renameCancel.Visible=titleEditing;
                gear.Visible=teamRename.Visible=editable&&!titleEditing;
                teamHeading.Visible=!titleEditing;
                int limit=w-U(116)-(editable?U(Yes(TV,"Center")?334:91):shownTab>0?U(236):shownTab==0&&Yes(TV,"Center")?U(244):Yes(TV,"Controller")?U(258):0);
                int measured=TextRenderer.MeasureText(teamHeading.Text,headingFont,Size.Empty,TextFormatFlags.NoPadding).Width+U(12);
                int end=Math.Max(1,Math.Min(measured,limit));
                teamHeading.SetBounds(0,0,end,U(40));
                teamRename.Font=gear.Font=renameOK.Font=renameCancel.Font=sectionFont;
                teamRename.SetBounds(end,0,U(38),U(40));gear.SetBounds(end+U(40),0,U(38),U(40));
                int width=Math.Max(1,Math.Min(U(400),limit));
                titleInput.Font=sectionFont;titleInput.SetBounds(0,U(5),width,U(30));
                renameOK.SetBounds(width+U(6),0,U(38),U(40));renameCancel.SetBounds(width+U(45),0,U(38),U(40));
            }

            // The editor lives inside the active grid row. Scroll and resize use
            // the grid's display coordinates, never a second form under the table.
            readonly TeamCanvas teamEditor=new TeamCanvas{BackColor=Ice,Visible=false};
            readonly TextBox editName=new TextBox{BorderStyle=BorderStyle.None,BackColor=Snow,ForeColor=Navy};
            readonly ComboBox editChoice=new StudioChoice{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat};
            readonly TeamToggle editEnabled=new TeamToggle{AccessibleName="账号状态",BackColor=Ice};
            readonly TeamButton addPerson=new TeamButton{Text="新增成员",Symbol="\uE710",Selected=true},
                editReset=new TeamButton{Symbol="\uE711",AccessibleName="取消编辑"},
                editSave=new TeamButton{Symbol="\uE73E",AccessibleName="保存",Selected=true},
                unbind=new TeamButton{Text="解除绑定",Symbol="\uE8C7"};
            readonly TeamButton roleMember=new TeamButton{Text="成员",Symbol="\uE8AB",Selected=true};
            readonly string[] rightLabels={"查看作业","管理作业","下载结果","远程更新","Agent 查看","Agent 提交","Agent 下载","Agent 读表"};
            readonly int[] rightBits={1,2,4,16,1,2,4,8};
            readonly TeamButton[] accessRights=new TeamButton[8];
            readonly List<string> memberValues=new List<string>();
            bool bindingRows,addingMember,canEditRows;
            string editKey="",editVersion="",accessFocus="";
            Map editSource;
            int editingRow=-1;
            bool Editing {get{return editKey!="";}}
            void InitTeamEditors(){
                teamPane.Controls.AddRange(new Control[]{teamRename,titleInput,renameOK,renameCancel,addPerson});
                teamHints.SetToolTip(renameOK,"保存名称 (Enter)");teamHints.SetToolTip(renameCancel,"取消改名 (Esc)");
                teamHints.SetToolTip(editSave,"保存 (Enter)");teamHints.SetToolTip(editReset,"取消 (Esc)");
                teamRename.Click+=delegate{BeginTeamRename();};
                renameOK.Click+=delegate{EndTeamRename(true);};renameCancel.Click+=delegate{EndTeamRename(false);};
                titleInput.KeyDown+=delegate(object s,KeyEventArgs e){
                    if(e.KeyCode==Keys.Enter||e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;EndTeamRename(e.KeyCode==Keys.Enter);}
                };
                tg.Controls.Add(teamEditor);
                teamEditor.Controls.AddRange(new Control[]{editName,editChoice,editEnabled,editReset,editSave,unbind,roleMember});
                teamEditor.Paint+=delegate(object s,PaintEventArgs e){
                    using(var b=new SolidBrush(Ocean))e.Graphics.FillRectangle(b,0,0,U(3),teamEditor.Height);
                    if(shownTab==MembersTab&&editingRow>=0&&editingRow<tg.Rows.Count){
                        TextRenderer.DrawText(e.Graphics,Convert.ToString(tg.Rows[editingRow].HeaderCell.Value),metaFont,
                            new Rectangle(0,0,tg.RowHeadersWidth,teamEditor.Height),Slate,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                        for(int i=3;i<tg.Columns.Count-1;i++){
                            var cell=tg.GetCellDisplayRectangle(i,editingRow,false);
                            WriteLine(e.Graphics,Convert.ToString(tg.Rows[editingRow].Cells[i].Value),bodyFont,Navy,
                                new Rectangle(cell.Left+U(8),0,cell.Width-U(12),teamEditor.Height));
                        }
                    }
                    var r=editName.Bounds;r.Inflate(U(7),U(5));
                    DrawSurface(e.Graphics,Snow,r.X,r.Y,r.Width,r.Height,U(4),editName.Focused?Ocean:Stroke);
                };
                editName.GotFocus+=delegate{teamEditor.Invalidate();};editName.LostFocus+=delegate{teamEditor.Invalidate();};
                for(int i=0;i<accessRights.Length;i++){
                    var c=accessRights[i]=new TeamButton{Text=rightLabels[i]};
                    teamEditor.Controls.Add(c);
                    c.Click+=delegate{SetRight(c,!c.Selected);};
                }
                roleMember.Click+=delegate{SetRole(roleMember.Text=="成员");};
                teamHints.SetToolTip(roleMember,"切换成员与管理员角色");
                addPerson.Click+=delegate{BeginRow(true);};
                editReset.Click+=delegate{EndRow();};
                editSave.Click+=delegate{CommitEditor(false);};
                unbind.Click+=delegate{CommitEditor(true);};
                foreach(Control c in teamEditor.Controls)c.KeyDown+=delegate(object s,KeyEventArgs e){
                    if(e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;EndRow();}
                    if(e.KeyCode==Keys.Enter&&s==editName){e.SuppressKeyPress=true;CommitEditor(false);}
                };
                tg.Scroll+=delegate{PlaceRow();};
                tg.ColumnWidthChanged+=delegate{PlaceRow();};
                tg.SizeChanged+=delegate{PlaceRow();};
                teamPane.Disposed+=delegate{Application.RemoveMessageFilter(this);};
                teamEditor.Leave+=delegate{
                    if(Editing&&shownTab==MembersTab&&!addingMember&&IsHandleCreated)
                        BeginInvoke(new Action(()=>{if(!IsDisposed&&!teamEditor.ContainsFocus)FinishMemberEdit();}));
                };
            }
            // Labels and empty panels do not take focus. Watch clicks only for
            // the duration of an existing member edit, including those surfaces.
            bool IMessageFilter.PreFilterMessage(ref Message m){
                if(m.Msg==0x201||m.Msg==0x204||m.Msg==0xA1){
                    var target=Control.FromChildHandle(m.HWnd);
                    if(target!=null&&target.FindForm()==this&&target!=teamEditor&&!teamEditor.Contains(target))
                        FinishMemberEdit();
                }
                return false;
            }
            void FinishMemberEdit(){
                if(Editing&&!addingMember&&shownTab==MembersTab)CommitEditor(false);
            }
            int NamePencil(string name,int width){
                int text=TextRenderer.MeasureText(name,bodyFont,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine).Width;
                return Math.Min(width-U(24),U(56)+text);
            }
            bool NameTool(DataGridViewCellMouseEventArgs e){
                if(shownTab!=MembersTab||!canEditRows||Editing||e.RowIndex<0||e.ColumnIndex!=0)return false;
                var cell=tg.Rows[e.RowIndex].Cells[0];
                return Math.Abs(e.Y-cell.Size.Height/2)<=U(16)&&Math.Abs(e.X-NamePencil(Convert.ToString(cell.Value),cell.Size.Width)-U(8))<=U(13);
            }
            void SetRole(bool admin){
                roleMember.Text=admin?"管理员":"成员";roleMember.Invalidate();
            }
            static void SetRight(TeamButton b,bool enabled){
                b.Symbol=enabled?"\uE73E":"\uE739";b.Selected=enabled;
                b.AccessibleName=b.Text+(enabled?"，已授权":"，未授权");b.Invalidate();
            }
            void GoToAccess(){
                accessFocus=SelectedTeam.Text("Id");teamTab=AccessTab;RefreshPage();
            }
            string EditorKey(Map r){
                if(Yes(r,"CenterGrant"))return "center/"+r.Text("TeamId")+"/"+r.Text("Member");
                if(PendingMember(r))return "person/"+r.Text("PendingMember");
                return shownTab==AccessTab?r.Text("Target")+"/"+r.Text("Pair"):r.Text("Id");
            }
            void PlaceRow(){
                if(!Editing||bindingRows||editingRow<0||editingRow>=tg.Rows.Count||tg.Columns.Count<4)return;
                var box=tg.GetRowDisplayRectangle(editingRow,false);
                if(box.Top<tg.ColumnHeadersHeight||box.Height==0){teamEditor.Visible=false;return;}
                int w=tg.ClientSize.Width-(tg.Controls.OfType<VScrollBar>().Any(b=>b.Visible)?SystemInformation.VerticalScrollBarWidth:0);
                bool access=shownTab==AccessTab;
                teamEditor.SetBounds(0,box.Top,w,box.Height-1);teamEditor.Visible=true;teamEditor.BringToFront();
                editName.Font=editChoice.Font=editEnabled.Font=bodyFont;roleMember.Font=metaFont;
                editReset.Font=editSave.Font=unbind.Font=bodyFont;
                int input=access?w/3:tg.GetCellDisplayRectangle(1,editingRow,false).Left;
                teamEditor.Invalidate();
                int start=access?0:tg.RowHeadersWidth;
                editName.SetBounds(start+U(19),(U(50)-editName.PreferredHeight)/2,Math.Max(U(48),input-start-U(34)),U(25));
                roleMember.SetBounds(input,U(8),tg.Columns[1].Width,U(34));
                editEnabled.SetBounds(input+tg.Columns[1].Width+U(3),U(11),tg.Columns[2].Width-U(3),U(28));
                editChoice.SetBounds(input+U(8),U(12),w-input-U(246),U(29));
                unbind.SetBounds(w-U(212),U(8),U(122),U(34));
                editSave.SetBounds(w-U(84),U(6),U(37),U(37));
                editReset.SetBounds(w-U(44),U(6),U(37),U(37));
                for(int i=0;i<8;i++){
                    var b=accessRights[i];b.Visible=access;b.Font=metaFont;
                    b.SetBounds(U(10)+i%4*((w-U(20))/4),U(51+31*(i/4)),(w-U(20))/4,U(29));
                }
            }
            void TrackEditor(){
                if(!Editing)return;
                var row=tg.Rows.Cast<DataGridViewRow>().FirstOrDefault(r=>addingMember?Yes((Map)r.Tag,"Draft"):EditorKey((Map)r.Tag)==editKey);
                if(row==null){EndRow(false);return;}
                if(editingRow!=row.Index&&editingRow>=0&&editingRow<tg.Rows.Count)tg.Rows[editingRow].Height=U(TeamRowHeight);
                editingRow=row.Index;
                int height=U(shownTab==AccessTab?120:51);
                if(row.Height!=height)row.Height=height;
                PlaceRow();
            }
            void EndRow(bool refresh=true){
                Application.RemoveMessageFilter(this);
                if(editingRow>=0&&editingRow<tg.Rows.Count)tg.Rows[editingRow].Height=U(TeamRowHeight);
                teamEditor.Visible=false;addingMember=false;editKey="";editSource=null;editingRow=-1;
                teamFind.Enabled=addPerson.Enabled=true;
                if(refresh){RefreshPage();tg.Focus();}
            }
            void BeginRow(bool create){
                if(!canEditRows||Editing||!create&&(SelectedTeam==null||PendingMember(SelectedTeam)))return;
                addingMember=create;
                var r=create?null:SelectedTeam;
                bool access=shownTab==AccessTab;
                editSource=r;editKey=create?"new":EditorKey(r);editVersion=access?r.Text("Version"):teamVersion;
                bool locked=!access&&!create&&IsOwner(TV,r);
                bool central=access&&Yes(r,"CenterGrant"),personal=access&&Yes(TV,"SelfAgent");
                if(central&&!Yes(TV,"Center")){editKey="";editSource=null;return;}
                editName.ReadOnly=central||personal;editChoice.Enabled=!central&&!personal;
                editName.Text=r.Text("Name");editName.AccessibleName=access?"控制端名称":"成员姓名";
                editChoice.Visible=unbind.Visible=access;
                roleMember.Visible=editEnabled.Visible=!access;
                roleMember.Enabled=!locked;
                editEnabled.Enabled=!locked&&(create||r.Text("Id")!=TV.Text("Me"));
                editEnabled.Checked=create||Yes(r,"Enabled");SetRole(r.Text("Role")=="管理员");
                if(locked)roleMember.Text="所有者";
                if(access){
                    editChoice.Items.Clear();memberValues.Clear();
                    string owner=r.Text("Owner");
                    foreach(var m in TV.Rows("Members")){
                        if(m.Text("Role")=="负责人"||owner!=""&&m.Text("Id")!=owner)continue;
                        memberValues.Add(m.Text("Id"));editChoice.Items.Add(m.Text("Name")+(Yes(m,"Enabled")?"":"（已停用）"));
                    }
                    bool bound=r.Text("Member")!="";
                    editChoice.SelectedIndex=memberValues.IndexOf(bound?r.Text("Member"):accessFocus);
                    unbind.Enabled=bound&&!central&&!personal;unbind.Visible=!central&&!personal;
                    for(int i=0;i<8;i++){
                        var button=accessRights[i];
                        button.Enabled=personal?i>=4&&(i==7||((int)Num(r,"Mask")&rightBits[i])!=0):!central||i!=0;
                        SetRight(button,((i<3?(bound?(int)Num(r,"Mask"):7):(int)Num(r,"Agent"))&rightBits[i])!=0);
                    }
                }
                teamFind.Enabled=addPerson.Enabled=!access&&!create;
                if(!access&&!create)Application.AddMessageFilter(this);
                if(create){teamFind.Text="";RefreshPage();tg.CurrentCell=tg.Rows[0].Cells[0];}
                if(!access&&tg.HorizontalScrollingOffset!=0)tg.HorizontalScrollingOffset=0;
                tg.FirstDisplayedScrollingRowIndex=Math.Max(0,tg.CurrentCell.RowIndex-Math.Max(0,tg.DisplayedRowCount(false)-4));
                TrackEditor();LayoutTeam();PlaceRow();editName.Focus();editName.SelectAll();
            }
            void CommitEditor(bool remove){
                if(!Editing||editingRow<0||editingRow>=tg.Rows.Count)return;
                var r=editSource;
                bool access=shownTab==AccessTab;
                var current=(Map)tg.Rows[editingRow].Tag;
                if(!addingMember&&EditorKey(current)!=editKey||(access?current.Text("Version"):teamVersion)!=editVersion){
                    teamInfo.Text="资料已在另一端更新，请取消后重新核对。";return;
                }
                var name=editName.Text.Trim();
                if(!remove&&!ValidLabel(name)){teamInfo.Text="请输入 1 至 32 个可见字符";return;}
                string role=roleMember.Text=="所有者"?"管理员":roleMember.Text;
                if(!access&&!addingMember&&name==r.Text("Name")&&role==r.Text("Role")&&editEnabled.Checked==Yes(r,"Enabled")){
                    EndRow();return;
                }
                var args=new Map{{"Name",name},{"Version",editVersion}};
                if(access){
                    if(!Yes(TV,"CanBind")&&!Yes(TV,"SelfAgent"))return;
                    if(!remove&&editChoice.SelectedIndex<0){teamInfo.Text="请选择绑定成员";return;}
                    if(remove&&(!unbind.Enabled||Prompt(this,"解除该设备的团队授权？已有文件将保留。","解除绑定",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK))return;
                    int mask=0,agent=0;
                    for(int i=0;i<8;i++)if(accessRights[i].Selected){if(i<3)mask|=rightBits[i];else agent|=rightBits[i];}
                    if(Yes(TV,"SelfAgent")){
                        if(!remove&&SendTeam("本人Agent",new Map{{"Pair",r.Text("Pair")},{"Member",r.Text("Member")},
                            {"Version",editVersion},{"Agent",agent&(mask|8)}})){accessFocus="";EndRow();}
                        return;
                    }
                    if(Yes(r,"CenterGrant")){
                        if(!remove&&Yes(TV,"Center")&&SendTeam("中控权限",new Map{{"Id",r.Text("TeamId")},{"Member",r.Text("Member")},
                            {"Version",editVersion},{"Mask",mask},{"Agent",agent}})){accessFocus="";EndRow();}
                        return;
                    }
                    args["Mask"]=mask;args["Agent"]=agent;args["Pair"]=r.Text("Pair");args["Target"]=r.Text("Target");
                    args["Member"]=remove?"":memberValues[editChoice.SelectedIndex];
                }else{
                    if(!Yes(TV,"Center"))return;
                    args["Id"]=r.Text("Id");args["Role"]=role;args["Enabled"]=editEnabled.Checked;
                }
                if(SendTeam(access?"绑定":"成员",args)){accessFocus="";EndRow();}
            }
            static string RightsText(Map r,bool agent){
                var names=agent?new[]{"查看","提交","下载","读表","更新"}:new[]{"查看","管理","下载"};
                int mask=(int)Num(r,agent?"Agent":"Mask");
                return mask==0?"—":String.Join(" · ",names.Where((s,i)=>(mask&(1<<i))!=0));
            }
        }
    }
}
