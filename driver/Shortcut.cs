// WScript.Shell can reject paths outside the machine ANSI code page.
// Use the Unicode shell interface for installation, including on English Windows.
using System;
using System.Text;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace ComsolInstall {
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellLinkW {
        void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer,int count,IntPtr data,uint flags);
        void GetIDList(out IntPtr value);
        void SetIDList(IntPtr value);
        void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer,int count);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer,int count);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer,int count);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetHotkey(out short value);
        void SetHotkey(short value);
        void GetShowCmd(out int value);
        void SetShowCmd(int value);
        void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer,int count,out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string value,int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string value,uint reserved);
        void Resolve(IntPtr window,uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string value);
    }

    public static class Shortcut {
        static IShellLinkW Create() {
            var id=new Guid("00021401-0000-0000-C000-000000000046");
            return (IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(id,true));
        }
        public static void Save(string file,string target,string directory) {
            var link=Create();
            try {
                link.SetPath(target);
                link.SetWorkingDirectory(directory);
                if(target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))link.SetIconLocation(target,0);
                ((IPersistFile)link).Save(file,true);
            } finally { Marshal.ReleaseComObject(link); }
        }
        public static string[] Read(string file) {
            var link=Create();
            try {
                ((IPersistFile)link).Load(file,0);
                var path=new StringBuilder(32768);
                var directory=new StringBuilder(32768);
                link.GetPath(path,path.Capacity,IntPtr.Zero,4);
                link.GetWorkingDirectory(directory,directory.Capacity);
                return new[]{path.ToString(),directory.ToString()};
            } finally { Marshal.ReleaseComObject(link); }
        }
    }
}
