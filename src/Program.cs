using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ShakeCursor
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--test-target") { Thread.Sleep(60000); return 0; }
            if (args.Length == 3 && args[0] == "--watchdog") return RecoveryGuard.Watch(Int32.Parse(args[1]), args[2]);
            if (args.Length == 2 && args[0] == "--self-test") return SelfTests.Run(args[1], false);
            if (args.Length == 2 && args[0] == "--integration-test") return SelfTests.Run(args[1], true);
            if (args.Length == 2 && args[0] == "--crash-test-child") return SelfTests.CrashChild(args[1]);
            if (args.Length == 1 && args[0] == "--restore-cursors") { try { Native.RestoreScheme(); return 0; } catch (Exception ex) { Log(ex); return 1; } }
            bool created;
            using (var singleton = new Mutex(true, "Local\\ShakeCursor-App", out created))
            {
                if (!created)
                {
                    Native.PostMessage(Native.FindWindow(null, SettingsForm.WindowTitle), Native.ShowSettingsMessage, IntPtr.Zero, IntPtr.Zero);
                    return 0;
                }
                Native.SetProcessDPIAware();
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                // 兜底：后台线程异常直接结束进程时，也要把系统光标恢复回去。
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    Log(e.ExceptionObject as Exception);
                    try { Native.RestoreScheme(); } catch (Exception restoreError) { Log(restoreError); }
                };
                AppContext context = null;
                try
                {
                    Settings settings;
                    try { settings = Settings.Load(); }
                    catch (Exception ex) { Log(ex); MessageBox.Show("设置文件无法读取，将使用默认设置。\n" + ex.Message, "光标助手"); settings = new Settings(); }
                    context = new AppContext(settings, args.Contains("--background"));
                    Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) { context.HandleFailure(e.Exception); };
                    Application.Run(context);
                    return 0;
                }
                catch (Exception ex) { Log(ex); MessageBox.Show(ex.Message, "光标助手启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
                finally { if (context != null) context.Dispose(); singleton.ReleaseMutex(); }
            }
        }
        internal static Icon LoadIcon()
        {
            try { using (var extracted = Icon.ExtractAssociatedIcon(Application.ExecutablePath)) return (Icon)extracted.Clone(); }
            catch { return (Icon)SystemIcons.Application.Clone(); }
        }
        internal static void Log(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                string path = Path.Combine(Settings.Folder, "error.log");
                if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024) File.WriteAllText(path, "");
                File.AppendAllText(path, DateTime.Now.ToString("s") + " " + ex + Environment.NewLine);
            }
            catch { }
        }
    }
}
