#!/usr/bin/env python3
# SUMMARY: Verifica el handshake MCP y la descarga autenticada del cliente de exportación
# WHEN: Al cambiar el cliente Python de paquetes TIA o su protocolo HTTP
# ENV: python

import hashlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import urllib.error
import urllib.request
import zipfile


def make_package():
    stream = io.BytesIO()
    with zipfile.ZipFile(stream, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        archive.writestr("manifest.json", '{"objects":[]}')
        archive.writestr("content/test.xml", "<Document />")
    return stream.getvalue()


PACKAGE = make_package()
PACKAGE_ID = "0123456789abcdef0123456789abcdef"
MODE = "success"


class Handler(BaseHTTPRequestHandler):
    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers.get("Content-Length", "0"))))
        if self.headers.get("Authorization") != "Bearer local-test-key":
            self.send_error(401)
            return
        if body.get("method") == "initialize":
            result = {"protocolVersion": "2025-03-26"}
        elif body.get("method") == "notifications/initialized":
            self.send_response(202)
            self.send_header("Mcp-Session-Id", "test-session")
            self.end_headers()
            return
        elif body.get("method") == "tools/call":
            args = body["params"]["arguments"]
            include_xrefs = MODE != "without-xrefs"
            if args != {"softwarePath": "PLC_1", "includeCrossReferences": include_xrefs}:
                self.send_error(400)
                return
            expected_hash = hashlib.sha256(PACKAGE).hexdigest()
            expected_size = len(PACKAGE)
            if MODE == "corrupt-zip":
                expected_hash = hashlib.sha256(b"not-a-zip").hexdigest()
                expected_size = len(b"not-a-zip")
            elif MODE == "wrong-hash":
                expected_hash = "0" * 64
            elif MODE == "incomplete":
                expected_size += 1
            result = {"structuredContent": {"meta": {
                "packageId": PACKAGE_ID,
                "downloadPath": "/mcp/files/" + PACKAGE_ID,
                "sha256": expected_hash,
                "size": expected_size,
                "success": MODE not in {"incomplete", "corrupt-zip", "missing-package"},
            }}}
        else:
            self.send_error(404)
            return
        payload = json.dumps({"jsonrpc": "2.0", "id": body.get("id"), "result": result}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Mcp-Session-Id", "test-session")
        self.send_header("Content-Length", str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)

    def do_GET(self):
        if self.path != "/mcp/files/" + PACKAGE_ID:
            self.send_error(404)
            return
        if self.headers.get("Authorization") != "Bearer local-test-key":
            self.send_error(401)
            return
        if MODE == "missing-package":
            self.send_error(404)
            return
        payload = b"not-a-zip" if MODE == "corrupt-zip" else PACKAGE
        self.send_response(200)
        self.send_header("Content-Type", "application/zip")
        self.send_header("Content-Length", str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)

    def log_message(self, *_):
        pass


def main():
    global MODE
    server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    try:
        script = Path(__file__).with_name("download-tia-project-export.py")
        with tempfile.TemporaryDirectory() as temp:
            for mode in ("success", "wrong-hash", "incomplete", "corrupt-zip", "missing-package"):
                MODE = mode
                output = Path(temp) / f"{mode}.zip"
                env = dict(os.environ, TIA_MCP_API_KEY="local-test-key")
                args = [sys.executable, str(script), "--server", f"http://127.0.0.1:{server.server_port}",
                        "--software-path", "PLC_1", "--output", str(output)]
                if mode == "without-xrefs":
                    args.append("--without-cross-references")
                input_key = None
                if mode == "success":
                    args.append("--api-key-stdin")
                    input_key = "local-test-key\n"
                result = subprocess.run(args, env=env, input=input_key, capture_output=True, text=True, timeout=30)
                if mode == "success":
                    if result.returncode:
                        raise RuntimeError(result.stderr or result.stdout)
                    actual = output.read_bytes()
                    assert actual == PACKAGE
                    assert hashlib.sha256(actual).hexdigest() == hashlib.sha256(PACKAGE).hexdigest()
                    assert not output.with_name("." + output.name + ".part").exists()
                else:
                    assert result.returncode != 0, f"{mode} unexpectedly succeeded"
                    assert not output.exists(), f"{mode} left a destination file behind"
                    assert not list(Path(temp).glob(f".{output.name}.*.part"))
            MODE = "success"
            url = f"http://127.0.0.1:{server.server_port}/mcp/files/" + "f" * 32
            try:
                urllib.request.urlopen(url, timeout=5)
                raise AssertionError("unknown package ID unexpectedly succeeded")
            except urllib.error.HTTPError as exc:
                assert exc.code == 404
            remote_http = subprocess.run(
                [
                    sys.executable, str(script), "--server", "http://example.invalid:18779",
                    "--software-path", "PLC_1", "--output", str(Path(temp) / "must-not-exist.zip"),
                ],
                env=dict(os.environ, TIA_MCP_API_KEY="local-test-key"),
                capture_output=True, text=True, timeout=10,
            )
            assert remote_http.returncode != 0
            assert "HTTPS is required for non-loopback" in remote_http.stderr
            assert not (Path(temp) / "must-not-exist.zip").exists()
        print(
            "PASS: authenticated ZIP download; remote HTTP rejected; "
            "wrong hash/size, corrupt ZIP, and missing package rejected"
        )
    finally:
        server.shutdown()
        server.server_close()
        thread.join(timeout=5)


if __name__ == "__main__":
    main()
