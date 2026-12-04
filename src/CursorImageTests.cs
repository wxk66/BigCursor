using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace ShakeCursor
{
    internal static class CursorImageTests
    {
        internal static void Run(string reportPath, Action<bool, string> check)
        {
            string fixture = reportPath + ".frames.cur", broken = reportPath + ".broken.cur";
            IntPtr high = IntPtr.Zero;
            try
            {
                WriteFixture(fixture);
                check(CursorImages.SelectFrame(fixture, new Size(80, 80)) == new Size(96, 96), "优先选择足够大的最小原生光标图像");
                check(CursorImages.SelectFrame(fixture, new Size(160, 160)) == new Size(128, 128), "超出资源尺寸时选取最大的原生图像");
                high = CursorImages.FromFile(fixture, new Size(80, 80));
                check(high != IntPtr.Zero && Native.CursorSize(high) == new Size(80, 80), "多分辨率光标加载后保持目标尺寸");
                using (var bitmap = Render(high, new Size(80, 80)))
                {
                    Color pixel = bitmap.GetPixel(40, 40);
                    check(pixel.G > 240 && pixel.R < 20 && pixel.B < 20, "使用绿色高清图像而非红色低分辨率图像");
                }
                Point hotspot = Hotspot(high);
                check(Math.Abs(hotspot.X - 12.5) <= 1 && Math.Abs(hotspot.Y - 17.5) <= 1, "高清图像缩放后点击热点按比例调整");
                File.WriteAllBytes(broken, new byte[] { 0, 0, 2, 0, 10, 0 });
                check(CursorImages.FromFile(broken, new Size(80, 80)) == IntPtr.Zero && CursorImages.FromFile(fixture + ".missing", new Size(80, 80)) == IntPtr.Zero, "损坏或缺失光标文件允许兼容回退");
                CompareArrow(reportPath, check);
                DuplicateTemplate(check);
            }
            finally
            {
                if (high != IntPtr.Zero) Native.DestroyCursor(high);
                if (File.Exists(fixture)) File.Delete(fixture);
                if (File.Exists(broken)) File.Delete(broken);
            }
        }
        private static void WriteFixture(string path)
        {
            int[] sizes = { 32, 128, 96 };
            Color[] colors = { Color.Red, Color.Blue, Color.Lime };
            using (var stream = File.Create(path))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((ushort)0); writer.Write((ushort)2); writer.Write((ushort)sizes.Length);
                uint offset = (uint)(6 + sizes.Length * 16);
                foreach (int size in sizes)
                {
                    uint length = (uint)(40 + size * size * 4 + ((size + 31) / 32 * 4) * size);
                    writer.Write((byte)size); writer.Write((byte)size); writer.Write((ushort)0);
                    writer.Write((ushort)(size * 5 / 32)); writer.Write((ushort)(size * 7 / 32));
                    writer.Write(length); writer.Write(offset); offset += length;
                }
                for (int i = 0; i < sizes.Length; i++)
                {
                    int size = sizes[i]; Color color = colors[i];
                    writer.Write(40); writer.Write(size); writer.Write(size * 2); writer.Write((ushort)1); writer.Write((ushort)32);
                    writer.Write(0); writer.Write(size * size * 4); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
                    for (int pixel = 0; pixel < size * size; pixel++) { writer.Write(color.B); writer.Write(color.G); writer.Write(color.R); writer.Write((byte)255); }
                    writer.Write(new byte[((size + 31) / 32 * 4) * size]);
                }
            }
        }
        private static Point Hotspot(IntPtr cursor)
        {
            Native.IconInfo info;
            if (!Native.GetIconInfo(cursor, out info)) throw new InvalidOperationException("无法读取点击热点。");
            try { return new Point((int)info.XHotspot, (int)info.YHotspot); }
            finally { if (info.Mask != IntPtr.Zero) Native.DeleteObject(info.Mask); if (info.Color != IntPtr.Zero) Native.DeleteObject(info.Color); }
        }
        private static Bitmap Render(IntPtr cursor, Size size)
        {
            var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            try
            {
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.Clear(Color.White);
                    IntPtr dc = graphics.GetHdc();
                    try { if (!Native.DrawIconEx(dc, 0, 0, cursor, size.Width, size.Height, 0, IntPtr.Zero, 3)) throw new InvalidOperationException("无法绘制光标预览。"); }
                    finally { graphics.ReleaseHdc(dc); }
                }
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
        }
        // 放大光标按模板缓存，每次触发用 CopyImage 复制一份交给系统。
        // 这里确认复制不会丢尺寸或点击热点，否则放大后点击位置会整体偏移。
        private static void DuplicateTemplate(Action<bool, string> check)
        {
            IntPtr source = Native.LoadCursor(IntPtr.Zero, new IntPtr(32512));
            Size baseSize = Native.CursorSize(source);
            Size desired = new Size(baseSize.Width * 2, baseSize.Height * 2);
            IntPtr template = IntPtr.Zero, copy = IntPtr.Zero;
            try
            {
                template = CursorImages.Enlarge(32512, source, desired);
                copy = Native.CopyImage(template, 2, 0, 0, 0);
                check(copy != IntPtr.Zero && Native.CursorSize(copy) == desired, "缓存模板复制后保持放大尺寸");
                check(copy != IntPtr.Zero && Hotspot(copy) == Hotspot(template), "缓存模板复制后保持点击热点");
            }
            finally
            {
                if (copy != IntPtr.Zero) Native.DestroyCursor(copy);
                if (template != IntPtr.Zero) Native.DestroyCursor(template);
            }
        }
        private static void CompareArrow(string reportPath, Action<bool, string> check)
        {
            IntPtr source = Native.LoadCursor(IntPtr.Zero, new IntPtr(32512));
            Size baseSize = Native.CursorSize(source), desired = new Size((int)Math.Round(baseSize.Width * 2.5), (int)Math.Round(baseSize.Height * 2.5));
            IntPtr old = Native.CopyImage(source, 2, desired.Width, desired.Height, 0), improved = IntPtr.Zero;
            try
            {
                improved = CursorImages.Enlarge(32512, source, desired);
                check(Native.CursorSize(improved) == desired, "当前系统方案的高清箭头保持放大尺寸");
                using (var before = Render(old, desired))
                using (var after = Render(improved, desired))
                using (var comparison = new Bitmap(640, 350))
                using (var graphics = Graphics.FromImage(comparison))
                using (var font = new Font("Microsoft YaHei UI", 13))
                {
                    graphics.Clear(Color.FromArgb(246, 247, 248));
                    graphics.DrawString("原版：小位图拉伸", font, Brushes.Black, 22, 16);
                    graphics.DrawString("修复：高分辨率资源", font, Brushes.Black, 342, 16);
                    graphics.DrawImageUnscaled(before, 22, 52); graphics.DrawImageUnscaled(after, 342, 52);
                    graphics.DrawString("边缘细节 ×4", font, Brushes.DimGray, 22, 168);
                    graphics.DrawString("边缘细节 ×4", font, Brushes.DimGray, 342, 168);
                    graphics.InterpolationMode = InterpolationMode.NearestNeighbor; graphics.PixelOffsetMode = PixelOffsetMode.Half;
                    graphics.DrawImage(before, new Rectangle(22, 207, 128, 128), new Rectangle(0, 0, 32, 32), GraphicsUnit.Pixel);
                    graphics.DrawImage(after, new Rectangle(342, 207, 128, 128), new Rectangle(0, 0, 32, 32), GraphicsUnit.Pixel);
                    comparison.Save(Path.Combine(Path.GetDirectoryName(reportPath), "cursor-quality-comparison.png"), ImageFormat.Png);
                    // 有高清文件时验证最终图像确实摆脱了旧的低分辨率拉伸路径。
                    string path = CursorImages.SchemePath(32512);
                    if (File.Exists(path) && Path.GetExtension(path).Equals(".cur", StringComparison.OrdinalIgnoreCase) && CursorImages.SelectFrame(path, desired).Width > baseSize.Width)
                    {
                        bool differs = false;
                        for (int y = 0; y < desired.Height && !differs; y++) for (int x = 0; x < desired.Width; x++) if (before.GetPixel(x, y) != after.GetPixel(x, y)) { differs = true; break; }
                        check(differs, "高清箭头图像与旧拉伸图像存在实际像素差异");
                    }
                }
            }
            finally { if (old != IntPtr.Zero) Native.DestroyCursor(old); if (improved != IntPtr.Zero) Native.DestroyCursor(improved); }
        }
    }
}
