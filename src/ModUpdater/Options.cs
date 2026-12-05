using System;
using System.Collections.Generic;

namespace ModUpdater
{
    /// <summary>Kommandozeilen-Optionen.</summary>
    public sealed class Options
    {
        // ---- normale Optionen
        public string ModsDir;
        public bool DryRun;
        public bool NoSelfUpdate;
        public bool? AutoClose;
        public bool Cli;
        public bool ListInstances;
        public bool Help;

        // ---- Debug-/Test-Optionen (siehe README, Abschnitt „Tests“)
        public string ModsJson;
        public string ReleasesJson;
        public string GitHubApi;
        public string ModrinthApi;
        public string DataDir;
        public string MinecraftVersion;

        // ---- intern (Neustart nach Selbst-Update)
        public string UpdatedFrom;

        /// <summary>Argumente ohne interne Optionen – werden beim Neustart nach Selbst-Update weitergereicht.</summary>
        public List<string> PassThroughArgs = new List<string>();

        public const string HelpText =
            "ModUpdater – hält Chemtek97s Minecraft-Mods aktuell\n\n" +
            "Optionen:\n" +
            "  --mods-dir <Ordner>   diesen Mod-Ordner benutzen (Einstellung bleibt unverändert)\n" +
            "  --dry-run             nur anzeigen, was passieren würde – nichts verändern\n" +
            "  --no-self-update      den Updater selbst nicht aktualisieren\n" +
            "  --auto-close          Fenster nach erfolgreichem Lauf automatisch schließen (Standard)\n" +
            "  --no-auto-close       Fenster nie automatisch schließen\n" +
            "  --cli, --console      ohne Fenster laufen, Ausgabe auf stdout, Exit-Code 1 bei Fehlern\n" +
            "  --list-instances      gefundene Minecraft-Instanzen auflisten (Konsole)\n" +
            "  --help                diese Hilfe\n\n" +
            "Nur für Tests:\n" +
            "  --mods-json <Datei|URL>      Mod-Liste von hier statt aus dem Repo laden\n" +
            "  --releases-json <Datei|URL>  GitHub-Releases-Liste von hier statt aus der GitHub-API\n" +
            "  --github-api <URL>           andere GitHub-API-Basis-URL\n" +
            "  --modrinth-api <URL>         andere Modrinth-API-Basis-URL\n" +
            "  --data-dir <Ordner>          config.json/log.txt hier statt in %APPDATA%\\ModUpdater\n" +
            "  --mc <Version>               Minecraft-Version fest vorgeben (keine Erkennung, nichts speichern)\n";

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string key = a.StartsWith("--") ? a.ToLowerInvariant() : a;
                string Value()
                {
                    if (i + 1 >= args.Length) throw new ArgumentException("Option " + a + " erwartet einen Wert.");
                    return args[++i];
                }

                switch (key)
                {
                    case "--mods-dir": o.ModsDir = Value(); o.PassThroughArgs.Add(a); o.PassThroughArgs.Add(o.ModsDir); break;
                    case "--dry-run": o.DryRun = true; o.PassThroughArgs.Add(a); break;
                    case "--no-self-update": o.NoSelfUpdate = true; o.PassThroughArgs.Add(a); break;
                    case "--auto-close": o.AutoClose = true; o.PassThroughArgs.Add(a); break;
                    case "--no-auto-close": o.AutoClose = false; o.PassThroughArgs.Add(a); break;
                    case "--cli":
                    case "--console": o.Cli = true; o.PassThroughArgs.Add(a); break;
                    case "--list-instances": o.ListInstances = true; o.Cli = true; break;
                    case "--help":
                    case "-h":
                    case "-?":
                    case "/?": o.Help = true; break;
                    case "--mods-json": o.ModsJson = Value(); o.PassThroughArgs.Add(a); o.PassThroughArgs.Add(o.ModsJson); break;
                    case "--releases-json": o.ReleasesJson = Value(); o.PassThroughArgs.Add(a); o.PassThroughArgs.Add(o.ReleasesJson); break;
                    case "--github-api": o.GitHubApi = Value(); o.PassThroughArgs.Add(a); o.PassThroughArgs.Add(o.GitHubApi); break;
                    case "--modrinth-api": o.ModrinthApi = Value(); o.PassThroughArgs.Add(a); o.PassThroughArgs.Add(o.ModrinthApi); break;
                    case "--data-dir": o.DataDir = Value(); o.PassThroughArgs.Add(a); o.PassThroughArgs.Add(o.DataDir); break;
                    case "--mc": o.MinecraftVersion = Value(); o.PassThroughArgs.Add(a); o.PassThroughArgs.Add(o.MinecraftVersion); break;
                    case "--updated-from": o.UpdatedFrom = Value(); break;
                    default: throw new ArgumentException("Unbekannte Option: " + a);
                }
            }
            return o;
        }
    }
}
