---
summary: Manual Windows tray launcher for the version-matched TIA MCP server
kind: doc
when: Building or running the standalone tray launcher
env: dotnet
---

# TIA MCP tray launcher

Build on Windows with .NET Framework 4.8 targeting tools and the .NET SDK:

```powershell
dotnet build tools/tiaportal-mcp/launcher/TiaMcpLauncher.csproj -c Release
```

Run `bin\Release\net48\TiaMcpTray.exe` manually. There is no autostart.
Select a detected TIA installation and the package root containing
`runtime\v18` through `runtime\v21`; confirm the configuration before starting.
`TiaPortalLocation` supports an installation outside the usual locations.
The matching version's runtime is copied into a newly created, ACL-restricted
directory under `%LOCALAPPDATA%`. Its `appsettings.json` contains the API key;
the key is never passed in process arguments. A randomly generated key persists
at `%LOCALAPPDATA%\TiaMcpTray\api-key.txt` across launcher restarts. Its
directory and file are checked for current-user ownership and restrictive ACLs.

The server binds **http://+:8765/** and remote clients connect to
`http://<server-name-or-LAN-IP>:8765/mcp`. Use the tray menu's
**Connection details** action to view or copy the endpoint and `X-API-Key`
header. The displayed computer name must resolve from the client; otherwise
substitute the server's reachable LAN IP. Protect the clipboard and share the
key securely. **HTTP sends the key and data in plaintext:** use this only on a
trusted LAN or VPN. No client configuration is modified.

The installer must reserve `http://+:8765/` for the current TIA user's SID.
The existing firewall rule must remain restricted to Domain and Private
profiles and LocalSubnet; VPN clients outside that scope need an appropriately
secured network path. The launcher does not modify URL reservations or firewall
rules. The
installer's HTTP service may already occupy port 8765, in which case the
launcher cannot start another listener; check the log and stop the conflicting
service separately if appropriate. Health and root identity endpoints are
unauthenticated in the server; MCP requests require the key.

The notification icon opens the stdout/stderr log. Closing the log window
hides it; use the icon's Exit menu to stop the **direct MCP process only**.
The launcher never enumerates or kills descendants or TIA. The log shows
process output, not proof that the listener is ready. The log buffer is bounded
and may drop lines under load; the server also writes its own startup logs.

On normal exit, the temporary private runtime is deleted after the MCP
process exits. If the launcher crashes, or the process cannot be stopped,
the temporary runtime and its key may remain under `%LOCALAPPDATA%`; remove them
manually only after confirming that no process is using them. Logs can contain
operational details; treat them accordingly.
The separate persistent key store is not deleted on exit; deleting its key
rotates the credential on the next launch and requires updating all clients.
