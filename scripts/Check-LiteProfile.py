# -*- coding: utf-8 -*-
"""Comprueba que el perfil lite permita completar el flujo principal.

lite solo expone [L0]/[L1]; esta comprobación evita perder herramientas
necesarias para operaciones como listar bloques e importar documentos.
Este repositorio selecciona el perfil mediante `TIA_MCP_PROFILE=lite|full`
y usa full por defecto, a diferencia del proyecto original.

Uso: python scripts/Check-LiteProfile.py [ruta del ejecutable]
Salida: 0 si lite cubre el flujo y respeta el límite del cliente; 1 si falla.
"""
import json
import os
import pathlib
import subprocess
import sys

# Configurar UTF-8 evita errores de codificación de salida en Windows.
try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

ROOT = pathlib.Path(__file__).resolve().parents[1]
EXE = pathlib.Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else ROOT / "runtime" / "v21" / "TiaMcpServer.exe"

# Flujo documentado: localizar → conectar/abrir → leer → escribir → compilar → guardar.
# FindTools/CallTool no se incluyen porque este repositorio no ofrece esas herramientas.
REQUIRED = [
    # Localización y diagnóstico
    "Bootstrap", "Doctor", "GetAuthoringGuide", "GetState", "ProbeSimulationCapability",
    # Sesión y proyecto
    "Connect", "ConnectIsolated", "Disconnect", "OpenProject", "CreateProject", "AttachToOpenProject",
    "CloseProject", "SaveProject", "GetProject", "GetProjectTree", "GetSoftwareTree",
    # Lectura y comprensión
    "GetBlocks", "GetBlockInfo", "DescribeBlockLogic", "GetPlcTagTables", "GetCrossReferences",
    # Escritura mediante documentos
    "ScaffoldProject", "PlcBuildAndImport", "WritePlcSclSourceFile",
    "ImportFromDocuments", "ExportBlocksAsDocuments", "ImportBlocksFromDocuments",
    "GenerateBlocksFromExternalSource",
    # Validación
    "CompileSoftware", "CompileAndDiagnosePlc", "CompileAndDiagnoseHmi",
    # Control de versiones (VCI, V20+): exportación, estado y sincronización.
    "GetVersionControlWorkspaces", "GetVersionControlStatus", "SyncVersionControlWorkspace",
    # Recuperación de respuestas grandes que superan el umbral.
    "GetExport", "ListExports", "SaveExport",
]

# El perfil lite debe respetar el límite de herramientas del cliente.
HOST_TOOL_CAP = 128


def tools_for_profile(profile):
    """Con profile=None utiliza el perfil predeterminado sin variable de entorno."""
    env = dict(os.environ)
    env.pop("TIA_MCP_PROFILE", None)
    env["TIAMCP_NO_REDIRECT"] = "1"
    if profile:
        env["TIA_MCP_PROFILE"] = profile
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
        p.stdin.write(json.dumps(msg) + "\n")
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

    try:
        send("initialize", {"protocolVersion": "2024-11-05", "capabilities": {},
                            "clientInfo": {"name": "lite-check", "version": "1"}})
        send("notifications/initialized", {}, notify=True)
        return [t["name"] for t in send("tools/list", {})["result"]["tools"]]
    finally:
        try:
            p.stdin.close()
        except Exception:
            pass
        p.terminate()


def main():
    if not EXE.exists():
        print("[FAIL] No se encontró el motor:", EXE)
        return 1
    print("Motor:", EXE)

    full = tools_for_profile("full")
    lite = tools_for_profile("lite")
    default = tools_for_profile(None)
    print("Perfil full               : %d herramientas" % len(full))
    print("Perfil lite               : %d herramientas" % len(lite))
    print("Perfil predeterminado     : %d herramientas" % len(default))

    failures = []

    missing = [n for n in REQUIRED if n not in lite]
    if missing:
        failures.append("A lite le faltan herramientas del flujo principal: %s" % ", ".join(missing))

    unknown = [n for n in REQUIRED if n not in full]
    if unknown:
        failures.append("REQUIRED contiene herramientas que no existen en el motor: %s" % ", ".join(unknown))

    if len(lite) > HOST_TOOL_CAP:
        failures.append("lite expone %d herramientas y supera el límite de %d" % (len(lite), HOST_TOOL_CAP))

    if not lite:
        failures.append("lite no expone ninguna herramienta")

    # Si ambas consultas devuelven lo mismo, las comprobaciones no sirven.
    if len(full) <= len(lite):
        failures.append("full(%d) no supera a lite(%d); las consultas no distinguen los perfiles"
                        % (len(full), len(lite)))

    # El perfil predeterminado debe coincidir con full.
    if sorted(default) != sorted(full):
        failures.append("El perfil predeterminado no es full: %d herramientas frente a %d de full"
                        % (len(default), len(full)))

    for f in failures:
        print("[FAIL]", f)
    if failures:
        return 1
    print("[ ok ] lite cubre %d herramientas y respeta el límite de %d; full tiene %d más; perfil predeterminado = full"
          % (len(REQUIRED), HOST_TOOL_CAP, len(full) - len(lite)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
