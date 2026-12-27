// Desktop command strip and native keyboard-accessible overflow menu.
// Dispatch uses the same guarded command path as physical keys.
namespace ComsolCli
{
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    public sealed partial class Terminal
    {
        internal sealed class DesktopAction
        {
            internal readonly string Shortcut, Caption;
            internal readonly Keys Key;
            internal Rectangle Bounds;

            internal DesktopAction(string shortcut, string caption) {
                Shortcut=shortcut;
                Caption=caption;
                Keys code;
                switch(shortcut) {
                    case "空格": code=Keys.Space; break;
                    case "Del": code=Keys.Delete; break;
                    case "Esc": code=Keys.Escape; break;
                    case "Ctrl+Enter": code=Keys.Control | Keys.Enter; break;
                    case "Ctrl+A": code=Keys.Control | Keys.A; break;
                    case "Ctrl+V": code=Keys.Control | Keys.V; break;
                    case "Ctrl+D": code=Keys.Control | Keys.D; break;
                    case "Shift+Tab": code=Keys.Shift | Keys.Tab; break;
                    case "PgUp": code=Keys.PageUp; break;
                    case "PgDn": code=Keys.PageDown; break;
                    case "←": code=Keys.Left; break;
                    case "→": code=Keys.Right; break;
                    default: if(!Enum.TryParse(shortcut,out code)) code=Keys.None; break;
                }
                Key=code;
            }
        }

        public sealed partial class Grid
        {
            readonly List<DesktopAction> buttons=new List<DesktopAction>();
            internal DesktopAction Hit(Point point) {
                return buttons.Find(a=>a.Bounds.Contains(point));
            }
            internal static List<DesktopAction> Actions(Terminal ui) {
                var result=new List<DesktopAction>();
                if(ui.pendingConfirmation!=null) {
                    result.Add(new DesktopAction("Esc","取消"));
                    result.Add(new DesktopAction("Y","确认"));
                    return result;
                }
                string[] hints=ui.footerHints;
                for(int i=0;i<hints.Length;i+=2) {
                    switch(hints[i]) {
                        case "W/S":
                            result.Add(new DesktopAction("W","上一项"));
                            result.Add(new DesktopAction("S","下一项"));
                            break;
                        case "PgUp/Dn":
                            result.Add(new DesktopAction("PgUp","上页"));
                            result.Add(new DesktopAction("PgDn","下页"));
                            break;
                        case "←/→":
                            result.Add(new DesktopAction("←","左栏"));
                            result.Add(new DesktopAction("→","右栏"));
                            break;
                        default: result.Add(new DesktopAction(hints[i],hints[i+1])); break;
                    }
                }
                if(!ui.renaming) {
                    result.Add(new DesktopAction("F11",ui.windowHint));
                    result.Add(new DesktopAction("F1","操作"));
                }
                return result;
            }
            void Footer(Graphics g,Terminal ui,int x,int y,int w) {
                buttons.Clear();
                int h=CellHeight, cy=y+h/2, right=x+w;
                bool confirm=ui.pendingConfirmation!=null;
                int badge=confirm?right:x+ui.badgeX*CellWidth;
                g.FillRectangle(Brush(Card),0,y,ui.width*CellWidth,h);
                Line(g,Edge,0,y,ui.width*CellWidth);
                foreach(var a in Actions(ui)) {
                    bool menu=a.Key==Keys.F1;
                    bool primary=a.Key==Keys.Enter || a.Key==Keys.Y;
                    int kw=Math.Max(U(25),U(Width(a.Shortcut)*8.8+12));
                    int tw=U(15*a.Caption.Length+5), size=kw+tw+U(13);
                    int left=menu?badge-U(82):x;
                    if(!menu && x+size>badge-(confirm||ui.renaming?0:U(85))) continue;
                    if(primary) Box(g,left,y+1,size,h-2,U(6),confirm?Error:Sky);
                    if(primary) Label(g,a.Shortcut,key,Card,left,y,kw,h,StringAlignment.Center);
                    else Keycap(g,a.Shortcut,left,cy,kw);
                    Label(g,a.Caption,small,primary?Card:menu?Sky:Soft,left+kw+U(6),y,tw,h);
                    a.Bounds=new Rectangle(left,y,size,h);
                    if(a.Key!=Keys.None) buttons.Add(a);
                    if(!menu) x+=size+U(9);
                }
                if(confirm) return;
                bool update=!ui.deviceMenu && ui.updateVersion.Length!=0;
                Box(g,badge,y+1,right-badge,h-2,U(6),update?Gold:Active);
                Label(g,ui.badgeText,small,update?Card:Sky,badge,y,right-badge,h,StringAlignment.Center);
                buttons.Add(new DesktopAction(ui.deviceMenu?"Esc":"F2",ui.badgeText) {
                    Bounds=new Rectangle(badge,y,right-badge,h)
                });
            }
        }

        sealed partial class Window
        {
            readonly ContextMenuStrip actionMenu=new ContextMenuStrip { ShowImageMargin=false };
            Rectangle hover;
            void AddAction(DesktopAction action) {
                if(action.Key==Keys.None || action.Key==Keys.F1) return;
                foreach(ToolStripItem old in actionMenu.Items)
                    if(old.Tag is Keys && (Keys)old.Tag==action.Key) return;
                var item=new ToolStripMenuItem(action.Caption) {
                    ShortcutKeyDisplayString=action.Shortcut, Tag=action.Key
                };
                item.Click+=delegate { Dispatch(action); };
                actionMenu.Items.Add(item);
            }
            bool BuildActions() {
                lock(ui.sync) {
                    if(ui.renaming || ui.busy || ui.installing || ui.restoringDevice ||
                       ui.pendingConfirmation!=null || ui.footerHints==null) return false;
                    for(int i=actionMenu.Items.Count-1;i>=0;i--) actionMenu.Items[i].Dispose();
                    foreach(var a in Grid.Actions(ui)) AddAction(a);
                    if(ui.deviceMenu) {
                        foreach(var code in ui.DeviceActionKeys) {
                            if(code==ConsoleKey.R) AddAction(new DesktopAction("R","改名"));
                            if(code==ConsoleKey.M) AddAction(new DesktopAction("M","管理"));
                        }
                    } else if(!ui.settings && !ui.linkPage) {
                        if(!ui.monitor && !ui.inArchive) AddAction(new DesktopAction("M","切换模式"));
                        if(ui.monitor && !ui.workspace.history && ui.workspace.undoDir!=null)
                            AddAction(new DesktopAction("U","撤销移除"));
                    }
                    actionMenu.Items.Add(new ToolStripSeparator());
                    if(!ui.deviceMenu && !ui.linkPage) {
                        AddAction(new DesktopAction("N","工作区"));
                        AddAction(new DesktopAction("P","作业进度"));
                        AddAction(new DesktopAction("G","模型归档"));
                    }
                    if(!ui.deviceMenu) AddAction(new DesktopAction("F2","设置"));
                    AddAction(new DesktopAction("Ctrl+D","设备"));
                    AddAction(new DesktopAction("F3","添加设备"));
                    AddAction(new DesktopAction("F4","网络线路"));
                    AddAction(new DesktopAction("F6","权限"));
                    AddAction(new DesktopAction("F11",ui.windowHint));
                    AddAction(new DesktopAction("Q","退出"));
                }
                return true;
            }
            void ShowActions() {
                if(!BuildActions()) return;
                actionMenu.Show(this,new Point(ClientSize.Width-12,offsetY+ui.badgeY*grid.CellHeight),
                    ToolStripDropDownDirection.AboveLeft);
            }
            void Dispatch(DesktopAction action) {
                lock(ui.sync) {
                    if(ui.installing || ui.restoringDevice || ui.busy) return;
                    if((action.Key==Keys.Y) && ui.pendingConfirmation==null) return;
                }
                if(action.Key==Keys.F1) { ShowActions(); return; }
                if(editing && action.Key==(Keys.Control|Keys.A)) { editor.SelectAll(); return; }
                if(editing && action.Key==(Keys.Control|Keys.V)) { editor.Paste(); return; }
                OnKeyDown(new KeyEventArgs(action.Key));
            }
            void HoverButton(DesktopAction action) {
                Rectangle next=action==null?Rectangle.Empty:action.Bounds;
                if(next==hover) return;
                if(!hover.IsEmpty) Invalidate(new Rectangle(hover.X+offsetX,hover.Y+offsetY,hover.Width,hover.Height));
                hover=next;
                Cursor=action==null?Cursors.Default:Cursors.Hand;
                if(!hover.IsEmpty) Invalidate(new Rectangle(hover.X+offsetX,hover.Y+offsetY,hover.Width,hover.Height));
            }
            readonly ToolTip details=new ToolTip { InitialDelay=450, AutoPopDelay=15000, ShowAlways=true };
            string RowText(Point point) {
                lock(ui.sync) {
                    if(ui.settings || ui.deviceMenu || ui.linkPage || ui.monitor) return "";
                    int x=point.X/grid.CellWidth-ui.inset, row=point.Y/grid.CellHeight-ui.itemsY;
                    if(x<0 || x>=ui.inner || row<0 || row>=ui.rows) return "";
                    var list=ui.inArchive?ui.workspace.archived:x<ui.leftWidth?ui.Models:ui.workspace.recipes;
                    if(!ui.inArchive && x>=ui.leftWidth && (ui.workspace.mode==1 || x<ui.leftWidth+2)) return "";
                    int index=list.Top+row;
                    return index>=0 && index<list.Items.Length?list.Items[index]:"";
                }
            }
            protected override void OnMouseMove(MouseEventArgs e) {
                var point=new Point(e.X-offsetX,e.Y-offsetY);
                HoverButton(grid.Hit(point));
                string text=RowText(point);
                if(details.GetToolTip(this)!=text) details.SetToolTip(this,text);
                base.OnMouseMove(e);
            }
            protected override void OnMouseLeave(EventArgs e) {
                HoverButton(null);
                base.OnMouseLeave(e);
            }
        }
    }
}
