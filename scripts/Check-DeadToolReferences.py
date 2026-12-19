"""Comprueba que las herramientas nombradas en las descripciones estén registradas.

Un nombre incorrecto puede llevar a un agente a buscar alternativas peligrosas.
Se comparan las descripciones visibles con los nombres registrados por el motor.

Esta versión corrige dos problemas del script original:
  1. Prefiere `manifest/tools-list.json`, generado desde tools/list en ejecución.
     Si falta, explora el código fuente omitiendo las líneas que empiezan por //.
  2. Omite las declaraciones [Description] comentadas, como
     `// [DISABLED-A] [...Description("...")]`.

Uso (desde la raíz del repositorio):
    python scripts/Check-DeadToolReferences.py             # 0=correcto 1=referencias inexistentes
    python scripts/Check-DeadToolReferences.py --selftest  # inyecta un nombre que debe detectarse
"""
import collections
import io
import json
import os
import re
import sys

# Configurar UTF-8 evita errores de codificación de salida en Windows.
try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

ROOT = "tools/tiaportal-mcp/src/TiaMcpServer"
MANIFEST = "manifest/tools-list.json"

# Excepciones: nombres similares a herramientas que no son herramientas del servidor.
# Cada excepción debe explicar su motivo para no inutilizar la comprobación.
ALLOWED = {
    "GetService": "Openness IEngineeringObject.GetService<T>()",
    "GetAttribute": "Openness IEngineeringObject.GetAttribute()",
    "GetAttributeInfos": "Openness IEngineeringObject.GetAttributeInfos()",
    "GetSupportedFileFormats": "Openness Workspace.GetSupportedFileFormats()",
    "ConnectObject": "Openness Workspace.ConnectObject()",
    "ImportDocumentOptions": "Nombre de enumeración Openness usado por importOption",
    "DownloadProvider": "Nombre de tipo Openness DownloadProvider",
    "AddSignalBoard": "Nombre habitual de la operación InsertDeviceItem / AddSignalBoard en TIA",
    "BuildPlc": "Prefijo de la familia BuildPlc* (BuildPlcUdtXml / BuildPlcObXml / …)",
    "CompileError": "Valor de código de error, no nombre de herramienta",
    "RunOut": "Variable HMI creada por EnsureStartStopUnifiedHmi",
    "DeleteDb": "La descripción indica usar DeleteBlock en lugar de DeleteDb/DeleteGlobalDb/DeleteFunctionBlock",
    "DeleteGlobalDb": "Igual que el anterior",
    "DeleteFunctionBlock": "Igual que el anterior",
    "ImportInstanceTexts": "La descripción indica que aún no está disponible",
}

VERB = re.compile(
    r"^(Get|Set|Add|Import|Export|Create|Delete|Compile|Download|Sync|Analyze"
    r"|Build|Write|Read|Ensure|Find|List|Describe|Invoke|Generate|Apply|Bind"
    r"|Move|Rename|Save|Open|Close|Connect|Run|Check|Validate|Preflight|Scaffold|Attach)[A-Z]")
STR = r'"[^"]*"'                                   # Las descripciones no contienen comillas escapadas
LIT = re.compile(r"Description\(\s*((?:@?" + STR + r"\s*\+?\s*)+)\)", re.S)
PIECE = re.compile(STR)
TOK = re.compile(r"\b([A-Z][A-Za-z0-9]{3,})\b")
DECL = re.compile(r'McpServerTool\(Name\s*=\s*"([A-Za-z0-9_]+)"')


def load(root):
    src = {}
    for dp, _, fs in os.walk(root):
        for f in fs:
            if f.endswith(".cs"):
                p = os.path.join(dp, f)
                src[p] = io.open(p, encoding="utf-8-sig", errors="replace").read()
    return src


def is_commented(s, pos):
    """Indica si la línea de pos comienza por // tras quitar espacios."""
    ls = s.rfind("\n", 0, pos) + 1
    return s[ls:pos].lstrip().startswith("//")


def registered_from_manifest():
    if os.path.isfile(MANIFEST):
        with io.open(MANIFEST, encoding="utf-8-sig") as f:
            d = json.load(f)
        return set(t["name"] for t in d.get("tools", [])), MANIFEST
    return None, None


def registered_from_source(src):
    names = set()
    for s in src.values():
        for line in s.splitlines():
            if line.lstrip().startswith("//"):
                continue
            names |= set(DECL.findall(line))
    return names


def scan(src, names, extra_text=None):
    """Devuelve {nombre sospechoso: [orígenes]}; extra_text inyecta el centinela."""
    items = list(src.items())
    if extra_text:
        items.append(("<sentinel>", extra_text))
    bad = collections.defaultdict(list)
    for p, s in items:
        for m in LIT.finditer(s):
            if p != "<sentinel>" and is_commented(s, m.start()):
                continue                       # Una declaración comentada no está activa
            text = " ".join(x[1:-1] for x in PIECE.findall(m.group(1)))
            line = s[:m.start()].count("\n") + 1
            for t in set(TOK.findall(text)):
                if t in names or t in ALLOWED or not VERB.match(t):
                    continue
                bad[t].append(os.path.basename(p) + ":" + str(line))
    return bad


def main():
    src = load(ROOT)
    if not src:
        print("No se encuentra el directorio fuente %s; ejecute desde la raíz del repositorio." % ROOT)
        return 2

    names, where = registered_from_manifest()
    if names is None:
        names = registered_from_source(src)
        where = "exploración del código fuente (%d archivos .cs)" % len(src)
    print("Herramientas registradas: %d (origen: %s); archivos explorados: %d" % (len(names), where, len(src)))

    # El centinela inyecta un nombre inexistente para verificar la comprobación.
    sentinel = '[McpServerTool(Name = "SentinelTool"), Description("Use GetNonexistentSentinelTool first.")]'
    if "GetNonexistentSentinelTool" not in scan(src, names, extra_text=sentinel):
        print("[FAIL] No se detectó el centinela; esta comprobación no es fiable.")
        return 2

    bad = scan(src, names)

    # Los nombres de ToolSafety.DirectOnly deben estar registrados: una tabla
    # desactualizada puede dejar herramientas peligrosas sin la restricción prevista.
    ts_path = os.path.join(ROOT, "ModelContextProtocol", "ToolSafety.cs")
    stale = []
    if os.path.isfile(ts_path):
        ts = open(ts_path, encoding="utf-8", errors="replace").read()
        block = ""
        m = re.search(r"DirectOnly\s*=\s*new HashSet<string>.*?\{(.*?)\};", ts, re.S)
        if m:
            block = m.group(1)
        for tool in re.findall(r'"([A-Za-z][A-Za-z0-9]*)"', block):
            if tool not in names:
                stale.append(tool)
    if stale:
        print("[FAIL] Estos nombres de ToolSafety.DirectOnly no están registrados:")
        for t in sorted(set(stale)):
            print("  %s" % t)
        print("Corrija el nombre o elimínelo de la tabla; un nombre obsoleto no protege la herramienta.")
        return 1

    if not bad:
        print("[PASS] Todas las herramientas nombradas están registradas; el centinela funciona.")
        return 0
    print("[FAIL] Estos nombres aparecen en [Description], pero no están registrados:")
    for t, locs in sorted(bad.items()):
        print("  %-40s %2d ubicaciones  %s" % (t, len(locs), ", ".join(sorted(set(locs))[:4])))
    print("Corrija la descripción o registre la herramienta. "
          "Si no es una herramienta, agréguela a ALLOWED con una explicación.")
    return 1


if __name__ == "__main__":
    if "--selftest" in sys.argv:
        src = load(ROOT)
        names, _ = registered_from_manifest()
        if names is None:
            names = registered_from_source(src)
        ok = "GetNonexistentSentinelTool" in scan(
            src, names, extra_text='[Description("Use GetNonexistentSentinelTool first.")]')
        print("Autoprueba del centinela: " + ("PASS (nombre falso detectado)" if ok else "FAIL (nombre falso no detectado)"))
        sys.exit(0 if ok else 1)
    sys.exit(main())
