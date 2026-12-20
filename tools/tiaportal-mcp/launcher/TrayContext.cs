using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace TiaMcpLauncher
{
    internal sealed class TrayContext : ApplicationContext
    {
        private readonly NotifyIcon icon;
        private readonly LogForm log;
        private readonly PrivateRuntime runtime;
        private Process child;
        private bool exiting;

        internal TrayContext(Selection selection)
        {
            runtime = PrivateRuntime.Create(selection);
            log = new LogForm();
            var menu = new ContextMenuStrip();
            menu.Items.Add("Show log", null, (s, e) => ShowLog());
            menu.Items.Add("Connection details", null, (s, e) => ShowConnectionDetails());
            menu.Items.Add("Exit", null, (s, e) => ExitThread());
            icon = new NotifyIcon
            {
                Icon = SystemIcons.Application,
                Text = "TIA MCP V" + selection.Version,
                ContextMenuStrip = menu,
                Visible = true
            };
            icon.DoubleClick += (s, e) => ShowLog();
            try
            {
                var start = new ProcessStartInfo
                {
                    FileName = runtime.ExecutablePath,
                    WorkingDirectory = runtime.DirectoryPath,
                    Arguments = "--tia-major-version " + selection.Version +
                                " --tia-portal-location " + Quote(selection.PortalPath) +
                                " --transport http --http-prefix " + PrivateRuntime.Prefix + " --logging 1",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                child = new Process { StartInfo = start, EnableRaisingEvents = true };
                child.OutputDataReceived += (s, e) => { if (e.Data != null) log.Enqueue("stdout", e.Data.Replace(runtime.ApiKey, "[redacted]")); };
                child.ErrorDataReceived += (s, e) => { if (e.Data != null) log.Enqueue("stderr", e.Data.Replace(runtime.ApiKey, "[redacted]")); };
                child.Exited += (s, e) => log.Enqueue("launcher", "MCP process exited. Open the log for details.");
                if (!child.Start()) throw new InvalidOperationException("Could not start the MCP process.");
                child.BeginOutputReadLine();
                child.BeginErrorReadLine();
                log.Enqueue("launcher", "Started MCP PID " + child.Id + " for TIA V" + selection.Version + ".");
                log.Enqueue("launcher", "Use the tray menu for connection details.");
                log.Enqueue("launcher", "Client configuration is not changed. Closing this window keeps the launcher running.");
                ShowLog();
            }
            catch
            {
                bool stopped = StopChild();
                icon.Visible = false;
                icon.Dispose();
                log.Dispose();
                if (stopped) runtime.Cleanup();
                throw;
            }
        }

        // Windows command line quoting for a single argument, including trailing backslashes.
        private static string Quote(string value)
        {
            var result = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') result.Append('\\', slashes * 2 + 1);
                else result.Append('\\', slashes);
                slashes = 0;
                result.Append(c);
            }
            result.Append('\\', slashes * 2);
            return result.Append('"').ToString();
        }

        private void ShowLog()
        {
            log.Show();
            if (log.WindowState == FormWindowState.Minimized) log.WindowState = FormWindowState.Normal;
            log.Activate();
        }

        private void ShowConnectionDetails()
        {
            string details = "Endpoint: http://" + Environment.MachineName + ":8765/mcp\r\n" +
                             "X-API-Key: " + runtime.ApiKey;
            using (var form = new Form { Text = "TIA MCP connection details", Width = 650, Height = 230,
                StartPosition = FormStartPosition.CenterScreen })
            {
                var warning = new Label { Dock = DockStyle.Top, Height = 55,
                    Text = "HTTP sends the API key and data in plaintext. Use only on a trusted LAN or VPN. " +
                           "Use the server's reachable LAN IP if its computer name does not resolve." };
                var text = new TextBox { Dock = DockStyle.Top, Height = 65, Multiline = true,
                    ReadOnly = true, Text = details };
                var copy = new Button { Dock = DockStyle.Bottom, Height = 35, Text = "Copy connection details" };
                copy.Click += (s, e) =>
                {
                    try { Clipboard.SetText(details); }
                    catch (System.Runtime.InteropServices.ExternalException)
                    { MessageBox.Show(form, "Could not access the clipboard.", "TIA MCP launcher"); }
                };
                form.Controls.Add(copy);
                form.Controls.Add(text);
                form.Controls.Add(warning);
                form.ShowDialog();
            }
        }

        protected override void ExitThreadCore()
        {
            if (exiting) return;
            exiting = true;
            if (!StopChild())
            {
                // Keep the tray icon and Process handle alive so the user can
                // inspect the failure and retry. Never abandon a possibly-live
                // child while pretending the launcher exited cleanly.
                log.Enqueue("launcher", "Exit was cancelled because the MCP process may still be running. Retry Exit after checking the log.");
                exiting = false;
                return;
            }
            icon.Visible = false;
            icon.ContextMenuStrip.Dispose();
            icon.Dispose();
            log.AllowClose = true;
            log.Close();
            log.Dispose();
            runtime.Cleanup();
            base.ExitThreadCore();
        }

        private bool StopChild()
        {
            if (child == null) return true;
            try
            {
                // Only the Process returned by our own Start is terminated. Never enumerate descendants.
                if (!child.HasExited)
                {
                    child.Kill();
                    if (!child.WaitForExit(5000)) return false;
                }
                child.Dispose();
                child = null;
                return true;
            }
            catch (InvalidOperationException)
            {
                if (child != null && child.HasExited)
                {
                    child.Dispose();
                    child = null;
                    return true;
                }
                return false;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                MessageBox.Show("Could not stop the MCP process: " + ex.Message, "TIA MCP launcher");
                return false;
            }
        }
    }

    internal sealed class LogForm : Form
    {
        private readonly TextBox text = new TextBox();
        private readonly ConcurrentQueue<string> queue = new ConcurrentQueue<string>();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private int queued;
        internal bool AllowClose;

        internal LogForm()
        {
            Text = "TIA MCP log";
            Width = 900;
            Height = 500;
            text.Multiline = true;
            text.ReadOnly = true;
            text.ScrollBars = ScrollBars.Both;
            text.WordWrap = false;
            text.Dock = DockStyle.Fill;
            text.Font = new Font(FontFamily.GenericMonospace, 9);
            Controls.Add(text);
            FormClosing += (s, e) => { if (!AllowClose) { e.Cancel = true; Hide(); } };
            timer.Interval = 250;
            timer.Tick += (s, e) => Drain();
            timer.Start();
        }

        internal void Enqueue(string source, string line)
        {
            if (Interlocked.Increment(ref queued) > 2000)
            {
                Interlocked.Decrement(ref queued);
                return;
            }
            if (line.Length > 8192) line = line.Substring(0, 8192) + " [truncated]";
            queue.Enqueue(DateTime.Now.ToString("HH:mm:ss") + " [" + source + "] " + line);
        }

        private void Drain()
        {
            string line;
            var batch = new StringBuilder();
            while (queue.TryDequeue(out line))
            {
                Interlocked.Decrement(ref queued);
                batch.AppendLine(line);
            }
            if (batch.Length == 0) return;
            if (text.TextLength + batch.Length > 1000000) text.Clear();
            text.AppendText(batch.ToString());
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
