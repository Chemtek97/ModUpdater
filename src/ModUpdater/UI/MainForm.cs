using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ModUpdater.Core;

namespace ModUpdater.UI
{
    /// <summary>Hauptfenster: führt das Update aus und zeigt den Fortschritt.</summary>
    public sealed class MainForm : Form, ILogSink
    {
        private const int CountdownSeconds = 5;

        private readonly Options _opts;
        private string _modsDir;

        private readonly Label _folderLabel;
        private readonly RichTextBox _log;
        private readonly ProgressBar _progress;
        private readonly Label _status;
        private readonly Button _changeBtn;
        private readonly Button _closeBtn;
        private readonly System.Windows.Forms.Timer _timer;

        private int _countdown;
        private bool _running;
        private bool _userInteracted;
        private bool _closeAfterRun;
        private string _mcVersion;
        private List<string> _knownMcVersions = new List<string>();
        private CancellationTokenSource _cts;

        public int ExitCode { get; private set; }

        public MainForm(Options opts, string modsDir)
        {
            _opts = opts;
            _modsDir = modsDir;

            Text = "ModUpdater " + AppInfo.CurrentVersionText + " – Minecraft-Mods aktualisieren";
            Font = new Font("Segoe UI", 9.75f);
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(720, 460);
            MinimumSize = new Size(520, 340);
            KeyPreview = true;
            Icon = AppIcon.Load();

            _folderLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = 34,
                Padding = new Padding(12, 10, 12, 0),
                AutoEllipsis = true
            };

            _log = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = SystemColors.Window,
                BorderStyle = BorderStyle.FixedSingle,
                DetectUrls = true,
                WordWrap = true,
                Font = new Font("Segoe UI", 9.75f)
            };
            _log.LinkClicked += (s, e) => OpenUrl(e.LinkText);
            var logHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 4, 12, 4) };
            logHost.Controls.Add(_log);

            _progress = new ProgressBar { Dock = DockStyle.Top, Height = 16, Minimum = 0, Maximum = 100 };
            _status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 86, Padding = new Padding(12, 6, 12, 10) };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
            _closeBtn = new Button { Text = "Schließen", AutoSize = true, MinimumSize = new Size(100, 30) };
            _closeBtn.Click += (s, e) => Close();
            _changeBtn = new Button { Text = "Mod-Ordner ändern", AutoSize = true, MinimumSize = new Size(150, 30) };
            _changeBtn.Click += (s, e) => ChangeFolder();
            var logBtn = new Button { Text = "Log öffnen", AutoSize = true, MinimumSize = new Size(100, 30) };
            logBtn.Click += (s, e) => OpenUrl(AppPaths.LogFile);
            buttons.Controls.Add(_closeBtn);
            buttons.Controls.Add(_changeBtn);
            buttons.Controls.Add(logBtn);

            var statusRow = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0) };
            statusRow.Controls.Add(_status);
            statusRow.Controls.Add(buttons);
            bottom.Controls.Add(statusRow);
            bottom.Controls.Add(_progress);

            Controls.Add(logHost);
            Controls.Add(bottom);
            Controls.Add(_folderLabel);

            _timer = new System.Windows.Forms.Timer { Interval = 1000 };
            _timer.Tick += (s, e) => CountdownTick();

            HookInteraction(this);
            KeyDown += (s, e) => UserInteracted();
            UpdateFolderLabel();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            StartRun();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_running)
            {
                // Laufende Dateioperationen sauber beenden lassen, danach schließen
                e.Cancel = true;
                _closeAfterRun = true;
                _cts?.Cancel();
                _status.Text = "Wird abgebrochen …";
                return;
            }
            _timer.Stop();
            base.OnFormClosing(e);
        }

        // ------------------------------------------------------------------ Ablauf

        private void StartRun()
        {
            _running = true;
            _timer.Stop();
            _changeBtn.Enabled = false;
            _progress.Value = 0;
            _status.Text = "Suche nach Updates …";
            if (_log.TextLength > 0) AppendLine(LogLevel.Info, "");

            var logger = new Logger(AppPaths.LogFile, this);
            var engine = new UpdateEngine(Program.BuildSettings(_opts, _modsDir), logger);
            engine.Progress += (done, total) => Ui(() =>
            {
                _progress.Value = total <= 0 ? 0 : Math.Min(100, done * 100 / total);
            });

            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            Task.Run(() =>
            {
                try { return engine.Run(ct); }
                catch (Exception ex)
                {
                    logger.Error("Unerwarteter Fehler: " + ex.Message);
                    logger.Detail(ex.ToString());
                    return new UpdateResult { Errors = logger.Errors, Warnings = logger.Warnings };
                }
            }).ContinueWith(t => Ui(() =>
            {
                if (engine.MinecraftVersion != null) _mcVersion = engine.MinecraftVersion;
                if (engine.KnownMinecraftVersions.Count > 0) _knownMcVersions = engine.KnownMinecraftVersions;
                UpdateFolderLabel();
                RunFinished(t.Result);
            }));
        }

        private void RunFinished(UpdateResult r)
        {
            _running = false;
            _changeBtn.Enabled = true;
            _progress.Value = 100;
            ExitCode = r.Errors > 0 ? 1 : 0;

            if (r.Restarting || _closeAfterRun)
            {
                Close();
                return;
            }

            bool autoClose = _opts.AutoClose ?? true;
            if (r.Errors > 0)
                _status.Text = "Es gab Fehler – bitte die rot markierten Zeilen lesen.";
            else if (r.Warnings > 0)
                _status.Text = "Fertig – bitte die Hinweise oben beachten.";
            else if (autoClose && !_userInteracted && !r.Cancelled)
                StartCountdown();
            else
                _status.Text = "Fertig – alles aktuell. Viel Spaß beim Spielen!";
        }

        private void ChangeFolder()
        {
            UserInteracted();
            if (_running) return;
            var known = _knownMcVersions;
            var cfg = new AppConfig();
            using (var dlg = new FolderSelectForm(_modsDir, false, _mcVersion,
                       () => known.Count > 0 ? known : Program.LoadKnownMcVersions(_opts)))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                _modsDir = dlg.SelectedPath;
                cfg.ModsPath = _modsDir;
                cfg.MinecraftVersion = dlg.SelectedMinecraftVersion;
                cfg.DetectedMinecraftVersion = dlg.DetectedMinecraftVersion;
            }
            _mcVersion = null;
            if (_opts.ModsDir != null)
            {
                // Ordner per --mods-dir vorgegeben: nichts speichern, gewählte Version nur für diese Sitzung
                if (cfg.MinecraftVersion != null) _opts.MinecraftVersion = cfg.MinecraftVersion;
            }
            else
            {
                try { cfg.Save(); }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Die Einstellung konnte nicht gespeichert werden:\n" + ex.Message, "ModUpdater",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            UpdateFolderLabel();
            StartRun();
        }

        // ------------------------------------------------------------------ Countdown

        private void StartCountdown()
        {
            _countdown = CountdownSeconds;
            UpdateCountdownText();
            _timer.Start();
        }

        private void CountdownTick()
        {
            _countdown--;
            if (_countdown <= 0)
            {
                _timer.Stop();
                Close();
                return;
            }
            UpdateCountdownText();
        }

        private void UpdateCountdownText()
        {
            _status.Text = "Alles aktuell! Fenster schließt sich in " + _countdown + " Sekunde" + (_countdown == 1 ? "" : "n") +
                           " … (Klicken zum Abbrechen)";
        }

        private void UserInteracted()
        {
            _userInteracted = true;
            if (_timer.Enabled)
            {
                _timer.Stop();
                _status.Text = "Automatisches Schließen abgebrochen.";
            }
        }

        private void HookInteraction(Control c)
        {
            c.MouseDown += (s, e) => UserInteracted();
            foreach (Control child in c.Controls) HookInteraction(child);
        }

        // ------------------------------------------------------------------ Log-Ausgabe

        void ILogSink.Write(LogLevel level, string message)
        {
            Ui(() => AppendLine(level, message));
        }

        private void AppendLine(LogLevel level, string message)
        {
            Color color;
            switch (level)
            {
                case LogLevel.Success: color = Color.FromArgb(0, 120, 40); break;
                case LogLevel.Warning: color = Color.FromArgb(176, 96, 0); break;
                case LogLevel.Error: color = Color.FromArgb(200, 0, 0); break;
                default: color = SystemColors.WindowText; break;
            }
            string prefix = level == LogLevel.Success ? "✔ " : level == LogLevel.Warning ? "⚠ " : level == LogLevel.Error ? "✖ " : "";
            _log.SelectionStart = _log.TextLength;
            _log.SelectionLength = 0;
            _log.SelectionColor = color;
            _log.SelectionFont = level == LogLevel.Error ? new Font(_log.Font, FontStyle.Bold) : _log.Font;
            _log.AppendText(prefix + message + Environment.NewLine);
            _log.SelectionColor = _log.ForeColor;
            _log.ScrollToCaret();
        }

        private void UpdateFolderLabel()
        {
            _folderLabel.Text = "Mod-Ordner: " + _modsDir + (_mcVersion != null ? "   ·   Minecraft " + _mcVersion : "") + (_opts.DryRun ? "   (Testlauf – es wird nichts verändert)" : "");
        }

        private void Ui(Action a)
        {
            if (IsDisposed || Disposing) return;
            try
            {
                if (InvokeRequired) BeginInvoke(a);
                else a();
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private static void OpenUrl(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Dispose();
                _cts?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
