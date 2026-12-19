# -*- coding: utf-8 -*-
"""tia_router.py — proceso MCP frontal con un conector y enrutamiento por versión.

Los ensamblados Siemens.Engineering de una versión de TIA se vinculan al proceso
del motor al iniciarlo y no pueden cambiarse durante su ejecución. Este proceso
expone un servidor MCP por stdio y reenvía las peticiones a un motor
TiaMcpServer independiente por versión.

Comportamiento:
    initialize   → usa el motor predeterminado y prepara los demás para listar herramientas
    tools/list   → devuelve la unión de herramientas; prevalece el motor activo
    tools/call   → OpenProject selecciona el motor por extensión; las demás llamadas van al activo
    Al cambiar   → ejecuta Disconnect en el motor anterior, activa el nuevo y envía
                   notifications/tools/list_changed al cliente

Reversión:
    Este archivo no modifica la configuración. Solo después de verificarlo y obtener
    consentimiento explícito se cambiaría command de tia-portal en mcp.json.
    Para revertirlo, restaurar tia_mcp_launcher.bat como command.

Uso (invocado por el anfitrión MCP; JSON-RPC por stdin/stdout):
    python tia_router.py [--default 20]

Diagnóstico manual:
    python tia_router.py --probe        # muestra versiones y rutas sin iniciar el bucle
"""
from __future__ import annotations

import json
import os
import re
import subprocess
import sys
import threading
import time
import queue
import argparse

HERE = os.path.dirname(os.path.abspath(__file__))
LAUNCHER_DIR = HERE                      # detect_tia_version.ps1 y bin-vXX están aquí

# En Windows, la página de códigos del sistema puede no representar caracteres
# como '↔'. Se fuerza UTF-8 y se usa json.dumps(ensure_ascii=True) como respaldo.
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

TIA_COMMON_PATHS = [
    r"C:\Program Files\Common Files\Siemens\Automation\Simatic OAM\bin",
    r"C:\Program Files (x86)\Common Files\Siemens\Bin",
    r"C:\Program Files (x86)\Common Files\Siemens\CommonArchiving",
    r"C:\Program Files (x86)\Common Files\Siemens\ACE\Bin",
]


def log(msg: str) -> None:
    """Escribe diagnósticos en stderr sin contaminar el JSON-RPC de stdout."""
    try:
        sys.stderr.write("[router] " + msg + "\n")
        sys.stderr.flush()
    except Exception:
        pass


# --------------------------------------------------------------------------- detección
def discover() -> dict:
    """Detecta las versiones instaladas y compatibles y sus raíces de instalación."""
    ps1 = os.path.join(LAUNCHER_DIR, "detect_tia_version.ps1")
    if not os.path.isfile(ps1):
        raise SystemExit("No se encontró detect_tia_version.ps1: %s" % ps1)
    out = subprocess.run(
        ["powershell", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", ps1, "-List"],
        capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=120,
    ).stdout
    if not out.strip():
        raise SystemExit("detect_tia_version.ps1 -List no devolvió resultados")
    info = json.loads(out)
    info["by_version"] = {int(s["version"]): s["root"] for s in (info.get("supported") or [])}
    return info


def engine_path(version: int) -> str:
    """Usa las mismas ubicaciones que el lanzador: bin-vXX o runtime\\vXX."""
    a = os.path.join(LAUNCHER_DIR, "src", "TiaMcpServer", "bin-v%d" % version, "Release", "net48", "TiaMcpServer.exe")
    if os.path.isfile(a):
        return a
    b = os.path.abspath(os.path.join(LAUNCHER_DIR, "..", "..", "runtime", "v%d" % version, "TiaMcpServer.exe"))
    if os.path.isfile(b):
        return b
    raise SystemExit("No hay motor compilado para V%d (buscado en bin-v%d y runtime\\v%d)" % (version, version, version))


def project_version(path: str) -> int | None:
    m = re.search(r"\.a(?:p|ls)(\d{2})$", os.path.splitext(path or "")[1], re.IGNORECASE)
    return int(m.group(1)) if m else None


def reap_orphan_children() -> None:
    """Elimina motores huérfanos que quedaron tras una terminación forzada.

    Solo afecta a procesos TiaMcpServer cuyo proceso padre ya no existe.
    No toca procesos cuyo padre sigue activo.
    """
    try:
        ps = (
            "$out=@();"
            "Get-CimInstance Win32_Process -Filter \"Name='TiaMcpServer.exe'\" | ForEach-Object {"
            "  $pp = Get-CimInstance Win32_Process -Filter ('ProcessId=' + $_.ParentProcessId) -ErrorAction SilentlyContinue;"
            "  if (-not $pp) { $out += $_.ProcessId }"
            "};"
            "$out -join ','"
        )
        r = subprocess.run(["powershell", "-NoProfile", "-Command", ps],
                           capture_output=True, text=True, timeout=60)
        ids = [x for x in (r.stdout or "").strip().split(",") if x.strip().isdigit()]
        for pid in ids:
            log("Eliminando motor huérfano pid=%s (su proceso padre ya no existe)" % pid)
            subprocess.run(["powershell", "-NoProfile", "-Command",
                            "Stop-Process -Id %s -Force -Confirm:$false -ErrorAction SilentlyContinue" % pid],
                           capture_output=True, timeout=30)
    except Exception as ex:
        log("Se omitió la limpieza de procesos huérfanos: %s" % ex)


# --------------------------------------------------------------------------- motor hijo
class SwitchAborted(Exception):
    """Cambio de versión abortado; el error se comunica al cliente."""
    pass


class Child:
    """Un proceso de motor hijo por versión, con hilo de lectura de stdout."""

    def __init__(self, version: int, root: str):
        self.version = version
        self.root = root
        self.proc: subprocess.Popen | None = None
        self.q: "queue.Queue[dict]" = queue.Queue()
        self.seq = 0
        self.tools: list = []
        self.init_result: dict | None = None
        self._alive = False

    # -- ciclo de vida
    def start(self) -> None:
        exe = engine_path(self.version)
        env = dict(os.environ)
        env["PATH"] = ";".join([os.path.join(self.root, "Bin")] + TIA_COMMON_PATHS + [env.get("PATH", "")])
        env["TIAMCP_NO_REDIRECT"] = "1"          # Impedir redirecciones a otra versión
        env["TIA_MCP_VERSION"] = str(self.version)
        env["TIA_MCP_PORTAL_LOCATION"] = self.root
        # Attach() se bloqueó en esta máquina; limitar la espera evita retrasar
        # la primera llamada durante todo el plazo predeterminado.
        env.setdefault("TIA_MCP_ATTACH_TIMEOUT_MS", "3000")
        env.setdefault("TIA_MCP_PROFILE", "full")
        log("Iniciando V%d: %s" % (self.version, exe))
        self.proc = subprocess.Popen(
            [exe, "--logging", "0", "--tia-major-version", str(self.version),
             "--tia-portal-location", self.root],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, encoding="utf-8", errors="replace", bufsize=1, env=env,
        )
        self._alive = True
        threading.Thread(target=self._reader, daemon=True, name="child-%d-stdout" % self.version).start()
        threading.Thread(target=self._err_reader, daemon=True, name="child-%d-stderr" % self.version).start()

    def _reader(self) -> None:
        try:
            for line in self.proc.stdout:
                line = (line or "").strip()
                if not line:
                    continue
                try:
                    self.q.put(json.loads(line))
                except json.JSONDecodeError:
                    log("Motor hijo V%d: salida no JSON en stdout: %s" % (self.version, line[:120]))
        finally:
            self._alive = False
            self.q.put({"_closed": True})

    def _err_reader(self) -> None:
        # Reenviar stderr solo si se solicita: llenar la tubería del anfitrión
        # MCP puede bloquear el enrutador.
        verbose = os.environ.get("TIA_ROUTER_VERBOSE", "") not in ("", "0", "false", "False")
        try:
            for line in self.proc.stderr:
                if not verbose:
                    continue
                line = (line or "").rstrip()
                if line:
                    log("Motor hijo V%d stderr: %s" % (self.version, line[:200]))
        except Exception:
            pass

    @property
    def alive(self) -> bool:
        return self._alive and self.proc is not None and self.proc.poll() is None

    # -- entrada y salida
    def send(self, msg: dict) -> None:
        if not self.alive:
            raise RuntimeError("El motor hijo V%d no está en ejecución" % self.version)
        # ensure_ascii=True evita problemas con caracteres de rutas en GBK.
        self.proc.stdin.write(json.dumps(msg, ensure_ascii=True) + "\n")
        self.proc.stdin.flush()

    def request(self, method: str, params=None, timeout=180.0) -> dict:
        self.seq += 1
        mid = self.seq
        msg = {"jsonrpc": "2.0", "method": method, "id": mid}
        if params is not None:
            msg["params"] = params
        self.send(msg)
        deadline = time.time() + timeout
        while time.time() < deadline:
            try:
                item = self.q.get(timeout=max(0.05, deadline - time.time()))
            except queue.Empty:
                break
            if item.get("_closed"):
                raise RuntimeError("El motor hijo V%d cerró stdout" % self.version)
            if item.get("id") == mid:
                return item
            emit_to_client(item)          # Reenviar las notificaciones de progreso sin cambios
        raise TimeoutError("El motor hijo V%d no respondió a %s en %.0fs" % (self.version, method, timeout))

    def notify(self, method: str, params=None) -> None:
        msg = {"jsonrpc": "2.0", "method": method}
        if params is not None:
            msg["params"] = params
        self.send(msg)

    @staticmethod
    def _payload(reply: dict) -> dict:
        """Interpreta el texto de content como dict o devuelve un dict vacío."""
        try:
            res = reply.get("result") or {}
            for item in res.get("content") or []:
                if item.get("type") == "text":
                    return json.loads(item.get("text") or "{}")
        except Exception:
            pass
        return {}

    def bound_project(self) -> str:
        try:
            return str(self._payload(self.request("tools/call", {"name": "GetState", "arguments": {}}, timeout=60))
                       .get("project") or "")
        except Exception:
            return ""

    def stop(self, graceful: bool = True) -> None:
        """Cierra el motor hijo; False indica que el cambio debe abortarse.

        Para no perder cambios, primero ejecuta CloseProject(saveBeforeClose=True).
        Si falla, aborta sin forzar el cierre. Solo ejecuta Disconnect y termina
        el proceso después de confirmar el cierre del proyecto.
        """
        if self.proc is None:
            return True
        if graceful and self.alive:
            proj = self.bound_project()
            if proj and proj not in ("-", ""):
                log("El motor hijo V%d tiene abierto el proyecto '%s'; se guardará antes del cambio" % (self.version, proj))
                try:
                    r = self.request("tools/call",
                                     {"name": "CloseProject", "arguments": {"saveBeforeClose": True}},
                                     timeout=180)
                except Exception as ex:
                    log("CloseProject del motor hijo V%d produjo un error: %s" % (self.version, ex))
                    return False
                if r.get("error") or (r.get("result") or {}).get("isError"):
                    detail = json.dumps(r, ensure_ascii=True)[:300]
                    log("CloseProject del motor hijo V%d falló: %s" % (self.version, detail))
                    return False
                log("Proyecto del motor hijo V%d guardado y cerrado" % self.version)
            try:
                self.request("tools/call", {"name": "Disconnect", "arguments": {"saveBeforeClose": True}},
                             timeout=90)
            except Exception as ex:
                log("Disconnect del motor hijo V%d produjo un error: %s" % (self.version, ex))
        try:
            if self.alive:
                self.proc.terminate()
        except Exception:
            pass
        try:
            self.proc.wait(timeout=15)
        except Exception:
            try:
                self.proc.kill()
            except Exception:
                pass
        self._alive = False
        return True

    # -- inspección
    def initialize(self, client_params: dict) -> dict:
        """Inicializa el motor hijo una sola vez y conserva el resultado."""
        if self.init_result is not None:
            return self.init_result
        self.init_result = self.request("initialize", client_params)
        try:
            self.notify("notifications/initialized", {})
        except Exception:
            pass
        return self.init_result

    def load_tools(self) -> list:
        res = self.request("tools/list", {})
        self.tools = (res.get("result") or {}).get("tools") or []
        log("El motor hijo V%d ofrece %d herramientas" % (self.version, len(self.tools)))
        return self.tools


# --------------------------------------------------------------------------- entrada y salida del cliente
_client_out_lock = threading.Lock()


def emit_to_client(msg: dict) -> None:
    # ensure_ascii=True produce ASCII puro para evitar errores de codificación
    # incluso si el entorno cambia el flujo a GBK; la semántica JSON no cambia.
    with _client_out_lock:
        sys.stdout.write(json.dumps(msg, ensure_ascii=True) + "\n")
        sys.stdout.flush()


def read_client_line() -> str:
    return sys.stdin.readline()


# --------------------------------------------------------------------------- enrutador
class Router:
    def __init__(self, default_version: int):
        self.info = discover()
        self.available = self.info["by_version"]
        if not self.available:
            raise SystemExit("No se encontró una instalación utilizable de TIA Portal (estado: %s)" % self.info.get("status"))
        if default_version not in self.available:
            fallback = max(self.available)
            log("La versión predeterminada V%d no está disponible; se usará V%d" % (default_version, fallback))
            default_version = fallback
        self.default_version = default_version
        self.active_version = default_version
        self.children: dict[int, Child] = {}
        self.union_tools: dict[str, dict] = {}
        self.client_init_params: dict | None = None

    # -- funciones auxiliares
    def child(self, version: int) -> Child:
        if version not in self.children:
            c = Child(version, self.available[version])
            c.start()
            self.children[version] = c
        return self.children[version]

    def active(self) -> Child:
        return self.child(self.active_version)

    def rebuild_union(self) -> None:
        union: dict[str, dict] = {}
        for c in self.children.values():
            for t in c.tools:
                if t["name"] not in union:
                    union[t["name"]] = t
        # El schema del motor hijo activo tiene prioridad.
        for t in self.active().tools:
            union[t["name"]] = t
        self.union_tools = union
        log("Herramientas en la unión: %d" % len(self.union_tools))

    def switch_to(self, version: int) -> None:
        if version == self.active_version:
            return
        old = self.active_version
        log("Cambiando motor V%d -> V%d" % (old, version))
        if old in self.children:
            log("  Deteniendo V%d anterior..." % old)
            old_proj = self.children[old].bound_project()
            if self.children[old].stop(graceful=True) is False:
                # Si no se guardó y cerró el proyecto, no forzar el cambio.
                raise SwitchAborted(
                    "Cambio abortado: el proyecto '%s' del motor V%d no se pudo guardar y cerrar."
                    " Forzar ahora el cambio a V%d perdería los cambios sin guardar."
                    " Guarde o cierre el proyecto manualmente en TIA y vuelva a intentarlo."
                    % (old_proj or "(desconocido)", old, version))
            self.children.pop(old, None)
            log("  V%d anterior detenido" % old)
        log("  Iniciando nuevo V%d..." % version)
        c = self.child(version)
        if not c.tools:
            log("  Inicializando nuevo V%d..." % version)
            c.initialize(self.client_init_params or {
                "protocolVersion": "2024-11-05", "capabilities": {},
                "clientInfo": {"name": "tia-router", "version": "1"}})
            c.load_tools()
        self.active_version = version
        self.rebuild_union()
        emit_to_client({"jsonrpc": "2.0", "method": "notifications/tools/list_changed", "params": {}})
        log("  Cambio a V%d completado" % version)

    # -- bucle principal
    def run(self) -> None:
        # Preparar las versiones para obtener la unión sin llamar a Connect.
        for v in sorted(self.available, reverse=True):
            try:
                c = self.child(v)
                c.initialize({"protocolVersion": "2024-11-05", "capabilities": {},
                              "clientInfo": {"name": "tia-router", "version": "1"}})
                c.load_tools()
            except Exception as ex:
                log("Falló la preparación de V%d: %s" % (v, ex))
                self.children.pop(v, None)
        if not self.children:
            raise SystemExit("No se pudo iniciar ningún motor hijo")
        if self.active_version not in self.children:
            self.active_version = max(self.children)
        self.rebuild_union()

        while True:
            line = read_client_line()
            if not line:
                break
            line = line.strip()
            if not line:
                continue
            try:
                msg = json.loads(line)
            except json.JSONDecodeError:
                emit_to_client({"jsonrpc": "2.0", "id": None,
                                "error": {"code": -32700, "message": "router: JSON no válido"}})
                continue
            try:
                self.dispatch(msg)
            except Exception as ex:
                log("Error al procesar la petición: %s" % ex)
                if msg.get("id") is not None:
                    emit_to_client({"jsonrpc": "2.0", "id": msg.get("id"),
                                    "error": {"code": -32603, "message": "router: %s" % ex}})
        self.shutdown()

    def dispatch(self, msg: dict) -> None:
        method = msg.get("method")
        mid = msg.get("id")
        params = msg.get("params") or {}

        if method == "initialize":
            self.client_init_params = params
            # Los motores ya se inicializaron; repetir initialize los haría fallar.
            # Se devuelve al cliente el resultado almacenado.
            res = self.active().initialize(params)
            payload = dict(res)
            payload["id"] = mid
            emit_to_client(payload)
            return

        if method == "notifications/initialized":
            return                              # Los motores ya se inicializaron

        if method == "tools/list":
            emit_to_client({"jsonrpc": "2.0", "id": mid,
                            "result": {"tools": list(self.union_tools.values())}})
            return

        if method == "ping":
            emit_to_client({"jsonrpc": "2.0", "id": mid, "result": {}})
            return

        if method in ("notifications/cancelled",):
            return

        if method != "tools/call":
            # Reenviar prompts/resources y otros métodos al motor activo.
            reply = self.active().request(method, params)
            reply["id"] = mid          # Restaurar el id del cliente.
            emit_to_client(reply)
            return

        name = params.get("name")
        args = params.get("arguments") or {}

        if name == "OpenProject":
            want = project_version(args.get("path", ""))
            if want and want in self.available and want != self.active_version:
                log("OpenProject necesita V%d (activo V%d) -> cambiando" % (want, self.active_version))
                self.switch_to(want)

        if name not in self.union_tools:
            emit_to_client({"jsonrpc": "2.0", "id": mid,
                            "error": {"code": -32601, "message": "router: herramienta desconocida '%s'" % name}})
            return

        # No cambiar automáticamente: interrumpiría el proyecto actual.
        if name not in {t["name"] for t in self.active().tools}:
            owners = [c.version for c in self.children.values() if name in {t["name"] for t in c.tools}]
            emit_to_client({"jsonrpc": "2.0", "id": mid,
                            "error": {"code": -32601,
                                      "message": "router: la herramienta '%s' solo está disponible en V%s (activo V%d). "
                                                 "Abra primero un proyecto de esa versión para cambiar."
                                                 % (name, "/V".join(map(str, owners)), self.active_version)}})
            return

        log("Reenviando %s -> V%d..." % (name, self.active_version))
        reply = self.active().request("tools/call", params)
        reply["id"] = mid              # Es imprescindible restaurar el id del cliente.
        log("Respuesta %s <- V%d ok=%s" % (name, self.active_version, not (reply.get("error") or (reply.get("result") or {}).get("isError"))))
        emit_to_client(reply)

    def shutdown(self) -> None:
        for c in list(self.children.values()):
            c.stop(graceful=True)
        self.children.clear()


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--default", type=int, default=0, help="versión principal predeterminada de TIA (0 = la más alta disponible)")
    ap.add_argument("--probe", action="store_true", help="mostrar el resultado de la detección y salir")
    a = ap.parse_args()

    info = discover()
    log("Detección status=%s supported=%s" % (info.get("status"), info["by_version"]))
    reap_orphan_children()
    if a.probe:
        for v, root in sorted(info["by_version"].items(), reverse=True):
            print("V%-3d %s" % (v, root))
            try:
                print("      motor: %s" % engine_path(v))
            except SystemExit as ex:
                print("      motor: NO ENCONTRADO (%s)" % ex)
        return 0

    default_version = a.default or (max(info["by_version"]) if info["by_version"] else 0)
    Router(default_version).run()
    return 0


if __name__ == "__main__":
    sys.exit(main())
