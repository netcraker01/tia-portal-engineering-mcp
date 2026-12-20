"""Source-contract checks; Windows installer integration still requires a VM."""
from pathlib import Path
import unittest


ROOT = Path(__file__).resolve().parent


class InstallerContracts(unittest.TestCase):
    def test_lan_urlacl_is_user_scoped_and_owned(self):
        source = (ROOT / "firewall.ps1").read_text(encoding="utf-8")
        self.assertIn("$url = 'http://+:8765/'", source)
        self.assertIn('$expectedSddl = "D:(A;;GX;;;$sid)"', source)
        self.assertIn("The requested URL is already reserved; ownership is ambiguous.", source)
        self.assertIn("Test-DescriptorMatches (Get-ReservationDescriptor) $ownedSddl", source)
        self.assertIn("New-ItemProperty -Path $markerPath -Name Sid", source)

    def test_firewall_rule_is_local_and_checked_before_removal(self):
        source = (ROOT / "firewall.ps1").read_text(encoding="utf-8")
        self.assertIn("-Profile Domain,Private -Protocol TCP -LocalPort 8765 -RemoteAddress LocalSubnet", source)
        self.assertIn("-EdgeTraversalPolicy Block", source)
        self.assertIn("function Get-OwnedRule", source)
        self.assertIn("Firewall rule filters changed; refusing to remove or overwrite it.", source)
        self.assertNotIn("Set-NetFirewallProfile", source[source.index("if ($Remove)"):source.index("if (-not $InstallDir")])

    def test_wizard_discloses_global_firewall_side_effects_and_account_scope(self):
        source = (ROOT / "TiaMcp.iss").read_text(encoding="utf-8")
        self.assertIn("does not restore the global firewall settings", source)
        self.assertIn("same Windows account that runs TIA", source)
        self.assertIn("HTTP does not encrypt the API key or traffic", source)
        self.assertIn("MB_DEFBUTTON2", source)


if __name__ == "__main__":
    unittest.main()
