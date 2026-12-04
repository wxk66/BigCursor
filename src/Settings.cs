using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using Microsoft.Win32;

namespace ShakeCursor
{
    public sealed class Settings
    {
        public bool FollowApps;
        public bool ExitWhenTargetsClose;
        public double Scale = 2.5;
        public int HoldMilliseconds = 1200;
        public int Sensitivity = 1;
        public List<string> Targets = new List<string>();
        [XmlIgnore] internal static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShakeCursor"); } }
        [XmlIgnore] internal static string FilePath { get { return Path.Combine(Folder, "settings.xml"); } }

        internal static Settings Load()
        {
            return Load(FilePath);
        }
        internal static Settings Load(string path)
        {
            if (!File.Exists(path)) return new Settings();
            using (var stream = File.OpenRead(path))
            {
                var result = (Settings)new XmlSerializer(typeof(Settings)).Deserialize(stream);
                result.Normalize();
                return result;
            }
        }
        internal void Normalize()
        {
            if (Double.IsNaN(Scale) || Double.IsInfinity(Scale)) Scale = 2.5;
            Scale = Math.Max(1.5, Math.Min(4, Scale));
            HoldMilliseconds = Math.Max(500, Math.Min(4000, HoldMilliseconds));
            Sensitivity = Math.Max(0, Math.Min(2, Sensitivity));
            Targets = (Targets ?? new List<string>()).Select(AppMonitor.NormalizeName).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        internal void Save()
        {
            Save(FilePath);
        }
        internal void Save(string path)
        {
            Normalize();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string temporary = path + ".tmp";
            try
            {
                using (var stream = File.Create(temporary)) new XmlSerializer(typeof(Settings)).Serialize(stream, this);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    internal static class StartupSetting
    {
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private static string Command { get { return "\"" + System.Windows.Forms.Application.ExecutablePath + "\" --background"; } }
        internal static bool Enabled
        {
            get { using (var key = Registry.CurrentUser.OpenSubKey(Key)) return key != null && String.Equals(key.GetValue("ShakeCursor") as string, Command, StringComparison.OrdinalIgnoreCase); }
        }
        internal static void Set(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (enabled) key.SetValue("ShakeCursor", Command, RegistryValueKind.String);
                else key.DeleteValue("ShakeCursor", false);
            }
        }
    }
}
