using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ShakeCursor
{
    internal static class Native
    {
        internal const uint ReloadCursors = 0x0057;
        internal const uint ShowSettingsMessage = 0x8001;

        // 低级鼠标钩子：事件驱动采样，鼠标不动时进程完全空闲。
        internal const int LowLevelMouseHook = 14;
        internal const int MouseMoveMessage = 0x0200;

        // SendInput 只用于自动化测试注入移动（SetCursorPos 不产生鼠标输入，钩子收不到）。
        internal const uint InputMouse = 0;
        internal const uint MouseMove = 0x0001;

        internal static readonly uint[] CursorIds = { 32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650, 32651 };

        // 我们自己的 SystemParametersInfo(SPI_SETCURSORS) 会广播 WM_SETTINGCHANGE，
        // 不去抖就会被自己的恢复动作再次触发“光标方案已变更”的处理逻辑。
        private static long schemeChangeSuppressedUntil;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Point { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct IconInfo { public bool IsIcon; public uint XHotspot; public uint YHotspot; public IntPtr Mask; public IntPtr Color; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct BitmapInfo { public int Type; public int Width; public int Height; public int WidthBytes; public ushort Planes; public ushort BitsPixel; public IntPtr Bits; }

        // MSLLHOOKSTRUCT：POINT 位于结构体开头，回调里按偏移读取前两个 int 即可，
        // 避免 Marshal.PtrToStructure 在高频回调中装箱分配。
        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseHookData { public Point Position; public uint MouseData; public uint Flags; public uint Time; public IntPtr ExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseInput { public int Dx; public int Dy; public uint MouseData; public uint Flags; public uint Time; public IntPtr ExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Input { public uint Type; public MouseInput Mouse; }

        internal delegate IntPtr LowLevelMouseProc(int code, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] internal static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll", EntryPoint = "LoadCursorW", SetLastError = true)] internal static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
        [DllImport("user32.dll", EntryPoint = "LoadImageW", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern IntPtr LoadCursorImage(IntPtr instance, string path, uint type, int width, int height, uint flags);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int width, int height, uint step, IntPtr brush, uint flags);
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr CopyImage(IntPtr handle, uint type, int width, int height, uint flags);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetSystemCursor(IntPtr cursor, uint id);
        [DllImport("user32.dll")] internal static extern bool DestroyCursor(IntPtr cursor);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool GetIconInfo(IntPtr cursor, out IconInfo info);
        [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] internal static extern int GetObject(IntPtr handle, int size, out BitmapInfo bitmap);
        [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr handle);
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] internal static extern bool SystemParametersInfo(uint action, uint parameter, IntPtr value, uint flags);
        [DllImport("user32.dll")] internal static extern uint GetDpiForSystem();
        [DllImport("user32.dll")] internal static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)] internal static extern IntPtr FindWindow(string className, string title);
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SetWindowsHookEx(int hook, LowLevelMouseProc procedure, IntPtr module, uint threadId);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)] internal static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll", SetLastError = true)] internal static extern uint SendInput(uint count, Input[] inputs, int size);

        internal static Size CursorSize(IntPtr cursor)
        {
            IconInfo info;
            if (!GetIconInfo(cursor, out info)) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                BitmapInfo bitmap;
                IntPtr source = info.Color != IntPtr.Zero ? info.Color : info.Mask;
                if (GetObject(source, Marshal.SizeOf(typeof(BitmapInfo)), out bitmap) == 0) throw new InvalidOperationException("无法读取光标位图。");
                return new Size(bitmap.Width, info.Color != IntPtr.Zero ? bitmap.Height : bitmap.Height / 2);
            }
            finally
            {
                if (info.Mask != IntPtr.Zero) DeleteObject(info.Mask);
                if (info.Color != IntPtr.Zero) DeleteObject(info.Color);
            }
        }

        // 恢复由 Windows 已保存的光标方案完成，不依赖我们自己缓存的任何句柄。
        internal static void RestoreScheme()
        {
            SuppressSchemeChangeNotification();
            if (!SystemParametersInfo(ReloadCursors, 0, IntPtr.Zero, 0)) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法恢复系统光标方案。");
        }

        internal static void SuppressSchemeChangeNotification()
        {
            schemeChangeSuppressedUntil = Clock.Now + 400;
        }

        internal static bool SchemeChangeSuppressed
        {
            get { return Clock.Now < schemeChangeSuppressedUntil; }
        }

        // 仅测试使用：真实鼠标移动才能穿过低级钩子，SetCursorPos 不会产生输入事件。
        internal static void SendRelativeMove(int dx, int dy)
        {
            var inputs = new Input[1];
            inputs[0].Type = InputMouse;
            inputs[0].Mouse.Dx = dx;
            inputs[0].Mouse.Dy = dy;
            inputs[0].Mouse.Flags = MouseMove;
            if (SendInput(1, inputs, Marshal.SizeOf(typeof(Input))) != 1) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法注入鼠标移动。");
        }
    }
}
