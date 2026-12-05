using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ModUpdater.Core
{
    public sealed class InstalledJar
    {
        public string Path;
        public string FileName;
        public string ModId;
        public string Version;
        public long Size;
        /// <summary>Vollständige Angaben aus fabric.mod.json (für die Kompatibilitätsprüfung).</summary>
        public FabricModInfo Info;
    }

    public sealed class FabricModInfo
    {
        public string Id;
        public string Version;
        public string Name;
        public List<string> Provides = new List<string>();
        /// <summary>Mod-ID -> Versions-Prädikat (String oder Liste von Strings), wie in fabric.mod.json.</summary>
        public Dictionary<string, object> Depends = NewMap();
        public Dictionary<string, object> Breaks = NewMap();
        public Dictionary<string, object> Recommends = NewMap();
        public Dictionary<string, object> Suggests = NewMap();
        public Dictionary<string, object> Conflicts = NewMap();
        /// <summary>Mitgelieferte Mods (jar-in-jar unter META-INF/jars).</summary>
        public List<FabricModInfo> Nested = new List<FabricModInfo>();

        public string DisplayName => string.IsNullOrEmpty(Name) ? Id : Name;

        internal static Dictionary<string, object> NewMap() => new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
    }

    public static class JarInspector
    {
        private const int MaxNestingDepth = 3;
        private const long MaxNestedJarBytes = 64L * 1024 * 1024;

        /// <summary>
        /// Liest fabric.mod.json im Jar (inkl. mitgelieferter Jars unter META-INF/jars). Gibt null zurück,
        /// wenn keine fabric.mod.json vorhanden ist.
        /// </summary>
        public static FabricModInfo Read(string jarPath)
        {
            // FileShare.ReadWrite|Delete: funktioniert auch, wenn Minecraft das Jar gerade geöffnet hat
            using (var fs = new FileStream(jarPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                return ReadZip(zip, 0);
            }
        }

        private static FabricModInfo ReadZip(ZipArchive zip, int depth)
        {
            var entry = zip.GetEntry("fabric.mod.json");
            if (entry == null) return null;
            string text;
            using (var r = new StreamReader(entry.Open(), Encoding.UTF8, true)) text = r.ReadToEnd();
            var info = ParseModJson(text, out var nestedFiles);
            if (info == null || depth >= MaxNestingDepth) return info;

            foreach (var file in nestedFiles)
            {
                try
                {
                    // manche Packer schreiben "\" statt "/" in Eintragsnamen
                    var e = zip.GetEntry(file) ?? zip.GetEntry(file.Replace('/', '\\'));
                    if (e == null || e.Length > MaxNestedJarBytes) continue;
                    using (var ms = new MemoryStream())
                    {
                        using (var s = e.Open()) s.CopyTo(ms);
                        ms.Position = 0;
                        using (var inner = new ZipArchive(ms, ZipArchiveMode.Read))
                        {
                            var n = ReadZip(inner, depth + 1);
                            if (n != null) info.Nested.Add(n);
                        }
                    }
                }
                catch
                {
                    // Defekte mitgelieferte Jars ignorieren – sie sind nur für die Kompatibilitätsprüfung relevant
                }
            }
            return info;
        }

        public static FabricModInfo ParseModJson(string text)
        {
            return ParseModJson(text, out _);
        }

        private static FabricModInfo ParseModJson(string text, out List<string> nestedFiles)
        {
            nestedFiles = new List<string>();
            try
            {
                var d = Json.Obj(Json.Parse(text));
                if (d != null)
                {
                    var id = Json.Str(d, "id");
                    if (!string.IsNullOrEmpty(id))
                    {
                        var info = new FabricModInfo { Id = id, Version = Json.Str(d, "version"), Name = Json.Str(d, "name") };
                        foreach (var p in Json.Arr(d, "provides") ?? new List<object>())
                            if (p is string ps && ps.Length > 0) info.Provides.Add(ps);
                        info.Depends = ReadMap(d, "depends");
                        info.Breaks = ReadMap(d, "breaks");
                        info.Recommends = ReadMap(d, "recommends");
                        info.Suggests = ReadMap(d, "suggests");
                        info.Conflicts = ReadMap(d, "conflicts");

                        // "jars": [{"file": "META-INF/jars/x.jar"}] (manche Mods schreiben ein einzelnes Objekt)
                        d.TryGetValue("jars", out var jars);
                        var list = Json.Arr(jars) ?? (jars is Dictionary<string, object> one ? new List<object> { one } : new List<object>());
                        foreach (var j in list)
                        {
                            var f = Json.Str(Json.Obj(j), "file");
                            if (!string.IsNullOrEmpty(f)) nestedFiles.Add(f.TrimStart('/'));
                        }
                        return info;
                    }
                }
            }
            catch
            {
                // Manche fabric.mod.json sind kein strenges JSON (z. B. Steuerzeichen) – Fallback unten
            }

            var mId = Regex.Match(text, "\"id\"\\s*:\\s*\"([^\"]+)\"");
            if (!mId.Success) return null;
            var mVer = Regex.Match(text, "\"version\"\\s*:\\s*\"([^\"]+)\"");
            var mName = Regex.Match(text, "\"name\"\\s*:\\s*\"([^\"]+)\"");
            return new FabricModInfo
            {
                Id = mId.Groups[1].Value,
                Version = mVer.Success ? mVer.Groups[1].Value : null,
                Name = mName.Success ? mName.Groups[1].Value : null
            };
        }

        private static Dictionary<string, object> ReadMap(Dictionary<string, object> d, string key)
        {
            var map = FabricModInfo.NewMap();
            var o = Json.Obj(d, key);
            if (o == null) return map;
            foreach (var kv in o)
                if (!string.IsNullOrEmpty(kv.Key)) map[kv.Key] = kv.Value;
            return map;
        }

        /// <summary>Scannt alle *.jar (keine *.disabled usw.) im Ordner. Unlesbare Jars werden ignoriert.</summary>
        public static Dictionary<string, List<InstalledJar>> ScanFolder(string modsDir, Logger log)
        {
            var result = new Dictionary<string, List<InstalledJar>>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.GetFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly))
            {
                // GetFiles("*.jar") liefert unter Windows auch "*.jarx" o. ä. (8.3-Namen) – exakt prüfen
                if (!path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var info = Read(path);
                    if (info == null || string.IsNullOrEmpty(info.Id))
                    {
                        log?.Detail("Keine fabric.mod.json: " + System.IO.Path.GetFileName(path));
                        continue;
                    }
                    var jar = new InstalledJar
                    {
                        Path = path,
                        FileName = System.IO.Path.GetFileName(path),
                        ModId = info.Id,
                        Version = info.Version,
                        Size = new FileInfo(path).Length,
                        Info = info
                    };
                    if (!result.TryGetValue(info.Id, out var list)) result[info.Id] = list = new List<InstalledJar>();
                    list.Add(jar);
                }
                catch (Exception ex)
                {
                    log?.Detail("Jar nicht lesbar, wird ignoriert: " + System.IO.Path.GetFileName(path) + " (" + ex.Message + ")");
                }
            }
            return result;
        }

        public static string HashFile(string path, string algorithm)
        {
            using (HashAlgorithm h = algorithm == "sha512" ? (HashAlgorithm)SHA512.Create()
                                   : algorithm == "sha256" ? SHA256.Create()
                                   : (HashAlgorithm)SHA1.Create())
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                return string.Concat(h.ComputeHash(fs).Select(b => b.ToString("x2")));
            }
        }
    }
}
