# -*- coding: utf-8 -*-
"""Prueba de humo en equipo real de ConnectIsolated: **ejecútala solo de forma manual en local; nunca la incluyas en CI**.

⚠️ **Lanza de verdad un proceso de TIA Portal**, por lo que solo es apta para equipos con TIA
   instalado y debe ejecutarla una persona de forma explícita. Los runners de CI no tienen TIA
   ni necesitan esta comprobación (verifica la **propiedad de seguridad** del "aislamiento",
   no la corrección de la compilación).

Verifica cuatro cosas:
  1. ConnectIsolated puede iniciar una instancia **nueva** y devuelve éxito;
  2. **Ningún PID de los procesos TIA preexistentes del usuario cambia** (la aserción de
     seguridad más importante);
  3. La nueva instancia es realmente nuestra (aparece en la diferencia de conjuntos de PID);
  4. Tras Disconnect **solo se libera nuestra propia instancia**; la del usuario sigue activa.

Disciplina de seguridad (este script la cumple; cúmplela también tú): instantánea antes de la
prueba → diferencia de conjuntos después → **terminar solo los PID que hemos lanzado nosotros**.
Uso: python scripts/Smoke-ConnectIsolated.py [ruta del exe]
     (por defecto el exe es el de bin-v20; los usuarios de V18 deben indicar el de bin-v18)
"""
import json
import os
import pathlib
import subprocess
import sys
import threading
import time

try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

ROOT = pathlib.Path(__file__).resolve().parents[1]
EXE = pathlib.Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else (
    ROOT / "tools" / "tiaportal-mcp" / "src" / "TiaMcpServer" / "bin-v20" / "Release" / "net48" / "TiaMcpServer.exe")
WATCHDOG_SEC = 420


def pids_of(name):
    ps = ("Get-Process -Name %s -ErrorAction SilentlyContinue | "
          "Select-Object -ExpandProperty Id" % name)
    out = subprocess.run(["powershell", "-NoProfile", "-Command", ps],
                         capture_output=True, text=True).stdout
    return set(int(x) for x in out.split() if x.strip().isdigit())


def snapshot():
    return pids_of("Siemens.Automation.Portal"), pids_of("TiaMcpServer")


def main():
    if not EXE.exists():
        print("[FAIL] engine not found:", EXE)
        print("       Compila primero la versión correspondiente (bin-v20 / bin-v18) o indica el exe como argumento.")
        return 1

    before_portal, before_mcp = snapshot()
    print("engine:", EXE)
    print("Instantánea previa a la prueba: TIA=%s  TiaMcpServer=%s" % (sorted(before_portal), sorted(before_mcp)))

    env = dict(os.environ)
    env["TIAMCP_NO_REDIRECT"] = "1"
    env["TIA_MCP_PROFILE"] = "full"
    p = subprocess.Popen([str(EXE), "--logging", "0"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                         stderr=subprocess.PIPE, text=True, encoding="utf-8", errors="replace",
                         bufsize=1, env=env)

    def watchdog():
        if p.poll() is None:
            print("!! Tiempo de espera del watchdog agotado (%ds); se fuerza el cierre del motor" % WATCHDOG_SEC)
            try:
                p.kill()
            except Exception:
                pass

    timer = threading.Timer(WATCHDOG_SEC, watchdog)
    timer.start()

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
                raise SystemExit("El motor cerró stdout:\n" + p.stderr.read())
            line = line.strip()
            if not line:
                continue
            try:
                d = json.loads(line)
            except json.JSONDecodeError:
                continue
            if d.get("id") == seq[0]:
                return d

    def text_of(res):
        r = (res or {}).get("result", {})
        return ("\n".join(b.get("text") or "" for b in r.get("content", []) if b.get("type") == "text"),
                bool(r.get("isError")))

    def call_failed(res, text, is_error):
        # Algunos hosts MCP normalizan las excepciones de herramientas en un
        # sobre JSON-RPC exitoso cuyo texto empieza con "An error occurred invoking".
        # No dejes que esa forma convierta una smoke real fallida en un PASS falso.
        return (is_error
                or bool((res or {}).get("error"))
                or "An error occurred invoking" in text)

    ok = True
    ours = set()
    try:
        send("initialize", {"protocolVersion": "2024-11-05", "capabilities": {},
                            "clientInfo": {"name": "isolated-smoke", "version": "1"}})
        send("notifications/initialized", {}, notify=True)

        print("\n① Llamando a ConnectIsolated (puede esperar al arranque en frío de TIA, hasta %ds)…" % WATCHDOG_SEC)
        t0 = time.time()
        connect_response = send("tools/call", {"name": "ConnectIsolated", "arguments": {}})
        txt, err = text_of(connect_response)
        print("   Duración %.1fs  isError=%s" % (time.time() - t0, err))
        print("   Respuesta: %s" % txt[:300].replace("\n", " "))

        after_portal, _ = snapshot()
        ours = after_portal - before_portal
        print("\n② Diferencia de conjuntos: nuevos procesos TIA = %s" % sorted(ours))
        print("   ¿Siguen activos todos los PID de TIA preexistentes del usuario?: %s" % before_portal.issubset(after_portal))
        if not before_portal.issubset(after_portal):
            print("   !! Los procesos del usuario han cambiado: se detiene de inmediato")
            ok = False
        if call_failed(connect_response, txt, err):
            print("   !! ConnectIsolated ha devuelto un error")
            ok = False
        if not ours:
            print("   !! No se observó ninguna instancia nueva: no se puede demostrar que el «aislamiento» funcione")
            ok = False

        if ok:
            state_response = send("tools/call", {"name": "GetState", "arguments": {}})
            txt2, err2 = text_of(state_response)
            print("\n③ GetState: isError=%s  %s" % (err2, txt2[:200].replace("\n", " ")))
            if call_failed(state_response, txt2, err2):
                print("   !! GetState ha devuelto un error")
                ok = False

            print("\n④ Llamando a Disconnect (debería liberar solo nuestra propia instancia)…")
            disconnect_response = send("tools/call", {"name": "Disconnect", "arguments": {}})
            txt3, err3 = text_of(disconnect_response)
            print("   isError=%s  Respuesta: %s" % (err3, txt3[:160].replace("\n", " ")))
            if call_failed(disconnect_response, txt3, err3):
                print("   !! Disconnect ha devuelto un error")
                ok = False

            gone = False
            for _ in range(30):
                time.sleep(2)
                if not (ours & snapshot()[0]):
                    gone = True
                    break
            now_portal, _ = snapshot()
            print("\n⑤ Instancia propia desaparecida=%s; ¿siguen activos todos los PID de TIA preexistentes del usuario?: %s"
                  % (gone, before_portal.issubset(now_portal)))
            if not before_portal.issubset(now_portal):
                print("   !! Hemos hecho desaparecer el TIA del usuario: error grave")
                ok = False
    finally:
        timer.cancel()
        try:
            p.stdin.close()
        except Exception:
            pass
        try:
            p.terminate()
        except Exception:
            pass

        # Limpiar solo según la diferencia de conjuntos: nunca tocar los procesos preexistentes del usuario
        time.sleep(2)
        leak = ours & snapshot()[0]
        if leak:
            print("\nLimpieza: se terminan solo los PID de TIA lanzados por nosotros %s" % sorted(leak))
            for pid in sorted(leak):
                subprocess.run(["taskkill", "/PID", str(pid), "/F"], capture_output=True, text=True)
        final_portal = snapshot()[0]
        print("\nCierre: TIA=%s (¿se conservan los preexistentes del usuario %s?: %s)"
              % (sorted(final_portal), sorted(before_portal), before_portal.issubset(final_portal)))
        if not before_portal.issubset(final_portal):
            ok = False
            print("!! Tras el cierre se ha perdido el proceso TIA del usuario")

    print("\nConclusión: " + ("la prueba de humo de ConnectIsolated en equipo real **ha pasado** (el aislamiento funciona, la instancia del usuario no se ha visto afectada y la instancia propia se ha liberado correctamente)"
                          if ok else "la prueba de humo en equipo real **no ha pasado**: consulta las líneas !! anteriores"))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
