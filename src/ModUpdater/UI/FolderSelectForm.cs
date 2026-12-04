using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using ModUpdater.Core;

namespace ModUpdater.UI
{
    /// <summary>Auswahl des mods-Ordners (erkannte Instanzen + „Durchsuchen…“).</summary>
    public sealed class FolderSelectForm : Form
    {
        private readonly ListView _list;
        private readonly Button _ok;
        private readonly string _current;

        public string SelectedPath { get; private set; }

        public FolderSelectForm(string currentPath, bool firstStart)
        {
            _current = currentPath;
            Text = "ModUpdater – Mod-Ordner auswählen";
            Font = new Font("Segoe UI", 9.75f);
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(760, 430);
            MinimumSize = new Size(560, 340);
            ShowInTaskbar = true;
            MinimizeBox = false;
            Icon = SystemIcons.Application;

            var intro = new Label
            {
                Dock = DockStyle.Top,
                Height = 78,
                Padding = new Padding(12, 12, 12, 0),
                Text = (firstStart ? "Willkommen! " : "") +
                       "Wähle den „mods“-Ordner der Minecraft-Instanz, mit der du Minecraft 26.3 (Fabric) spielst.\n" +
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
            _list.SelectedIndexChanged += (s, e) => _ok.Enabled = _list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is string;
            _list.DoubleClick += (s, e) => AcceptSelected();

            var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 4, 12, 4) };
            listHost.Controls.Add(_list);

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
            Controls.Add(buttons);
            Controls.Add(intro);
            AcceptButton = _ok;
            CancelButton = cancel;

            Load += (s, e) => FillList();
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
                    var item = new ListViewItem(new[] { c.Name, c.Launcher, c.VersionText, c.ModsPath }) { Tag = c.ModsPath };
                    if (c.Matches("26.3", "fabric")) item.Font = new Font(_list.Font, FontStyle.Bold);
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
            _list.Focus();
        }

        private void AcceptSelected()
        {
            if (_list.SelectedItems.Count == 0 || !(_list.SelectedItems[0].Tag is string path)) return;
            TryAccept(path);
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
                if (dlg.ShowDialog(this) == DialogResult.OK) TryAccept(dlg.SelectedPath);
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

            SelectedPath = path;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
