using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace ModUpdater.Core
{
    public sealed class ModEntry
    {
        /// <summary>Fabric-Mod-ID aus fabric.mod.json.</summary>
        public string Id;
        public string Name;
        /// <summary>"github" (eigene Releases in diesem Repo) oder "modrinth".</summary>
        public string Source;
        /// <summary>Modrinth-Projekt (Slug oder ID).</summary>
        public string Project;
        /// <summary>Nur für Modrinth: "ifMissingOrOlder" (Standard) oder "ifMissing".</summary>
        public string Policy;

        public string DisplayName => string.IsNullOrEmpty(Name) ? Id : Name;
    }

    public sealed class ModManifest
    {
        public string MinecraftVersion = "26.3";
        public string Loader = "fabric";
        public List<ModEntry> Mods = new List<ModEntry>();

        public static ModManifest Parse(string json)
        {
            var d = Json.Obj(Json.Parse(json));
            if (d == null) throw new FormatException("mods.json ist kein JSON-Objekt");
            var m = new ModManifest
            {
                MinecraftVersion = Json.Str(d, "minecraftVersion") ?? "26.3",
                Loader = Json.Str(d, "loader") ?? "fabric"
            };
            var mods = Json.Arr(d, "mods") ?? throw new FormatException("mods.json enthält keine \"mods\"-Liste");
            foreach (var o in mods)
            {
                var md = Json.Obj(o);
                if (md == null) continue;
                var e = new ModEntry
                {
                    Id = Json.Str(md, "id"),
                    Name = Json.Str(md, "name"),
                    Source = (Json.Str(md, "source") ?? "github").ToLowerInvariant(),
                    Project = Json.Str(md, "project"),
                    Policy = Json.Str(md, "policy")
                };
                if (string.IsNullOrWhiteSpace(e.Id)) continue;
                if (string.IsNullOrEmpty(e.Project)) e.Project = e.Id;
                if (string.IsNullOrEmpty(e.Policy)) e.Policy = "ifMissingOrOlder";
                m.Mods.Add(e);
            }
            return m;
        }

        public static string LoadEmbeddedJson()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ModUpdater.mods.json"))
            {
                if (s == null) return null;
                using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
            }
        }
    }

    public sealed class GhAsset
    {
        public string Name;
        public long Size;
        public string Url;
        /// <summary>z. B. "sha256:abc…" (neuere GitHub-API), sonst null.</summary>
        public string Digest;
    }

    public sealed class GhRelease
    {
        public string Tag;
        public bool Draft;
        public bool Prerelease;
        public DateTime? PublishedAt;
        public string HtmlUrl;
        public List<GhAsset> Assets = new List<GhAsset>();

        public static List<GhRelease> ParseList(string json)
        {
            var list = new List<GhRelease>();
            var arr = Json.Arr(Json.Parse(json)) ?? throw new FormatException("Unerwartete Antwort von GitHub (keine Liste)");
            foreach (var o in arr)
            {
                var d = Json.Obj(o);
                if (d == null) continue;
                var r = new GhRelease
                {
                    Tag = Json.Str(d, "tag_name"),
                    Draft = Json.Bool(d, "draft"),
                    Prerelease = Json.Bool(d, "prerelease"),
                    PublishedAt = Json.Date(d, "published_at"),
                    HtmlUrl = Json.Str(d, "html_url")
                };
                foreach (var ao in Json.Arr(d, "assets") ?? new List<object>())
                {
                    var ad = Json.Obj(ao);
                    if (ad == null) continue;
                    r.Assets.Add(new GhAsset
                    {
                        Name = Json.Str(ad, "name"),
                        Size = Json.Long(ad, "size", -1),
                        Url = Json.Str(ad, "browser_download_url"),
                        Digest = Json.Str(ad, "digest")
                    });
                }
                if (!string.IsNullOrEmpty(r.Tag)) list.Add(r);
            }
            return list;
        }
    }
}
