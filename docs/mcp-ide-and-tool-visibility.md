---
summary: Configure MCP clients and control which TIA Portal tools are exposed to an agent.
kind: doc
when: Connecting an MCP client or reducing the visible tool surface.
env: none
---

# MCP client and tool visibility

## Local stdio clients

Local MCP clients on Windows should launch
`tools/tiaportal-mcp/tia_mcp_launcher.bat`. Use the example at
`cursor-mcp.example.json` as the starting point and replace
`<repository-root>` with the absolute checkout path.

## Remote OpenCode client

OpenCode on Linux should use the Windows host's HTTP endpoint instead of
launching a Windows process locally:

```jsonc
{
  "mcp": {
    "servers": {
      "tia-portal-engineering": {
        "type": "remote",
        "url": "http://<windows-lan-ip>:8765/mcp",
        "oauth": false,
        "protocol": "legacy"
      }
    }
  }
}
```

Unauthenticated network mode must only be enabled on a trusted LAN and should
be restricted with Windows Firewall rules. The endpoint exposes real project
write and PLC download operations.

## Reducing the tool surface

Prefer the server's lite profile or OpenCode permissions when an agent only
needs read-only project inspection. Tool visibility is not an authorization
boundary: the server must enforce safety and write policies independently.
