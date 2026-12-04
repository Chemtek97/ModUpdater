using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ModUpdater.Core
{
    public sealed class InstanceCandidate
    {
        public string Launcher;
        public string Name;
        public string ModsPath;
        /// <summary>z. B. "26.3", null wenn unbekannt.</summary>
        public string GameVersion;
        /// <summary>z. B. "fabric", null wenn unbekannt.</summary>
        public string Loader;
        /// <summary>true, wenn Version/Loader nur aus Dateinamen geraten wurden.</summary>
        public bool Guessed;

        public string VersionText
        {
            get
            {
                if (GameVersion == null && Loader == null) return "unbekannt";
                string loader = string.IsNullOrEmpty(Loader) ? "" : char.ToUpperInvariant(Loader[0]) + Loader.Substring(1) + " ";
                return (loader + (GameVersion ?? "")).Trim() + (Guessed ? " (vermutet)" : "");
            }
        }

        public bool Matches(string gameVersion, string loader)
        {
            return string.Equals(GameVersion, gameVersion, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(Loader, loader, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Sucht mods-Ordner bekannter Launcher. Liest nur, verändert nichts.</summary>
    public static class InstanceFinder
    {
        public static List<InstanceCandidate> Find(string preferGameVersion = "26.3", string preferLoader = "fabric")
        {
            var list = new List<InstanceCandidate>();
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            // Modrinth App (neu und alt)
            foreach (var root in new[] { Path.Combine(appData, "ModrinthApp", "profiles"), Path.Combine(appData, "com.modrinth.theseus", "profiles") })
                foreach (var inst in SafeDirs(root))
                    Add(list, ReadModrinth(inst));

            // CurseForge
            foreach (var inst in SafeDirs(Path.Combine(home, "curseforge", "minecraft", "Instances")))
                Add(list, ReadCurseForge(inst));

            // Prism Launcher / MultiMC (Standardpfade)
            foreach (var root in new[] { Path.Combine(appData, "PrismLauncher", "instances"), Path.Combine(appData, "MultiMC", "instances") })
                foreach (var inst in SafeDirs(root))
                    Add(list, ReadPrism(inst, root.Contains("Prism") ? "Prism Launcher" : "MultiMC"));

            // Offizieller Launcher
            string official = Path.Combine(appData, ".minecraft", "mods");
            if (Directory.Exists(official))
            {
                var c = new InstanceCandidate { Launcher = "Minecraft Launcher", Name = ".minecraft", ModsPath = official };
                GuessFromJars(c);
                Add(list, c);
            }

            return list
                .OrderByDescending(c => c.Matches(preferGameVersion, preferLoader))
                .ThenByDescending(c => c.GameVersion != null)
                .ThenBy(c => c.Launcher)
                .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private static void Add(List<InstanceCandidate> list, InstanceCandidate c)
        {
            if (c == null) return;
            if (list.Any(x => string.Equals(x.ModsPath, c.ModsPath, StringComparison.OrdinalIgnoreCase))) return;
            list.Add(c);
        }

        private static IEnumerable<string> SafeDirs(string root)
        {
            try { return Directory.Exists(root) ? Directory.GetDirectories(root) : new string[0]; }
            catch { return new string[0]; }
        }

        private static InstanceCandidate ReadModrinth(string profileDir)
        {
            var c = new InstanceCandidate { Launcher = "Modrinth App", Name = Path.GetFileName(profileDir), ModsPath = Path.Combine(profileDir, "mods") };
            // Ältere Versionen der App hatten eine profile.json; neuere speichern alles in einer Datenbank.
            try
            {
                string pj = Path.Combine(profileDir, "profile.json");
                if (File.Exists(pj))
                {
                    var d = Json.Obj(Json.Parse(File.ReadAllText(pj)));
                    var meta = Json.Obj(d, "metadata") ?? d;
                    c.Name = Json.Str(meta, "name") ?? c.Name;
                    c.GameVersion = Json.Str(meta, "game_version");
                    c.Loader = Json.Str(meta, "loader")?.ToLowerInvariant();
                }
            }
            catch { }
            if (c.GameVersion == null) GuessFromJars(c);
            bool looksLikeInstance = Directory.Exists(c.ModsPath) || File.Exists(Path.Combine(profileDir, "profile.json")) ||
                                     Directory.Exists(Path.Combine(profileDir, "saves"));
            return looksLikeInstance ? c : null;
        }

        private static InstanceCandidate ReadCurseForge(string instDir)
        {
            var c = new InstanceCandidate { Launcher = "CurseForge", Name = Path.GetFileName(instDir), ModsPath = Path.Combine(instDir, "mods") };
            string mi = Path.Combine(instDir, "minecraftinstance.json");
            try
            {
                if (File.Exists(mi))
                {
                    var d = Json.Obj(Json.Parse(File.ReadAllText(mi)));
                    c.Name = Json.Str(d, "name") ?? c.Name;
                    c.GameVersion = Json.Str(d, "gameVersion");
                    var loaderName = Json.Str(Json.Obj(d, "baseModLoader"), "name") ?? "";
                    foreach (var l in new[] { "fabric", "quilt", "neoforge", "forge" })
                        if (loaderName.StartsWith(l, StringComparison.OrdinalIgnoreCase)) { c.Loader = l; break; }
                    if (c.Loader == null && c.GameVersion != null && loaderName.Length == 0) c.Loader = "vanilla";
                }
            }
            catch { }
            if (c.GameVersion == null) GuessFromJars(c);
            return Directory.Exists(c.ModsPath) || File.Exists(mi) ? c : null;
        }

        private static InstanceCandidate ReadPrism(string instDir, string launcher)
        {
            string mc = Directory.Exists(Path.Combine(instDir, ".minecraft")) ? Path.Combine(instDir, ".minecraft") : Path.Combine(instDir, "minecraft");
            var c = new InstanceCandidate { Launcher = launcher, Name = Path.GetFileName(instDir), ModsPath = Path.Combine(mc, "mods") };
            try
            {
                string cfg = Path.Combine(instDir, "instance.cfg");
                if (File.Exists(cfg))
                {
                    var m = Regex.Match(File.ReadAllText(cfg), "^name=(.+)$", RegexOptions.Multiline);
                    if (m.Success) c.Name = m.Groups[1].Value.Trim();
                }
                string pack = Path.Combine(instDir, "mmc-pack.json");
                if (File.Exists(pack))
                {
                    var d = Json.Obj(Json.Parse(File.ReadAllText(pack)));
                    foreach (var co in Json.Arr(d, "components") ?? new List<object>())
                    {
                        var cd = Json.Obj(co);
                        string uid = Json.Str(cd, "uid");
                        if (uid == "net.minecraft") c.GameVersion = Json.Str(cd, "version");
                        else if (uid == "net.fabricmc.fabric-loader") c.Loader = "fabric";
                        else if (uid == "org.quiltmc.quilt-loader") c.Loader = "quilt";
                        else if (uid == "net.neoforged") c.Loader = "neoforge";
                        else if (uid == "net.minecraftforge") c.Loader = "forge";
                    }
                }
            }
            catch { }
            if (c.GameVersion == null) GuessFromJars(c);
            return Directory.Exists(c.ModsPath) || File.Exists(Path.Combine(instDir, "instance.cfg")) ? c : null;
        }

        /// <summary>Günstige Schätzung über den Dateinamen der Fabric API (z. B. fabric-api-0.168.0+26.3.jar).</summary>
        private static void GuessFromJars(InstanceCandidate c)
        {
            try
            {
                if (!Directory.Exists(c.ModsPath)) return;
                foreach (var f in Directory.GetFiles(c.ModsPath, "fabric-api-*.jar"))
                {
                    var m = Regex.Match(Path.GetFileName(f), @"^fabric-api-[\d.]+\+([\w.\-]+)\.jar$", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        c.GameVersion = m.Groups[1].Value;
                        c.Loader = "fabric";
                        c.Guessed = true;
                        return;
                    }
                }
            }
            catch { }
        }
    }
}
