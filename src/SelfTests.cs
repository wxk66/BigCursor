using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ShakeCursor
{
    internal static class SelfTests
    {
        private static readonly List<string> report = new List<string>();
        private static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("FAIL " + name);
            report.Add("PASS " + name);
        }
        internal static int Run(string output, bool integration)
        {
            try
            {
                Check(AppMonitor.NormalizeName(@"D:\Apps\Paint.EXE") == "Paint", "带路径与扩展名的进程名规范化");
                Check(AppMonitor.NormalizeName("notepad.exe") == "notepad", "普通进程名规范化");
                Check(AppMonitor.NormalizeName("") == "", "忽略空进程名");
                var targets = new[] { "paint", "notepad" };
                Check(AppMonitor.ShouldEnable(false, false, targets, new string[0]), "始终启用模式");
                Check(!AppMonitor.ShouldEnable(true, false, targets, targets), "暂停优先于运行模式");
                Check(AppMonitor.ShouldEnable(false, true, targets, new[] { "NOTEPAD" }), "任一目标进程匹配且忽略大小写");
                Check(!AppMonitor.ShouldEnable(false, true, targets, new[] { "other" }), "目标全部关闭时停用");
                Check(!AppMonitor.ShouldEnable(false, true, new string[0], targets), "目标列表为空时保持停用");
                Check(!new Settings().ExitWhenTargetsClose, "目标退出时关闭助手默认关闭");
                Check(!AppMonitor.ShouldExitWhenTargetsClose(false, true, true, targets, new string[0]), "关闭选项关闭时保留后台监控");
                Check(!AppMonitor.ShouldExitWhenTargetsClose(true, true, false, targets, new string[0]), "首次检测到目标前继续等待");
                Check(!AppMonitor.ShouldExitWhenTargetsClose(true, false, true, targets, new string[0]), "始终启用模式不自动退出");
                Check(!AppMonitor.ShouldExitWhenTargetsClose(true, true, true, targets, new[] { "NOTEPAD" }), "仍有目标运行时不退出");
                Check(AppMonitor.ShouldExitWhenTargetsClose(true, true, true, targets, new string[0]), "全部目标退出后允许退出助手");
                Check(!AppMonitor.ShouldExitWhenTargetsClose(true, true, true, new string[0], new string[0]), "目标列表为空时不自动退出");
                Check(AppMonitor.FindRunning(new string[0]).Count == 0, "目标列表为空时不枚举进程");
                string selfName = Path.GetFileNameWithoutExtension(Application.ExecutablePath);
                Check(AppMonitor.FindRunning(new[] { selfName.ToUpperInvariant() }).Count == 1, "当前的 EXE 进程能被跟随扫描命中（忽略大小写）");
                var settings = new Settings { Scale = Double.NaN, HoldMilliseconds = 99, Sensitivity = 9, Targets = new List<string> { "paint.exe", "PAINT", "" } };
                settings.Normalize();
                Check(settings.Scale == 2.5 && settings.HoldMilliseconds == 500 && settings.Sensitivity == 2 && settings.Targets.Count == 1, "设置校验与目标去重");
                string legacySettingsPath = output + ".legacy-settings-test.xml";
                try
                {
                    File.WriteAllText(legacySettingsPath, "<Settings><FollowApps>true</FollowApps></Settings>", System.Text.Encoding.UTF8);
                    var legacySettings = Settings.Load(legacySettingsPath);
                    Check(legacySettings.FollowApps && !legacySettings.ExitWhenTargetsClose, "旧设置文件默认关闭自动退出");
                }
                finally { if (File.Exists(legacySettingsPath)) File.Delete(legacySettingsPath); }
                string settingsPath = output + ".settings-test.xml";
                try
                {
                    settings.Save(settingsPath);
                    settings.FollowApps = true; settings.ExitWhenTargetsClose = true; settings.Scale = 3; settings.HoldMilliseconds = 1700; settings.Targets.Add("notepad");
                    settings.Save(settingsPath);
                    var loaded = Settings.Load(settingsPath);
                    Check(loaded.FollowApps && loaded.ExitWhenTargetsClose && loaded.Scale == 3 && loaded.HoldMilliseconds == 1700 && loaded.Targets.SequenceEqual(new[] { "paint", "notepad" }), "设置首次保存、原子覆盖与重新读取");
                }
                finally { if (File.Exists(settingsPath)) File.Delete(settingsPath); }
                var detector = new MotionDetector(); bool triggered = false; bool moving;
                for (int i = 0; i < 35; i++) triggered |= detector.Add(i * 25, 0, i * 16, 1, out moving);
                Check(!triggered, "快速单向移动不误触发");
                detector.Reset(); triggered = false;
                for (int i = 0; i < 35; i++) triggered |= detector.Add(i % 2 * 3, i % 3 * 2, i * 16, 2, out moving);
                Check(!triggered, "小幅抖动不误触发");
                detector.Reset(); int triggerCount = 0;
                for (int i = 0; i < 35; i++) if (detector.Add(i % 2 * 120, 0, i * 16, 1, out moving)) triggerCount++;
                Check(triggerCount == 1, "水平晃动触发且冷却期阻止重复触发");
                detector.Reset(); triggered = false;
                for (int i = 0; i < 12; i++) triggered |= detector.Add(0, i % 2 * 120, i * 32, 1, out moving);
                Check(triggered, "垂直晃动触发");
                detector.Reset(); triggered = false;
                for (int i = 0; i < 10; i++) triggered |= detector.Add(i % 2 * 120, 0, i * 250, 1, out moving);
                Check(!triggered, "慢速往返不误触发");
                detector.Reset(); triggerCount = 0;
                for (int i = 0; i < 160; i++) if (detector.Add(i % 2 * 120, 0, i * 16, 1, out moving)) triggerCount++;
                Check(triggerCount > 1, "采样窗口环绕后仍持续识别晃动");

                var highRate = new MotionDetector(); int highRateHits = 0;
                for (int i = 0; i < 1200; i++) if (highRate.Add((i / 8) % 2 == 0 ? 0 : 120, 0, i, 1, out moving)) highRateHits++;
                Check(highRateHits >= 1, "1 ms 上报的高回报率鼠标仍能触发并受采样上限保护");

                var motion = new MotionDetector(); bool anyMoving = false;
                for (int i = 0; i < 12; i++) { motion.Add(i * 20, 0, i * 16, 1, out moving); anyMoving |= moving; }
                Check(anyMoving, "快速移动被标记为仍在移动");
                motion.Reset(); bool slowMoving = false;
                for (int i = 0; i < 20; i++) { motion.Add(i, 0, i * 16, 1, out moving); slowMoving |= moving; }
                Check(!slowMoving, "缓慢微动不延长放大时间");
                CursorImageTests.Run(output, Check);
                using (var effect = new CursorEffect())
                {
                    int first = effect.PrepareTemplates(2.5, 0);
                    Check(first > 0, "按当前方案生成放大光标模板");
                    Check(effect.PrepareTemplates(2.5, 500) == first, "缓存有效期内复用模板");
                    effect.Invalidate();
                    Check(effect.CachedTemplateCount == 0, "清除缓存后释放模板");
                }
                if (integration) Integration(output);
                report.Add("全部测试通过。");
                File.WriteAllLines(output, report, System.Text.Encoding.UTF8);
                return 0;
            }
            catch (Exception ex) { report.Add(ex.ToString()); File.WriteAllLines(output, report, System.Text.Encoding.UTF8); return 1; }
        }
        private static Size ArrowSize() { return Native.CursorSize(Native.LoadCursor(IntPtr.Zero, new IntPtr(32512))); }
        private static void Pump(int milliseconds)
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < milliseconds) { Application.DoEvents(); Thread.Sleep(10); }
        }
        private static void Wait(Func<bool> predicate, int timeout, string name)
        {
            var watch = Stopwatch.StartNew();
            while (!predicate() && watch.ElapsedMilliseconds < timeout) Pump(30);
            Check(predicate(), name);
        }
        private static IEnumerable<Control> Descendants(Control control)
        {
            foreach (Control child in control.Controls) { yield return child; foreach (var descendant in Descendants(child)) yield return descendant; }
        }
        private static void Integration(string reportPath)
        {
            Native.SetProcessDPIAware(); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Size baseline = ArrowSize();
            using (var effect = new CursorEffect())
            {
                effect.Show(2.5, 500, 0);
                Size larger = ArrowSize();
                Check(larger.Width >= baseline.Width * 2 && larger.Height >= baseline.Height * 2, "真实系统光标放大");
                effect.Tick(501);
                Check(ArrowSize() == baseline && !effect.Enlarged, "超时后恢复原始光标尺寸");
                // 持续移动期间每一帧续期，不应提前恢复；停下后才按保持时间恢复。
                effect.Show(2.5, 500, 1000);
                for (long at = 1100; at <= 1900; at += 100) effect.Extend(at, 500);
                effect.Tick(2300);
                Check(effect.Enlarged && ArrowSize() == larger, "连续移动期间保持放大，不中途闪回");
                effect.Tick(2500);
                Check(!effect.Enlarged && ArrowSize() == baseline, "停止移动后按保持时间恢复");
                effect.Show(2, 1000, 0); effect.Restore(500);
                Check(ArrowSize() == baseline, "主动停用后恢复光标");
            }
            string targetPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "ShakeCursorTestTarget.exe");
            string secondPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "ShakeCursorTestSecond.exe");
            string signal = reportPath + ".ready";
            Process target = null;
            Process second = null;
            AppContext context = null;
            AppContext autoExitContext = null;
            Native.Point original; Native.GetCursorPos(out original);
            try
            {
                File.Copy(Application.ExecutablePath, targetPath, true);
                File.Copy(Application.ExecutablePath, secondPath, true);
                var settings = new Settings { FollowApps = true, Targets = new List<string> { "ShakeCursorTestTarget", "ShakeCursorTestSecond" } };
                context = new AppContext(settings, true);
                Pump(350); Check(!context.IsActive, "实际跟随模式等待目标启动");
                target = Process.Start(new ProcessStartInfo(targetPath, "--test-target") { UseShellExecute = false, CreateNoWindow = true });
                Wait(() => context.IsActive, 4000, "目标进程启动后自动启用");
                second = Process.Start(new ProcessStartInfo(secondPath, "--test-target") { UseShellExecute = false, CreateNoWindow = true });
                Pump(1300);
                target.Kill(); target.WaitForExit(); target.Dispose(); target = null;
                Pump(1300);
                Check(context.IsActive, "关闭一个目标时另一个仍在运行，效果继续启用");
                // 通过真实鼠标输入验证“钩子采集 -> 判定 -> 投递 -> 系统光标变大”整条路径。
                // SetCursorPos 不产生鼠标输入，钩子收不到，必须用 SendInput 注入相对移动。
                var area = Screen.PrimaryScreen.WorkingArea;
                int x = area.Left + area.Width / 2, y = area.Top + area.Height / 2;
                Native.SetCursorPos(x, y);
                for (int i = 0; i < 24 && !context.IsEnlarged; i++) { Native.SendRelativeMove(i % 2 == 0 ? 150 : -150, 0); Pump(20); }
                Check(context.IsEnlarged && ArrowSize().Width > baseline.Width, "实际鼠标晃动触发放大");
                second.Kill(); second.WaitForExit(); second.Dispose(); second = null;
                Wait(() => !context.IsActive, 4000, "目标进程关闭后自动停用");
                Check(ArrowSize() == baseline && !context.IsEnlarged, "目标关闭时立即恢复放大的光标");
                context.Window.Reveal(); Pump(150);
                string screenshot = Path.Combine(Path.GetDirectoryName(reportPath), "settings-preview.png");
                using (var bitmap = new Bitmap(context.Window.Width, context.Window.Height)) { context.Window.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size)); bitmap.Save(screenshot, System.Drawing.Imaging.ImageFormat.Png); }
                Check(File.Exists(screenshot), "设置窗口渲染截图");
                context.Window.Close(); Check(!context.Window.Visible && !context.Window.IsDisposed, "关闭设置窗口后继续托盘运行");
                context.Window.Reveal();
                var preview = Descendants(context.Window).OfType<Button>().First(b => b.Text == "试一下放大"); preview.PerformClick();
                Check(context.IsEnlarged, "设置中的预览按钮实际生效");
                var pause = Descendants(context.Window).OfType<Button>().First(b => b.Text == "暂停效果"); pause.PerformClick();
                Check(!context.IsEnlarged && ArrowSize() == baseline, "等待目标时暂停也立即结束预览并恢复光标");
                preview.PerformClick();
                context.Dispose(); context = null;
                Check(ArrowSize() == baseline, "程序退出后恢复光标");
                var exitSettings = new Settings { FollowApps = true, ExitWhenTargetsClose = true, Targets = new List<string> { "ShakeCursorTestTarget", "ShakeCursorTestSecond" } };
                autoExitContext = new AppContext(exitSettings, true);
                Pump(350);
                Check(!autoExitContext.IsExiting, "目标首次启动前保持等待");
                target = Process.Start(new ProcessStartInfo(targetPath, "--test-target") { UseShellExecute = false, CreateNoWindow = true });
                Wait(() => autoExitContext.IsActive, 4000, "自动退出模式检测到首个目标");
                second = Process.Start(new ProcessStartInfo(secondPath, "--test-target") { UseShellExecute = false, CreateNoWindow = true });
                Pump(1300);
                target.Kill(); target.WaitForExit(); target.Dispose(); target = null;
                Pump(1300);
                Check(!autoExitContext.IsExiting, "仍有其他目标运行时保留助手");
                second.Kill(); second.WaitForExit(); second.Dispose(); second = null;
                Wait(() => autoExitContext.IsExiting, 4000, "所有目标退出后自动退出助手");
                autoExitContext.Dispose(); autoExitContext = null;
                Check(ArrowSize() == baseline, "自动退出时恢复系统光标");
                using (var child = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--crash-test-child \"" + signal + "\"") { UseShellExecute = false, CreateNoWindow = true }))
                {
                    Wait(() => File.Exists(signal) || child.HasExited, 7000, "异常恢复测试子进程启动");
                    Check(File.Exists(signal) && ArrowSize().Width > baseline.Width, "异常退出前已真实放大光标");
                    child.Kill(); child.WaitForExit();
                    Wait(() => ArrowSize() == baseline, 5000, "主进程被强制结束后保护进程自动恢复光标");
                }
            }
            finally
            {
                if (context != null) context.Dispose();
                if (autoExitContext != null) autoExitContext.Dispose();
                if (target != null) { if (!target.HasExited) { target.Kill(); target.WaitForExit(); } target.Dispose(); }
                if (second != null) { if (!second.HasExited) { second.Kill(); second.WaitForExit(); } second.Dispose(); }
                Native.SetCursorPos(original.X, original.Y);
                Native.RestoreScheme();
                if (File.Exists(targetPath)) File.Delete(targetPath);
                if (File.Exists(secondPath)) File.Delete(secondPath);
                if (File.Exists(signal)) File.Delete(signal);
            }
        }
        internal static int CrashChild(string readyPath)
        {
            using (var effect = new CursorEffect()) { effect.Show(2, 60000, 0); File.WriteAllText(readyPath, "ready"); Thread.Sleep(60000); }
            return 0;
        }
    }
}
