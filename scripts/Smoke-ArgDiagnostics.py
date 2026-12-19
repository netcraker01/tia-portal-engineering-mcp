# -*- coding: utf-8 -*-
"""Comprueba de extremo a extremo la integración del diagnóstico de argumentos.

No requiere TIA. Las pruebas sin conexión verifican la lógica de ArgDiagnostics,
pero solo una llamada real con argumentos incorrectos demuestra que se ejecuta.

Se comprueba que se rechacen nombres incorrectos, argumentos obligatorios ausentes
y argumentos inesperados en herramientas sin parámetros. También se comprueba que
las llamadas válidas, con o sin parámetros, no se rechacen.

Uso: python scripts/Smoke-ArgDiagnostics.py [ruta del ejecutable]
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

NO_ARG_TOOL = "GetState"          # Sin parámetros: comprobar ambos sentidos.
SAFE_TOOL = "ListExports"         # Parámetros opcionales y operación en memoria.


def session():
    env = dict(os.environ)
    env["TIAMCP_NO_REDIRECT"] = "1"
    env["TIA_MCP_PROFILE"] = "full"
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


def text_of(res):
    r = (res or {}).get("result", {})
    return ("\n".join(b.get("text") or "" for b in r.get("content", []) if b.get("type") == "text"),
            bool(r.get("isError")))


def main():
    if not EXE.exists():
        print("[FALLO] no se encontró el motor:", EXE)
        return 1
    print("motor:", EXE)

    failures = []
    p, send = session()
    try:
        send("initialize", {"protocolVersion": "2024-11-05", "capabilities": {},
                            "clientInfo": {"name": "argdiag-smoke", "version": "1"}})
        send("notifications/initialized", {}, notify=True)

        # Elegir una herramienta con parámetros obligatorios del esquema real.
        tools = send("tools/list", {}).get("result", {}).get("tools", [])
        required_tool, required_names = None, []
        for t in tools:
            req = (t.get("inputSchema") or {}).get("required") or []
            props = (t.get("inputSchema") or {}).get("properties") or {}
            if req and props:
                required_tool, required_names = t["name"], list(req)
                break
        print("  herramienta con parámetros obligatorios del esquema: %s required=%s" % (required_tool, required_names))

        # ① Nombre de parámetro incorrecto.
        txt, err = text_of(send("tools/call", {"name": SAFE_TOOL,
                                               "arguments": {"limitt": 5}}))
        print("① %s(limitt=5) isError=%s" % (SAFE_TOOL, err))
        print("   mensaje: %s" % txt[:220].replace("\n", " "))
        if not err:
            failures.append("No se rechazó el nombre de parámetro incorrecto")
        if "SILENTLY IGNORED" not in txt:
            failures.append("No se indicó que el parámetro se ignoraría silenciosamente")
        if "Expected signature" not in txt:
            failures.append("No se indicó la firma correcta")
        if "Did you mean" not in txt or "limitt -> limit" not in txt:
            failures.append("No se sugirió la corrección del nombre (limitt -> limit)")
        if "nothing was executed" not in txt:
            failures.append("No se garantizó que no se hubiera ejecutado nada")

        # ② Falta un parámetro obligatorio de una herramienta del esquema real.
        if required_tool:
            txt2, err2 = text_of(send("tools/call", {"name": required_tool, "arguments": {}}))
            print("② %s() isError=%s" % (required_tool, err2))
            print("   mensaje: %s" % txt2[:220].replace("\n", " "))
            if not err2:
                failures.append("%s no rechazó la ausencia de parámetros obligatorios" % required_tool)
            if "missing required" not in txt2:
                failures.append("No se indicó que faltaban parámetros obligatorios")
            if required_names and not any(n in txt2 for n in required_names):
                failures.append("No se identificó el parámetro obligatorio ausente (%s)" % required_names)
        else:
            failures.append("tools/list no contiene herramientas con required; no se puede comprobar ese caso")

        # ③ Rechazar argumentos inesperados para una herramienta sin parámetros.
        txt3, err3 = text_of(send("tools/call", {"name": NO_ARG_TOOL,
                                                 "arguments": {"whatever": 1}}))
        print("③ %s(whatever=1) isError=%s" % (NO_ARG_TOOL, err3))
        print("   mensaje: %s" % txt3[:220].replace("\n", " "))
        if not err3:
            failures.append("%s no rechazó argumentos inesperados pese a no aceptar parámetros" % NO_ARG_TOOL)
        if "takes no arguments" not in txt3:
            failures.append("El error de la herramienta sin parámetros no incluyó 'takes no arguments'")

        # ④ Una llamada válida no debe rechazarse.
        txt4, err4 = text_of(send("tools/call", {"name": SAFE_TOOL, "arguments": {"limit": 5}}))
        print("④ %s(limit=5) isError=%s (se espera False)" % (SAFE_TOOL, err4))
        if err4:
            failures.append("Se rechazó una llamada válida: %s" % txt4[:200])

        # ⑤ Una llamada válida sin parámetros no debe rechazarse.
        txt5, err5 = text_of(send("tools/call", {"name": NO_ARG_TOOL, "arguments": {}}))
        print("⑤ %s() isError=%s (se espera False)" % (NO_ARG_TOOL, err5))
        if err5:
            failures.append("Se rechazó una llamada válida sin parámetros: %s" % txt5[:200])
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
    print("[ correcto ] El diagnóstico rechaza argumentos incorrectos o ausentes y explica por qué; las llamadas válidas no se ven afectadas.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
