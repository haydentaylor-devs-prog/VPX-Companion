using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace VPXCompanion
{
    // Saved in %APPDATA%\VPX Companion\settings.json.
    public class Settings
    {
        public bool AutoStretch = true;
        public string ProcessName = "Wow";
        public string PathContains = "_forever_";
        public int SettleSeconds = 4;
        // Login and character select stay on the left chosen monitor; stretch on entering the world.
        public bool CharacterSelectOnOneMonitor = true;
        // WoW's game-server port. A second connection to it means the player is in the world.
        public int WorldPort = 3724;
        // Seconds without the world connection before the window goes back to one monitor.
        public int LeaveDelaySeconds = 3;
        // Windows kept above the game (Win+Ctrl+T) are raised only while the game is the
        // active window; false keeps them above everything while the game is open.
        public bool PinOnlyWhileGameActive = true;
        // Monitors the window covers, as x, y, width, height. Empty means the default pick.
        public List<int[]> Monitors = new List<int[]>();

        public static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VPX Companion"); }
        }

        public static string DefaultPath { get { return Path.Combine(Folder, "settings.json"); } }

        public static Settings Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    Settings s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(path));
                    if (s != null)
                    {
                        if (s.Monitors == null) s.Monitors = new List<int[]>();
                        if (s.ProcessName == null) s.ProcessName = "Wow";
                        if (s.PathContains == null) s.PathContains = "";
                        s.SettleSeconds = Math.Max(1, Math.Min(60, s.SettleSeconds));
                        if (s.WorldPort <= 0 || s.WorldPort > 65535) s.WorldPort = 3724;
                        s.LeaveDelaySeconds = Math.Max(0, Math.Min(60, s.LeaveDelaySeconds));
                        return s;
                    }
                }
            }
            catch (Exception e)
            {
                Log.Write("Could not read settings, using defaults: " + e.Message);
            }
            return new Settings();
        }

        public void Save(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, new JavaScriptSerializer().Serialize(this));
            }
            catch (Exception e)
            {
                Log.Write("Could not save settings: " + e.Message);
            }
        }
    }

    // A short log next to the settings, for when something doesn't work.
    public static class Log
    {
        public static string FilePath { get { return Path.Combine(Settings.Folder, "log.txt"); } }

        public static void Write(string message)
        {
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 200 * 1024) info.Delete();
                File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
