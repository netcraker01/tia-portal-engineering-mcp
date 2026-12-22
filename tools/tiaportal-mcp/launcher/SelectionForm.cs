using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TiaMcpLauncher
{
    internal sealed class Selection
    {
        internal int Version;
        internal string PortalPath;
        internal string EnginePath;
        public override string ToString() { return "TIA Portal V" + Version + " — " + PortalPath; }
    }

    internal sealed class SelectionForm : Form
    {
        private readonly ComboBox versions = new ComboBox();
        private readonly TextBox bundle = new TextBox();
        private Selection result;

        private SelectionForm(IEnumerable<Selection> installed)
        {
            Text = "Start TIA MCP";
            Width = 620;
            Height = 225;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Controls.Add(new Label { Left = 15, Top = 18, Width = 570, Text = "Select an installed TIA Portal version:" });
            versions.SetBounds(18, 40, 565, 25);
            versions.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (Selection item in installed) versions.Items.Add(item);
            if (versions.Items.Count > 0) versions.SelectedIndex = 0;
            Controls.Add(versions);
            Controls.Add(new Label { Left = 15, Top = 78, Width = 570, Text = "Package root (contains runtime\\v18 … runtime\\v21):" });
            bundle.SetBounds(18, 100, 470, 25);
            bundle.Text = FindBundleRoot();
            Controls.Add(bundle);
            var browse = new Button { Left = 495, Top = 98, Width = 88, Text = "Browse..." };
            browse.Click += (s, e) =>
            {
                using (var dialog = new FolderBrowserDialog())
                    if (dialog.ShowDialog(this) == DialogResult.OK) bundle.Text = dialog.SelectedPath;
            };
            Controls.Add(browse);
            var start = new Button { Left = 410, Top = 145, Width = 80, Text = "Start" };
            start.Click += StartClicked;
            Controls.Add(start);
            var cancel = new Button { Left = 500, Top = 145, Width = 80, Text = "Cancel", DialogResult = DialogResult.Cancel };
            Controls.Add(cancel);
            AcceptButton = start;
            CancelButton = cancel;
        }

        private void StartClicked(object sender, EventArgs e)
        {
            var selected = versions.SelectedItem as Selection;
            if (selected == null)
            {
                MessageBox.Show(this, "No supported TIA Portal installation was detected.", Text);
                return;
            }
            if (!PrepareSelection(selected, bundle.Text.Trim(), this)) return;
            if (MessageBox.Show(this,
                "¿Iniciar TIA MCP V" + selected.Version + " en el endpoint autenticado local " +
                "http://127.0.0.1:8765/mcp?\n\n" +
                "Los clientes remotos deben conectarse mediante un túnel SSH autenticado. " +
                "Se creará un entorno privado para este usuario. No se modificarán los ajustes de los clientes. " +
                "Al salir solo se detendrá este proceso MCP, no TIA.",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
            result = selected;
            DialogResult = DialogResult.OK;
            Close();
        }

        internal static Selection SelectVersion(bool startIfSingle)
        {
            var installed = FindInstalled().ToArray();
            if (startIfSingle && installed.Length == 1)
            {
                string bundleRoot = FindBundleRoot();
                return PrepareSelection(installed[0], bundleRoot, null) ? installed[0] : null;
            }
            using (var form = new SelectionForm(installed))
                return form.ShowDialog() == DialogResult.OK ? form.result : null;
        }

        private static bool PrepareSelection(Selection selected, string bundleRoot, IWin32Window owner)
        {
            string path = Path.Combine(bundleRoot, "runtime", "v" + selected.Version, "TiaMcpServer.exe");
            if (!File.Exists(path))
            {
                MessageBox.Show(owner, "No se encontró el runtime del paquete para esta versión:\n" + path,
                    "Iniciar TIA MCP", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            selected.EnginePath = Path.GetFullPath(path);
            return true;
        }

        private static IEnumerable<Selection> FindInstalled()
        {
            var found = new Dictionary<int, string>();
            string explicitPath = Environment.GetEnvironmentVariable("TiaPortalLocation");
            if (!String.IsNullOrWhiteSpace(explicitPath))
            {
                for (int version = 18; version <= 21; version++)
                    if (Directory.Exists(Path.Combine(explicitPath, "PublicAPI", "V" + version)))
                        found[version] = explicitPath;
            }
            var roots = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Siemens", "Automation"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Siemens", "Automation"),
                @"D:\Program Files\Siemens\Automation"
            };
            foreach (string root in roots)
                for (int version = 18; version <= 21; version++)
                {
                    string path = Path.Combine(root, "Portal V" + version);
                    if (!found.ContainsKey(version) && Directory.Exists(path)) found[version] = path;
                }
            return found.OrderBy(pair => pair.Key).Select(pair =>
                new Selection { Version = pair.Key, PortalPath = pair.Value }).ToArray();
        }

        private static string FindBundleRoot()
        {
            var directory = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (directory != null)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "runtime"))) return directory.FullName;
                directory = directory.Parent;
            }
            return "";
        }
    }
}
