using System;
using System.IO;
using System.Text;

namespace ModUpdater.Core
{
    public enum LogLevel
    {
        /// <summary>Nur in der Log-Datei.</summary>
        Detail,
        Info,
        Success,
        Warning,
        Error
    }

    public interface ILogSink
    {
        void Write(LogLevel level, string message);
    }

    /// <summary>Schreibt in die Log-Datei und leitet sichtbare Zeilen an UI/Konsole weiter. Thread-sicher.</summary>
    public sealed class Logger
    {
        private const long MaxLogBytes = 1024 * 1024;
        private readonly object _lock = new object();
        private readonly string _logFile;
        private readonly ILogSink _sink;

        public int Errors { get; private set; }
        public int Warnings { get; private set; }

        public Logger(string logFile, ILogSink sink)
        {
            _logFile = logFile;
            _sink = sink;
            RotateIfLarge();
        }

        public void ResetCounters()
        {
            lock (_lock) { Errors = 0; Warnings = 0; }
        }

        public void Detail(string msg) { Write(LogLevel.Detail, msg); }
        public void Info(string msg) { Write(LogLevel.Info, msg); }
        public void Success(string msg) { Write(LogLevel.Success, msg); }
        public void Warn(string msg) { Write(LogLevel.Warning, msg); }
        public void Error(string msg) { Write(LogLevel.Error, msg); }

        public void Write(LogLevel level, string message)
        {
            lock (_lock)
            {
                if (level == LogLevel.Error) Errors++;
                else if (level == LogLevel.Warning) Warnings++;
                WriteFile(level, message);
            }
            if (level != LogLevel.Detail)
            {
                try { _sink?.Write(level, message); } catch { /* UI evtl. schon geschlossen */ }
            }
        }

        private void WriteFile(LogLevel level, string message)
        {
            if (string.IsNullOrEmpty(_logFile)) return;
            try
            {
                string tag;
                switch (level)
                {
                    case LogLevel.Detail: tag = "DETAIL"; break;
                    case LogLevel.Success: tag = "OK"; break;
                    case LogLevel.Warning: tag = "WARNUNG"; break;
                    case LogLevel.Error: tag = "FEHLER"; break;
                    default: tag = "INFO"; break;
                }
                File.AppendAllText(_logFile,
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] [" + tag + "] " + message + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch
            {
                // Log-Datei ist nicht kritisch
            }
        }

        private void RotateIfLarge()
        {
            try
            {
                if (string.IsNullOrEmpty(_logFile)) return;
                var dir = Path.GetDirectoryName(_logFile);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var fi = new FileInfo(_logFile);
                if (fi.Exists && fi.Length > MaxLogBytes)
                {
                    var old = _logFile + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(_logFile, old);
                }
            }
            catch { }
        }
    }
}
