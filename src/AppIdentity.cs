using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace AnimeRenamer
{
    /// <summary>
    /// 给进程一个显式 AppUserModelID，并建一个带同一 ID 的开始菜单快捷方式。
    /// 这样任务管理器 / 开始菜单能把图标和这个程序正确关联起来。
    /// </summary>
    public static class AppIdentity
    {
        public const string Aumid = "LittleYuYu.AnimeRenamerModern";

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SetCurrentProcessExplicitAppUserModelID(string appUserModelId);

        public static void Apply()
        {
            try { SetCurrentProcessExplicitAppUserModelID(Aumid); } catch { }
        }

        public static string ShortcutPath
        {
            get
            {
                string dir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                return Path.Combine(dir, "动漫批量重命名.lnk");
            }
        }

        /// <summary>没有快捷方式（或指向别处）就重建一份；同目录就跳过。</summary>
        public static void EnsureStartMenuShortcut(string exePath)
        {
            try
            {
                if (string.IsNullOrEmpty(exePath)) return;
                if (exePath.StartsWith("\\\\")) return;     // 网络路径不建快捷方式

                string lnk = ShortcutPath;
                if (File.Exists(lnk) && exePath.Equals(ReadTarget(lnk), StringComparison.OrdinalIgnoreCase)) return;

                string dir = Path.GetDirectoryName(lnk);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;

                object shell = Activator.CreateInstance(shellType);
                object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                Type sct = sc.GetType();
                sct.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { exePath });
                sct.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(exePath) });
                sct.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { exePath + ",0" });
                sct.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "动漫批量重命名 v" + AppInfo.Version });
                sct.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);

                Marshal.ReleaseComObject(sc);
                Marshal.ReleaseComObject(shell);

                SetShortcutAumid(lnk, Aumid);
            }
            catch { }
        }

        static string ReadTarget(string lnk)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return "";
                object shell = Activator.CreateInstance(shellType);
                object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                object target = sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null);
                Marshal.ReleaseComObject(sc);
                Marshal.ReleaseComObject(shell);
                return Convert.ToString(target);
            }
            catch { return ""; }
        }

        // ---------------- 给 .lnk 写入 System.AppUserModel.ID ----------------

        [StructLayout(LayoutKind.Sequential)]
        struct PROPERTYKEY { public Guid fmtid; public uint pid; }

        [StructLayout(LayoutKind.Sequential)]
        struct PROPVARIANT
        {
            public ushort vt;
            public ushort r1;
            public ushort r2;
            public ushort r3;
            public IntPtr p;
            public IntPtr p2;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            void GetCount(out uint cProps);
            void GetAt(uint iProp, out PROPERTYKEY pkey);
            void GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
            void SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
            void Commit();
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetPropertyStoreFromParsingName(
            string path, IntPtr reserved, uint flags, ref Guid iid, out IPropertyStore store);

        const uint GPS_READWRITE = 0x2;
        const ushort VT_LPWSTR = 31;

        static void SetShortcutAumid(string lnkPath, string aumid)
        {
            IPropertyStore store = null;
            IntPtr mem = IntPtr.Zero;
            try
            {
                Guid iid = typeof(IPropertyStore).GUID;
                if (SHGetPropertyStoreFromParsingName(lnkPath, IntPtr.Zero, GPS_READWRITE, ref iid, out store) != 0) return;

                PROPERTYKEY key = new PROPERTYKEY();
                key.fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
                key.pid = 5;   // PKEY_AppUserModel_ID

                mem = Marshal.StringToCoTaskMemUni(aumid);
                PROPVARIANT pv = new PROPVARIANT();
                pv.vt = VT_LPWSTR;
                pv.p = mem;

                store.SetValue(ref key, ref pv);
                store.Commit();
            }
            catch { }
            finally
            {
                if (mem != IntPtr.Zero) Marshal.FreeCoTaskMem(mem);
                if (store != null) Marshal.ReleaseComObject(store);
            }
        }
    }
}
