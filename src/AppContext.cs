using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ShakeCursor
{
    // 取舍与职责：
    // 1) 采样由鼠标钩子事件驱动。空闲时没有定时器、没有唤醒，CPU 占用为 0；
    //    钩子回调只做常数时间记录，真正的光标替换投递到 MessageSink 执行。
    // 2) 恢复时刻从“最后一次有效移动”起算并随移动续期，所以连续晃动不会闪一下变小，
    //    松手静置 Settings.HoldMilliseconds 后才恢复。
    // 3) 钩子只在启用期间安装，跟随模式下目标软件没运行时连钩子都不挂。
    internal sealed class AppContext : ApplicationContext
    {
        private readonly SettingsForm form;
        private readonly NotifyIcon tray;
        private readonly MessageSink sink;
        private readonly MouseTracker tracker = new MouseTracker();
        private readonly Timer restoreTimer = new Timer { Interval = 60 };
        private readonly Timer monitor = new Timer { Interval = 1000 };
        private readonly MotionDetector detector = new MotionDetector();
        private readonly CursorEffect effect = new CursorEffect();
        private readonly ToolStripMenuItem pauseMenu = new ToolStripMenuItem("暂停效果");

        private Settings settings;
        private List<string> running = new List<string>();
        private Task<List<string>> scan;
        private double dpi = 1;
        private int revision, scanRevision;
        private bool paused, active, exiting, disposed, hasObservedTarget;

        internal bool IsActive { get { return active; } }
        internal bool IsEnlarged { get { return effect.Enlarged; } }
        internal bool IsExiting { get { return exiting; } }
        internal SettingsForm Window { get { return form; } }

        internal AppContext(Settings initial, bool background)
        {
            settings = initial;
            dpi = DetectDpi();
            form = new SettingsForm(settings);
            // 先建句柄：第二次启动时才能靠 FindWindow 找到窗口并把设置唤到前台。
            IntPtr window = form.Handle;
            if (window == IntPtr.Zero) throw new InvalidOperationException("无法创建设置窗口。");

            sink = new MessageSink(ShowEffect, CompleteScan);
            tracker.Moved += OnMouseMoved;
            restoreTimer.Tick += delegate { HandleRestoreTick(); };
            monitor.Tick += delegate { Scan(); };

            form.SettingsChanged += OnSettingsChanged;
            form.PreviewRequested += delegate { ShowEffect(); };
            form.PauseRequested += delegate { TogglePause(); };
            form.ExitRequested += delegate { Shutdown(); };

            tray = BuildTray();

            // 会话锁定、显示器/DPI 变化、光标方案被改动时，放大状态必须立刻收尾，
            // 否则会留下一个“回不去”的大光标。
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            UpdateState();
            Scan();
            if (!background) form.Show();
        }

        private NotifyIcon BuildTray()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("打开设置", null, delegate { form.Reveal(); });
            menu.Items.Add(pauseMenu);
            menu.Items.Add("试一下放大", null, delegate { ShowEffect(); });
            menu.Items.Add("恢复系统光标", null, delegate
            {
                try { Restore(); Native.RestoreScheme(); }
                catch (Exception ex) { form.ShowError(ex); }
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { Shutdown(); });
            pauseMenu.Click += delegate { TogglePause(); };

            var icon = new NotifyIcon { Icon = Program.LoadIcon(), ContextMenuStrip = menu, Text = "CursorLens · 光标透镜", Visible = true };
            icon.DoubleClick += delegate { form.Reveal(); };
            return icon;
        }

        private static double DetectDpi()
        {
            try
            {
                double value = Native.GetDpiForSystem() / 96.0;
                return value > 0 ? value : 1;
            }
            catch (EntryPointNotFoundException) { return 1; }   // Windows 10 1607 之前没有该 API
        }

        // 鼠标钩子回调：只做记录与投递，禁止任何耗时调用。
        private void OnMouseMoved(int x, int y)
        {
            if (!active || exiting || disposed) return;
            long now = Clock.Now;
            bool moving;
            bool triggered = detector.Add(x / dpi, y / dpi, now, settings.Sensitivity, out moving);
            if (moving) effect.Extend(now, settings.HoldMilliseconds);
            if (!triggered) return;
            if (sink.IsReady) sink.PostApply();
            else ShowEffect();
        }

        private void ShowEffect()
        {
            if (exiting || disposed) return;
            try
            {
                effect.Show(settings.Scale, settings.HoldMilliseconds, Clock.Now);
                if (effect.Enlarged && !restoreTimer.Enabled) restoreTimer.Start();
            }
            catch (Exception ex) { HandleFailure(ex); }
        }

        private void HandleRestoreTick()
        {
            if (exiting)
            {
                restoreTimer.Stop();
                return;
            }
            effect.Tick(Clock.Now);
            // 放大结束后立刻停表：没有放大、没有跟随扫描时，进程不该有任何周期性唤醒。
            if (!effect.Enlarged) restoreTimer.Stop();
        }

        private void Restore()
        {
            try { effect.Restore(Clock.Now); }
            catch (Exception ex) { Program.Log(ex); }
            if (!effect.Enlarged) restoreTimer.Stop();
        }

        private void Scan()
        {
            if (exiting || disposed || !settings.FollowApps) return;
            // 没有目标可跟随时扫描毫无意义：连定时器和进程快照都省掉。
            if (settings.Targets.Count == 0) return;
            CompleteScan();
            if (exiting || scan != null) return;

            string[] targets = settings.Targets.ToArray();
            scanRevision = revision;
            Task<List<string>> pending = Task.Run(() => AppMonitor.FindRunning(targets));
            scan = pending;
            // 扫描完成立即回到 UI 线程，不再靠高频定时器轮询 IsCompleted。
            pending.ContinueWith(delegate(Task<List<string>> task)
            {
                if (sink.IsReady) sink.PostScanDone();
            });
        }

        private void CompleteScan()
        {
            if (scan == null) return;
            if (!scan.IsCompleted) return;

            bool canCheckShutdown = false;
            if (scan.IsFaulted) { Program.Log(scan.Exception); running.Clear(); }
            else if (scanRevision == revision)
            {
                running = scan.Result;
                if (running.Count > 0) hasObservedTarget = true;
                canCheckShutdown = true;
            }
            scan = null;
            UpdateState();
            if (canCheckShutdown && !exiting && AppMonitor.ShouldExitWhenTargetsClose(
                settings.ExitWhenTargetsClose, settings.FollowApps, hasObservedTarget, settings.Targets, running)) Shutdown();
        }

        private void OnSettingsChanged(Settings value)
        {
            bool targetsChanged = settings.FollowApps != value.FollowApps || !settings.Targets.SequenceEqual(value.Targets, StringComparer.OrdinalIgnoreCase);
            bool exitSettingChanged = settings.ExitWhenTargetsClose != value.ExitWhenTargetsClose;
            bool scaleChanged = Math.Abs(settings.Scale - value.Scale) > 0.0001;

            settings = value;
            if (targetsChanged) { running.Clear(); hasObservedTarget = false; }
            if (targetsChanged || exitSettingChanged) revision++;
            if (scaleChanged) effect.Invalidate();   // 倍率变了，缓存模板作废

            detector.Reset();
            Restore();
            UpdateState();
            if (targetsChanged || exitSettingChanged) Scan();
        }

        private void UpdateState()
        {
            bool next = AppMonitor.ShouldEnable(paused, settings.FollowApps, settings.Targets, running);
            if (active != next)
            {
                detector.Reset();
                if (!next) Restore();
            }
            active = next;
            TrackMouse(active);
            monitor.Enabled = !exiting && settings.FollowApps && settings.Targets.Count > 0;
            if (!effect.Enlarged) restoreTimer.Stop();
            UpdateTrayText();
        }

        private void TrackMouse(bool enabled)
        {
            if (!enabled) { tracker.Stop(); return; }
            if (tracker.Start()) return;
            // 装不上钩子说明核心功能不可用。暂停并说明，比默默失效好；
            // HandleFailure 自带“已暂停就不再弹窗”的去重，不会形成提示风暴。
            HandleFailure(new InvalidOperationException("无法监听鼠标移动，光标增强无法工作。"));
        }

        private void UpdateTrayText()
        {
            string status;
            if (paused) status = "已暂停 · 点击恢复后继续";
            else if (!settings.FollowApps) status = "● 已启用 · 快速晃动鼠标试试";
            else if (active) status = "● 已启用 · " + String.Join("、", running.Select(n => n + ".exe"));
            else status = settings.Targets.Count == 0 ? "○ 等待添加目标软件" : "○ 等待目标软件启动";

            form.UpdateStatus(status, paused);
            pauseMenu.Text = paused ? "恢复效果" : "暂停效果";
            if (tray != null) tray.Text = paused ? "CursorLens · 已暂停" : active ? "CursorLens · 已启用" : "CursorLens · 等待目标软件";
        }

        private void TogglePause()
        {
            paused = !paused;
            if (paused) { detector.Reset(); Restore(); }
            UpdateState();
        }

        internal void HandleFailure(Exception ex)
        {
            Program.Log(ex);
            if (exiting || disposed) return;   // 退出过程中不再弹窗
            if (paused) return;                // 已经在暂停状态就不重复弹窗
            paused = true;
            detector.Reset();
            Restore();
            UpdateState();
            form.ShowError(ex);
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e) { PostEnvironmentChange(EnvironmentChange.Display); }
        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            PostEnvironmentChange(e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.SessionLogoff
                || e.Reason == SessionSwitchReason.ConsoleDisconnect || e.Reason == SessionSwitchReason.RemoteDisconnect
                ? EnvironmentChange.SessionLost : EnvironmentChange.SessionReturned);
        }
        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            PostEnvironmentChange(e.Mode == PowerModes.Suspend ? EnvironmentChange.SessionLost : EnvironmentChange.SessionReturned);
        }
        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            // 我们自己调用 SPI_SETCURSORS 也会广播这个事件，去抖掉，避免恢复后又被当成外部改动。
            if (Native.SchemeChangeSuppressed) return;
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Mouse
                || e.Category == UserPreferenceCategory.Accessibility) PostEnvironmentChange(EnvironmentChange.Scheme);
        }

        private void PostEnvironmentChange(EnvironmentChange change)
        {
            if (exiting || disposed) return;
            try
            {
                if (!form.IsHandleCreated) return;
                form.BeginInvoke(new Action<EnvironmentChange>(HandleEnvironmentChange), change);
            }
            catch (InvalidOperationException) { }   // 窗口正在销毁
        }

        private void HandleEnvironmentChange(EnvironmentChange change)
        {
            if (exiting || disposed) return;
            detector.Reset();
            switch (change)
            {
                case EnvironmentChange.Display:
                    dpi = DetectDpi();
                    effect.Invalidate();
                    Restore();
                    break;
                case EnvironmentChange.Scheme:
                    effect.Invalidate();
                    Restore();   // 用户或其它工具换了方案，先退出放大，避免继续顶替别人的设置
                    break;
                case EnvironmentChange.SessionLost:
                    // 锁屏、切换用户、休眠时先撤掉钩子：低级钩子跨越安全桌面会拖慢系统输入。
                    tracker.Stop();
                    Restore();
                    break;
                case EnvironmentChange.SessionReturned:
                    UpdateState();   // 回到当前会话后重新挂钩子并重置采样
                    break;
            }
        }

        private void Shutdown()
        {
            if (exiting) return;
            exiting = true;
            restoreTimer.Stop();
            monitor.Stop();
            Restore();
            if (tray != null) tray.Visible = false;
            form.Shutdown();
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                exiting = true;
                monitor.Stop();
                restoreTimer.Stop();

                // 静态事件必须解绑，否则 SystemEvents 会一直持有本对象（进程内泄漏 + 退出后再回调）。
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                tracker.Moved -= OnMouseMoved;

                monitor.Dispose();
                restoreTimer.Dispose();
                tracker.Dispose();
                sink.Dispose();
                try { effect.Dispose(); }
                catch (Exception ex) { Program.Log(ex); }

                if (tray != null)
                {
                    tray.Visible = false;
                    if (tray.Icon != null) tray.Icon.Dispose();
                    if (tray.ContextMenuStrip != null) tray.ContextMenuStrip.Dispose();
                    tray.Dispose();
                }
                form.Shutdown();
                if (form.Icon != null) form.Icon.Dispose();
                form.Dispose();
            }
            base.Dispose(disposing);
        }

        private enum EnvironmentChange { Display, Scheme, SessionLost, SessionReturned }
    }
}
