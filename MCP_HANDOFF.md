---
summary: Operative handoff for a Linux OpenCode agent using the read-only TIA V19 PLC package export
kind: doc
when: Before connecting an independent agent to the authorized TIA V19 MCP export endpoint
env: python
---

# MCP handoff: export PLC software for know-how analysis

**Status: LISTO PARA INTEGRACIÓN**, using the existing, separately configured V19 acceptance instance. Do not restart, replace, stop, or reconfigure any Windows MCP/TIA process as part of this handoff.

This document is for an independent Linux/OpenCode agent that needs to obtain an existing PLC program for later know-how analysis. It covers connection and file retrieval only. It does not authorize decrypting know-how-protected blocks, modifying PLC code, compiling the TIA project, connecting to a physical PLC, or downloading to hardware.

## 1. Version identity and evidence

| Artifact | Identity | Verification |
|---|---|---|
| Definitive source | Tag `v0.0.4`, commit `79459f75e6845307896993f75997d97f728d8a50` | Reproducible source snapshot in Git; V19 project targets assembly version `0.0.4`. |
| V19 executable used by the accepted integration run | Assembly `0.0.3.0`; SHA-256 `2f9b2c6b64aa96fe763d22818b9f610b88d666b8a86aa02387f6b220dfde1bfe`; 2,237,440 bytes | Persisted in the separate V19 acceptance build directory and still present as the running acceptance instance. Its source tree has the same SHA-256 for all 128 C# files as `v0.0.4`; the V19 project file also matches after normalizing only `<AssemblyVersion>0.0.3</AssemblyVersion>` to `0.0.4`. |
| Packaged V19 executable in `v0.0.4` | Assembly `0.0.4.0`; SHA-256 `ddc9f1284c78954aef39c74d7c785d272a400b4d52cd581c7ef7373bc25f3e00`; 2,237,440 bytes | Built from the `v0.0.4` source with .NET SDK 8.0.428; build completed with zero errors. This exact file was **not** swapped into the active acceptance service or replayed end-to-end. |

The functional acceptance therefore proves the V19 C# implementation in the `v0.0.4` source tree, but the executable that served the final test retained the earlier `0.0.3.0` assembly label. Do not misreport the packaged `0.0.4.0` executable as the exact file used in that integration run. The two builds have the same 128 C# source files; only the V19 assembly-version metadata differs in the project file. No existing service was replaced to remove this label discrepancy.

The final acceptance ZIP is identified without publishing its project-specific pathname:

- Size: **1,248,553 bytes**
- SHA-256: **`0f2895a33d8b1b3c4fa95a80490ea29760a32bee2a08061ab47993074641e49a`**

The final integration report is `ACCEPTANCE_REPORT.md`. It records the direct HTTPS test, 335 exported objects, per-object hashes, valid ZIP CRC, and the outstanding limits below.

## 2. Windows MCP instance: persistence and safe operation

Read-only inspection confirmed that the accepted V19 executable remains in its separate persistent acceptance build directory and that its process is still running. Its private HTTPS listener is on port `18779`; the host address, certificate location, API key, Windows account, and build path are intentionally omitted from this repository document. Obtain the actual URL and CA material from the authorized operator through a private channel.

The acceptance instance is separate from the pre-existing local MCP instances. **Do not stop or replace either the acceptance instance or any pre-existing process.** The OpenCode agent should use the existing HTTPS endpoint, not install another copy.

If a future operator must recreate an isolated test instance, first obtain explicit authorization and use a new versioned directory. Copy the complete V19 runtime/output directory (not only the EXE), verify its EXE SHA-256 against the selected build above, and keep a private `appsettings.json` adjacent to the executable. Never put the API key in command-line arguments or a tracked file. An illustrative private file is:

```json
{
  "tia": { "majorVersion": 19 },
  "mcp": {
    "transport": "http",
    "httpPrefix": "https://<authorized-bind-host>:<approved-port>/",
    "httpApiKey": "<inject-from-secret-store; never commit>"
  }
}
```

The `transport` value is MCP's HTTP transport; the prefix itself must be HTTPS for any non-loopback listener. The server refuses non-loopback HTTP or a non-loopback listener without an API key. Configure and verify the HTTPS certificate binding, host name/SAN, firewall scope, URL reservation, and config-file ACL with the Windows administrator before starting any new listener. Do not change global firewall policy or ports to make the test work.

For an authorized start of a **new isolated instance only**, with its private settings already provisioned:

```powershell
$env:TIA_MCP_EXPORT_DIRECTORY = '<private, ACL-restricted export directory>'
& '<isolated-v19-directory>\TiaMcpServer.exe' `
  --tia-major-version 19 --transport http `
  --http-prefix 'https://<authorized-bind-host>:<approved-port>/'
```

The server reads `appsettings.json` from the executable directory. `TIA_MCP_EXPORT_DIRECTORY` is optional, but setting a private persistent directory avoids relying on the Windows temp directory. Generated package registrations are process-local and expire after 24 hours; download immediately. A restart invalidates outstanding package IDs. The server removes expired archives when it purges expired package registrations.

## 3. OpenCode V2 configuration on Linux

Use the approved URL and key from the private handoff; do not put either literal into Git. Set `TIA_MCP_URL` to the complete HTTPS MCP endpoint ending in `/mcp`, and inject `TIA_MCP_API_KEY` into the OpenCode process environment from the approved secret store. The config below is a project or user-local example; it is not an instruction to overwrite an existing OpenCode config.

```jsonc
{
  "$schema": "https://opencode.ai/config.json",
  "mcp": {
    "servers": {
      "tia-v19-export": {
        "type": "remote",
        "url": "{env:TIA_MCP_URL}",
        "oauth": false,
        "headers": {
          "Authorization": "Bearer {env:TIA_MCP_API_KEY}"
        },
        "codemode": false
      }
    }
  }
}
```

`codemode: false` exposes the MCP tools directly. After the private values are provisioned, verify with `opencode mcp list`; the server must report connected before using it. Do not paste the key into chat, a command argument, the JSON file, or logs.

TLS verification must remain enabled. Prefer installing the authorized CA into the Linux trust store. For OpenCode's current Rust CLI, `SSL_CERT_FILE` may point to a CA bundle; use the documented trust mechanism for the exact OpenCode build if it differs. The export client accepts the same private CA as a PEM file through `--ca-cert`. Never disable certificate validation or accept a certificate whose hostname/SAN does not match the endpoint.

## 4. Select the PLC and download the ZIP

1. Connect only to the authorized V19 MCP endpoint. Start with `Bootstrap` and follow its read-only recommended next step. Use `GetProjectTree` to discover the actual PLC software path; do not guess `softwarePath`.
2. Select the desired PLC software path exactly as returned by the tree. The accepted example exported 335 objects from one PLC software, but its project-specific path is deliberately not included here.
3. Run the downloader from the repository root. Choose a durable Linux output path with sufficient free space. Use the private CA PEM when it is not already trusted:

```bash
python3 scripts/download-tia-project-export.py \
  --server "$TIA_MCP_URL" \
  --software-path "$PLC_SOFTWARE_PATH" \
  --output "$HOME/Projects/plc/exports/<chosen-name>.zip" \
  --api-key-stdin \
  --ca-cert "$TIA_MCP_CA_CERT" \
  < <(python3 "$HOME/.config/opencode/skills/key-manager/key-manager.py" get "$TIA_MCP_KEY_ENTRY")
```

Set `TIA_MCP_KEY_ENTRY` to the exact authorized Key Manager entry name obtained privately; do not guess among credentials for the same host. Omit `--ca-cert` only when the issuing CA is already trusted by the Linux runtime. For a public CA, the default verified trust store is used.

The downloader performs MCP initialize/notification, calls `ExportProjectPackage`, then streams the binary ZIP directly from the returned opaque package ID. It verifies the byte count, SHA-256 and ZIP CRC before atomically moving the temporary file to `--output`. It rejects invalid IDs, unexpected download paths, hash/size mismatches, corrupt ZIPs, and non-loopback HTTP before making a request. Plain HTTP is permitted only for loopback testing. HTTPS certificate verification is not disabled; redirects are not followed.

For OpenCode tool use, the agent can call `ExportProjectPackage` directly after discovering the exact `softwarePath`; the returned `packageId`, `downloadPath`, `size`, and `sha256` describe the download. Prefer the Python client for durable file retrieval so XML/Base64/ZIP bytes do not pass through model context.

## 5. ZIP layout and manifest contract

The ZIP uses UTF-8 paths and contains:

```text
manifest.json
objects/<object-type>/<index>-<safe-identity>.json
content/blocks/<safe-name>-<hash-prefix>.xml
content/types/<safe-name>-<hash-prefix>.xml
content/tag-tables/<safe-name>-<hash-prefix>.xml
```

`content/` holds native TIA/SimaticML XML. Identical XML is deduplicated by SHA-256; each object's manifest entry points to its `File`. Object names are sanitized for file paths; the original identity and TIA path remain in manifest data.

`manifest.json` is the package index. It includes:

- `format` (`tia-mcp-plc-export-v1`) and `createdUtc`;
- project metadata, `softwarePath`, software name/description, and project hierarchy;
- `objects`: the per-object records also written under `objects/`;
- `counts`: total, exported, partial, failed, unsupported, and unique-file counts.

Each individual object manifest records `Identity`, `Path`, `Type`, `Language`, `KnowHowProtected`, `Status`, `File`, `Size`, `Sha256`, `Error`, `CrossReferencesAvailable`, and `CrossReferences` (PascalCase in these per-object JSON files). Global manifest object fields are camelCase. Status is `exported`, `partial`, `failed`, or `unsupported`; a cross-reference error makes an otherwise exported block/type partial but does not stop the rest of the batch.

The package exports native XML for PLC blocks (including OB, FB, FC and DB/instance DB), PLC user types/`PlcStruct`, and PLC tag tables. On V19, external-source objects are recorded as unsupported; this operation does not import SCL or `.s7dcl` documents. Cross-reference collection defaults on and is available for blocks and PLC types; use `--without-cross-references` to skip it. The final acceptance observed 5 OB, 54 FB, 12 FC, 83 DB, 173 `PlcStruct`, and 8 tag tables.

The archive contains project and object names, project paths, native XML, and reference information. Treat it as sensitive engineering data: keep it in approved local storage and do not publish or attach it to public issues. `KnowHowProtected` is metadata only; this handoff provides no decryption or protection-removal workflow.

## 6. Transport/security boundary

The accepted export and download were Linux-to-Windows direct HTTPS requests; SSH, SCP/SFTP, network shares, and Windows user credentials were not used by the export/download flow. SSH was used only for prior maintenance/build verification and is not part of this procedure.

The current Python client now refuses every non-loopback `http://` URL before it reads or attaches an API key. Remote access therefore requires `https://`; TLS certificate validation remains on by default and can use the provided CA PEM. The server also requires HTTPS plus a configured key on non-loopback binds. Do not weaken either check.

## 7. Independent follow-up work (not a blocker for read-only extraction)

- Run the full MCP regression suite and reconcile the acceptance `tools/list` count (229 observed on the V19 acceptance process) with the release inventory (234 total across versions; the documented V19 count is 228).
- Test recursion/coverage for grouped PLC tag tables; the accepted sample had eight tables but did not prove grouped-table behavior.
- Re-test the exact packaged V19 `0.0.4.0` executable in a new authorized isolated slot. Do not replace the currently running acceptance service to do so.
- Compare the final `.ap19` file hash when TIA releases its lock; no project writes, compile, online access, or hardware download are permitted for this handoff.
- Complete fresh-machine installer, URL reservation, firewall, and certificate-binding regression separately from the export feature.
- Resolve the build warnings (including the reported YamlDotNet advisory and MSBuild intermediate-path warning) in a separate dependency/build task.

Do not implement or modify a know-how extraction skill here. The receiving agent owns that separate work and must ask for the password before any authorized operation involving know-how-protected blocks.
