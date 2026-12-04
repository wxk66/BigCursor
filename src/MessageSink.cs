using System;
using System.Windows.Forms;

namespace ShakeCursor
{
    // 消息专用隐藏窗口（HWND_MESSAGE），只用来接收本进程投递的两类请求：
    //   - 放大：来自鼠标钩子回调，避免在钩子线程里做耗时的系统调用；
    //   - 扫描完成：来自后台进程扫描任务，避免为它单独跑一个轮询定时器。
    internal sealed class MessageSink : NativeWindow, IDisposable
    {
        internal const int ApplyMessage = 0x8002;
        internal const int ScanDoneMessage = 0x8003;

        private readonly Action apply;
        private readonly Action scanDone;
        private bool disposed;

        internal MessageSink(Action apply, Action scanDone)
        {
            this.apply = apply;
            this.scanDone = scanDone;
            try
            {
                var parameters = new CreateParams();
                parameters.Caption = "ShakeCursorSink";
                parameters.Parent = new IntPtr(-3);   // HWND_MESSAGE
                CreateHandle(parameters);
            }
            catch (Exception ex)
            {
                // 建不出来就退化成同步调用，功能不受影响，只是少了这一层解耦。
                Program.Log(ex);
            }
        }

        internal bool IsReady { get { return Handle != IntPtr.Zero; } }

        internal void PostApply() { Post(ApplyMessage); }
        internal void PostScanDone() { Post(ScanDoneMessage); }

        private void Post(int message)
        {
            if (Handle != IntPtr.Zero) Native.PostMessage(Handle, (uint)message, IntPtr.Zero, IntPtr.Zero);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == ApplyMessage) { Dispatch(apply); return; }
            if (m.Msg == ScanDoneMessage) { Dispatch(scanDone); return; }
            base.WndProc(ref m);
        }

        private static void Dispatch(Action action)
        {
            try { if (action != null) action(); }
            catch (Exception ex) { Program.Log(ex); }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { DestroyHandle(); }
            catch (Exception ex) { Program.Log(ex); }
        }
    }
}
