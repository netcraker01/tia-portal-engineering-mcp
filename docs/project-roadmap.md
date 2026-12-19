---
summary: Project identity, scope, architecture, and phased plan for TIA Portal V19 support.
kind: doc
when: Planning implementation, deployment, or verification of this project.
env: none
---

# TIA Portal Engineering MCP — Project Roadmap

## Project identity

- **Display name:** TIA Portal Engineering MCP
- **Repository:** `netcraker01/tia-portal-engineering-mcp`
- **Initial basis:** `1748477582/tia-portal-openness-mcp`
- **License basis:** MIT; retain the upstream license and copyright notice.

## Goal

Build a maintained MCP server that drives Siemens TIA Portal through Openness,
with TIA Portal V19 as the first supported target and OpenCode as the primary
client.

The first release must support this deployment topology:

```text
OpenCode on Linux
        │
        │ MCP Streamable HTTP over the trusted LAN
        ▼
Windows host (TIA Portal V19 + Openness)
        │
        ▼
TIA Portal V19
```

## Current baseline

V19 support is implemented as a version-specific .NET Framework build. The
Windows V19 host has compiled and loaded the build successfully. The upstream
code uses version-specific builds because Siemens Openness assemblies are bound
to a TIA Portal major version.

## Delivery phases

1. **Environment**
   - Install the .NET SDK, .NET Framework targeting pack, Git, and Python on
     the Windows build host.
   - Verify TIA Portal V19, Openness, and membership in the
     `Siemens TIA Openness` group.

2. **V19 build**
   - Add `TiaMcpServer.V19.csproj`.
   - Reference Siemens Openness V19.
   - Add the V19 runtime output and version-aware launcher support.
   - Audit APIs currently guarded as V20+ and produce a V19 capability matrix.
   - V19 compile-time exclusions: SIMATIC SD document import, Version Control
     mapped objects, and hardware `CommunicationConnections`.

3. **Remote transport**
   - Run the MCP server on the Windows host.
   - Expose the `/mcp` endpoint on the Windows LAN address.
   - Support unauthenticated access only when explicitly enabled and protected
     by a trusted network and Windows Firewall rules.

4. **Verification**
   - Run offline checks on Linux and Windows.
    - Run the V19 build and its managed test project on the Windows host.
   - Validate read-only project operations before enabling writes.
   - Test the remote MCP handshake and tool calls from OpenCode on Linux.

5. **Documentation**
   - Document Windows prerequisites and build steps.
   - Document SSH-assisted deployment.
   - Document OpenCode remote configuration.
   - Document backup, write safety, network exposure, and rollback.

## Safety boundary

This MCP can modify engineering projects and may download software to PLCs.
No write operation should be tested against a production project. Every
write-path change must include a backup and a real verification step.
