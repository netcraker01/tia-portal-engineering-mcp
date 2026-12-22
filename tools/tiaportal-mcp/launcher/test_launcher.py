"""Focused source contract checks; these do not replace Windows integration tests."""
import pathlib
import re
import unittest

ROOT = pathlib.Path(__file__).resolve().parent


class LauncherContracts(unittest.TestCase):
    def test_only_direct_child_is_terminated(self):
        source = (ROOT / "TrayContext.cs").read_text(encoding="utf-8")
        self.assertEqual(len(re.findall(r"\.Kill\s*\(", source)), 1)
        self.assertIn("child.Kill()", source)
        self.assertIn("if (!child.WaitForExit(5000)) return false;", source)
        self.assertIn("if (!StopChild())", source)
        self.assertIn("exiting = false;", source)
        for unsafe in ("taskkill", "Kill(true)", "GetProcesses", "ManagementObjectSearcher"):
            self.assertNotIn(unsafe, source)

    def test_key_is_private_settings_not_arguments(self):
        source = (ROOT / "PrivateRuntime.cs").read_text(encoding="utf-8")
        tray = (ROOT / "TrayContext.cs").read_text(encoding="utf-8")
        self.assertIn('http://127.0.0.1:8765/', source)
        self.assertIn('\\"httpApiKey\\"', source)
        self.assertIn("SetAccessRuleProtection(true, false)", source)
        self.assertIn("RandomHex(32)", source)
        self.assertIn('Path.Combine(path, "api-key.txt")', source)
        self.assertIn("FileMode.CreateNew", source)
        self.assertIn("File.ReadAllText(keyPath)", source)
        self.assertIn("FileAttributes.ReparsePoint", source)
        self.assertIn("mutex.WaitOne", source)
        self.assertNotIn("--http-api-key", tray)
        self.assertIn('Replace(runtime.ApiKey, "[redacted]")', tray)
        self.assertIn('menu.Items.Add("Connection details"', tray)
        self.assertIn("X-API-Key: ", tray)
        self.assertIn("Clipboard.SetText(details)", tray)
        self.assertIn("solo acepta conexiones locales", tray)
        self.assertLess(tray.index("PrivateRuntime.Create(selection)"), tray.index("child.Start()"))

    def test_installer_output_contract(self):
        project = (ROOT / "TiaMcpLauncher.csproj").read_text(encoding="utf-8")
        self.assertIn("<AssemblyName>TiaMcpTray</AssemblyName>", project)

    def test_version_selection_is_exact(self):
        source = (ROOT / "SelectionForm.cs").read_text(encoding="utf-8")
        self.assertIn('\"v\" + selected.Version, \"TiaMcpServer.exe\"', source)
        self.assertIn("startIfSingle && installed.Length == 1", source)
        self.assertIn("version = 18; version <= 21", source)
        self.assertIn("MessageBoxButtons.OKCancel", source)


if __name__ == "__main__":
    unittest.main()
