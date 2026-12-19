# -*- coding: utf-8 -*-
"""Comprueba de extremo a extremo la integración del almacenamiento de respuestas grandes.

Las pruebas unitarias sin conexión verifican la lógica de ExportStore, pero solo
un motor real y una respuesta que supere el umbral demuestran que se invoca la
envoltura. Compilar, registrar la herramienta y pasar las pruebas no basta.

Se reduce el umbral a 200 mediante TIA_MCP_MAX_RESPONSE_CHARS y se usa Bootstrap,
que funciona sin conexión. Se verifica el identificador, la reconstrucción por
páginas, la coincidencia del encabezado y el error ante un identificador falso.

No requiere TIA. Uso: python scripts/Smoke-ResponseParking.py [ruta del ejecutable]
Código de salida 0: integración correcta; distinto de 0: alguna comprobación falló.
"""
import json
import os
import pathlib
import subprocess
import sys

try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

ROOT = pathlib.Path(__file__).resolve().parents[1]
EXE = pathlib.Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else (
    ROOT / "runtime" / "v21" / "TiaMcpServer.exe")
LIMIT = 200
BIG_TOOL = "Bootstrap"          # Sin conexión; su salida supera siempre los 200 caracteres.


def rpc_session(env_extra):
    env = dict(os.environ)
    env["TIAMCP_NO_REDIRECT"] = "1"
    env["TIA_MCP_PROFILE"] = "full"
    env.update(env_extra)
    p = subprocess.Popen([str(EXE), "--logging", "0"],
                         stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                         text=True, encoding="utf-8", errors="replace", bufsize=1, env=env)
    seq = [0]

    def send(method, params=None, notify=False):
        msg = {"jsonrpc": "2.0", "method": method}
        if params is not None:
            msg["params"] = params
        if not notify:
            seq[0] += 1
            msg["id"] = seq[0]
        p.stdin.write(json.dumps(msg, ensure_ascii=False) + "\n")
        p.stdin.flush()
        if notify:
            return None
        while True:
            line = p.stdout.readline()
            if not line:
                raise SystemExit("el motor cerró la salida estándar:\n" + p.stderr.read())
            line = line.strip()
            if not line:
                continue
            try:
                d = json.loads(line)
            except json.JSONDecodeError:
                continue
            if d.get("id") == seq[0]:
                return d

    return p, send


def envelope(res):
    r = (res or {}).get("result", {})
    txt = "\n".join(b.get("text") or "" for b in r.get("content", []) if b.get("type") == "text")
    try:
        return json.loads(txt), r
    except Exception:
        return {"message": txt, "meta": {}}, r


def main():
    if not EXE.exists():
        print("[FALLO] no se encontró el motor:", EXE)
        return 1
    print("motor:", EXE, "| umbral:", LIMIT)

    failures = []
    p, send = rpc_session({"TIA_MCP_MAX_RESPONSE_CHARS": str(LIMIT)})
    try:
        send("initialize", {"protocolVersion": "2024-11-05", "capabilities": {},
                            "clientInfo": {"name": "parking-smoke", "version": "1"}})
        send("notifications/initialized", {}, notify=True)

        e, r = envelope(send("tools/call", {"name": BIG_TOOL, "arguments": {}}))
        m = e.get("meta") or {}
        if r.get("isError"):
            print("[FALLO] falló la llamada a %s" % BIG_TOOL)
            return 1
        if not m.get("truncated") or not m.get("exportId"):
            failures.append("El umbral es %d, pero la respuesta de %s no se almacenó (faltan truncated/exportId): la integración no funciona"
                            % (LIMIT, BIG_TOOL))
        else:
            ex, total, head = m["exportId"], m["totalLength"], e.get("message", "")
            print("  almacenada: %s totalLength=%s returned=%s" % (ex, total, m.get("returned")))
            if len(head) != LIMIT:
                failures.append("El fragmento inicial tiene %d caracteres, distinto del umbral %d" % (len(head), LIMIT))

            parts, pages, off, guard = [head], 1, m.get("nextOffset"), 0
            while off is not None and guard < 500:
                guard += 1
                e2, r2 = envelope(send("tools/call", {"name": "GetExport",
                                                      "arguments": {"exportId": ex, "offset": off, "length": LIMIT}}))
                if r2.get("isError"):
                    failures.append("Falló la paginación: %s" % (e2.get("message") or "")[:200]); break
                m2 = e2.get("meta") or {}
                parts.append(e2.get("message", ""))
                pages += 1
                if m2.get("eof"):
                    break
                nxt = m2.get("nextOffset")
                if nxt is None or nxt <= off:
                    failures.append("La paginación no avanza: offset=%s nextOffset=%s" % (off, nxt)); break
                off = nxt

            whole = "".join(parts)
            print("  paginación: %d páginas → %d caracteres (declarados: %s)" % (pages, len(whole), total))
            if len(whole) != total:
                failures.append("Los %d caracteres reconstruidos no coinciden con totalLength %s" % (len(whole), total))
            if not whole.startswith(head):
                failures.append("El resultado paginado no coincide con el fragmento inicial")
            if total > LIMIT and whole[-60:] in head:
                failures.append("El contenido final coincide con el inicial: puede que no se haya obtenido el resto")

        _, r3 = envelope(send("tools/call", {"name": "GetExport",
                                            "arguments": {"exportId": "totally-bogus", "offset": 0}}))
        if not r3.get("isError"):
            failures.append("El identificador falso no produjo un error (se esperaba isError=true), por lo que la exportación podría parecer vacía")
    finally:
        try:
            p.stdin.close()
        except Exception:
            pass
        p.terminate()

    for f in failures:
        print("[FALLO]", f)
    if failures:
        return 1
    print("[ correcto ] Al superar el umbral se devuelve un identificador y un fragmento; la paginación reconstruye la longitud y un identificador falso produce un error.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
