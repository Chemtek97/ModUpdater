using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using ModUpdater.Core;

namespace ModUpdater.Cli
{
    /// <summary>Konsolen-Modus (--cli): gleiche Logik wie das Fenster, Ausgabe auf stdout, Exit-Code 1 bei Fehlern.</summary>
    internal static class ConsoleRunner
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        [DllImport("kernel32.dll")]
        private static extern int GetFileType(IntPtr hFile);

        private const int AttachParentProcess = -1;
        private const int StdOutputHandle = -11;
        private const int FileTypeDisk = 1;
        private const int FileTypePipe = 3;

        public static TextWriter Out = TextWriter.Null;

        /// <summary>Die EXE ist eine Fenster-Anwendung: stdout nutzen, wenn umgeleitet, sonst an die Konsole des Aufrufers anhängen.</summary>
        public static void AttachOutput()
        {
            if (Out != TextWriter.Null) return;
            try
            {
                // Gültiges stdout-Handle (Datei/Pipe), z. B. bei "ModUpdater.exe --cli > log.txt" oder aus Skripten
                IntPtr h = GetStdHandle(StdOutputHandle);
                if (h != IntPtr.Zero && h != new IntPtr(-1) && (GetFileType(h) == FileTypeDisk || GetFileType(h) == FileTypePipe))
                {
                    Out = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
                    return;
                }
            }
            catch { }

            try
            {
                if (AttachConsole(AttachParentProcess))
                {
                    var w = new StreamWriter(Console.OpenStandardOutput(), Console.OutputEncoding) { AutoFlush = true };
                    w.WriteLine();
                    Out = w;
                }
            }
            catch { }
        }

        public static void WriteError(string msg)
        {
            AttachOutput();
            Out.WriteLine("[FEHLER] " + msg);
        }

        private sealed class ConsoleSink : ILogSink
        {
            public void Write(LogLevel level, string message)
            {
                string prefix;
                switch (level)
                {
                    case LogLevel.Success: prefix = "[OK]     "; break;
                    case LogLevel.Warning: prefix = "[HINWEIS] "; break;
                    case LogLevel.Error: prefix = "[FEHLER] "; break;
                    default: prefix = "         "; break;
                }
                Out.WriteLine(prefix + message);
            }
        }

        public static int Run(Options opts)
        {
            AttachOutput();
            Out.WriteLine("ModUpdater " + AppInfo.CurrentVersionText);

            if (opts.ListInstances)
            {
                var list = InstanceFinder.Find();
                if (list.Count == 0) Out.WriteLine("Keine Instanzen gefunden.");
                foreach (var c in list)
                    Out.WriteLine(c.Launcher + " | " + c.Name + " | " + c.VersionText + " | " + c.ModsPath);
                return 0;
            }

            string modsDir = opts.ModsDir ?? AppConfig.Load()?.ModsPath;
            if (string.IsNullOrEmpty(modsDir))
            {
                WriteError("Kein Mod-Ordner eingestellt. Bitte --mods-dir <Ordner> angeben oder ModUpdater einmal ohne --cli starten.");
                return 1;
            }

            var logger = new Logger(AppPaths.LogFile, new ConsoleSink());
            var engine = new UpdateEngine(Program.BuildSettings(opts, modsDir), logger);
            UpdateResult res;
            try
            {
                res = engine.Run(CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.Error("Unerwarteter Fehler: " + ex.Message);
                logger.Detail(ex.ToString());
                return 1;
            }
            Out.Flush();
            return res.Errors > 0 ? 1 : 0;
        }
    }
}
