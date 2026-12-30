// Desktop-only style definitions and preference store. No scheduler or network state.
namespace ComsolCli {
    using System.Drawing;
    using System.IO;
    using System.Windows.Forms;
    using System.Collections.Generic;

    public sealed partial class Terminal {
        static Color Paper { get { return Appearance.Current[Role.Paper]; } }
        static Color Navy { get { return Appearance.Current[Role.Navy]; } }
        static Color Ocean { get { return Appearance.Current[Role.Ocean]; } }
        static Color Ice { get { return Appearance.Current[Role.Ice]; } }
        static Color Slate { get { return Appearance.Current[Role.Slate]; } }
        static Color Jade { get { return Appearance.Current[Role.Jade]; } }
        static Color Stroke { get { return Appearance.Current[Role.Stroke]; } }
        static Color Snow { get { return Appearance.Current[Role.Snow]; } }
        static Color MutedFill { get { return Appearance.Current[Role.MutedFill]; } }
        static Color Danger { get { return Appearance.Current[Role.Danger]; } }
        static Color Warning { get { return Appearance.Current[Role.Warning]; } }
        static Color AccentHover { get { return Appearance.Current[Role.AccentHover]; } }
        static Color OnAccent { get { return Appearance.Current[Role.OnAccent]; } }
        static Color RailFill { get { return Appearance.Current[Role.RailFill]; } }
        static Color RailText { get { return Appearance.Current[Role.RailText]; } }
        static Color RailHover { get { return Appearance.Current[Role.RailHover]; } }
        static Color RailAccent { get { return Appearance.Current[Role.RailAccent]; } }
        enum Role { Paper, Navy, Ocean, Ice, Slate, Jade, Stroke, Snow, MutedFill, Danger, Warning, AccentHover, OnAccent, RailFill, RailText, RailHover, RailAccent }

        sealed class Palette {
            readonly Color[] colors;
            public Color this[Role role] {get{return colors[(int)role];}}
            public Palette(string hex) {
                string[] values=hex.Split(' ');
                if(values.Length!=Enum.GetValues(typeof(Role)).Length)throw new ArgumentException("Missing desktop colors");
                colors=Array.ConvertAll(values,x=>Color.FromArgb(255,Color.FromArgb(Convert.ToInt32(x,16))));
            }
            // Native controls cache colors, while owner-drawn controls read live roles.
            // Keep roles distinct even for monochrome palettes to make switching reversible.
            public Dictionary<Color,Color> Replacement(Palette next) {
                var map=new Dictionary<Color,Color>();
                for(int i=0;i<colors.Length;i++)map.Add(colors[i],next.colors[i]);
                return map;
            }
        }
        sealed class VisualStyle {
            public readonly string Name;
            public readonly int Radius,Transition;
            public readonly bool RuledRows,SubtleNavigation;
            public readonly Palette Light,Dark;
            public VisualStyle(string name,int radius,int milliseconds,string light,string dark,bool ruledRows=false,bool subtleNavigation=false) {
                Name=name; Radius=radius; Transition=milliseconds;
                RuledRows=ruledRows; SubtleNavigation=subtleNavigation;
                Light=new Palette(light); Dark=new Palette(dark);
            }
        }
        sealed class StudioMenu : ContextMenuStrip {
            sealed class MenuColors : ProfessionalColorTable {
                public override Color ToolStripDropDownBackground {get{return Snow;}}
                public override Color ImageMarginGradientBegin {get{return Snow;}}
                public override Color ImageMarginGradientMiddle {get{return Snow;}}
                public override Color ImageMarginGradientEnd {get{return Snow;}}
                public override Color MenuBorder {get{return Stroke;}}
                public override Color MenuItemBorder {get{return Ice;}}
                public override Color MenuItemSelected {get{return Ice;}}
                public override Color CheckBackground {get{return Ice;}}
                public override Color CheckSelectedBackground {get{return Ice;}}
            }
            sealed class MenuRenderer : ToolStripProfessionalRenderer {
                public MenuRenderer():base(new MenuColors()){RoundedEdges=false;}
                protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
                    if(!e.Item.Selected||!e.Item.Enabled)return;
                    DrawSurface(e.Graphics,Ice,4,1,e.Item.Width-8,e.Item.Height-2,5,Color.Empty);
                }
                protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){
                    using(var p=new Pen(Stroke))e.Graphics.DrawLine(p,10,e.Item.Height/2,e.Item.Width-10,e.Item.Height/2);
                }
                protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
                    e.TextColor=!e.Item.Enabled?Slate:e.Item.Selected?Ocean:Navy;
                    base.OnRenderItemText(e);
                }
            }
            public StudioMenu() {
                Renderer=new MenuRenderer();ShowImageMargin=false;
            }
            protected override void OnOpening(System.ComponentModel.CancelEventArgs e) {
                base.OnOpening(e);
                BackColor=Snow; ForeColor=Navy;
                int pad=Math.Max(4,Font.Height/3);
                Padding=new Padding(1,pad,1,pad);
                foreach(ToolStripItem item in Items){
                    if(item is ToolStripSeparator)continue;
                    item.ForeColor=item.Enabled?Navy:Slate;
                    item.Padding=new Padding(pad*2,pad,pad*2,pad);
                }
            }
        }

        static class Appearance {
            // Each row follows Role order, light first, dark second.
            static readonly VisualStyle[] styles={
                new VisualStyle("Fluent",10,150,
                    "edf3fa 122842 0065b3 dcecff 475d74 006c5d c1d1df ffffff e1eaf3 b42337 925208 00559a f9fdff 102b48 daebfe 21456a 78dfed",
                    "111a25 edf5ff 73c3ff 203d56 adc2d8 64dcbe 354d63 192635 233548 ff939b ffd082 97d3ff 081d30 0c1621 d9eaff 20344b 6be7dd"),
                new VisualStyle("E-Ink",0,85,
                    "e9e7dd 20211e 30312c dcdacf 555750 404239 99998e f5f3ea e3e1d6 282922 4b473d 171815 fcfbf3 e2e0d5 292a26 cccbc0 474841",
                    "1d1e1b efede2 e5e3d8 41423b bdbeb1 d3d5c7 747568 282925 35362f f5f3e7 dedccc f8f6ed 191a17 22231f e8e6db 383933 c7c8ba",ruledRows:true),
                new VisualStyle("Linear",5,120,
                    "f6f6f8 191921 515bc1 e9eaff 595a69 137253 d9d9e1 fefeff eeeef3 c12842 955614 414aa9 fdfdff eeeef5 333343 e0e0eb 545dc4",
                    "0a0a0b f2f2f5 9fa8ff 292a47 a5a6b4 68d6a4 32323c 151519 202026 ff8596 f1c568 b9c0ff 12122a 101013 d7d7e2 21212b b3baff",subtleNavigation:true)
            };
            internal static readonly string[] Names=Array.ConvertAll(styles,s=>s.Name);
            internal static readonly string[] Modes={"跟随系统","浅色","深色"};
            static readonly string[] modeKeys={"system","light","dark"};
            static readonly string file=Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")??
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"comsol-export","state","appearance.txt");
            internal static int StyleIndex {get; private set;}
            internal static int ModeIndex {get; private set;}
            internal static bool Dark {get; private set;}
            internal static Palette Current {get; private set;}
            internal static event Action<Palette> Changed;
            internal static Palette Preview(int style) {return Dark?styles[style].Dark:styles[style].Light;}
            internal static bool RuledRows {get{return styles[StyleIndex].RuledRows;}}
            internal static bool SubtleNavigation {get{return styles[StyleIndex].SubtleNavigation;}}
            internal static int Radius {get{return styles[StyleIndex].Radius;}}
            internal static int Transition {get{return styles[StyleIndex].Transition;}}
            internal static bool Motion {get; private set;}
            [DllImport("user32.dll")]
            static extern bool SystemParametersInfo(int action,int param,out int value,int flags);
            static Appearance() {
                try {
                    if(File.Exists(file)) {
                        var lines=File.ReadAllLines(file);
                        if(lines.Length>=2) {
                            StyleIndex=Math.Max(0,Array.IndexOf(Names,lines[0]));
                            ModeIndex=Math.Max(0,Array.IndexOf(modeKeys,lines[1]));
                        }
                    }
                } catch(IOException) {} catch(UnauthorizedAccessException) {} catch(System.Security.SecurityException) {}
                Refresh();
            }
            static bool SystemDark() {
                try {
                    return Object.Equals(0,Microsoft.Win32.Registry.GetValue(
                        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1));
                } catch(IOException) {} catch(UnauthorizedAccessException) {} catch(System.Security.SecurityException) {}
                return false;
            }
            internal static void Refresh() {
                int animations;
                Motion=!SystemInformation.HighContrast && (SystemParametersInfo(0x1042,0,out animations,0)
                    ? animations!=0 : SystemInformation.IsMenuAnimationEnabled);
                var old=Current;
                Dark=ModeIndex==2 || (ModeIndex==0 && SystemDark());
                Current=Preview(StyleIndex);
                if(old!=Current && Changed!=null)Changed(old);
            }
            internal static bool Select(int style,int mode) {
                if(style<0||style>=styles.Length||mode<0||mode>=Modes.Length)return false;
                if(style==StyleIndex&&mode==ModeIndex)return true;
                var temp=Path.Combine(Path.GetDirectoryName(file),"TEMP_"+Guid.NewGuid().ToString("N")+".tmp");
                try {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllLines(temp,new[]{Names[style],modeKeys[mode]});
                    if(File.Exists(file))File.Replace(temp,file,null);
                    else File.Move(temp,file);
                } catch(IOException) {return false;} catch(UnauthorizedAccessException) {return false;}
                catch(System.Security.SecurityException) {return false;}
                finally {
                    try {if(File.Exists(temp))File.Delete(temp);} catch(IOException) {} catch(UnauthorizedAccessException) {}
                }
                StyleIndex=style; ModeIndex=mode;
                Refresh();
                return true;
            }

            [DllImport("dwmapi.dll")]
            static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
            static void CaptionMode(Control c) {
                if(!c.IsHandleCreated)return;
                int dark=Dark?1:0;
                try {
                    if(DwmSetWindowAttribute(c.Handle,20,ref dark,4)!=0)
                        DwmSetWindowAttribute(c.Handle,19,ref dark,4);
                } catch(DllNotFoundException) {} catch(EntryPointNotFoundException) {}
            }
            [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)]
            static extern int SetWindowTheme(IntPtr handle,string appName,string classes);
            static bool NativeChrome(Control c) {
                return c is ScrollBar || c is TextBoxBase || c is ListBox || c is TreeView ||
                    c is ListView || c is ComboBox || (c is ScrollableControl && ((ScrollableControl)c).AutoScroll);
            }
            static void Chrome(Control c) {
                if(!c.IsHandleCreated)return;
                if(c is Form)CaptionMode(c);
                if(NativeChrome(c)) {
                    // System scrollbars retain native input and fall back on older Windows.
                    try {SetWindowTheme(c.Handle,Dark&&!SystemInformation.HighContrast?"DarkMode_Explorer":null,null);}
                    catch(DllNotFoundException) {} catch(EntryPointNotFoundException) {}
                }
            }
            static void ChildAdded(object sender,ControlEventArgs e) { Attach(e.Control); }
            static void Created(object sender,EventArgs e) {Chrome((Control)sender);}
            internal static void Attach(Control c) {
                if(c is Form || NativeChrome(c)) {
                    c.HandleCreated-=Created;
                    c.HandleCreated+=Created;
                    Chrome(c);
                }
                if(c is TextBoxBase||c is ComboBox||c is ListView||c is ListBox||c is TreeView||c is Form) {
                    if(c.ForeColor.IsSystemColor)c.ForeColor=Navy;
                    if(c.BackColor.IsSystemColor)c.BackColor=Snow;
                }
                var link=c as LinkLabel;
                if(link!=null) {
                    link.LinkColor=link.VisitedLinkColor=Ocean;
                    link.ActiveLinkColor=AccentHover;
                }
                if(c is ComboBox && ((ComboBox)c).FlatStyle!=FlatStyle.Flat)((ComboBox)c).FlatStyle=FlatStyle.Flat;
                if(c is DataGridView)((DataGridView)c).DefaultCellStyle.BackColor=Snow;
                c.ControlAdded-=ChildAdded;
                c.ControlAdded+=ChildAdded;
                foreach(Control child in c.Controls)Attach(child);
            }
            internal static void Update(Control c,Dictionary<Color,Color> map) {
                Color next;
                Chrome(c);
                if(map.TryGetValue(c.BackColor,out next))c.BackColor=next;
                if(map.TryGetValue(c.ForeColor,out next))c.ForeColor=next;
                var b=c as Button;
                if(b!=null) {
                    var f=b.FlatAppearance;
                    if(map.TryGetValue(f.BorderColor,out next))f.BorderColor=next;
                    if(map.TryGetValue(f.MouseOverBackColor,out next))f.MouseOverBackColor=next;
                    if(map.TryGetValue(f.MouseDownBackColor,out next))f.MouseDownBackColor=next;
                }
                var link=c as LinkLabel;
                if(link!=null) {
                    link.LinkColor=link.VisitedLinkColor=Ocean;
                    link.ActiveLinkColor=AccentHover;
                }
                var tree=c as TreeView;
                if(tree!=null && map.TryGetValue(tree.LineColor,out next))tree.LineColor=next;
                var grid=c as DataGridView;
                if(grid!=null) {
                    grid.BackgroundColor=Snow; grid.GridColor=Stroke;
                    foreach(var cell in new[]{grid.ColumnHeadersDefaultCellStyle,grid.DefaultCellStyle,grid.AlternatingRowsDefaultCellStyle}) {
                        if(map.TryGetValue(cell.BackColor,out next))cell.BackColor=next;
                        if(map.TryGetValue(cell.ForeColor,out next))cell.ForeColor=next;
                        if(map.TryGetValue(cell.SelectionBackColor,out next))cell.SelectionBackColor=next;
                        if(map.TryGetValue(cell.SelectionForeColor,out next))cell.SelectionForeColor=next;
                    }
                }
                var list=c as ListView;
                if(list!=null&&!list.OwnerDraw&&!list.VirtualMode) {
                    list.BeginUpdate();
                    try {
                        foreach(ListViewItem item in list.Items)
                            foreach(ListViewItem.ListViewSubItem sub in item.SubItems) {
                                if(map.TryGetValue(sub.BackColor,out next))sub.BackColor=next;
                                if(map.TryGetValue(sub.ForeColor,out next))sub.ForeColor=next;
                            }
                    } finally {list.EndUpdate();}
                }
                foreach(Control child in c.Controls)Update(child,map);
                c.Invalidate();
            }
        }
    }
}
