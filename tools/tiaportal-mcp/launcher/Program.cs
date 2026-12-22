using System;
using System.Windows.Forms;

namespace TiaMcpLauncher
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                bool startIfSingle = Array.IndexOf(args, "--start-if-single") >= 0;
                var selection = SelectionForm.SelectVersion(startIfSingle);
                if (selection == null) return;
                Application.Run(new TrayContext(selection));
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "TIA MCP launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
