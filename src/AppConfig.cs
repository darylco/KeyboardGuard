using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace KeyboardGuard
{
    /// <summary>程序的"记忆"：存在 %APPDATA%\KeyboardGuard\config.ini</summary>
    class AppConfig
    {
        public string InternalId = "";
        public string InternalName = "";
        public string PendingAction = "";   // "Disable" / "Enable" / ""：已提交但要重启才生效
        public string PendingAt = "";
        public bool SmartMode = false;
        public List<string> Ignored = new List<string>();

        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KeyboardGuard"); }
        }

        public static string FilePath { get { return Path.Combine(Dir, "config.ini"); } }
        public static string LogPath { get { return Path.Combine(Dir, "history.log"); } }

        public bool IsIgnored(string id)
        {
            return Ignored.Any(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        }

        public static AppConfig Load()
        {
            AppConfig c = new AppConfig();
            string computer = "";
            try
            {
                if (!File.Exists(FilePath)) return c;
                foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int i = raw.IndexOf('=');
                    if (i <= 0) continue;
                    string k = raw.Substring(0, i).Trim();
                    string v = raw.Substring(i + 1).Trim();
                    switch (k)
                    {
                        case "ComputerName": computer = v; break;
                        case "InternalId": c.InternalId = v; break;
                        case "InternalName": c.InternalName = v; break;
                        case "PendingAction": c.PendingAction = v; break;
                        case "PendingAt": c.PendingAt = v; break;
                        case "SmartMode": c.SmartMode = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                        case "Ignored": c.Ignored = v.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList(); break;
                    }
                }
                // 配置来自别的电脑（比如漫游配置）：设备相关的记忆作废
                if (computer.Length > 0 && !string.Equals(computer, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                {
                    c.InternalId = c.InternalName = c.PendingAction = c.PendingAt = "";
                    c.Ignored.Clear();
                }
            }
            catch { }
            return c;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                string[] lines =
                {
                    "ComputerName=" + Environment.MachineName,
                    "InternalId=" + InternalId,
                    "InternalName=" + InternalName,
                    "PendingAction=" + PendingAction,
                    "PendingAt=" + PendingAt,
                    "SmartMode=" + (SmartMode ? "1" : "0"),
                    "Ignored=" + string.Join("|", Ignored)
                };
                File.WriteAllLines(FilePath, lines, new UTF8Encoding(false));
            }
            catch { }
        }

        public static void Log(string message)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine;
                File.AppendAllText(LogPath, line, new UTF8Encoding(false));

                FileInfo fi = new FileInfo(LogPath);
                if (fi.Length > 200 * 1024)
                {
                    string[] all = File.ReadAllLines(LogPath, Encoding.UTF8);
                    File.WriteAllLines(LogPath, all.Skip(Math.Max(0, all.Length - 300)).ToArray(), new UTF8Encoding(false));
                }
            }
            catch { }
        }

        public static string[] RecentLog(int n)
        {
            try
            {
                if (!File.Exists(LogPath)) return new string[0];
                string[] all = File.ReadAllLines(LogPath, Encoding.UTF8);
                return all.Skip(Math.Max(0, all.Length - n)).ToArray();
            }
            catch { return new string[0]; }
        }
    }
}
