namespace ComsolCli {
    using System.Collections.Generic;
    using System.Linq;
    using System.Drawing;
    using System.Windows.Forms;
    using ComsolCli.Workflows;
    using Map=System.Collections.Generic.Dictionary<string,object>;

    public sealed partial class Terminal {
        sealed partial class Window {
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
                bool editable=shownTab==0&&Yes(TV,"Admin")&&Yes(ui.teamData,"Online");
                if(!editable)titleEditing=false;
                titleInput.Visible=renameOK.Visible=renameCancel.Visible=titleEditing;
                gear.Visible=teamRename.Visible=editable&&!titleEditing;
                teamHeading.Visible=!titleEditing;
                int limit=w-(editable?U(91):shownTab>0?U(236):0);
                int measured=TextRenderer.MeasureText(teamHeading.Text,headingFont,Size.Empty,TextFormatFlags.NoPadding).Width+U(12);
                int end=Math.Max(1,Math.Min(measured,limit));
                teamHeading.SetBounds(0,0,end,U(40));
                teamRename.Font=gear.Font=renameOK.Font=renameCancel.Font=sectionFont;
                teamRename.SetBounds(end,0,U(38),U(40));gear.SetBounds(end+U(40),0,U(38),U(40));
                int width=Math.Max(1,Math.Min(U(400),limit));
                titleInput.Font=sectionFont;titleInput.SetBounds(0,U(5),width,U(30));
                renameOK.SetBounds(width+U(6),0,U(38),U(40));renameCancel.SetBounds(width+U(45),0,U(38),U(40));
            }

            readonly TeamCanvas teamEditor=new TeamCanvas{BackColor=Snow};
            readonly Label editorHeading=Caption("",Navy),editorHint=Caption("",Slate),
                editorName=Caption("",Slate),editorChoice=Caption("",Slate),editorEnabled=Caption("账号状态",Slate);
            readonly TextBox editName=new TextBox{BorderStyle=BorderStyle.FixedSingle};
            readonly ComboBox editChoice=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
            readonly TeamToggle editEnabled=new TeamToggle{AccessibleName="账号状态"};
            readonly TeamButton addPerson=new TeamButton{Text="新增成员",Symbol="\uE710"},
                editReset=new TeamButton{Symbol="\uE7A7",Text="重置"},
                editSave=new TeamButton{Symbol="\uE74E",Text="保存",Selected=true},
                editAccess=new TeamButton{Symbol="\uE72E",Text="权限管理"},
                unbind=new TeamButton{Symbol="\uE711",Text="解除绑定"};
            readonly string[] rightLabels={"查看作业","提交与管理","下载本人结果","远程更新","Agent 查看","Agent 提交","Agent 下载","Agent 读取结果"};
            readonly int[] rightBits={1,2,4,16,1,2,4,8};
            readonly CheckBox[] accessRights=new CheckBox[8];
            readonly List<string> memberValues=new List<string>();
            bool bindingRows,addingMember;
            string editKey="",editVersion="",accessFocus="",baseline="";
            Map editSource;
            void InitTeamEditors(){
                teamPane.Controls.AddRange(new Control[]{teamRename,titleInput,renameOK,renameCancel,teamEditor});
                teamHints.SetToolTip(renameOK,"保存名称 (Enter)");teamHints.SetToolTip(renameCancel,"取消 (Esc)");
                teamRename.Click+=delegate{BeginTeamRename();};
                renameOK.Click+=delegate{EndTeamRename(true);};renameCancel.Click+=delegate{EndTeamRename(false);};
                titleInput.KeyDown+=delegate(object s,KeyEventArgs e){
                    if(e.KeyCode==Keys.Enter||e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;EndTeamRename(e.KeyCode==Keys.Enter);}
                };
                teamEditor.Controls.AddRange(new Control[]{editorHeading,editorHint,editorName,editorChoice,editorEnabled,
                    editName,editChoice,editEnabled,addPerson,editReset,editSave,editAccess,unbind});
                for(int i=0;i<accessRights.Length;i++){
                    var c=accessRights[i]=new CheckBox{Text=rightLabels[i],AutoSize=false,BackColor=Snow,ForeColor=Navy,UseVisualStyleBackColor=false};
                    teamEditor.Controls.Add(c);
                }
                addPerson.Click+=delegate{addingMember=true;LoadEditor(true);editName.Focus();};
                editReset.Click+=delegate{addingMember=false;LoadEditor(true);};
                editSave.Click+=delegate{CommitEditor(false);};
                unbind.Click+=delegate{CommitEditor(true);};
                editAccess.Click+=delegate{GoToAccess();};
                tg.SelectionChanged+=delegate{
                    if(bindingRows||!teamEditor.Visible)return;
                    addingMember=false;LoadEditor(false);
                };
                tg.CellClick+=delegate(object s,DataGridViewCellEventArgs e){
                    if(addingMember&&e.RowIndex>=0){addingMember=false;LoadEditor(true);}
                };
                editName.KeyDown+=delegate(object s,KeyEventArgs e){
                    if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;CommitEditor(false);}
                    if(e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;addingMember=false;LoadEditor(true);}
                };
            }
            void GoToAccess(){
                accessFocus=SelectedTeam.Text("Id");teamTab=5;RefreshPage();
            }
            void LayoutEditor(){
                if(!teamEditor.Visible)return;
                bool access=shownTab==5;
                int w=teamEditor.Width,p=U(17),size=U(31);
                teamEditor.Font=bodyFont;
                editorHeading.Font=sectionFont;editorHint.Font=editorName.Font=editorChoice.Font=editorEnabled.Font=metaFont;
                addPerson.Font=editAccess.Font=editReset.Font=editSave.Font=unbind.Font=bodyFont;
                editorHeading.SetBounds(p,U(7),w-U(428),size);
                editSave.SetBounds(w-U(92),U(6),U(80),size);
                editReset.SetBounds(w-U(174),U(6),U(78),size);
                addPerson.SetBounds(w-U(420),U(6),U(116),size);
                editAccess.SetBounds(w-U(298),U(6),U(116),size);
                unbind.SetBounds(w-U(304),U(6),U(122),size);
                int col=access?(w-p*3)/2:(w-p*4)/3;
                editorName.SetBounds(p,U(44),col,U(22));
                editName.SetBounds(p,U(69),col,size);
                editorChoice.SetBounds(p*2+col,U(44),col,U(22));
                editChoice.SetBounds(p*2+col,U(68),col,size);
                editorEnabled.SetBounds(p*3+col*2,U(44),col,U(22));
                editEnabled.SetBounds(p*3+col*2,U(66),U(115),size);
                editorHint.SetBounds(p,teamEditor.Height-U(34),w-p*2,U(28));
                addPerson.Visible=editAccess.Visible=editEnabled.Visible=editorEnabled.Visible=!access;
                unbind.Visible=access;
                for(int i=0;i<accessRights.Length;i++){
                    int width=(w-2*p)/4;
                    var c=accessRights[i];c.Visible=access;c.Font=metaFont;
                    c.SetBounds(p+(i%4)*width,U(106+(i/4)*30),width,U(28));
                }
            }
            string EditorKey(Map r){
                return shownTab==5?r.Text("Target")+"/"+r.Text("Pair"):r.Text("Id");
            }
            string EditorContents(){
                return editName.Text+"|"+editChoice.SelectedIndex+"|"+editEnabled.Checked+"|"+
                    String.Join("",accessRights.Select(c=>c.Checked?"1":"0"));
            }
            void LoadEditor(bool force){
                if(!teamEditor.Visible||bindingRows)return;
                var r=addingMember?null:SelectedTeam;
                string key=addingMember?"new":EditorKey(r);
                bool access=shownTab==5,exists=r!=null;
                string version=access?r.Text("Version"):teamVersion;
                if(!force&&key==editKey&&baseline!=""){
                    if(version==editVersion)return;
                    if(EditorContents()!=baseline){editorHint.Text="数据已更新，请重置后核对修改。";return;}
                }
                editSource=r;editKey=key;editVersion=version;
                bool locked=!access&&exists&&r.Text("Id")==TV.Text("Me");
                editName.Text=r.Text("Name");editName.Enabled=exists||addingMember;
                editChoice.Enabled=(exists||addingMember)&&!locked;
                editEnabled.Checked=addingMember||Yes(r,"Enabled");editEnabled.Enabled=editChoice.Enabled;
                editChoice.Items.Clear();memberValues.Clear();
                editorName.Text=editName.AccessibleName=access?"控制端名称":"成员姓名";
                editorChoice.Text=editChoice.AccessibleName=access?"绑定到成员":"角色";
                editSave.Enabled=editName.Enabled;editAccess.Enabled=exists;
                if(access){
                    editorHeading.Text=exists?"设备授权    /    "+r.Text("Host"):"设备授权";
                    var owner=r.Text("Owner");
                    foreach(var m in TV.Rows("Members")){
                        if(m.Text("Role")=="负责人"||owner!=""&&m.Text("Id")!=owner)continue;
                        memberValues.Add(m.Text("Id"));editChoice.Items.Add(m.Text("Name")+(Yes(m,"Enabled")?"":"（已停用）"));
                    }
                    int selected=memberValues.IndexOf(r.Text("Member"));
                    bool bound=r.Text("Member")!="";
                    if(!bound&&accessFocus!="")selected=memberValues.IndexOf(accessFocus);
                    editChoice.SelectedIndex=selected;
                    unbind.Enabled=exists&&bound;
                    for(int i=0;i<accessRights.Length;i++){
                        int mask=i<3?(bound?(int)Num(r,"Mask"):7):(int)Num(r,"Agent");
                        accessRights[i].Checked=exists&&(mask&rightBits[i])!=0;
                        accessRights[i].Enabled=exists;
                    }
                    editorHint.Text=exists?"权限按控制端分别保存，同时受设备管理中的配对权限限制。换人需重新配对。":"请先连接计算端，并在计算端配对成员的控制端。";
                }else{
                    editorHeading.Text=addingMember?"新增成员":"成员资料";
                    editChoice.Items.AddRange(new object[]{"成员","管理员"});
                    editChoice.SelectedIndex=r.Text("Role")=="管理员"?1:0;
                    editorHint.Text=locked?"管理中心账户须保持启用和管理员角色。":"停用后，成员在下一次授权同步时失去访问权限。历史记录和文件保留。";
                }
                baseline=EditorContents();
            }
            void CommitEditor(bool remove){
                if(!teamEditor.Visible||!editSave.Enabled)return;
                bool access=shownTab==5;
                var r=editSource;
                if(!addingMember&&EditorKey(SelectedTeam)!=editKey){editorHint.Text="选择已变化，请重新选择。";return;}
                string name=editName.Text.Trim();
                if(!remove&&!ValidLabel(name)){editorHint.Text="请输入 1 至 32 个可见字符。";return;}
                var args=new Map{{"Name",name},{"Version",editVersion}};
                if(access){
                    if(r==null||!Yes(TV,"CanBind"))return;
                    if(!remove&&editChoice.SelectedIndex<0){editorHint.Text="请选择要绑定的成员。";return;}
                    if(remove&&!unbind.Enabled)return;
                    if(r.Text("Version")!=SelectedTeam.Text("Version")){editorHint.Text="权限已刷新，请重置后再编辑。";return;}
                    for(int i=0;i<8;i++)if(accessRights[i].Checked){
                        string id=i<3?"Mask":"Agent";
                        args[id]=(int)Num(args,id)|rightBits[i];
                    }
                    if(!args.ContainsKey("Mask"))args["Mask"]=0;
                    if(!args.ContainsKey("Agent"))args["Agent"]=0;
                    args["Pair"]=r.Text("Pair");args["Target"]=r.Text("Target");
                    args["Member"]=remove?"":memberValues[editChoice.SelectedIndex];
                }else{
                    if(!Yes(TV,"Center"))return;
                    if(editVersion!=teamVersion){editorHint.Text="成员资料已刷新，请重置后再编辑。";return;}
                    args["Id"]=r.Text("Id");args["Role"]=editChoice.Text;args["Enabled"]=editEnabled.Checked;
                }
                if(SendTeam(access?"绑定":"成员",args)){
                    addingMember=false;editKey="";accessFocus="";baseline="";
                    editorHint.Text="已提交，等待同步。";
                }
            }
            static string RightsText(Map r,bool agent){
                var names=agent?new[]{"查看","提交","下载","读表","更新"}:new[]{"查看","提交","下载"};
                int mask=(int)Num(r,agent?"Agent":"Mask");
                return mask==0?"—":String.Join(" · ",names.Where((s,i)=>(mask&(1<<i))!=0));
            }
        }
    }
}
