using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ModUpdater.Core
{
    /// <summary>Ergebnis der automatischen Erkennung der Minecraft-Version einer Instanz.</summary>
    public sealed class McDetection
    {
        public string Version;
        /// <summary>Woher die Version stammt (für Log/Anzeige), z. B. "mmc-pack.json".</summary>
        public string Source;
        /// <summary>true = aus Launcher-Dateien oder der Fabric API gelesen; false = nur vermutet (depends.minecraft der Mods).</summary>
        public bool Confident;
    }

    /// <summary>Welche Minecraft-Version für einen Lauf benutzt wird und ob die Einstellung gespeichert werden soll.</summary>
    public sealed class McResolution
    {
        public string Version;
        public string Source;
        /// <summary>Neuer Inhalt für config.json (minecraftVersion/detectedMinecraftVersion), null = nichts speichern.</summary>
        public string SaveVersion;
        public string SaveDetected;
        public bool ShouldSave;
        /// <summary>Gespeicherte Version wurde durch eine neu erkannte ersetzt (Instanz wurde umgestellt).</summary>
        public string ChangedFrom;
    }

    public static class McVersionDetector
    {
        /// <summary>
        /// Erkennt die Minecraft-Version zum Mod-Ordner: Launcher-Dateien der Instanz (CurseForge minecraftinstance.json,
        /// Prism/MultiMC mmc-pack.json, alte Modrinth-App profile.json), sonst Fabric API (Version "+&lt;mc&gt;"),
        /// sonst (unsicher) die häufigste Angabe in depends.minecraft der installierten Mods.
        /// </summary>
        public static McDetection Detect(string modsDir, IEnumerable<FabricModInfo> installed = null)
        {
            if (string.IsNullOrEmpty(modsDir)) return null;
            string inst;
            try { inst = Path.GetDirectoryName(Path.GetFullPath(modsDir).TrimEnd('\\', '/')); }
            catch { return null; }
            if (inst == null) return null;

            var d = FromLauncherFiles(inst);
            if (d != null) return d;

            if (installed == null)
            {
                try
                {
                    installed = Directory.Exists(modsDir)
                        ? JarInspector.ScanFolder(modsDir, null).Values.SelectMany(l => l).Select(j => j.Info).ToList()
                        : new List<FabricModInfo>();
                }
                catch { installed = new List<FabricModInfo>(); }
            }
            var list = installed.Where(i => i != null).ToList();

            // Fabric API: Version "0.141.0+26.3"
            foreach (var fa in list.Where(i => string.Equals(i.Id, "fabric-api", StringComparison.OrdinalIgnoreCase) ||
                                               string.Equals(i.Id, "fabric", StringComparison.OrdinalIgnoreCase)))
            {
                string mc = BuildSuffix(fa.Version);
                if (mc != null) return new McDetection { Version = mc, Source = "Fabric API " + fa.Version, Confident = true };
            }
            // Fallback: Dateiname fabric-api-<x>+<mc>.jar
            try
            {
                if (Directory.Exists(modsDir))
                    foreach (var f in Directory.GetFiles(modsDir, "fabric-api-*.jar"))
                    {
                        var m = Regex.Match(Path.GetFileName(f), @"^fabric-api-[\d.]+\+([\w.\-]+)\.jar$", RegexOptions.IgnoreCase);
                        if (m.Success && LooksLikeMcVersion(m.Groups[1].Value))
                            return new McDetection { Version = m.Groups[1].Value, Source = Path.GetFileName(f), Confident = true };
                    }
            }
            catch { }

            // Unsicher: depends.minecraft der installierten Mods ("~26.3", ">=26.3 <26.4", "26.3")
            var votes = list.Select(i => i.Depends.TryGetValue("minecraft", out var v) ? LowerBound(v) : null)
                            .Where(v => v != null)
                            .GroupBy(v => v)
                            .OrderByDescending(g => g.Count())
                            .ToList();
            if (votes.Count > 0)
                return new McDetection { Version = votes[0].Key, Source = "Angaben der installierten Mods (" + votes[0].Count() + "×)", Confident = false };
            return null;
        }

        private static McDetection FromLauncherFiles(string inst)
        {
            try
            {
                // CurseForge: <Instanz>\minecraftinstance.json, mods direkt darunter
                string mi = Path.Combine(inst, "minecraftinstance.json");
                string v = ReadCurseForge(mi);
                if (v != null) return new McDetection { Version = v, Source = "minecraftinstance.json", Confident = true };

                // Prism/MultiMC: <Instanz>\mmc-pack.json, mods unter <Instanz>\.minecraft\mods bzw. \minecraft\mods
                foreach (var dir in new[] { Path.GetDirectoryName(inst), inst })
                {
                    if (dir == null) continue;
                    v = ReadMmcPack(Path.Combine(dir, "mmc-pack.json"));
                    if (v != null) return new McDetection { Version = v, Source = "mmc-pack.json", Confident = true };
                }

                // Modrinth App (alte Versionen): <Profil>\profile.json
                v = ReadModrinthProfile(Path.Combine(inst, "profile.json"));
                if (v != null) return new McDetection { Version = v, Source = "profile.json", Confident = true };
            }
            catch { }
            return null;
        }

        public static string ReadCurseForge(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                return Clean(Json.Str(Json.Obj(Json.Parse(File.ReadAllText(file))), "gameVersion"));
            }
            catch { return null; }
        }

        public static string ReadMmcPack(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                var d = Json.Obj(Json.Parse(File.ReadAllText(file)));
                foreach (var co in Json.Arr(d, "components") ?? new List<object>())
                {
                    var cd = Json.Obj(co);
                    if (Json.Str(cd, "uid") == "net.minecraft") return Clean(Json.Str(cd, "version"));
                }
            }
            catch { }
            return null;
        }

        public static string ReadModrinthProfile(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                var d = Json.Obj(Json.Parse(File.ReadAllText(file)));
                var meta = Json.Obj(d, "metadata") ?? d;
                return Clean(Json.Str(meta, "game_version"));
            }
            catch { return null; }
        }

        private static string Clean(string v)
        {
            v = v?.Trim();
            return string.IsNullOrEmpty(v) ? null : v;
        }

        /// <summary>"0.141.0+26.3" -> "26.3".</summary>
        private static string BuildSuffix(string version)
        {
            if (string.IsNullOrEmpty(version)) return null;
            int plus = version.LastIndexOf('+');
            if (plus < 0) return null;
            string mc = version.Substring(plus + 1);
            return LooksLikeMcVersion(mc) ? mc : null;
        }

        public static bool LooksLikeMcVersion(string s)
        {
            return !string.IsNullOrEmpty(s) && Regex.IsMatch(s, @"^\d+(\.\d+)+(-[0-9A-Za-z.\-]+)?$|^\d{2}w\d{2}[a-z]$");
        }

        /// <summary>Untere Grenze aus einem depends.minecraft-Wert ("~26.3", "&gt;=26.3 &lt;26.4", "26.3") – sonst null.</summary>
        internal static string LowerBound(object predicate)
        {
            string s = predicate as string;
            if (s == null)
            {
                var arr = Json.Arr(predicate);
                s = arr != null && arr.Count == 1 ? arr[0] as string : null;
            }
            if (s == null) return null;
            foreach (var raw in s.Split(' '))
            {
                string t = raw.Trim();
                foreach (var op in new[] { ">=", "~", "=" })
                    if (t.StartsWith(op, StringComparison.Ordinal)) { t = t.Substring(op.Length); break; }
                if (t.StartsWith("<") || t.StartsWith(">") || t.StartsWith("^")) continue;
                t = VersionPredicate.CleanVersion(t);
                if (LooksLikeMcVersion(t)) return t;
            }
            return null;
        }

        /// <summary>
        /// Legt fest, welche Minecraft-Version benutzt wird:
        /// 1. --mc (Test-Option) gewinnt immer, es wird nichts gespeichert.
        /// 2. Gibt es eine gespeicherte Version: Liefert die Erkennung sicher eine andere Version als bei der letzten
        ///    Erkennung (Instanz wurde umgestellt), wird die neue benutzt und gespeichert. Sonst bleibt die gespeicherte
        ///    (auch wenn sie vom Benutzer bewusst korrigiert wurde).
        /// 3. Ohne gespeicherte Version (alte config.json): Erkennung, sonst Standard aus mods.json.
        /// </summary>
        public static McResolution Resolve(string overrideVersion, McDetection detected, string savedVersion, string savedDetected,
                                           string manifestDefault, bool configApplies)
        {
            if (!string.IsNullOrWhiteSpace(overrideVersion))
                return new McResolution { Version = overrideVersion.Trim(), Source = "--mc" };

            string det = detected?.Version;
            bool confident = detected != null && detected.Confident && det != null;
            if (!configApplies)
            {
                if (det != null) return new McResolution { Version = det, Source = "erkannt: " + detected.Source };
                return new McResolution { Version = manifestDefault, Source = "Standard aus mods.json" };
            }

            if (!string.IsNullOrWhiteSpace(savedVersion))
            {
                bool detectionChanged = confident &&
                                        !string.Equals(det, savedVersion, StringComparison.OrdinalIgnoreCase) &&
                                        !string.Equals(det, savedDetected, StringComparison.OrdinalIgnoreCase);
                if (detectionChanged)
                    return new McResolution
                    {
                        Version = det, Source = "erkannt: " + detected.Source, ChangedFrom = savedVersion,
                        ShouldSave = true, SaveVersion = det, SaveDetected = det
                    };
                var r = new McResolution { Version = savedVersion, Source = "gespeichert" };
                if (confident && !string.Equals(det, savedDetected, StringComparison.OrdinalIgnoreCase))
                {
                    // Erkennung bestätigt die gespeicherte Version – merken, damit eine spätere Umstellung auffällt
                    r.ShouldSave = true;
                    r.SaveVersion = savedVersion;
                    r.SaveDetected = det;
                }
                return r;
            }

            if (det != null)
                return new McResolution
                {
                    Version = det, Source = "erkannt: " + detected.Source,
                    ShouldSave = confident, SaveVersion = confident ? det : null, SaveDetected = confident ? det : null
                };
            return new McResolution { Version = manifestDefault, Source = "Standard aus mods.json" };
        }
    }
}
