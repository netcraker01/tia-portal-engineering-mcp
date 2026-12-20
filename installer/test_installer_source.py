"""Comprobaciones estáticas del instalador; la integración aún requiere Windows."""
from pathlib import Path
import unittest


ROOT = Path(__file__).resolve().parent


class InstallerContracts(unittest.TestCase):
    def test_lan_urlacl_is_user_scoped_and_owned(self):
        source = (ROOT / "firewall.ps1").read_text(encoding="utf-8")
        self.assertIn("$url = 'http://+:8765/'", source)
        self.assertIn('$expectedSddl = "D:(A;;GX;;;$sid)"', source)
        self.assertIn("La URL solicitada ya está reservada; no se puede determinar la propiedad.", source)
        self.assertIn("Test-DescriptorMatches (Get-ReservationDescriptor) $ownedSddl", source)
        self.assertIn("New-ItemProperty -Path $markerPath -Name Sid", source)

    def test_firewall_rule_is_local_and_checked_before_removal(self):
        source = (ROOT / "firewall.ps1").read_text(encoding="utf-8")
        self.assertIn("-Profile Domain,Private -Protocol TCP -LocalPort 8765 -RemoteAddress LocalSubnet", source)
        self.assertIn("-EdgeTraversalPolicy Block", source)
        self.assertIn("function Get-OwnedRule", source)
        self.assertIn("Los filtros de la regla del Firewall cambiaron; se rechaza su eliminación o sustitución.", source)
        self.assertNotIn("Set-NetFirewallProfile", source[source.index("if ($Remove)"):source.index("if (-not $InstallDir")])

    def test_wizard_discloses_global_firewall_side_effects_and_account_scope(self):
        source = (ROOT / "TiaMcp.iss").read_text(encoding="utf-8")
        self.assertIn("no se restauran los cambios globales del Firewall", source)
        self.assertIn("misma cuenta de Windows que utiliza TIA Portal", source)
        self.assertIn("HTTP no cifra la clave de API ni el tráfico", source)
        self.assertIn("MB_DEFBUTTON2", source)

    def test_signed_opc_ua_dependency_is_fetched_and_hash_verified(self):
        source = (ROOT / "InstallOpcUaDependency.ps1").read_text(encoding="utf-8")
        build = (ROOT / "build.ps1").read_text(encoding="utf-8")
        wizard = (ROOT / "TiaMcp.iss").read_text(encoding="utf-8")
        legacy = (ROOT.parent / "install-mcp.ps1").read_text(encoding="utf-8")
        self.assertIn("api.nuget.org/v3-flatcontainer/workstation.uaclient/3.2.3", source)
        self.assertIn("Get-FileHash -LiteralPath $packagePath -Algorithm SHA256", source)
        self.assertIn("5853a7fa9aa8481633f5eed1a939b4a7f957759508bcefb309ca24a3bd963347", source)
        self.assertIn("Workstation.UaClient.dll", build)
        self.assertIn("InstallOpcUaDependency.ps1", wizard)
        self.assertIn("InstallOpcUaDependency.ps1", legacy)
        self.assertIn("if (-not $DryRun -and -not $Remove -and $engine)", legacy)

    def test_build_excludes_dependency_symbols_and_local_startup_logs(self):
        build = (ROOT / "build.ps1").read_text(encoding="utf-8")
        self.assertIn("Workstation.UaClient.dll", build)
        self.assertIn("Get-ChildItem -LiteralPath $stage -Recurse -File", build)
        self.assertIn("$_.Extension -eq '.pdb'", build)
        self.assertIn("$_.Name -like '*.startup.log'", build)


if __name__ == "__main__":
    unittest.main()
