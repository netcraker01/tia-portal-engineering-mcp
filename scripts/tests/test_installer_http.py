# SUMMARY: Offline source-contract checks for Windows HTTP installer safety
# WHEN: After changing install-mcp.ps1 or bootstrap.ps1; no Windows host is modified
# ENV: python
"""Source contracts, not a substitute for the PowerShell tests or Windows acceptance."""
from pathlib import Path
import re
import unittest


ROOT = Path(__file__).resolve().parents[2]
INSTALL = (ROOT / "install-mcp.ps1").read_text(encoding="utf-8-sig")
BOOTSTRAP = (ROOT / "bootstrap.ps1").read_text(encoding="utf-8-sig")


def function(name):
    match = re.search(rf"(?m)^function {re.escape(name)} \{{\n", INSTALL)
    if not match:
        raise AssertionError(f"Missing function: {name}")
    end = re.search(r"(?m)^\}", INSTALL[match.end():])
    if not end:
        raise AssertionError(f"Missing function end: {name}")
    return INSTALL[match.start():match.end() + end.end()]


class InstallerSafetyContracts(unittest.TestCase):
    def test_elevation_precedes_installer_download_and_client_mutation(self):
        guard = INSTALL.index("    Assert-InstallerAdministrator\n")
        self.assertLess(guard, INSTALL.index("# ── 1."))
        self.assertIn("WindowsBuiltInRole]::Administrator", function("Assert-InstallerAdministrator"))
        self.assertIn("PSVersion.Major -ne 5", function("Assert-InstallerAdministrator"))

    def test_bootstrap_preflight_precedes_download(self):
        guard = BOOTSTRAP.index("# Fail before downloading/unpacking anything.")
        acquisition = BOOTSTRAP.index("# ── Obtención del paquete")
        self.assertLess(guard, acquisition)
        self.assertIn("WindowsBuiltInRole]::Administrator", BOOTSTRAP[guard:acquisition])

    def test_bootstrap_dryrun_without_package_never_downloads(self):
        branch = BOOTSTRAP.index("} elseif ($DryRun) {")
        download = BOOTSTRAP.index("    $downloaded = $false")
        self.assertIn("    exit 0", BOOTSTRAP[branch:download])
        self.assertIn("$installArgs['Source'] = $pkg", BOOTSTRAP)

    def test_http_dryrun_returns_before_os_calls_or_secret_generation(self):
        body = function("Install-HttpEndpoint")
        plan = body.index("    if ($PlanOnly)")
        spec = body.index("    $spec = Get-HttpInstallSpec")
        self.assertIn("        return\n", body[plan:spec])
        self.assertIn("Requires elevation", body[plan:spec])
        self.assertLess(spec, body.index("RandomNumberGenerator"))

    def test_source_has_no_firewall_profile_changes(self):
        self.assertNotRegex(INSTALL + BOOTSTRAP, r"(?i)\b(?:Set|Enable|Disable)-NetFirewallProfile\b")
        self.assertIn("$_.DefaultInboundAction -ne 'Block'", INSTALL)
        self.assertIn("$_.Enabled -ne $true", INSTALL)

    def test_firewall_is_scoped_and_checks_effective_policy(self):
        self.assertIn("-Profile Domain,Private -RemoteAddress LocalSubnet -EdgeTraversalPolicy Block", INSTALL)
        self.assertIn("-Direction Inbound -Action Allow -Enabled True -Protocol TCP -LocalPort 8765", INSTALL)
        self.assertIn("Get-NetFirewallRule -PolicyStore ActiveStore -Name $spec.Rule", INSTALL)
        self.assertNotRegex(INSTALL, r"-Profile\s+(?:Any|Public)\b")

    def test_firewall_preflight_precedes_any_new_remote_components(self):
        body = function("Install-HttpEndpoint")
        preflight = body.index("$profiles = @(Get-NetFirewallProfile -PolicyStore ActiveStore)")
        create = body.index("[IO.Directory]::CreateDirectory")
        self.assertLess(preflight, create)
        self.assertIn("$profiles.Count -ne 3", body[preflight:create])

    def test_token_is_cryptographically_generated_and_never_a_cli_argument(self):
        self.assertIn("New-Object byte[] 32", INSTALL)
        self.assertIn("[Security.Cryptography.RandomNumberGenerator]::Create()", INSTALL)
        self.assertIn("$rng.GetBytes($bytes)", INSTALL)
        self.assertNotIn("--http-api-key", INSTALL + BOOTSTRAP)
        spec = function("Get-HttpInstallSpec")
        self.assertNotIn("$token", spec)

    def test_secret_written_only_after_private_directory_validation(self):
        body = function("Install-HttpEndpoint")
        create = body.index("[IO.Directory]::CreateDirectory($spec.Base, $acl)")
        validate = body.index("Assert-PrivateHttpTree $spec", create)
        secret = body.index("$rng.GetBytes($bytes)")
        self.assertLess(create, validate)
        self.assertLess(validate, secret)
        self.assertIn("Write-JsonNoBom -Path $spec.Settings -Object $settings", body)
        self.assertIn("$acl.SetAccessRuleProtection($true, $false)", body)
        self.assertIn("Private HTTP runtime must be outside the package/checkout.", body)

    def test_private_location_and_no_package_appsettings_copy(self):
        self.assertIn("Join-Path $env:LOCALAPPDATA 'TiaPortalMcp-Http'", INSTALL)
        self.assertNotIn("Copy-Item", function("Get-HttpInstallSpec"))
        self.assertIn("$file.Extension -in @('.dll', '.exe')", INSTALL)
        self.assertIn("Assert-NoReparsePath $spec.Base", INSTALL)

    def test_task_uses_interactive_limited_logon_and_no_force_adoption(self):
        self.assertIn("-AtLogOn -User $spec.Sid", INSTALL)
        self.assertIn("-LogonType Interactive -RunLevel Limited", INSTALL)
        self.assertIn("-MultipleInstances IgnoreNew", INSTALL)
        register = re.search(r"Register-ScheduledTask -TaskPath.*?(?=\n\s+\$createdTask)", INSTALL, re.S).group()
        self.assertNotIn("-Force", register)
        self.assertIn("Conflicting scheduled task", function("Assert-HttpTask"))

    def test_conflicts_and_existing_payload_are_checked(self):
        for expected in (
            "TCP port 8765 is already in use",
            "Conflicting task, firewall rule or URL reservation",
            "Owned runtime has changed",
            "Explicit removal is required before upgrading",
            "Conflicting HTTP.sys reservation",
        ):
            self.assertIn(expected, INSTALL)
        self.assertIn("Get-FileHash", function("Install-HttpEndpoint"))
        self.assertIn("Threading.Mutex", INSTALL)

    def test_running_existing_task_is_not_stopped_on_remove(self):
        self.assertIn("if ($task.State -eq 'Running') { throw", INSTALL)
        self.assertIn("if ($started) {", INSTALL)
        self.assertNotRegex(INSTALL, r"(?i)\b(?:Stop-Process|taskkill|Dispose-Tia|AttachToOpenProject)\b")

    def test_rollback_checks_ownership_and_only_new_components(self):
        body = function("Install-HttpEndpoint")
        rollback = body[body.index("# Only components created/started"): ]
        for flag, check in (
            ("$started", "Assert-HttpTask"),
            ("$createdTask", "Assert-HttpTask"),
            ("$createdRule", "Assert-HttpRule"),
            ("$createdUrl", "Assert-HttpReservation"),
            ("$createdRoot", "Assert-PrivateHttpTree"),
        ):
            self.assertIn(f"if ({flag})", rollback)
            self.assertIn(check, rollback)

    def test_health_checks_process_identity_and_auth_without_mcp_call(self):
        health = function("Assert-HttpHealth")
        for expected in ("ExecutablePath -eq $Spec.Exe", "'/mcp/health'", ".Status -ne 401", ".Status -ne 405"):
            self.assertIn(expected, health)
        self.assertNotIn("POST", health)
        self.assertIn("$request.Proxy = $null", function("Get-HttpStatus"))
        self.assertIn("$request.AllowAutoRedirect = $false", function("Get-HttpStatus"))
        self.assertNotRegex(INSTALL, r"& \$engine.Path doctor\b")

    def test_existing_endpoint_cannot_mask_another_listener_or_url_acl_principal(self):
        health = function("Assert-HttpHealth")
        self.assertIn("$_.OwningProcess -ne 4", health)
        self.assertIn("conflicting HTTP.sys registrations", health)
        reservation = function("Assert-HttpReservation")
        self.assertIn("$descriptors[0] -ne $Spec.Sddl", reservation)
        self.assertNotIn(".Contains($Spec.Sddl)", reservation)

    def test_stdio_entries_are_unchanged(self):
        entry = function("Set-McpEntry")
        self.assertIn("-NotePropertyValue 'stdio'", entry)
        self.assertIn("@('--tia-major-version', \"$Ver\")", entry)
        self.assertNotIn("httpApiKey", entry)
        self.assertNotIn("--transport", entry)

    def test_remote_provisioning_precedes_local_client_writes(self):
        call = INSTALL.index("Install-HttpEndpoint -Engine $engine")
        local_write = INSTALL.index("try { Ok (Set-McpEntry")
        self.assertLess(call, local_write)
        self.assertIn("$null = $raw | ConvertFrom-Json", INSTALL[:call])

    def test_ambiguous_auto_version_fails_closed(self):
        self.assertIn("$choice.Mode -eq 'auto' -and $supported.Count -gt 1", INSTALL)
        self.assertIn("HTTP endpoint must be pinned to one version", INSTALL)
        self.assertIn("@{ v = 19; rel = 'runtime/v19/TiaMcpServer.exe' }", INSTALL)


if __name__ == "__main__":
    unittest.main()
