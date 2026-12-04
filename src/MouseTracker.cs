using System;
using System.Runtime.InteropServices;

namespace ShakeCursor
{
    // 低级鼠标钩子。相比 16 ms 轮询 GetCursorPos：
    //   - 鼠标不动时没有任何唤醒，CPU 占用归零；
    //   - 触发延迟从“最多 16 ms”降到“一次事件”。
    // 约束：
    //   - 必须在有消息循环的线程（主线程）安装和卸载；
    //   - 回调只做常数时间的记录，耗时动作一律投递到消息队列。低级钩子有超时限制，
    //     一旦回调超时，Windows 会静默摘掉钩子，程序看起来“还在运行但其实失效”。
    //   - 回调里绝不能让异常逃逸，否则整个进程直接崩溃。
    internal sealed class MouseTracker : IDisposable
    {
        private readonly Native.LowLevelMouseProc callback;
        private IntPtr hook;

        internal MouseTracker() { callback = HandleMouse; }

        internal event Action<int, int> Moved;

        internal bool IsRunning { get { return hook != IntPtr.Zero; } }

        internal bool Start()
        {
            if (hook != IntPtr.Zero) return true;
            hook = Native.SetWindowsHookEx(Native.LowLevelMouseHook, callback, Native.GetModuleHandle(null), 0);
            return hook != IntPtr.Zero;
        }

        internal void Stop()
        {
            if (hook == IntPtr.Zero) return;
            Native.UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }

        private IntPtr HandleMouse(int code, IntPtr wParam, IntPtr lParam)
        {
            // code < 0 时必须原样转交；滚轮、按键等事件与晃动判定无关，直接放行。
            if (code >= 0 && wParam == (IntPtr)Native.MouseMoveMessage)
            {
                Action<int, int> handler = Moved;
                if (handler != null)
                {
                    try { handler(Marshal.ReadInt32(lParam, 0), Marshal.ReadInt32(lParam, 4)); }
                    catch (Exception ex) { Program.Log(ex); }
                }
            }
            return Native.CallNextHookEx(hook, code, wParam, lParam);
        }

        public void Dispose() { Stop(); }
    }
}
