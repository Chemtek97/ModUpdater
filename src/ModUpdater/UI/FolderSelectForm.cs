using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using ModUpdater.Core;

namespace ModUpdater.UI
{
    /// <summary>Auswahl des mods-Ordners (erkannte Instanzen + „Durchsuchen…“) und der Minecraft-Version.</summary>
    public sealed class FolderSelectForm : Form
    {
        private readonly ListView _list;
        private readonly ComboBox _mc;
        private readonly Label _mcHint;
        private readonly Button _ok;
        private readonly string _current;
        private readonly string _currentMc;
        private readonly Func<List<string>> _loadKnownVersions;
        private string _browsedPath;

        public string SelectedPath { get; private set; }
        /// <summary>Gewählte Minecraft-Version (null = automatisch erkennen).</summary>
        public string SelectedMinecraftVersion { get; private set; }
        /// <summary>Was die Erkennung für den gewählten Ordner ergab (sicher erkannt), sonst null.</summary>
        public string DetectedMinecraftVersion { get; private set; }

        /// <param name="currentMc">bisher benutzte Minecraft-Version (wird vorgeschlagen, wenn nichts erkannt wird)</param>
        /// <param name="loadKnownVersions">liefert die Minecraft-Versionen, für die eigene Mods veröffentlicht sind (läuft im Hintergrund)</param>
        public FolderSelectForm(string currentPath, bool firstStart, string currentMc = null, Func<List<string>> loadKnownVersions = null)
        {
            _current = currentPath;
            _currentMc = currentMc;
            _loadKnownVersions = loadKnownVersions;
            Text = "ModUpdater – Mod-Ordner auswählen";
            Font = new Font("Segoe UI", 9.75f);
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(760, 470);
            MinimumSize = new Size(560, 380);
            ShowInTaskbar = true;
            MinimizeBox = false;
            Icon = AppIcon.Load();

            var intro = new Label
            {
                Dock = DockStyle.Top,
                Height = 78,
                Padding = new Padding(12, 12, 12, 0),
                Text = (firstStart ? "Willkommen! " : "") +
                       "Wähle den „mods“-Ordner der Minecraft-Instanz (Fabric), deren Mods aktuell gehalten werden sollen.\n" +
                       "Passende Instanzen stehen oben. Nicht dabei? Dann klicke auf „Durchsuchen…“.\n" +
                       "Der Ordner wird gespeichert – beim nächsten Start geht es sofort los."
            };

            _list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HideSelection = false,
                HeaderStyle = ColumnHeaderStyle.Nonclickable
            };
            _list.Columns.Add("Instanz", 190);
            _list.Columns.Add("Launcher", 120);
            _list.Columns.Add("Version", 130);
            _list.Columns.Add("Pfad", 400);
            _list.SelectedIndexChanged += (s, e) => SelectionChanged();
            _list.DoubleClick += (s, e) => AcceptSelected();

            var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 4, 12, 4) };
            listHost.Controls.Add(_list);

            // ---- Minecraft-Version
            var mcRow = new Panel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(12, 6, 12, 0) };
            var mcLabel = new Label { Text = "Minecraft-Version:", AutoSize = true, Location = new Point(12, 12) };
            _mc = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 110, Location = new Point(140, 8) };
            _mcHint = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                Location = new Point(260, 12),
                Size = new Size(480, 20),
                Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right,
                ForeColor = SystemColors.GrayText,
                Text = "wird automatisch erkannt – nur ändern, wenn sie nicht stimmt"
            };
            mcRow.Controls.Add(mcLabel);
            mcRow.Controls.Add(_mc);
            mcRow.Controls.Add(_mcHint);

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(8, 8, 8, 8)
            };
            var cancel = new Button { Text = "Abbrechen", AutoSize = true, MinimumSize = new Size(100, 30), DialogResult = DialogResult.Cancel };
            _ok = new Button { Text = "Übernehmen", AutoSize = true, MinimumSize = new Size(110, 30), Enabled = false };
            _ok.Click += (s, e) => AcceptSelected();
            var browse = new Button { Text = "Durchsuchen…", AutoSize = true, MinimumSize = new Size(120, 30) };
            browse.Click += (s, e) => Browse();
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(_ok);
            buttons.Controls.Add(browse);

            Controls.Add(listHost);
            Controls.Add(mcRow);
            Controls.Add(buttons);
            Controls.Add(intro);
            AcceptButton = _ok;
            CancelButton = cancel;

            Load += (s, e) =>
            {
                AddVersions(new[] { _currentMc });
                FillList();
                LoadKnownVersionsAsync();
            };
        }

        private void AddVersions(IEnumerable<string> versions)
        {
            foreach (var v in versions)
            {
                if (string.IsNullOrWhiteSpace(v)) continue;
                if (_mc.Items.Cast<string>().Any(x => string.Equals(x, v, StringComparison.OrdinalIgnoreCase))) continue;
                _mc.Items.Add(v);
            }
        }

        private void LoadKnownVersionsAsync()
        {
            if (_loadKnownVersions == null) return;
            Task.Run(() =>
            {
                try { return _loadKnownVersions() ?? new List<string>(); }
                catch { return new List<string>(); }
            }).ContinueWith(t =>
            {
                try
                {
                    if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(() => AddVersions(t.Result)));
                }
                catch { }
            });
        }

        private void FillList()
        {
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear();
                var candidates = InstanceFinder.Find();
                foreach (var c in candidates)
                {
                    var item = new ListViewItem(new[] { c.Name, c.Launcher, c.VersionText, c.ModsPath }) { Tag = c };
                    if (string.Equals(c.Loader, "fabric", StringComparison.OrdinalIgnoreCase)) item.Font = new Font(_list.Font, FontStyle.Bold);
                    _list.Items.Add(item);
                    if (_current != null && string.Equals(c.ModsPath.TrimEnd('\\'), _current.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        item.Selected = true;
                }
                if (candidates.Count == 0)
                {
                    _list.Items.Add(new ListViewItem(new[] { "Keine Instanzen gefunden – bitte „Durchsuchen…“ verwenden.", "", "", "" })
                    {
                        ForeColor = SystemColors.GrayText
                    });
                }
                else if (_list.SelectedItems.Count == 0)
                {
                    _list.Items[0].Selected = true;
                }
            }
            finally
            {
                _list.EndUpdate();
            }
            if (_list.SelectedItems.Count == 0 && _current != null) ShowDetected(_current, null);
            _list.Focus();
        }

        private void SelectionChanged()
        {
            var c = _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as InstanceCandidate : null;
            if (c != null) _browsedPath = null;
            _ok.Enabled = c != null || _browsedPath != null;
            if (c != null) ShowDetected(c.ModsPath, c);
        }

        /// <summary>Trägt die erkannte Minecraft-Version des Ordners in das Feld ein.</summary>
        private McDetection ShowDetected(string modsPath, InstanceCandidate c)
        {
            McDetection det = null;
            try { det = McVersionDetector.Detect(modsPath); } catch { }
            string v = det?.Version ?? c?.GameVersion;
            if (v != null)
            {
                AddVersions(new[] { v });
                _mc.Text = v;
                _mcHint.Text = "erkannt (" + (det?.Source ?? c?.Launcher) + ")" + (det != null && !det.Confident ? " – bitte prüfen" : "") +
                               " – nur ändern, wenn sie nicht stimmt";
            }
            else
            {
                if (string.IsNullOrWhiteSpace(_mc.Text) && _currentMc != null) _mc.Text = _currentMc;
                _mcHint.Text = "nicht erkannt – bitte die Minecraft-Version der Instanz eintragen";
            }
            return det;
        }

        private void AcceptSelected()
        {
            if (_list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is InstanceCandidate c) TryAccept(c.ModsPath);
            else if (_browsedPath != null) TryAccept(_browsedPath);
        }

        private void Browse()
        {
            using (var dlg = new FolderBrowserDialog
            {
                Description = "Wähle den „mods“-Ordner deiner Minecraft-Instanz:",
                ShowNewFolderButton = false
            })
            {
                if (!string.IsNullOrEmpty(_current) && Directory.Exists(_current)) dlg.SelectedPath = _current;
                else dlg.SelectedPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string path = dlg.SelectedPath;
                _list.SelectedItems.Clear();
                _browsedPath = path;
                var det = ShowDetected(path, null);
                if (det != null && det.Confident)
                {
                    TryAccept(path);
                    return;
                }
                // Version nicht sicher erkannt: erst prüfen/eintragen lassen, dann „Übernehmen“
                _ok.Enabled = true;
                _mc.Focus();
            }
        }

        private void TryAccept(string path)
        {
            path = path.TrimEnd('\\', '/');
            if (!string.Equals(Path.GetFileName(path), "mods", StringComparison.OrdinalIgnoreCase))
            {
                var r = MessageBox.Show(this,
                    "Der gewählte Ordner heißt nicht „mods“:\n\n" + path +
                    "\n\nNormalerweise liegen die Mods in einem Ordner namens „mods“ innerhalb der Instanz. Trotzdem diesen Ordner verwenden?",
                    "Ordner prüfen", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (r != DialogResult.Yes) return;
            }

            string mc = (_mc.Text ?? "").Trim();
            if (mc.Length > 0 && !McVersionDetector.LooksLikeMcVersion(mc))
            {
                MessageBox.Show(this, "„" + mc + "“ ist keine gültige Minecraft-Version (Beispiel: 26.3).", "ModUpdater",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _mc.Focus();
                return;
            }

            if (!Directory.Exists(path))
            {
                try { Directory.CreateDirectory(path); }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Der Ordner konnte nicht angelegt werden:\n" + ex.Message, "ModUpdater",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }

            McDetection det = null;
            try { det = McVersionDetector.Detect(path); } catch { }
            SelectedPath = path;
            SelectedMinecraftVersion = mc.Length > 0 ? mc : null;
            DetectedMinecraftVersion = det != null && det.Confident ? det.Version : null;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
