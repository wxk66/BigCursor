using System;

namespace ShakeCursor
{
    // 晃动判定：短时间窗口内路径够长、跨度够大、方向反转够多，三者同时成立才触发。
    // 采样发生在鼠标钩子回调里，因此这里必须是常数时间、零分配：
    //   - 高回报率鼠标（可达 1000 Hz）按 MinSampleInterval 合并，窗口内样本数恒有界；
    //   - 固定容量环形缓冲，淘汰旧样本不搬移元素；
    //   - 单趟遍历同时累计路径、跨度与两个方向的反转次数。
    internal sealed class MotionDetector
    {
        private const int WindowMilliseconds = 650;
        private const int CooldownMilliseconds = 800;
        private const int MinSampleInterval = 8;   // 125 Hz 上限，足够还原人手轨迹
        private const int Capacity = 96;           // 650 ms / 8 ms ≈ 82，留余量
        private const double ReversalSpan = 22;    // 计作一次方向反转的最小位移
        private const double MinimumSpan = 90;     // 窗口内单轴最小跨度
        private const double MotionSpeed = 120;    // px/s，判定“用户还在移动”的下限
        private const int MinimumSamples = 6;

        private struct Sample { public double X; public double Y; public long Time; }
        private struct Tuning { public double Path; public int Reversals; }

        // 索引与 Settings.Sensitivity 一一对应：低 / 标准 / 高。
        private static readonly Tuning[] Tunings =
        {
            new Tuning { Path = 700, Reversals = 5 },
            new Tuning { Path = 480, Reversals = 4 },
            new Tuning { Path = 350, Reversals = 3 }
        };

        private readonly Sample[] samples = new Sample[Capacity];
        private int firstSample, sampleCount;
        private long nextSampleAt, cooldownUntil;

        // 速度锚点：每 16 ms 用位移/时间估算一次速度。直接比较相邻两次上报告位移
        // 在 1000 Hz 鼠标上会被整数坐标的 1 px 抖动放大成虚假高速。
        private double anchorX, anchorY;
        private long anchorTime;
        private bool hasAnchor;

        internal void Reset()
        {
            firstSample = 0;
            sampleCount = 0;
            nextSampleAt = 0;
            cooldownUntil = 0;
            hasAnchor = false;
        }

        // 返回是否触发晃动；moving 表示按当前速度用户仍在移动（用于续期放大时间）。
        internal bool Add(double x, double y, long now, int sensitivity, out bool moving)
        {
            moving = UpdateSpeed(x, y, now);

            if (now < nextSampleAt) return false;   // 高频上报合并，窗口内样本数有界
            nextSampleAt = now + MinSampleInterval;

            while (sampleCount > 0 && now - SampleAt(0).Time > WindowMilliseconds) RemoveOldest();
            if (sampleCount == Capacity) RemoveOldest();
            samples[(firstSample + sampleCount) % Capacity] = new Sample { X = x, Y = y, Time = now };
            sampleCount++;

            if (now < cooldownUntil || sampleCount < MinimumSamples) return false;

            Sample first = SampleAt(0);
            double path = 0, minX = x, maxX = x, minY = y, maxY = y;
            double extremeX = first.X, extremeY = first.Y;
            int directionX = 0, directionY = 0, reversalsX = 0, reversalsY = 0;
            for (int i = 1; i < sampleCount; i++)
            {
                Sample previous = SampleAt(i - 1), current = SampleAt(i);
                double dx = current.X - previous.X, dy = current.Y - previous.Y;
                path += Math.Sqrt(dx * dx + dy * dy);
                if (current.X < minX) minX = current.X;
                if (current.X > maxX) maxX = current.X;
                if (current.Y < minY) minY = current.Y;
                if (current.Y > maxY) maxY = current.Y;
                UpdateReversals(current.X, ref extremeX, ref directionX, ref reversalsX);
                UpdateReversals(current.Y, ref extremeY, ref directionY, ref reversalsY);
            }

            Tuning tuning = Tunings[sensitivity < 0 ? 0 : sensitivity > Tunings.Length - 1 ? Tunings.Length - 1 : sensitivity];
            double span = Math.Max(maxX - minX, maxY - minY);
            if (path < tuning.Path || span < MinimumSpan) return false;
            if (Math.Max(reversalsX, reversalsY) < tuning.Reversals) return false;

            cooldownUntil = now + CooldownMilliseconds;
            sampleCount = 0;
            return true;
        }

        private bool UpdateSpeed(double x, double y, long now)
        {
            if (!hasAnchor)
            {
                anchorX = x; anchorY = y; anchorTime = now; hasAnchor = true;
                return false;
            }
            long span = now - anchorTime;
            if (span < 16) return false;
            double dx = x - anchorX, dy = y - anchorY;
            anchorX = x; anchorY = y; anchorTime = now;
            return Math.Sqrt(dx * dx + dy * dy) * 1000.0 / span >= MotionSpeed;
        }

        private Sample SampleAt(int index) { return samples[(firstSample + index) % Capacity]; }
        private void RemoveOldest() { firstSample = (firstSample + 1) % Capacity; sampleCount--; }

        private static void UpdateReversals(double value, ref double extreme, ref int direction, ref int count)
        {
            if (direction == 0)
            {
                if (Math.Abs(value - extreme) >= ReversalSpan) { direction = value > extreme ? 1 : -1; extreme = value; }
            }
            else if (direction > 0)
            {
                if (value > extreme) extreme = value;
                else if (extreme - value >= ReversalSpan) { count++; direction = -1; extreme = value; }
            }
            else
            {
                if (value < extreme) extreme = value;
                else if (value - extreme >= ReversalSpan) { count++; direction = 1; extreme = value; }
            }
        }
    }
}
