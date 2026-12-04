using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace ModUpdater.Core
{
    /// <summary>Feste Werte der Anwendung.</summary>
    public static class AppInfo
    {
        public const string Repo = "Chemtek97/ModUpdater";
        public const string ModsJsonUrl = "https://raw.githubusercontent.com/" + Repo + "/main/mods.json";
        public const string GitHubApi = "https://api.github.com";
        public const string ModrinthApi = "https://api.modrinth.com/v2";
        public const string DownloadUrl = "https://github.com/" + Repo + "/releases/latest/download/ModUpdater.exe";
        public const string ReleasesPage = "https://github.com/" + Repo + "/releases/latest";
        public const string UpdaterTagPrefix = "updater-v";
        public const string UpdaterAssetName = "ModUpdater.exe";

        public static Version CurrentVersion
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0, 0);
                return VersionUtil.Normalize(v);
            }
        }

        public static string CurrentVersionText
        {
            get
            {
                var v = CurrentVersion;
                return v.Major + "." + v.Minor + "." + v.Build;
            }
        }

        public static string UserAgent => "Chemtek97/ModUpdater/" + CurrentVersionText;

        public static string ExePath => Assembly.GetExecutingAssembly().Location;
    }

    /// <summary>Speicherorte für Konfiguration und Log (%APPDATA%\ModUpdater, per --data-dir überschreibbar).</summary>
    public static class AppPaths
    {
        public static string DataDir { get; private set; }
        public static string ConfigFile => Path.Combine(DataDir, "config.json");
        public static string LogFile => Path.Combine(DataDir, "log.txt");

        public static void Init(string overrideDir)
        {
            DataDir = !string.IsNullOrEmpty(overrideDir)
                ? Path.GetFullPath(overrideDir)
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ModUpdater");
            try { Directory.CreateDirectory(DataDir); } catch { }
        }
    }

    /// <summary>config.json: {"modsPath": "..."}</summary>
    public sealed class AppConfig
    {
        public string ModsPath { get; set; }

        public static AppConfig Load()
        {
            try
            {
                if (!File.Exists(AppPaths.ConfigFile)) return null;
                var d = Json.Obj(Json.Parse(File.ReadAllText(AppPaths.ConfigFile)));
                if (d == null) return null;
                return new AppConfig { ModsPath = Json.Str(d, "modsPath") };
            }
            catch
            {
                return null;
            }
        }

        public void Save()
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            var d = new Dictionary<string, object> { { "modsPath", ModsPath } };
            var tmp = AppPaths.ConfigFile + ".tmp";
            File.WriteAllText(tmp, Json.Serialize(d));
            if (File.Exists(AppPaths.ConfigFile)) File.Delete(AppPaths.ConfigFile);
            File.Move(tmp, AppPaths.ConfigFile);
        }
    }
}
