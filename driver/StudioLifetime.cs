namespace ComsolCli {
    using System.Drawing;
    using System.IO;
    using System.Windows.Forms;

    public sealed partial class Terminal {
        enum CloseMode { Ask, Exit, Tray }

        // Persist with this installation's UI state. Read again on close so
        // simultaneous windows see the same preference without a restart.
        CloseMode ReadCloseMode() {
            if(String.IsNullOrEmpty(TransferFolder))return CloseMode.Ask;
            try {
                string value=File.ReadAllText(Path.Combine(TransferFolder,"window-close.txt")).Trim();
                if(value=="Tray")return CloseMode.Tray;
                if(value=="Exit")return CloseMode.Exit;
            } catch(IOException) { }
              catch(UnauthorizedAccessException) { }
            return CloseMode.Ask;
        }
        bool SaveCloseMode(CloseMode mode) {
            if(String.IsNullOrEmpty(TransferFolder))return false;
            string file=Path.Combine(TransferFolder,"window-close.txt");
            string temp=Path.Combine(TransferFolder,"TEMP_"+Guid.NewGuid().ToString("N"));
            try {
                try {
                    File.WriteAllText(temp,mode.ToString());
                    if(File.Exists(file))File.Replace(temp,file,null);
                    else File.Move(temp,file);
                    return true;
                } finally {File.Delete(temp);}
            } catch(IOException) {return false;}
              catch(UnauthorizedAccessException) {return false;}
        }

        sealed partial class Window {
            NotifyIcon tray;
            bool choosingClose;
            FormWindowState restoreState=FormWindowState.Normal;
            CloseMode AskCloseMode(out bool remember) {
                using(var dialog=new Form {Text="关闭 COMSOL Hub",ShowInTaskbar=false,
                    StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
                    MaximizeBox=false,MinimizeBox=false,AutoScaleMode=AutoScaleMode.None,
                    BackColor=Snow,Font=bodyFont,ClientSize=new Size(U(458),U(228))}) {
                    var title=new Label {Text="关闭窗口时，如何处理？",Font=sectionFont,ForeColor=Navy,
                        Bounds=new Rectangle(U(24),U(20),U(410),U(32))};
                    var hint=new Label {Text="收起到系统托盘后，中台会继续在后台运行。\r\n可随时在「设置 → 常规」中修改关闭方式。",
                        Font=metaFont,ForeColor=Slate,Bounds=new Rectangle(U(24),U(64),U(415),U(62))};
                    var save=new CheckBox {Name="rememberClose",Text="记住选择",ForeColor=Navy,
                        Bounds=new Rectangle(U(24),U(121),U(240),U(28)),AutoSize=false};
                    var exit=Tool("直接关闭",delegate {dialog.DialogResult=DialogResult.No;});
                    var hide=Tool("自动关闭到系统托盘",delegate {dialog.DialogResult=DialogResult.Yes;},true);
                    exit.SetBounds(U(118),U(166),U(108),U(40));
                    hide.SetBounds(U(238),U(166),U(196),U(40));
                    dialog.Controls.AddRange(new Control[]{title,hint,save,hide,exit});
                    dialog.KeyPreview=true;
                    dialog.KeyDown+=delegate(object sender,KeyEventArgs e){
                        if(e.KeyCode==Keys.Escape) {e.SuppressKeyPress=true;dialog.DialogResult=DialogResult.Cancel;}
                    };
                    Appearance.Attach(dialog);
                    var choice=dialog.ShowDialog(this);
                    remember=save.Checked;
                    return choice==DialogResult.Yes?CloseMode.Tray:choice==DialogResult.No?CloseMode.Exit:CloseMode.Ask;
                }
            }
            void RestoreWindow() {
                Show();
                WindowState=restoreState;
                if(tray!=null)tray.Visible=false;
                Activate();
                Render();
            }
            void HideToTray() {
                if(tray==null) {
                    var menu=new StudioMenu();
                    menu.Items.Add("打开 COMSOL Hub",null,delegate { RestoreWindow(); });
                    menu.Items.Add("退出",null,delegate { RequestExit(); });
                    tray=new NotifyIcon {Text="COMSOL Hub  "+ui.version,Icon=appIcon??SystemIcons.Application,ContextMenuStrip=menu};
                    tray.MouseClick+=delegate(object sender,MouseEventArgs e) {if(e.Button==MouseButtons.Left)RestoreWindow();};
                }
                if(WindowState!=FormWindowState.Minimized)restoreState=WindowState;
                popup.Hide();
                tray.Visible=true;
                Hide();
            }
            void RequestExit() {
                lock(ui.sync) {
                    if(!ui.busy && !ui.installing) {
                        ui.commands.Add(new UiCommand {Kind="Quit"});
                        return;
                    }
                }
                if(!Visible)RestoreWindow();
                status.Text="正在处理请求或安装更新，请稍后再退出。";
            }
            protected override void OnFormClosing(FormClosingEventArgs e) {
                base.OnFormClosing(e);
                if(quitting || e.Cancel || e.CloseReason!=CloseReason.UserClosing)return;
                e.Cancel=true;
                if(choosingClose)return;
                var mode=engines.Exists(x=>x.Active)?CloseMode.Tray:ui.ReadCloseMode();
                if(mode==CloseMode.Ask) {
                    choosingClose=true;
                    bool remember;
                    try {mode=AskCloseMode(out remember);}
                    finally {choosingClose=false;}
                    if(mode==CloseMode.Ask || quitting || IsDisposed)return;
                    if(remember && !ui.SaveCloseMode(mode))
                        MessageBox.Show(this,"未能保存关闭偏好，本次选择仅对当前操作生效。","COMSOL Hub");
                }
                if(mode==CloseMode.Tray)HideToTray();
                else RequestExit();
            }
            void DisposeTray() {
                if(tray==null)return;
                tray.Visible=false;
                tray.ContextMenuStrip.Dispose();
                tray.Dispose();
                tray=null;
            }
        }
    }
}
