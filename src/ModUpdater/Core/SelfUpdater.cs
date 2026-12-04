using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

namespace ModUpdater.Core
{
    public enum SelfUpdateOutcome
    {
        None,
        Restarting
    }

    /// <summary>Aktualisiert ModUpdater.exe selbst (Releases mit Tag "updater-vX.Y.Z" und Asset ModUpdater.exe).</summary>
    public static class SelfUpdater
    {
        public static SelfUpdateOutcome Run(List<GhRelease> releases, UpdateSettings s, Logger log, CancellationToken ct)
        {
            var best = releases
                .Where(r => !r.Draft && !r.Prerelease && r.Tag.StartsWith(AppInfo.UpdaterTagPrefix, StringComparison.OrdinalIgnoreCase))
                .Select(r => new { Release = r, Version = VersionUtil.TryParseSystemVersion(r.Tag.Substring(AppInfo.UpdaterTagPrefix.Length)) })
                .Where(x => x.Version != null)
                .OrderByDescending(x => x.Version)
                .FirstOrDefault();

            var current = AppInfo.CurrentVersion;
            if (best == null || best.Version <= current)
            {
                log.Detail("Updater ist aktuell (" + AppInfo.CurrentVersionText + ").");
                return SelfUpdateOutcome.None;
            }

            var asset = best.Release.Assets.FirstOrDefault(a => string.Equals(a.Name, AppInfo.UpdaterAssetName, StringComparison.OrdinalIgnoreCase));
            if (asset == null || string.IsNullOrEmpty(asset.Url))
            {
                log.Detail("Updater-Release " + best.Release.Tag + " hat kein " + AppInfo.UpdaterAssetName + ".");
                return SelfUpdateOutcome.None;
            }

            string newText = best.Version.ToString(3);
            log.Info("Neue Updater-Version " + newText + " verfügbar (installiert: " + AppInfo.CurrentVersionText + ").");
            if (s.DryRun)
            {
                log.Info("Testlauf: Der Updater würde sich jetzt aktualisieren und neu starten.");
                return SelfUpdateOutcome.None;
            }

            string exe = s.ExePath;
            string dir = Path.GetDirectoryName(exe);
            if (!IsWritable(dir))
            {
                log.Warn("Der Updater kann sich nicht selbst aktualisieren (keine Schreibrechte in „" + dir + "“). " +
                         "Neue Version bitte hier herunterladen: " + AppInfo.DownloadUrl);
                return SelfUpdateOutcome.None;
            }

            string newPath = exe + ".new";
            string oldPath = exe + ".old";
            try
            {
                TryDelete(newPath);
                Http.Download(asset.Url, newPath, "GitHub", ct);
                if (asset.Size >= 0 && new FileInfo(newPath).Length != asset.Size)
                    throw new FriendlyException("Download unvollständig.");

                // Plausibilitätsprüfung: ist es wirklich eine neuere ModUpdater-Assembly?
                Version downloaded;
                try { downloaded = VersionUtil.Normalize(AssemblyName.GetAssemblyName(newPath).Version); }
                catch (Exception ex) { throw new FriendlyException("Die heruntergeladene Datei ist keine gültige ModUpdater.exe.", ex); }
                if (downloaded <= current)
                    throw new FriendlyException("Die heruntergeladene Datei hat Version " + downloaded.ToString(3) + " und ist nicht neuer.");

                if (File.Exists(oldPath)) File.Delete(oldPath);
                File.Move(exe, oldPath); // eine laufende EXE darf umbenannt werden
                try { File.Move(newPath, exe); }
                catch
                {
                    File.Move(oldPath, exe);
                    throw;
                }
            }
            catch (OperationCanceledException)
            {
                TryDelete(newPath);
                throw;
            }
            catch (Exception ex)
            {
                TryDelete(newPath);
                log.Warn("Updater-Aktualisierung fehlgeschlagen (" + ex.Message.TrimEnd('.') + "). Es geht mit der bisherigen Version weiter. " +
                         "Neue Version: " + AppInfo.DownloadUrl);
                log.Detail(ex.ToString());
                return SelfUpdateOutcome.None;
            }

            log.Success("Updater auf Version " + newText + " aktualisiert – starte neu …");
            try
            {
                var args = new List<string>(s.RestartArgs ?? new string[0]) { "--updated-from", AppInfo.CurrentVersionText };
                var psi = new ProcessStartInfo(exe, JoinArgs(args))
                {
                    UseShellExecute = false,
                    WorkingDirectory = Environment.CurrentDirectory
                };
                Process.Start(psi);
                return SelfUpdateOutcome.Restarting;
            }
            catch (Exception ex)
            {
                log.Warn("Neue Version konnte nicht gestartet werden (" + ex.Message + "). Bitte ModUpdater einfach neu starten.");
                return SelfUpdateOutcome.None;
            }
        }

        /// <summary>Beim Start: Reste eines früheren Selbst-Updates entfernen (mit Wiederholung, falls der alte Prozess noch endet).</summary>
        public static void CleanupLeftovers(string exePath)
        {
            var t = new Thread(() =>
            {
                foreach (var p in new[] { exePath + ".old", exePath + ".new" })
                {
                    for (int i = 0; i < 20 && File.Exists(p); i++)
                    {
                        try { File.Delete(p); }
                        catch { Thread.Sleep(500); }
                    }
                }
            }) { IsBackground = true, Name = "Cleanup" };
            t.Start();
        }

        private static bool IsWritable(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, "ModUpdater.write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void TryDelete(string p)
        {
            try { if (File.Exists(p)) File.Delete(p); } catch { }
        }

        /// <summary>Windows-Kommandozeilen-Quoting (CommandLineToArgvW-kompatibel).</summary>
        public static string JoinArgs(IEnumerable<string> args)
        {
            var sb = new StringBuilder();
            foreach (var a in args)
            {
                if (sb.Length > 0) sb.Append(' ');
                if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
                {
                    sb.Append(a);
                    continue;
                }
                sb.Append('"');
                int backslashes = 0;
                foreach (char c in a)
                {
                    if (c == '\\') { backslashes++; continue; }
                    if (c == '"') { sb.Append('\\', backslashes * 2 + 1); sb.Append('"'); }
                    else { sb.Append('\\', backslashes); sb.Append(c); }
                    backslashes = 0;
                }
                sb.Append('\\', backslashes * 2);
                sb.Append('"');
            }
            return sb.ToString();
        }
    }
}
