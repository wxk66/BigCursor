using System.Diagnostics;

namespace ShakeCursor
{
    // 统一的单调毫秒时钟。检测、放大、恢复共用同一时间基准，
    // 避免各处各自 StartNew 造成时间线错位（原始代码里 Tick 与 Show 就分别取过时间）。
    internal static class Clock
    {
        private static readonly Stopwatch watch = Stopwatch.StartNew();
        internal static long Now { get { return watch.ElapsedMilliseconds; } }
    }
}
