using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace ModUpdater.Core
{
    public sealed class UpdateSettings
    {
        public string ModsDir;
        public bool DryRun;
        public bool SelfUpdate = true;
        public string ModsJsonSource = AppInfo.ModsJsonUrl;
        public string GitHubApi = AppInfo.GitHubApi;
        public string ModrinthApi = AppInfo.ModrinthApi;
        /// <summary>Nur für Tests: Releases-Liste aus Datei/URL statt GitHub-API.</summary>
        public string ReleasesJsonSource;
        public string ExePath = AppInfo.ExePath;
        /// <summary>Argumente, mit denen nach einem Selbst-Update neu gestartet wird.</summary>
        public string[] RestartArgs = new string[0];
        /// <summary>Gesetzt, wenn dieser Prozess gerade per Selbst-Update gestartet wurde.</summary>
        public string UpdatedFrom;
    }

    public sealed class UpdateResult
    {
        public int Errors;
        public int Warnings;
        public int Installed;
        public int Updated;
        public int UpToDate;
        public bool Restarting;
        public bool Cancelled;
    }

    /// <summary>
    /// Die eigentliche Update-Logik (ohne UI). Wird von Fenster und Konsolen-Modus gleichermaßen benutzt.
    /// </summary>
    public sealed class UpdateEngine
    {
        private const string LockedMessage = "Datei ist gesperrt (läuft Minecraft noch?). Bitte Minecraft schließen und erneut starten.";

        private readonly UpdateSettings _s;
        private readonly Logger _log;
        private string _dir;
        private List<string> _allIds = new List<string>();

        /// <summary>Fortschritt (erledigt, gesamt).</summary>
        public event Action<int, int> Progress;

        public UpdateEngine(UpdateSettings settings, Logger log)
        {
            _s = settings ?? throw new ArgumentNullException(nameof(settings));
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public UpdateResult Run(CancellationToken ct)
        {
            _log.ResetCounters();
            var res = new UpdateResult();
            _log.Detail("===== ModUpdater " + AppInfo.CurrentVersionText + " – Start =====");
            if (!string.IsNullOrEmpty(_s.UpdatedFrom))
                _log.Success("Updater wurde von Version " + _s.UpdatedFrom + " auf " + AppInfo.CurrentVersionText + " aktualisiert.");

            _dir = string.IsNullOrWhiteSpace(_s.ModsDir) ? null : Path.GetFullPath(_s.ModsDir.Trim());
            _log.Info("Mod-Ordner: " + (_dir ?? "(keiner)"));
            if (_s.DryRun) _log.Info("Testlauf (--dry-run): Es wird nichts verändert.");

            if (_dir == null || !Directory.Exists(_dir))
            {
                _log.Error("Der Mod-Ordner existiert nicht. Bitte über „Mod-Ordner ändern“ den richtigen Ordner auswählen.");
                return Finish(res);
            }

            Report(0, 1);
            if (!_s.DryRun) CleanupTempFiles();

            var manifest = LoadManifest();
            if (manifest == null) return Finish(res);
            _allIds = manifest.Mods.Select(m => m.Id).ToList();

            bool hasGitHubMods = manifest.Mods.Any(m => m.Source == "github");
            List<GhRelease> releases = null;
            if (hasGitHubMods || _s.SelfUpdate)
            {
                try
                {
                    releases = LoadReleases();
                    _log.Detail(releases.Count + " Releases geladen.");
                }
                catch (FriendlyException ex)
                {
                    if (hasGitHubMods) _log.Error("Eigene Mods können gerade nicht geprüft werden: " + ex.Message);
                    else _log.Warn("Updater-Version konnte nicht geprüft werden: " + ex.Message);
                    _log.Detail(ex.InnerException?.ToString() ?? ex.ToString());
                }
            }

            if (_s.SelfUpdate && releases != null && string.IsNullOrEmpty(_s.UpdatedFrom))
            {
                try
                {
                    if (SelfUpdater.Run(releases, _s, _log, ct) == SelfUpdateOutcome.Restarting)
                    {
                        res.Restarting = true;
                        return Finish(res);
                    }
                }
                catch (OperationCanceledException)
                {
                    res.Cancelled = true;
                    _log.Warn("Abgebrochen.");
                    return Finish(res);
                }
            }

            Dictionary<string, List<InstalledJar>> installed;
            try
            {
                installed = JarInspector.ScanFolder(_dir, _log);
            }
            catch (Exception ex)
            {
                _log.Error("Der Mod-Ordner kann nicht gelesen werden: " + ex.Message);
                return Finish(res);
            }

            int total = manifest.Mods.Count, done = 0;
            foreach (var mod in manifest.Mods)
            {
                Report(done, total);
                if (ct.IsCancellationRequested)
                {
                    res.Cancelled = true;
                    _log.Warn("Abgebrochen.");
                    break;
                }

                var jars = installed.TryGetValue(mod.Id, out var l) ? l : new List<InstalledJar>();
                try
                {
                    switch (mod.Source)
                    {
                        case "github":
                            ProcessGitHub(mod, jars, releases, ct, res);
                            break;
                        case "modrinth":
                            ProcessModrinth(mod, jars, manifest, ct, res);
                            break;
                        default:
                            _log.Warn(mod.DisplayName + ": unbekannte Quelle „" + mod.Source + "“ in mods.json – übersprungen.");
                            break;
                    }
                }
                catch (OperationCanceledException)
                {
                    res.Cancelled = true;
                    _log.Warn(mod.DisplayName + ": abgebrochen.");
                    break;
                }
                catch (FriendlyException ex)
                {
                    _log.Error(mod.DisplayName + ": Fehler – " + ex.Message);
                    if (ex.InnerException != null) _log.Detail(ex.InnerException.ToString());
                }
                catch (Exception ex)
                {
                    _log.Error(mod.DisplayName + ": unerwarteter Fehler – " + ex.Message);
                    _log.Detail(ex.ToString());
                }
                done++;
            }
            Report(total, total);
            return Finish(res);
        }

        private UpdateResult Finish(UpdateResult res)
        {
            res.Errors = _log.Errors;
            res.Warnings = _log.Warnings;
            if (res.Restarting) return res;

            var parts = new List<string>();
            if (res.Installed > 0) parts.Add(res.Installed + " installiert");
            if (res.Updated > 0) parts.Add(res.Updated + " aktualisiert");
            if (res.UpToDate > 0) parts.Add(res.UpToDate + " aktuell");
            string summary = parts.Count > 0 ? " (" + string.Join(", ", parts) + ")" : "";

            if (res.Errors > 0)
                _log.Info("Fertig mit " + res.Errors + " Fehler(n)" + summary + ". Details stehen oben.");
            else if (res.Warnings > 0)
                _log.Info("Fertig mit " + res.Warnings + " Hinweis(en)" + summary + ".");
            else
                _log.Info("Fertig – alles in Ordnung" + summary + ".");
            _log.Detail("===== Ende =====");
            return res;
        }

        private void Report(int done, int total)
        {
            try { Progress?.Invoke(done, total); } catch { }
        }

        // ------------------------------------------------------------------ Laden

        private ModManifest LoadManifest()
        {
            try
            {
                var text = Http.GetText(_s.ModsJsonSource, "GitHub (Mod-Liste)").Body;
                var m = ModManifest.Parse(text);
                _log.Detail("mods.json geladen von " + _s.ModsJsonSource + " (" + m.Mods.Count + " Mods)");
                return m;
            }
            catch (Exception ex)
            {
                _log.Warn("Die aktuelle Mod-Liste konnte nicht geladen werden (" + ex.Message.TrimEnd('.') + "). Es wird die im Updater eingebaute Liste verwendet.");
                try
                {
                    return ModManifest.Parse(ModManifest.LoadEmbeddedJson());
                }
                catch (Exception ex2)
                {
                    _log.Error("Keine Mod-Liste verfügbar: " + ex2.Message);
                    return null;
                }
            }
        }

        private List<GhRelease> LoadReleases()
        {
            try
            {
                if (!string.IsNullOrEmpty(_s.ReleasesJsonSource))
                    return GhRelease.ParseList(Http.GetText(_s.ReleasesJsonSource, "Releases-Datei").Body);

                var headers = new Dictionary<string, string>
                {
                    { "Accept", "application/vnd.github+json" },
                    { "X-GitHub-Api-Version", "2022-11-28" }
                };
                string url = _s.GitHubApi.TrimEnd('/') + "/repos/" + AppInfo.Repo + "/releases?per_page=100";
                var all = new List<GhRelease>();
                for (int page = 0; page < 20 && url != null; page++)
                {
                    var r = Http.GetText(url, "GitHub", headers);
                    all.AddRange(GhRelease.ParseList(r.Body));
                    url = NextLink(r.Headers["Link"]);
                }
                return all;
            }
            catch (FormatException ex)
            {
                throw new FriendlyException("Unerwartete Antwort von GitHub (" + ex.Message + ").", ex);
            }
            catch (ArgumentException ex)
            {
                throw new FriendlyException("Unerwartete Antwort von GitHub (" + ex.Message + ").", ex);
            }
        }

        private static string NextLink(string linkHeader)
        {
            if (string.IsNullOrEmpty(linkHeader)) return null;
            var m = Regex.Match(linkHeader, "<([^>]+)>\\s*;\\s*rel=\"next\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        // ------------------------------------------------------------------ Eigene Mods (GitHub-Releases)

        /// <summary>Ordnet ein Tag der Mod mit der längsten passenden ID zu (verhindert Verwechslung "foo-" vs. "foo-bar-").</summary>
        private string OwnerOfTag(string tag)
        {
            string best = null;
            foreach (var id in _allIds)
                if (tag.StartsWith(id + "-", StringComparison.OrdinalIgnoreCase) && (best == null || id.Length > best.Length))
                    best = id;
            return best;
        }

        public GhRelease FindLatestModRelease(string modId, IEnumerable<GhRelease> releases)
        {
            return releases
                .Where(r => !r.Draft && !r.Prerelease && r.Tag.Length > modId.Length + 1 &&
                            string.Equals(OwnerOfTag(r.Tag), modId, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.PublishedAt ?? DateTime.MinValue)
                .FirstOrDefault();
        }

        private static GhAsset PickJar(List<GhAsset> assets)
        {
            var jars = assets.Where(a => a.Name != null && a.Name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)).ToList();
            return jars.FirstOrDefault(a => !a.Name.EndsWith("-sources.jar", StringComparison.OrdinalIgnoreCase) &&
                                            !a.Name.EndsWith("-dev.jar", StringComparison.OrdinalIgnoreCase))
                   ?? jars.FirstOrDefault();
        }

        private void ProcessGitHub(ModEntry mod, List<InstalledJar> jars, List<GhRelease> releases, CancellationToken ct, UpdateResult res)
        {
            string name = mod.DisplayName;
            if (releases == null)
            {
                _log.Info(name + ": übersprungen (GitHub nicht erreichbar)" + InstalledSuffix(jars));
                return;
            }

            var rel = FindLatestModRelease(mod.Id, releases);
            if (rel == null)
            {
                _log.Info(name + ": noch keine Version veröffentlicht" + InstalledSuffix(jars));
                return;
            }

            string tagVersion = rel.Tag.Substring(mod.Id.Length + 1);
            var asset = PickJar(rel.Assets);
            if (asset == null || string.IsNullOrEmpty(asset.Url))
            {
                _log.Warn(name + ": Release „" + rel.Tag + "“ enthält keine .jar-Datei – übersprungen.");
                return;
            }
            string fileName = SafeJarName(asset.Name, mod.Id, tagVersion);

            var current = jars.FirstOrDefault(j => string.Equals(j.Version, tagVersion, StringComparison.OrdinalIgnoreCase))
                          ?? jars.FirstOrDefault(j => string.Equals(j.FileName, fileName, StringComparison.OrdinalIgnoreCase) && j.Size == asset.Size);
            if (current != null)
            {
                var dupes = jars.Where(j => j != current).ToList();
                if (dupes.Count == 0)
                {
                    _log.Info(name + ": aktuell (" + tagVersion + ")");
                    res.UpToDate++;
                    return;
                }
                string names = string.Join(", ", dupes.Select(d => d.FileName));
                if (_s.DryRun)
                {
                    _log.Info(name + ": aktuell (" + tagVersion + "), würde doppelte Datei(en) entfernen: " + names);
                    return;
                }
                foreach (var d in dupes) EnsureNotLocked(d.Path);
                foreach (var d in dupes) DeleteJar(d.Path);
                _log.Success(name + ": aktuell (" + tagVersion + "), doppelte Datei(en) entfernt: " + names);
                res.UpToDate++;
                return;
            }

            string from = jars.Count > 0 ? DescribeVersions(jars) : null;
            if (_s.DryRun)
            {
                _log.Info(from != null
                    ? name + ": würde aktualisiert werden von " + from + " auf " + tagVersion
                    : name + ": würde installiert werden (" + tagVersion + ")");
                return;
            }

            string temp = Path.Combine(_dir, fileName + ".download");
            try
            {
                TryDelete(temp);
                Http.Download(asset.Url, temp, "GitHub", ct);
                VerifySize(temp, asset.Size);
                VerifyDigest(temp, asset.Digest);
                ReadDownloadedJar(temp, mod.Id);
                ReplaceJars(jars, temp, fileName);
                temp = null;
            }
            finally
            {
                if (temp != null) TryDelete(temp);
            }

            if (from != null)
            {
                _log.Success(name + ": aktualisiert von " + from + " auf " + tagVersion);
                res.Updated++;
            }
            else
            {
                _log.Success(name + ": installiert (" + tagVersion + ")");
                res.Installed++;
            }
        }

        // ------------------------------------------------------------------ Fremd-Mods (Modrinth)

        private sealed class MrFile
        {
            public string FileName, Url, Sha1, Sha512;
            public long Size;
            public bool Primary;
        }

        private sealed class MrVersion
        {
            public string Number, Type;
            public DateTime Date;
            public List<MrFile> Files = new List<MrFile>();
        }

        private List<MrVersion> LoadModrinthVersions(ModEntry mod, ModManifest manifest)
        {
            string url = _s.ModrinthApi.TrimEnd('/') + "/project/" + Uri.EscapeDataString(mod.Project) + "/version" +
                         "?loaders=" + Uri.EscapeDataString("[\"" + manifest.Loader + "\"]") +
                         "&game_versions=" + Uri.EscapeDataString("[\"" + manifest.MinecraftVersion + "\"]");
            string body = Http.GetText(url, "Modrinth").Body;
            List<object> arr;
            try { arr = Json.Arr(Json.Parse(body)); }
            catch (Exception ex) { throw new FriendlyException("Unerwartete Antwort von Modrinth (" + ex.Message + ").", ex); }
            if (arr == null) throw new FriendlyException("Unerwartete Antwort von Modrinth.");

            var list = new List<MrVersion>();
            foreach (var o in arr)
            {
                var d = Json.Obj(o);
                if (d == null) continue;
                var v = new MrVersion
                {
                    Number = Json.Str(d, "version_number"),
                    Type = (Json.Str(d, "version_type") ?? "release").ToLowerInvariant(),
                    Date = Json.Date(d, "date_published") ?? DateTime.MinValue
                };
                foreach (var fo in Json.Arr(d, "files") ?? new List<object>())
                {
                    var fd = Json.Obj(fo);
                    if (fd == null) continue;
                    var hashes = Json.Obj(fd, "hashes");
                    v.Files.Add(new MrFile
                    {
                        FileName = Json.Str(fd, "filename"),
                        Url = Json.Str(fd, "url"),
                        Size = Json.Long(fd, "size", -1),
                        Primary = Json.Bool(fd, "primary"),
                        Sha1 = Json.Str(hashes, "sha1"),
                        Sha512 = Json.Str(hashes, "sha512")
                    });
                }
                list.Add(v);
            }
            return list;
        }

        private static MrVersion PickModrinthVersion(List<MrVersion> versions)
        {
            foreach (var type in new[] { "release", "beta", "alpha" })
            {
                var v = versions.Where(x => x.Type == type).OrderByDescending(x => x.Date).FirstOrDefault();
                if (v != null) return v;
            }
            return versions.OrderByDescending(x => x.Date).FirstOrDefault();
        }

        private void ProcessModrinth(ModEntry mod, List<InstalledJar> jars, ModManifest manifest, CancellationToken ct, UpdateResult res)
        {
            string name = mod.DisplayName;
            var versions = LoadModrinthVersions(mod, manifest);
            var ver = PickModrinthVersion(versions);
            if (ver == null)
            {
                _log.Warn(name + ": keine Version für Minecraft " + manifest.MinecraftVersion + " (" + manifest.Loader + ") auf Modrinth gefunden" + InstalledSuffix(jars));
                return;
            }
            var file = ver.Files.FirstOrDefault(f => f.Primary && IsJar(f.FileName)) ?? ver.Files.FirstOrDefault(f => IsJar(f.FileName));
            if (file == null || string.IsNullOrEmpty(file.Url))
            {
                _log.Warn(name + ": Modrinth-Version " + ver.Number + " enthält keine .jar-Datei.");
                return;
            }
            string fileName = SafeJarName(file.FileName, mod.Id, ver.Number);
            _log.Detail(name + ": Modrinth-Kandidat " + ver.Number + " (" + ver.Type + ", " + ver.Date.ToString("u") + "), Datei " + fileName);

            // ---- nicht installiert -> installieren
            if (jars.Count == 0)
            {
                if (_s.DryRun)
                {
                    _log.Info(name + ": würde installiert werden (" + ver.Number + ")");
                    return;
                }
                string temp = Path.Combine(_dir, fileName + ".download");
                try
                {
                    TryDelete(temp);
                    DownloadModrinthFile(file, temp, ct);
                    var info = ReadDownloadedJar(temp, mod.Id);
                    ReplaceJars(jars, temp, fileName);
                    temp = null;
                    _log.Success(name + ": installiert (" + (info.Version ?? ver.Number) + ")");
                    res.Installed++;
                }
                finally
                {
                    if (temp != null) TryDelete(temp);
                }
                return;
            }

            // ---- installiert
            string dupHint = jars.Count > 1
                ? "Mehrere Dateien für " + name + " gefunden (" + string.Join(", ", jars.Select(j => j.FileName)) + ") – bitte nur eine davon behalten."
                : null;
            try
            {
                if (string.Equals(mod.Policy, "ifMissing", StringComparison.OrdinalIgnoreCase))
                {
                    _log.Info(name + ": vorhanden (" + DescribeVersions(jars) + "), wird laut mods.json nicht aktualisiert");
                    res.UpToDate++;
                    return;
                }

                // Gleiche Datei schon vorhanden? (Hash-Vergleich, zuverlässig und ohne Download)
                if (!string.IsNullOrEmpty(file.Sha1))
                {
                    var same = jars.FirstOrDefault(j => SafeHash(j.Path, "sha1") == file.Sha1.ToLowerInvariant());
                    if (same != null)
                    {
                        _log.Info(name + ": aktuell (" + (same.Version ?? ver.Number) + ")");
                        res.UpToDate++;
                        return;
                    }
                }

                var best = Highest(jars);
                int? cmp = VersionUtil.Compare(best.Version, ver.Number);
                if (cmp.HasValue && cmp.Value >= 0)
                {
                    if (cmp.Value == 0) _log.Info(name + ": aktuell (" + best.Version + ")");
                    else _log.Info(name + ": installierte Version " + best.Version + " ist neuer als " + ver.Number + " – bleibt unverändert");
                    res.UpToDate++;
                    return;
                }

                // Laut Modrinth-Versionsnummer älter (oder nicht vergleichbar): Datei laden und die echte Version
                // aus fabric.mod.json vergleichen.
                string tmp = _s.DryRun
                    ? Path.Combine(Path.GetTempPath(), "ModUpdater-" + Guid.NewGuid().ToString("N") + ".jar.download")
                    : Path.Combine(_dir, fileName + ".download");
                try
                {
                    TryDelete(tmp);
                    DownloadModrinthFile(file, tmp, ct);
                    var info = ReadDownloadedJar(tmp, mod.Id);
                    int? cmp2 = VersionUtil.Compare(best.Version, info.Version);
                    if (!cmp2.HasValue)
                    {
                        _log.Warn(name + ": Versionen nicht vergleichbar (installiert " + best.Version + ", verfügbar " + info.Version + ") – bleibt unverändert.");
                        return;
                    }
                    if (cmp2.Value >= 0)
                    {
                        if (cmp2.Value == 0) _log.Info(name + ": aktuell (" + best.Version + ")");
                        else _log.Info(name + ": installierte Version " + best.Version + " ist neuer als " + info.Version + " – bleibt unverändert");
                        res.UpToDate++;
                        return;
                    }
                    string from = DescribeVersions(jars);
                    if (_s.DryRun)
                    {
                        _log.Info(name + ": würde aktualisiert werden von " + from + " auf " + info.Version);
                        return;
                    }
                    ReplaceJars(jars, tmp, fileName);
                    tmp = null;
                    dupHint = null; // alle alten Dateien wurden ersetzt
                    _log.Success(name + ": aktualisiert von " + from + " auf " + info.Version);
                    res.Updated++;
                }
                finally
                {
                    if (tmp != null) TryDelete(tmp);
                }
            }
            finally
            {
                if (dupHint != null) _log.Warn(dupHint);
            }
        }

        private void DownloadModrinthFile(MrFile file, string target, CancellationToken ct)
        {
            Http.Download(file.Url, target, "Modrinth", ct);
            VerifySize(target, file.Size);
            if (!string.IsNullOrEmpty(file.Sha512))
            {
                if (JarInspector.HashFile(target, "sha512") != file.Sha512.ToLowerInvariant())
                    throw new FriendlyException("Download beschädigt (SHA-512 stimmt nicht). Bitte erneut versuchen.");
            }
            else if (!string.IsNullOrEmpty(file.Sha1))
            {
                if (JarInspector.HashFile(target, "sha1") != file.Sha1.ToLowerInvariant())
                    throw new FriendlyException("Download beschädigt (SHA-1 stimmt nicht). Bitte erneut versuchen.");
            }
        }

        // ------------------------------------------------------------------ Dateioperationen

        private static bool IsJar(string name) => name != null && name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);

        private static string SafeJarName(string name, string modId, string version)
        {
            string n = string.IsNullOrEmpty(name) ? null : Path.GetFileName(name.Replace('/', '\\'));
            if (string.IsNullOrEmpty(n) || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !IsJar(n))
            {
                n = modId + "-" + version + ".jar";
                foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            }
            return n;
        }

        private static string InstalledSuffix(List<InstalledJar> jars)
        {
            return jars.Count > 0 ? " (installiert: " + DescribeVersions(jars) + ")" : "";
        }

        private static string DescribeVersions(List<InstalledJar> jars)
        {
            return string.Join(" + ", jars.Select(j => j.Version ?? j.FileName).Distinct());
        }

        private static InstalledJar Highest(List<InstalledJar> jars)
        {
            var best = jars[0];
            foreach (var j in jars.Skip(1))
            {
                var c = VersionUtil.Compare(j.Version, best.Version);
                if (c.HasValue && c.Value > 0) best = j;
            }
            return best;
        }

        private static string SafeHash(string path, string alg)
        {
            try { return JarInspector.HashFile(path, alg); } catch { return null; }
        }

        private static void VerifySize(string file, long expected)
        {
            if (expected < 0) return;
            long actual = new FileInfo(file).Length;
            if (actual != expected)
                throw new FriendlyException("Download unvollständig (" + actual + " statt " + expected + " Bytes). Bitte erneut versuchen.");
        }

        private static void VerifyDigest(string file, string digest)
        {
            if (string.IsNullOrEmpty(digest)) return;
            int colon = digest.IndexOf(':');
            if (colon <= 0) return;
            string alg = digest.Substring(0, colon).ToLowerInvariant();
            string expected = digest.Substring(colon + 1).ToLowerInvariant();
            if (alg != "sha256" && alg != "sha512" && alg != "sha1") return;
            if (JarInspector.HashFile(file, alg) != expected)
                throw new FriendlyException("Download beschädigt (Prüfsumme stimmt nicht). Bitte erneut versuchen.");
        }

        private static FabricModInfo ReadDownloadedJar(string file, string expectedId)
        {
            FabricModInfo info;
            try { info = JarInspector.Read(file); }
            catch (Exception ex) { throw new FriendlyException("Die heruntergeladene Datei ist kein gültiges Mod-Jar.", ex); }
            if (info == null) throw new FriendlyException("Die heruntergeladene Datei enthält keine fabric.mod.json.");
            if (!string.Equals(info.Id, expectedId, StringComparison.OrdinalIgnoreCase))
                throw new FriendlyException("Die heruntergeladene Datei hat die Mod-ID „" + info.Id + "“ statt „" + expectedId + "“ – wird nicht installiert.");
            return info;
        }

        private static bool IsSharingViolation(IOException ex)
        {
            int code = ex.HResult & 0xFFFF;
            return code == 32 || code == 33; // ERROR_SHARING_VIOLATION / ERROR_LOCK_VIOLATION
        }

        private static FriendlyException FileError(Exception ex, string path)
        {
            if (ex is IOException io && IsSharingViolation(io)) return new FriendlyException(LockedMessage, ex);
            if (ex is UnauthorizedAccessException)
                return new FriendlyException("Keine Berechtigung für „" + Path.GetFileName(path) + "“ (schreibgeschützt oder von einem anderen Programm benutzt). Bitte Minecraft schließen und erneut starten.", ex);
            return new FriendlyException("Datei „" + Path.GetFileName(path) + "“ konnte nicht ersetzt werden (" + ex.Message + ").", ex);
        }

        private static void EnsureNotLocked(string path)
        {
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                throw FileError(ex, path);
            }
        }

        private static void DeleteJar(string path)
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { throw FileError(ex, path); }
        }

        /// <summary>
        /// Ersetzt alle Jars der Mod durch die heruntergeladene Datei. Die alten Dateien werden erst beiseite
        /// geschoben und bei einem Fehler zurückgeholt, sodass nie ein halber Zustand übrig bleibt.
        /// </summary>
        private void ReplaceJars(List<InstalledJar> oldJars, string tempFile, string finalName)
        {
            string finalPath = Path.Combine(_dir, finalName);
            bool finalIsOld = oldJars.Any(j => string.Equals(Path.GetFullPath(j.Path), Path.GetFullPath(finalPath), StringComparison.OrdinalIgnoreCase));
            if (File.Exists(finalPath) && !finalIsOld)
                throw new FriendlyException("Die Datei „" + finalName + "“ liegt bereits im Ordner, gehört aber nicht zu dieser Mod – bitte manuell prüfen.");

            foreach (var j in oldJars) EnsureNotLocked(j.Path);

            var moved = new List<KeyValuePair<string, string>>();
            string current = null;
            try
            {
                foreach (var j in oldJars)
                {
                    current = j.Path;
                    string bak = j.Path + ".modupdater-old";
                    if (File.Exists(bak)) File.Delete(bak);
                    File.Move(j.Path, bak);
                    moved.Add(new KeyValuePair<string, string>(j.Path, bak));
                }
                current = finalPath;
                File.Move(tempFile, finalPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                for (int i = moved.Count - 1; i >= 0; i--)
                {
                    try { if (!File.Exists(moved[i].Key)) File.Move(moved[i].Value, moved[i].Key); }
                    catch (Exception rex) { _log.Detail("Wiederherstellen fehlgeschlagen: " + rex.Message); }
                }
                throw FileError(ex, current ?? finalPath);
            }

            foreach (var kv in moved)
            {
                try { File.Delete(kv.Value); }
                catch (Exception ex) { _log.Detail("Alte Datei konnte nicht gelöscht werden: " + kv.Value + " (" + ex.Message + ")"); }
            }
        }

        private void CleanupTempFiles()
        {
            try
            {
                foreach (var pattern in new[] { "*.jar.download", "*.jar.modupdater-old" })
                    foreach (var f in Directory.GetFiles(_dir, pattern, SearchOption.TopDirectoryOnly))
                    {
                        if (!f.EndsWith(pattern.Substring(1), StringComparison.OrdinalIgnoreCase)) continue;
                        try { File.Delete(f); _log.Detail("Alte Temp-Datei gelöscht: " + Path.GetFileName(f)); }
                        catch { }
                    }
            }
            catch { }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
