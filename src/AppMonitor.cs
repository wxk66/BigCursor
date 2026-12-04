using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ShakeCursor
{
    internal static class AppMonitor
    {
        internal static string NormalizeName(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return "";
            try
            {
                string name = Path.GetFileName(value.Trim().Trim('"'));
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
                return name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "" : name.Trim();
            }
            catch (ArgumentException) { return ""; }
        }
        internal static bool ShouldEnable(bool paused, bool follow, IEnumerable<string> targets, IEnumerable<string> running)
        {
            return !paused && (!follow || new HashSet<string>(targets, StringComparer.OrdinalIgnoreCase).Overlaps(running));
        }
        internal static bool ShouldExitWhenTargetsClose(bool enabled, bool follow, bool observedTarget, IEnumerable<string> targets, IEnumerable<string> running)
        {
            return enabled && follow && observedTarget && targets.Any() && !running.Any();
        }
        internal static List<string> FindRunning(IEnumerable<string> targets)
        {
            var wanted = new List<string>(new HashSet<string>(targets, StringComparer.OrdinalIgnoreCase));
            var result = new List<string>();
            if (wanted.Count == 0) return result;

            int session;
            using (var current = Process.GetCurrentProcess()) session = current.SessionId;
            // 按名字取进程：GetProcessesByName 只物化命中的进程，读 SessionId 的次数等于命中数。
            // 反过来“一次快照 + 逐进程读 SessionId”会为几百个无关进程付出访问被拒的异常开销，
            // 实测慢了近一个数量级，不要那样写。
            foreach (string name in wanted)
            {
                Process[] processes = Process.GetProcessesByName(name);
                foreach (var process in processes)
                {
                    using (process)
                    {
                        try
                        {
                            if (!process.HasExited && process.SessionId == session && !result.Contains(name)) result.Add(name);
                        }
                        catch (InvalidOperationException) { }
                        catch (System.ComponentModel.Win32Exception) { }
                    }
                }
            }
            return result;
        }
        internal static List<string> ListRunning()
        {
            int session;
            using (var current = Process.GetCurrentProcess()) session = current.SessionId;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    try { if (!process.HasExited && process.SessionId == session) names.Add(process.ProcessName); }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
            }
            return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
