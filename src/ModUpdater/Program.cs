using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Windows.Forms;
using ModUpdater.Cli;
using ModUpdater.Core;
using ModUpdater.UI;

namespace ModUpdater
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Options opts;
            try
            {
                opts = Options.Parse(args);
            }
            catch (ArgumentException ex)
            {
                return ShowUsage(ex.Message, Array.Exists(args, a => a == "--cli" || a == "--console"));
            }

            if (opts.Help) return ShowUsage(null, opts.Cli);

            // TLS 1.2 explizit aktivieren (GitHub und Modrinth verlangen es)
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 4);

            AppPaths.Init(opts.DataDir);
            SelfUpdater.CleanupLeftovers(AppInfo.ExePath);

            // Nur eine Instanz pro Benutzer gleichzeitig (nach einem Selbst-Update kurz auf den alten Prozess warten)
            using (var mutex = new Mutex(false, "Local\\Chemtek97.ModUpdater"))
            {
                bool owned;
                try { owned = mutex.WaitOne(opts.UpdatedFrom != null ? TimeSpan.FromSeconds(20) : TimeSpan.FromSeconds(2)); }
                catch (AbandonedMutexException) { owned = true; }

                if (!owned)
                {
                    const string msg = "ModUpdater läuft bereits.";
                    if (opts.Cli) { ConsoleRunner.WriteError(msg); return 1; }
                    MessageBox.Show(msg, "ModUpdater", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }

                try
                {
                    return opts.Cli ? ConsoleRunner.Run(opts) : RunGui(opts);
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
        }

        public static UpdateSettings BuildSettings(Options o, string modsDir)
        {
            var s = new UpdateSettings
            {
                ModsDir = modsDir,
                DryRun = o.DryRun,
                SelfUpdate = !o.NoSelfUpdate,
                RestartArgs = o.PassThroughArgs.ToArray(),
                UpdatedFrom = o.UpdatedFrom,
                ReleasesJsonSource = o.ReleasesJson,
                MinecraftVersionOverride = o.MinecraftVersion
            };
            if (!string.IsNullOrEmpty(o.ModsJson)) s.ModsJsonSource = o.ModsJson;
            if (!string.IsNullOrEmpty(o.GitHubApi)) s.GitHubApi = o.GitHubApi;
            if (!string.IsNullOrEmpty(o.ModrinthApi)) s.ModrinthApi = o.ModrinthApi;
            return s;
        }

        /// <summary>Minecraft-Versionen, für die eigene Mods veröffentlicht sind (für die Auswahlliste; Fehler -> leer).</summary>
        public static List<string> LoadKnownMcVersions(Options opts)
        {
            try { return UpdateEngine.McVersionsOfReleases(UpdateEngine.LoadReleases(BuildSettings(opts, null))); }
            catch { return new List<string>(); }
        }

        private static int RunGui(Options opts)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => ReportCrash(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ReportCrash(e.ExceptionObject as Exception);

            string modsDir = opts.ModsDir;
            if (modsDir == null)
            {
                var cfg = AppConfig.Load();
                modsDir = cfg?.ModsPath;
                if (string.IsNullOrEmpty(modsDir) || !Directory.Exists(modsDir))
                {
                    // Erster Start (oder Ordner existiert nicht mehr): Ordner und Minecraft-Version auswählen lassen
                    var newCfg = new AppConfig();
                    using (var dlg = new FolderSelectForm(modsDir, true, cfg?.MinecraftVersion, () => LoadKnownMcVersions(opts)))
                    {
                        if (dlg.ShowDialog() != DialogResult.OK) return 0;
                        modsDir = dlg.SelectedPath;
                        newCfg.ModsPath = modsDir;
                        newCfg.MinecraftVersion = dlg.SelectedMinecraftVersion;
                        newCfg.DetectedMinecraftVersion = dlg.DetectedMinecraftVersion;
                    }
                    try { newCfg.Save(); }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Die Einstellung konnte nicht gespeichert werden:\n" + ex.Message, "ModUpdater",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }

            using (var form = new MainForm(opts, modsDir))
            {
                Application.Run(form);
                return form.ExitCode;
            }
        }

        private static void ReportCrash(Exception ex)
        {
            try
            {
                File.AppendAllText(AppPaths.LogFile, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] [ABSTURZ] " + ex + Environment.NewLine);
            }
            catch { }
            try
            {
                MessageBox.Show("Unerwarteter Fehler:\n" + (ex?.Message ?? "unbekannt") + "\n\nDetails stehen in:\n" + AppPaths.LogFile,
                    "ModUpdater", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }

        private static int ShowUsage(string error, bool console)
        {
            string text = (error != null ? error + "\n\n" : "") + Options.HelpText;
            if (console)
            {
                ConsoleRunner.AttachOutput();
                ConsoleRunner.Out.WriteLine(text);
                ConsoleRunner.Out.Flush();
            }
            else
            {
                MessageBox.Show(text, "ModUpdater", MessageBoxButtons.OK, error != null ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            }
            return error != null ? 2 : 0;
        }
    }
}
