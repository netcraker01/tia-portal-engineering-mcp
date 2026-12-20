using System;
using System.Windows.Forms;

namespace TiaMcpLauncher
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                var selection = SelectionForm.SelectVersion();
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
