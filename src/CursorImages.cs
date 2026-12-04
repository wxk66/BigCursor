using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ShakeCursor
{
    internal static class CursorImages
    {
        private static readonly string[] SchemeNames = { "Arrow", "IBeam", "Wait", "Crosshair", "UpArrow", "SizeNWSE", "SizeNESW", "SizeWE", "SizeNS", "SizeAll", "No", "Hand", "AppStarting", "Help" };

        internal static IntPtr Enlarge(uint id, IntPtr source, Size desired)
        {
            string path = SchemePath(id);
            IntPtr result = FromFile(path, desired);
            if (result != IntPtr.Zero) return result;
            // 内置光标可能没有方案文件；让 Windows 重新选取资源中的大尺寸版本。
            result = Native.CopyImage(source, 2, desired.Width, desired.Height, 0x4000);
            if (result != IntPtr.Zero) return ExactSize(result, desired);
            result = Native.CopyImage(source, 2, desired.Width, desired.Height, 0);
            if (result == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法创建放大光标。");
            return result;
        }

        internal static string SchemePath(uint id)
        {
            int index = Array.IndexOf(Native.CursorIds, id);
            if (index < 0) return "";
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors"))
                {
                    string path = key == null ? "" : key.GetValue(SchemeNames[index], "") as string;
                    return String.IsNullOrWhiteSpace(path) ? "" : Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
                }
            }
            catch (System.Security.SecurityException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        internal static IntPtr FromFile(string path, Size desired)
        {
            if (String.IsNullOrWhiteSpace(path)) return IntPtr.Zero;
            try
            {
                if (!File.Exists(path)) return IntPtr.Zero;
                Size selected = desired;
                if (String.Equals(Path.GetExtension(path), ".cur", StringComparison.OrdinalIgnoreCase))
                {
                    selected = SelectFrame(path, desired);
                    if (selected.IsEmpty) return IntPtr.Zero;
                }
                else if (!String.Equals(Path.GetExtension(path), ".ani", StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;
                IntPtr loaded = Native.LoadCursorImage(IntPtr.Zero, path, 2, selected.Width, selected.Height, 0x10);
                return loaded == IntPtr.Zero ? IntPtr.Zero : ExactSize(loaded, desired);
            }
            catch (IOException) { return IntPtr.Zero; }
            catch (UnauthorizedAccessException) { return IntPtr.Zero; }
            catch (ArgumentException) { return IntPtr.Zero; }
            catch (Win32Exception) { return IntPtr.Zero; }
        }

        internal static Size SelectFrame(string path, Size desired)
        {
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length < 6 || reader.ReadUInt16() != 0 || reader.ReadUInt16() != 2) return Size.Empty;
                int count = reader.ReadUInt16();
                if (count < 1 || count > 256 || stream.Length < 6L + count * 16L) return Size.Empty;
                Size adequate = Size.Empty, largest = Size.Empty;
                for (int i = 0; i < count; i++)
                {
                    int width = reader.ReadByte(), height = reader.ReadByte();
                    if (width == 0) width = 256; if (height == 0) height = 256;
                    reader.ReadUInt16(); reader.ReadUInt16(); reader.ReadUInt16();
                    uint length = reader.ReadUInt32(), offset = reader.ReadUInt32();
                    if (length == 0 || offset < 6L + count * 16L || (long)offset + length > stream.Length) continue;
                    int area = width * height;
                    if (area > largest.Width * largest.Height) largest = new Size(width, height);
                    // 优先选够大的最小图像，然后向下缩放，而不是放大小尺寸像素。
                    if (width >= desired.Width && height >= desired.Height && (adequate.IsEmpty || area < adequate.Width * adequate.Height)) adequate = new Size(width, height);
                }
                return adequate.IsEmpty ? largest : adequate;
            }
        }

        private static IntPtr ExactSize(IntPtr owned, Size desired)
        {
            bool transferred = false;
            try
            {
                if (Native.CursorSize(owned) == desired) { transferred = true; return owned; }
                IntPtr resized = Native.CopyImage(owned, 2, desired.Width, desired.Height, 0);
                if (resized == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法调整高分辨率光标尺寸。");
                return resized;
            }
            finally { if (!transferred) Native.DestroyCursor(owned); }
        }
    }
}
