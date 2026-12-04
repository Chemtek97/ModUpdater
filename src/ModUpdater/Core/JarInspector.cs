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
    }

    public sealed class FabricModInfo
    {
        public string Id;
        public string Version;
    }

    public static class JarInspector
    {
        /// <summary>Liest id/version aus fabric.mod.json im Jar. Gibt null zurück, wenn keine fabric.mod.json vorhanden ist.</summary>
        public static FabricModInfo Read(string jarPath)
        {
            // FileShare.ReadWrite|Delete: funktioniert auch, wenn Minecraft das Jar gerade geöffnet hat
            using (var fs = new FileStream(jarPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                var entry = zip.GetEntry("fabric.mod.json");
                if (entry == null) return null;
                string text;
                using (var r = new StreamReader(entry.Open(), Encoding.UTF8, true)) text = r.ReadToEnd();
                return ParseModJson(text);
            }
        }

        public static FabricModInfo ParseModJson(string text)
        {
            try
            {
                var d = Json.Obj(Json.Parse(text));
                if (d != null)
                {
                    var id = Json.Str(d, "id");
                    if (!string.IsNullOrEmpty(id)) return new FabricModInfo { Id = id, Version = Json.Str(d, "version") };
                }
            }
            catch
            {
                // Manche fabric.mod.json sind kein strenges JSON (z. B. Steuerzeichen) – Fallback unten
            }

            var mId = Regex.Match(text, "\"id\"\\s*:\\s*\"([^\"]+)\"");
            if (!mId.Success) return null;
            var mVer = Regex.Match(text, "\"version\"\\s*:\\s*\"([^\"]+)\"");
            return new FabricModInfo { Id = mId.Groups[1].Value, Version = mVer.Success ? mVer.Groups[1].Value : null };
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
                        Size = new FileInfo(path).Length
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
