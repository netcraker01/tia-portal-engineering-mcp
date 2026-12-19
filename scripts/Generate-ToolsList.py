"""Regenera manifest/tools-list.json desde la respuesta tools/list del motor MCP.

Adaptaciones respecto al proyecto original:
  * TIA_MCP_PROFILE selecciona el perfil (full | lite); se usa full explícitamente.
  * TIAMCP_NO_REDIRECT=1 impide que Siemens/EngineRouter.cs cambie de ejecutable.
  * Las líneas de stdout que no son JSON se omiten.

Seguridad: tools/list solo obtiene metadatos y no llama a Connect. No debe
usarse para dirigir un flujo que modifique proyectos.

Uso:
  python scripts/Generate-ToolsList.py [exe-path] [out-path]
"""

import datetime
import json
import os
import pathlib
import re
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
EXE = pathlib.Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else (
    ROOT / "runtime" / "v21" / "TiaMcpServer.exe"
)
OUT = pathlib.Path(sys.argv[2]).resolve() if len(sys.argv) > 2 else ROOT / "manifest" / "tools-list.json"

if not EXE.exists():
    raise SystemExit(f"No se encontró el ejecutable del motor: {EXE}")

env = dict(os.environ)
env["TIA_MCP_PROFILE"] = "full"        # Seleccionar explícitamente el perfil completo.
env["TIAMCP_NO_REDIRECT"] = "1"        # Evitar redirecciones durante la captura.

process = subprocess.Popen(
    [str(EXE), "--logging", "0"],
    stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
    text=True, encoding="utf-8", errors="replace", bufsize=1, env=env,
)
seq = 0


def request(method, params=None):
    global seq
    seq += 1
    message = {"jsonrpc": "2.0", "id": seq, "method": method}
    if params is not None:
        message["params"] = params
    process.stdin.write(json.dumps(message, ensure_ascii=False) + "\n")
    process.stdin.flush()
    while True:
        line = process.stdout.readline()
        if not line:
            raise RuntimeError("El motor terminó: " + process.stderr.read())
        line = line.strip()
        if not line:
            continue
        try:
            response = json.loads(line)
        except json.JSONDecodeError:
            continue                                  # Omitir mensajes ajenos al protocolo.
        if response.get("id") == seq:
            if "error" in response:
                raise RuntimeError(str(response["error"]))
            return response["result"]


try:
    request("initialize", {"protocolVersion": "2024-11-05", "capabilities": {},
                           "clientInfo": {"name": "tools-list-generator", "version": "1"}})
    process.stdin.write(json.dumps({"jsonrpc": "2.0", "method": "notifications/initialized"}) + "\n")
    process.stdin.flush()
    result = request("tools/list")
    rows = []
    for tool in result.get("tools", []):
        description = tool.get("description", "")
        match = re.match(r"^\[(L\d+)\]\[(?:Category:)?([^\]]+)\]", description)
        schema = tool.get("inputSchema", {}) or {}
        rows.append({
            "name": tool.get("name", ""),
            "layer": match.group(1) if match else "L?",
            "domain": match.group(2) if match else "Misc",
            "method": tool.get("name", ""),
            "returnType": "",
            "parameters": list((schema.get("properties", {}) or {}).keys()),
            "description": description,
        })
    rows.sort(key=lambda item: item["name"].lower())

    # Obtener la etiqueta de package-manifest.json evita regenerar un nombre
    # desactualizado después de cambiar la versión.
    pm_path = ROOT / "manifest" / "package-manifest.json"
    package_label = "TIA_MCP_Delivery"
    if pm_path.exists():
        try:
            _pm = json.loads(pm_path.read_text(encoding="utf-8-sig"))
            package_label = _pm.get("packageName") or (
                "TIA_MCP_Delivery_v" + str(_pm.get("bundleVersion", "")) if _pm.get("bundleVersion")
                else package_label)
        except Exception:
            pass

    document = {
        "package": package_label,
        "generatedAt": datetime.datetime.now(
            datetime.timezone(datetime.timedelta(hours=8))).isoformat(),
        "source": f"tools/list MCP en ejecución de {EXE.name} (compilación de desarrollo)",
        "toolCount": len(rows),
        "note": "Lista completa generada desde el motor MCP en ejecución. Regenerar con "
                "scripts/Generate-ToolsList.py al añadir o eliminar herramientas. "
                "tools/list sigue siendo la fuente de referencia durante la ejecución.",
        "tools": rows,
    }
    OUT.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"Se escribieron {len(rows)} herramientas en {OUT}")

    # Sincronizar el número de herramientas y las capas en package-manifest.json.
    if pm_path.exists():
        pm = json.loads(pm_path.read_text(encoding="utf-8-sig"))
        layers = {}
        for r in rows:
            layers[r["layer"]] = layers.get(r["layer"], 0) + 1
        caps = pm.setdefault("capabilities", {})
        caps["mcpToolCount"] = len(rows)
        # Registrar todas las capas para que la suma coincida con mcpToolCount.
        # 'L?' indica que falta el prefijo "[Lx][Domain]" en una [Description].
        caps["mcpToolLayers"] = {k: layers[k] for k in sorted(layers)}
        pm["refreshedAt"] = document["generatedAt"]
        pm_path.write_text(json.dumps(pm, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(f"Se sincronizó package-manifest.json: mcpToolCount={len(rows)}, capas={caps['mcpToolLayers']}")
finally:
    process.terminate()
    try:
        process.wait(5)
    except subprocess.TimeoutExpired:
        process.kill()
