# -*- coding: utf-8 -*-
"""Comprobación de versiones: csproj y package-manifest deben coincidir.

Evita publicar versiones inconsistentes que dificulten identificar la entrega.
CHANGELOG.md se mantiene por versión, pero su integridad no se comprueba aquí:
esta verificación solo compara las versiones de csproj y package-manifest.

Uso (desde la raíz del repositorio):
    python scripts/Check-VersionConsistency.py            # 0=coinciden 1=no coinciden
    python scripts/Check-VersionConsistency.py --selftest  # inyecta errores que deben detectarse
"""
import glob
import io
import json
import os
import re
import sys

# Configurar UTF-8 evita errores de codificación al imprimir en Windows.
try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

SRC = "tools/tiaportal-mcp/src/TiaMcpServer"
PKG_MANIFEST = "manifest/package-manifest.json"
VER_RE = re.compile(r"<AssemblyVersion>\s*([^<\s]+)\s*</AssemblyVersion>")


def collect():
    versions = {}
    for p in sorted(glob.glob(os.path.join(SRC, "*.csproj"))):
        text = io.open(p, encoding="utf-8-sig", errors="replace").read()
        m = VER_RE.search(text)
        versions[os.path.basename(p)] = m.group(1) if m else None
    pm = json.load(io.open(PKG_MANIFEST, encoding="utf-8-sig"))
    return versions, pm


def check(versions, pm):
    fails = []

    missing = [k for k, v in versions.items() if not v]
    if missing:
        fails.append("No se encuentra <AssemblyVersion> en estos csproj: %s" % ", ".join(missing))

    known = sorted(set(v for v in versions.values() if v))
    if len(known) > 1:
        fails.append("AssemblyVersion no coincide entre los csproj: %s"
                     % ", ".join("%s=%s" % (k, v) for k, v in sorted(versions.items())))

    bv = pm.get("bundleVersion")
    pn = pm.get("packageName", "") or ""
    if known:
        if bv != known[0]:
            fails.append("package-manifest.bundleVersion=%r no coincide con %r de csproj" % (bv, known[0]))
        if bv and str(bv) not in pn:
            fails.append("package-manifest.packageName=%r no contiene la versión %s" % (pn, bv))
    else:
        fails.append("No se encontró ninguna versión de csproj para comparar")
    return fails


def main():
    versions, pm = collect()
    print("csproj AssemblyVersion: %s" % ", ".join("%s=%s" % (k, v) for k, v in sorted(versions.items())))
    print("package-manifest: bundleVersion=%r packageName=%r"
          % (pm.get("bundleVersion"), pm.get("packageName")))
    fails = check(versions, pm)
    if not fails:
        print("[PASS] Las versiones de csproj y package-manifest coinciden.")
        return 0
    print("[FAIL] Las versiones no coinciden:")
    for f in fails:
        print("  -", f)
    return 1


def selftest():
    versions, pm = collect()
    assert not check(versions, pm), "La autoprueba requiere que las versiones actuales coincidan"
    import copy
    cases = []

    a = copy.deepcopy(versions)
    a[sorted(a)[0]] = "9.9.9"
    cases.append(("csproj no coinciden", check(a, copy.deepcopy(pm))))

    b = copy.deepcopy(pm)
    b["bundleVersion"] = "0.0.1"
    cases.append(("manifest y csproj no coinciden", check(copy.deepcopy(versions), b)))

    c = copy.deepcopy(pm)
    c["packageName"] = "TIA_MCP_Delivery_sin_version"
    cases.append(("packageName sin versión", check(copy.deepcopy(versions), c)))

    ok = True
    for label, fails in cases:
        caught = bool(fails)
        print("  Inyección %-22s -> %s" % (label, "detectada OK" if caught else "!! no detectada"))
        ok = ok and caught
    print("Autoprueba de inyección de errores: " + ("PASS" if ok else "FAIL"))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(selftest() if "--selftest" in sys.argv else main())
