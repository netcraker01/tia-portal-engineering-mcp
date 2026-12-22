#!/usr/bin/env python3
# SUMMARY: Exporta un software PLC por MCP y descarga el ZIP autenticado directamente a Linux
# WHEN: Cuando un cliente Linux necesite guardar un paquete PLC sin pasar sus bytes por el modelo
# ENV: python
"""Call ExportProjectPackage over MCP HTTP and stream its ZIP directly to local disk."""

import argparse
import hashlib
import ipaddress
import json
import os
from pathlib import Path
import re
import ssl
import sys
import tempfile
import urllib.error
import urllib.parse
import urllib.request
import zipfile


PROTOCOL_VERSION = "2025-03-26"


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, new_url):
        return None


def validate_server_url(server):
    try:
        parsed = urllib.parse.urlsplit(server)
        hostname = parsed.hostname
        # Accessing .port also rejects malformed port values early.
        _ = parsed.port
    except ValueError as exc:
        raise RuntimeError(f"Invalid MCP server URL: {exc}") from exc
    if parsed.scheme not in {"http", "https"} or not hostname:
        raise RuntimeError("MCP server URL must be an absolute HTTP or HTTPS URL.")
    if parsed.username is not None or parsed.password is not None:
        raise RuntimeError("Do not put credentials in the MCP server URL.")
    if parsed.query or parsed.fragment:
        raise RuntimeError("MCP server URL must not contain a query or fragment.")
    if parsed.scheme == "http":
        try:
            loopback = hostname.lower() == "localhost" or ipaddress.ip_address(hostname).is_loopback
        except ValueError:
            loopback = False
        if not loopback:
            raise RuntimeError(
                "HTTPS is required for non-loopback MCP servers; refusing to send credentials over HTTP."
            )


def request_json(url, payload, headers, timeout, opener):
    body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
    req = urllib.request.Request(
        url,
        data=body,
        headers={**headers, "Content-Type": "application/json", "Accept": "application/json"},
        method="POST",
    )
    with opener.open(req, timeout=timeout) as response:
        return json.loads(response.read().decode("utf-8")), response.headers


def request_notification(url, payload, headers, timeout, opener):
    body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
    req = urllib.request.Request(
        url,
        data=body,
        headers={**headers, "Content-Type": "application/json", "Accept": "application/json"},
        method="POST",
    )
    with opener.open(req, timeout=timeout) as response:
        response.read()


def find_value(value, key):
    if isinstance(value, dict):
        for name, child in value.items():
            if name.lower() == key.lower() and child is not None:
                return child
        for child in value.values():
            found = find_value(child, key)
            if found is not None:
                return found
    elif isinstance(value, list):
        for child in value:
            found = find_value(child, key)
            if found is not None:
                return found
    elif isinstance(value, str) and value.lstrip().startswith("{"):
        try:
            return find_value(json.loads(value), key)
        except json.JSONDecodeError:
            return None
    return None


def rpc(server, method, params, headers, session_id, request_id, timeout, opener):
    rpc_headers = dict(headers)
    rpc_headers["MCP-Protocol-Version"] = PROTOCOL_VERSION
    if session_id:
        rpc_headers["Mcp-Session-Id"] = session_id
    payload = {"jsonrpc": "2.0", "id": request_id, "method": method, "params": params}
    result, response_headers = request_json(server, payload, rpc_headers, timeout, opener)
    if "error" in result:
        raise RuntimeError(f"MCP {method} failed: {result['error']}")
    return result, response_headers.get("Mcp-Session-Id", session_id)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--server", required=True,
        help="MCP base URL; remote servers must use HTTPS (HTTP is allowed only on loopback)",
    )
    parser.add_argument("--software-path", required=True, help="PLC software path returned by GetProjectTree")
    parser.add_argument("--output", required=True, type=Path, help="Local ZIP destination")
    parser.add_argument("--api-key-env", default="TIA_MCP_API_KEY", help="Environment variable holding the HTTP API key")
    parser.add_argument("--api-key-stdin", action="store_true", help="Read the HTTP API key from stdin without placing it in args or environment")
    parser.add_argument("--ca-cert", type=Path, help="Optional PEM CA/server certificate for private HTTPS endpoints")
    parser.add_argument("--without-cross-references", action="store_true", help="Skip cross-reference collection")
    parser.add_argument("--timeout", type=int, default=300)
    args = parser.parse_args()

    server = args.server.rstrip("/")
    if not server.endswith("/mcp"):
        server += "/mcp"
    validate_server_url(server)
    headers = {}
    tls_context = ssl.create_default_context(cafile=str(args.ca_cert) if args.ca_cert else None)
    opener = urllib.request.build_opener(NoRedirect, urllib.request.HTTPSHandler(context=tls_context))
    if args.api_key_stdin:
        api_key = sys.stdin.read().strip()
        if not api_key:
            raise RuntimeError("No API key was provided on stdin.")
    else:
        api_key = os.environ.get(args.api_key_env)
    if api_key:
        headers["Authorization"] = "Bearer " + api_key

    init, session = rpc(server, "initialize", {
        "protocolVersion": PROTOCOL_VERSION,
        "capabilities": {},
        "clientInfo": {"name": "tia-project-export-client", "version": "1.0"},
    }, headers, None, 1, args.timeout, opener)
    negotiated = find_value(init, "protocolVersion")
    if negotiated:
        headers["MCP-Protocol-Version"] = negotiated
    notif_headers = dict(headers)
    if session:
        notif_headers["Mcp-Session-Id"] = session
    request_notification(server, {"jsonrpc": "2.0", "method": "notifications/initialized"},
                         notif_headers, args.timeout, opener)

    result, session = rpc(server, "tools/call", {
        "name": "ExportProjectPackage",
        "arguments": {
            "softwarePath": args.software_path,
            "includeCrossReferences": not args.without_cross_references,
        },
    }, headers, session, 2, args.timeout, opener)
    package_id = find_value(result, "packageId")
    download_path = find_value(result, "downloadPath")
    expected_hash = find_value(result, "sha256")
    expected_size = find_value(result, "size")
    if not package_id or not download_path or not expected_hash or not expected_size:
        raise RuntimeError("ExportProjectPackage did not return packageId/downloadPath/sha256/size.")
    if not isinstance(package_id, str) or not re.fullmatch(r"[0-9a-fA-F]{32}", package_id):
        raise RuntimeError("Server returned an invalid package identifier.")
    if download_path != "/mcp/files/" + package_id:
        raise RuntimeError("Server returned an unexpected download path.")

    base = urllib.parse.urlsplit(server)
    download_url = urllib.parse.urlunsplit((base.scheme, base.netloc, download_path, "", ""))
    args.output.parent.mkdir(parents=True, exist_ok=True)
    temporary = None
    get_headers = dict(headers)
    get_headers["Accept"] = "application/zip"
    req = urllib.request.Request(download_url, headers=get_headers, method="GET")
    digest = hashlib.sha256()
    received = 0
    try:
        with opener.open(req, timeout=args.timeout) as response:
            handle = tempfile.NamedTemporaryFile(
                mode="wb", prefix="." + args.output.name + ".", suffix=".part",
                dir=str(args.output.parent), delete=False,
            )
            temporary = Path(handle.name)
            with handle as target:
                while True:
                    chunk = response.read(1024 * 1024)
                    if not chunk:
                        break
                    target.write(chunk)
                    digest.update(chunk)
                    received += len(chunk)
        if received != int(expected_size) or digest.hexdigest().lower() != str(expected_hash).lower():
            raise RuntimeError(
                f"Integrity check failed: received {received} bytes / {digest.hexdigest()}, "
                f"expected {expected_size} bytes / {expected_hash}."
            )
        try:
            with zipfile.ZipFile(temporary) as package:
                corrupt_member = package.testzip()
        except (OSError, zipfile.BadZipFile) as exc:
            raise RuntimeError(f"Downloaded package is not a readable ZIP: {exc}") from exc
        if corrupt_member is not None:
            raise RuntimeError(f"Downloaded ZIP failed CRC validation at {corrupt_member}.")
        os.replace(temporary, args.output)
    except Exception:
        if temporary is not None:
            try:
                temporary.unlink()
            except FileNotFoundError:
                pass
        raise

    print(f"Saved {received} bytes to {args.output} (SHA-256 {digest.hexdigest()})")
    if find_value(result, "success") is False:
        raise RuntimeError(
            "The ZIP was saved, but ExportProjectPackage reported incomplete results; "
            f"inspect manifest.json in {args.output}."
        )


if __name__ == "__main__":
    try:
        main()
    except (OSError, RuntimeError, urllib.error.URLError, json.JSONDecodeError) as exc:
        print(f"Export download failed: {exc}", file=sys.stderr)
        sys.exit(1)
