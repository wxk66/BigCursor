using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace ShakeCursor
{
    // 主进程被强制结束时，由同名 EXE 的保护子进程恢复光标方案。
    // 只有在“确实放大过”之后才启动子进程（dirty 事件），平时不额外占一个进程。
    internal sealed class RecoveryGuard : IDisposable
    {
        private readonly string name;
        private readonly EventWaitHandle dirty;
        private readonly EventWaitHandle ready;
        private Process watcher;

        internal RecoveryGuard()
        {
            name = "Local\\ShakeCursor-" + Process.GetCurrentProcess().Id + "-" + Guid.NewGuid().ToString("N");
            dirty = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-dirty");
            ready = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-ready");
        }

        internal void Arm()
        {
            if (watcher == null || watcher.HasExited)
            {
                ready.Reset();
                if (watcher != null) watcher.Dispose();
                watcher = Process.Start(new ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath,
                    "--watchdog " + Process.GetCurrentProcess().Id + " " + name) { UseShellExecute = false, CreateNoWindow = true });
                if (watcher == null || !ready.WaitOne(5000)) throw new InvalidOperationException("光标恢复保护未能启动，已取消放大。");
            }
            dirty.Set();
        }

        internal void Disarm() { dirty.Reset(); }

        internal static int Watch(int parentId, string name)
        {
            try
            {
                using (var signal = EventWaitHandle.OpenExisting(name + "-dirty"))
                using (var readySignal = EventWaitHandle.OpenExisting(name + "-ready"))
                {
                    Process parent = null;
                    try { parent = Process.GetProcessById(parentId); }
                    catch (ArgumentException) { }
                    readySignal.Set();
                    if (parent != null) { using (parent) parent.WaitForExit(); }
                    if (signal.WaitOne(0)) Native.RestoreScheme();
                }
                return 0;
            }
            catch (Exception ex) { Program.Log(ex); return 1; }
        }

        public void Dispose()
        {
            dirty.Dispose();
            ready.Dispose();
            if (watcher != null) watcher.Dispose();
        }
    }

    // 系统光标放大。
    // 性能要点：放大后的光标按“当前方案 + 倍率”缓存成模板（TemplateLifetime 内复用），
    // 再次触发只需一次 CopyImage，不必重新读注册表、解析 .cur/.ani、缩放位图。
    // 所有权要点：SetSystemCursor 成功即接管句柄，不能再 DestroyCursor；失败时句柄仍归我们。
    internal sealed class CursorEffect : IDisposable
    {
        private const long TemplateLifetime = 60000;   // 方案可能被用户或其它工具改动，缓存不永久保留
        private const long RetryDelay = 250;
        private const int MaxCursorPixels = 256;

        private readonly Dictionary<uint, IntPtr> templates = new Dictionary<uint, IntPtr>();
        private readonly RecoveryGuard guard = new RecoveryGuard();
        private long templatesExpireAt, retryAt;
        private bool retrying;

        internal bool Enlarged { get; private set; }
        internal long RestoreAt { get; private set; }
        internal int CachedTemplateCount { get { return templates.Count; } }

        // 开始（或续期）放大。已处于放大状态时只延长时间，不重建光标。
        internal void Show(double scale, int holdMilliseconds, long now)
        {
            if (Enlarged) { Renew(holdMilliseconds, now); return; }
            Apply(scale, now);
            RestoreAt = now + holdMilliseconds;
        }

        // 用户仍在快速移动时续期：移动不止，放大就不结束。
        internal void Extend(long now, int holdMilliseconds)
        {
            if (Enlarged) Renew(holdMilliseconds, now);
        }

        private void Renew(int holdMilliseconds, long now)
        {
            RestoreAt = now + holdMilliseconds;
            retrying = false;   // 用户主动续期，上一轮恢复失败的退避重试作废
        }

        internal void Tick(long now)
        {
            if (!Enlarged) return;
            if (retrying) { if (now >= retryAt) Restore(now); return; }
            if (now >= RestoreAt) Restore(now);
        }

        internal void Restore(long now)
        {
            if (!Enlarged) return;
            try
            {
                Native.RestoreScheme();
                Enlarged = false;
                retrying = false;
                guard.Disarm();
            }
            catch (Exception ex)
            {
                // 恢复失败（会话锁屏、独占全屏等）不能就此放弃，否则光标会永久停在放大状态。
                Program.Log(ex);
                retrying = true;
                retryAt = now + RetryDelay;
            }
        }

        // 显示设置、DPI、倍率或光标方案变化后，缓存必须作废。
        internal void Invalidate()
        {
            foreach (IntPtr handle in templates.Values) Native.DestroyCursor(handle);
            templates.Clear();
            templatesExpireAt = 0;
        }

        // 预先生成模板（不修改系统光标），供测试与首次放大使用。返回可用条数。
        internal int PrepareTemplates(double scale, long now)
        {
            if (templates.Count > 0 && now < templatesExpireAt) return templates.Count;
            Invalidate();
            var built = new Dictionary<uint, IntPtr>();
            try
            {
                foreach (uint id in Native.CursorIds)
                {
                    IntPtr template = BuildTemplate(id, scale);
                    if (template != IntPtr.Zero) built.Add(id, template);
                }
                if (built.Count == 0) throw new InvalidOperationException("无法生成放大光标。");
            }
            catch
            {
                foreach (IntPtr handle in built.Values) Native.DestroyCursor(handle);
                throw;
            }
            foreach (KeyValuePair<uint, IntPtr> item in built) templates.Add(item.Key, item.Value);
            templatesExpireAt = now + TemplateLifetime;
            return templates.Count;
        }

        private void Apply(double scale, long now)
        {
            // 先把放大图准备好并武装保护进程，再动系统光标：中途失败也不会留下半套光标。
            PrepareTemplates(scale, now);
            guard.Arm();
            Native.SuppressSchemeChangeNotification();
            Enlarged = true;
            retrying = false;
            try
            {
                foreach (KeyValuePair<uint, IntPtr> item in templates)
                {
                    IntPtr copy = Native.CopyImage(item.Value, 2, 0, 0, 0);
                    if (copy == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法复制放大光标。");
                    if (!Native.SetSystemCursor(copy, item.Key))
                    {
                        int error = Marshal.GetLastWin32Error();
                        Native.DestroyCursor(copy);   // 失败时代码仍持有句柄
                        throw new Win32Exception(error, "无法替换系统光标。");
                    }
                }
            }
            catch
            {
                Restore(now);
                throw;
            }
        }

        private static IntPtr BuildTemplate(uint id, double scale)
        {
            try
            {
                IntPtr source = Native.LoadCursor(IntPtr.Zero, new IntPtr(id));
                if (source == IntPtr.Zero) return IntPtr.Zero;
                Size size = Native.CursorSize(source);
                int width = Math.Min(MaxCursorPixels, Math.Max(1, (int)Math.Round(size.Width * scale)));
                int height = Math.Min(MaxCursorPixels, Math.Max(1, (int)Math.Round(size.Height * scale)));
                return CursorImages.Enlarge(id, source, new Size(width, height));
            }
            catch (Win32Exception) { return IntPtr.Zero; }        // 个别光标不可用时跳过，不牵连其它光标
            catch (InvalidOperationException) { return IntPtr.Zero; }
            catch (ArgumentException) { return IntPtr.Zero; }
        }

        public void Dispose()
        {
            try { Restore(Clock.Now); }
            catch (Exception ex) { Program.Log(ex); }
            finally { Invalidate(); guard.Dispose(); }
        }
    }
}
