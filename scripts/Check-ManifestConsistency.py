"""Barrera de coherencia de manifiestos: los dos manifiestos deben ser coherentes entre sí.

Corrige un problema real que ocurría en este repositorio (2026-09-21): `tools-list.json` indicaba 200,
`package-manifest.json` indicaba 201 y el código fuente tenía realmente 211. Los tres números
se contradecían y nada lo detenía. Los datos que "parecen correctos pero no lo son" solo se
detectan contrastándolos entre sí.

Comprobaciones:
  T1 tools-list.toolCount      == len(tools)
  T2 los nombres de herramienta de tools-list son únicos (sin duplicados)
  T3 cada entrada tiene name / layer / domain / description no vacía
  P1 package-manifest.capabilities.mcpToolCount == len(tools)
  P2 sum(mcpToolLayers) == len(tools)
  P3 mcpToolLayers == recuento por capas calculado realmente a partir de tools-list (sin versiones contradictorias)
  P4 las rutas de package-manifest.entrypoints existen (solo se comprueban rutas relativas dentro del repositorio)

Uso (desde la raíz del repositorio):
    python scripts/Check-ManifestConsistency.py             # 0=limpio 1=incoherente
    python scripts/Check-ManifestConsistency.py --selftest  # inyección de fallos: debe detectarlos
"""
import collections
import io
import json
import os
import sys

# En Windows, Python imprime por defecto en cp1252 (como el runner de Windows de GitHub Actions),
# y al imprimir caracteres no latinos falla con UnicodeEncodeError. Que la barrera "no se
# ejecute" y que "detecte un problema" se ven igual, así que se fuerza UTF-8 para que la
# salida funcione en cualquier host.
try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

TOOLS_LIST = "manifest/tools-list.json"
PKG_MANIFEST = "manifest/package-manifest.json"


def load_json(path):
    with io.open(path, encoding="utf-8-sig") as f:
        return json.load(f)


def check(tl, pm, root="."):
    fails = []
    tools = tl.get("tools", [])

    # T1
    if tl.get("toolCount") != len(tools):
        fails.append("T1 tools-list.toolCount=%r pero hay %d entradas" % (tl.get("toolCount"), len(tools)))

    # T2
    names = [t.get("name", "") for t in tools]
    dups = [n for n, c in collections.Counter(names).items() if c > 1]
    if dups:
        fails.append("T2 tools-list tiene herramientas con nombre duplicado: %s" % dups)

    # T3
    for t in tools:
        for key in ("name", "layer", "domain", "description"):
            if not str(t.get(key, "")).strip():
                fails.append("T3 la herramienta %r tiene %s vacío" % (t.get("name"), key))

    caps = (pm.get("capabilities") or {})

    # P1
    if caps.get("mcpToolCount") != len(tools):
        fails.append("P1 package-manifest.mcpToolCount=%r pero tools-list tiene %d entradas"
                     % (caps.get("mcpToolCount"), len(tools)))

    # P2
    layers = caps.get("mcpToolLayers") or {}
    if sum(layers.values()) != len(tools):
        fails.append("P2 mcpToolLayers suma %d pero tools-list tiene %d entradas"
                     % (sum(layers.values()), len(tools)))

    # P3
    actual = dict(collections.Counter(t.get("layer", "?") for t in tools))
    if layers and layers != actual:
        fails.append("P3 mcpToolLayers=%s no coincide con las capas reales de tools-list %s" % (layers, actual))

    # P4: solo se comprueban las rutas que "deberían estar en el checkout". Los artefactos de
    # compilación (rutas con segmentos bin/ u obj/) no existen en un checkout limpio, y exigir
    # que existan pondría en rojo todo el CI: justo el problema que apareció la primera vez
    # que esta barrera se ejecutó en CI.
    for key, rel in (pm.get("entrypoints") or {}).items():
        if not rel:
            continue
        parts = rel.replace("\\", "/").split("/")
        if "bin" in parts or "obj" in parts:
            continue
        if not os.path.exists(os.path.join(root, rel.replace("/", os.sep))):
            fails.append("P4 entrypoints.%s apunta a una ruta que no existe: %s" % (key, rel))
    return fails


def main():
    if not os.path.isfile(TOOLS_LIST) or not os.path.isfile(PKG_MANIFEST):
        print("No se encuentran los archivos de manifiesto: ejecuta el script desde la raíz del repositorio.")
        return 2
    tl = load_json(TOOLS_LIST)
    pm = load_json(PKG_MANIFEST)
    print("tools-list: %d entradas | package-manifest.mcpToolCount: %r"
          % (len(tl.get("tools", [])), (pm.get("capabilities") or {}).get("mcpToolCount")))
    fails = check(tl, pm)
    if not fails:
        print("[PASS] Los dos manifiestos son totalmente coherentes (incluida la existencia de las rutas de entrypoints).")
        return 0
    print("[FAIL] Los manifiestos no son coherentes:")
    for f in fails:
        print("  -", f)
    return 1


def selftest():
    """Inyección de fallos: se rompe cada comprobación una vez y todas deben dar error."""
    tl = load_json(TOOLS_LIST)
    pm = load_json(PKG_MANIFEST)
    assert not check(tl, pm), "Precondición de la autoprueba: los manifiestos actuales deben estar limpios"

    import copy
    cases = []

    a = copy.deepcopy(tl); a["toolCount"] = 999
    cases.append(("T1", check(a, copy.deepcopy(pm))))

    b = copy.deepcopy(tl); b["tools"][1]["name"] = b["tools"][0]["name"]
    cases.append(("T2", check(b, copy.deepcopy(pm))))

    c = copy.deepcopy(tl); c["tools"][0]["domain"] = ""
    cases.append(("T3", check(c, copy.deepcopy(pm))))

    d = copy.deepcopy(pm); d["capabilities"]["mcpToolCount"] = 1
    cases.append(("P1", check(copy.deepcopy(tl), d)))

    e = copy.deepcopy(pm); e["capabilities"]["mcpToolLayers"] = {"L0": 1}
    cases.append(("P2/P3", check(copy.deepcopy(tl), e)))

    f = copy.deepcopy(pm); f["entrypoints"]["toolRoster"] = "manifest/does-not-exist.json"
    cases.append(("P4", check(copy.deepcopy(tl), f)))

    ok = True
    for label, fails in cases:
        caught = bool(fails)
        print("  Inyección %-6s -> %s" % (label, "detectada OK" if caught else "!! no detectada"))
        ok = ok and caught
    print("Autoprueba de inyección de fallos: " + ("PASS (todas las comprobaciones detectan el fallo)" if ok else "FAIL (hay comprobaciones que no sirven de nada)"))
    return 0 if ok else 1


if __name__ == "__main__":
    if "--selftest" in sys.argv:
        sys.exit(selftest())
    sys.exit(main())
