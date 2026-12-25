using System;
using System.Drawing;
using System.Net;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AnimeRenamer
{
    /// <summary>鼠标在列表外也能滚动的消息转发（只转发 WM_MOUSEWHEEL）。</summary>
    public class WheelRouter : IMessageFilter
    {
        const int WM_MOUSEWHEEL = 0x020A;

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")]
        static extern IntPtr WindowFromPoint(POINT p);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != WM_MOUSEWHEEL) return false;
            try
            {
                POINT p = new POINT();
                p.X = unchecked((short)(long)m.LParam);
                p.Y = unchecked((short)((long)m.LParam >> 16));
                IntPtr h = WindowFromPoint(p);
                if (h != IntPtr.Zero) SendMessage(h, m.Msg, m.WParam, m.LParam);
            }
            catch { }
            return false;
        }
    }

    public static class Program
    {
        /// <summary>把未处理异常写进 错误日志.txt，并弹一个简短的提示。</summary>
        static void CrashLog(Exception ex)
        {
            if (ex == null) return;
            string detail;
            try
            {
                detail = "时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine
                       + "版本：" + AppInfo.Version + Environment.NewLine
                       + "类型：" + ex.GetType().FullName + Environment.NewLine
                       + "消息：" + ex.Message + Environment.NewLine
                       + ex.StackTrace + Environment.NewLine;
            }
            catch
            {
                detail = "无法读取异常信息" + Environment.NewLine;
            }
            string path = "";
            try
            {
                string dir = System.IO.Path.GetDirectoryName(Application.ExecutablePath);
                path = System.IO.Path.Combine(dir, "错误日志.txt");
                System.IO.File.AppendAllText(path, detail + new string('-', 60) + Environment.NewLine,
                    new System.Text.UTF8Encoding(false));
            }
            catch { }

            try
            {
                MessageBox.Show("程序遇到一个错误，已记录到：" + path + Environment.NewLine + Environment.NewLine
                    + "类型：" + ex.GetType().Name + Environment.NewLine
                    + "消息：" + ex.Message,
                    "动漫批量重命名 v" + AppInfo.Version, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            AppIdentity.Apply();                        // 显式 AppUserModelID，任务管理器/开始菜单据此关联图标

            if (args != null && args.Length > 0 && (args[0] == "--selftest" || args[0] == "/selftest"))
            {
                AppInfo.Selftest = true;
            Environment.ExitCode = SelfTest.Run(System.Reflection.Assembly.GetExecutingAssembly().Location);
                return;
            }
            // 工作目录是 UNC 路径时，某些 .NET 文件 API 会出问题，先切到安全目录
            try
            {
                string cwd = Environment.CurrentDirectory;
                if (!string.IsNullOrEmpty(cwd) && cwd.StartsWith("\\\\"))
                {
                    string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                    Environment.CurrentDirectory = (!string.IsNullOrEmpty(win) && System.IO.Directory.Exists(win)) ? win : "C:\\";
                }
            }
            catch { }

            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

            // 兜住任何未处理异常：只写日志，绝不弹 WinForms 那个"继续/退出"框
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e) { CrashLog(e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { CrashLog(e.ExceptionObject as Exception); };

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var app = new System.Windows.Application();
            // WPF 线程上的异常也兜住：只写日志，不弹那个"继续/退出"的错误框
            app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
            {
                CrashLog(e.Exception);
                e.Handled = true;
            };
            app.Run(new RenameDesktop().Window);
        }
    }
}

