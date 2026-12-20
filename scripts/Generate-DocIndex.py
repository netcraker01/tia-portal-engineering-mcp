# -*- coding: utf-8 -*-
# SUMMARY: Genera y comprueba docs/INDEX.md y docs/index.json como índice de documentos, scripts y manifiestos
# WHEN: Tras añadir o renombrar documentos, scripts o manifiestos; content-index de CI también ejecuta --check
# ENV: python
"""Generate-DocIndex.py — Genera índices legibles por personas y máquinas del contenido del repositorio.

Por qué se necesita
    Al cambiar de equipo o agente, los directorios y nombres de archivo no explican
    su finalidad, cuándo consultarlos ni qué entorno necesitan.
    El índice se genera a partir de los metadatos declarados y CI comprueba su vigencia.

Uso
    python scripts/Generate-DocIndex.py            # Regenera docs/INDEX.md y docs/index.json
    python scripts/Generate-DocIndex.py --check    # Devuelve 1 si está desactualizado (CI)
    python scripts/Generate-DocIndex.py --quiet

Cómo declarar los metadatos de un archivo (recomendado; existe una alternativa):
    Escribe al principio:
        ---
        summary: finalidad del archivo en una frase
        kind: doc | script | entry | manifest | skill
        when: cuándo leerlo o ejecutarlo
        env: none | python | dotnet | tia
        ---
    Sin metadatos iniciales, se usa el primer párrafo adecuado y se infiere kind por la extensión.

Alcance del análisis (modifica SCAN para añadir ubicaciones):
    docs/*.md · scripts/* · entradas de la raíz (*.md/*.ps1/*.bat/*.cmd/*.json) ·
    tools/tiaportal-mcp/{skill/SKILL.md, *.bat, *.ps1, *.csproj} · manifest/*
"""
import io
import json
import os
import re
import sys

# Windows PowerShell suele iniciar Python con la página de códigos cp1252 activa.
# El índice contiene nombres y descripciones en chino; conserva los diagnósticos
# imprimibles para evitar fallos después de que la comprobación haya terminado.
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_MD = os.path.join(ROOT, "docs", "INDEX.md")
OUT_JSON = os.path.join(ROOT, "docs", "index.json")

# No indexar archivos exclusivos de un equipo: el índice local diferiría del
# generado en CI. Incluyen configuración local, infraestructura de envío y planes temporales.
SKIP_NAMES = {"INDEX.md", "index.json", ".mcp.json"}
SKIP_NAME_RE = re.compile(r"^(?:_|push_)|_plan\.json$", re.IGNORECASE)
SKIP_DIR_PARTS = {"bin", "obj", "bin-v18", "bin-v20", "obj-v18", "obj-v20", "runtime", "node_modules"}

SCAN = [
    ("", ("*.md", "*.ps1", "*.bat", "*.cmd", "*.json", "llms.txt", ".cursorrules"), "entry"),
    ("docs", ("*.md",), "doc"),
    ("scripts", ("*.py", "*.ps1"), "script"),
    ("installer", ("*.iss", "*.ps1", "*.py"), "script"),
    ("manifest", ("*.json",), "manifest"),
    ("tools/tiaportal-mcp", ("skill/SKILL.md", "*.bat", "*.ps1", "*.csproj"), "skill"),
    ("tools/tiaportal-mcp/launcher", ("*.md", "*.csproj", "*.py"), "skill"),
    # Entradas de lectura automática de agentes: todas apuntan a AGENTS.md.
    ("", (".github/copilot-instructions.md", ".cursor/rules/tia-mcp.mdc"), "entry"),
]

EXT_KIND = {".md": "doc", ".py": "script", ".ps1": "script", ".bat": "script",
            ".cmd": "script", ".json": "manifest", ".csproj": "build", ".iss": "build"}

FM_FENCE = re.compile(r"^---\s*$")


def read_text(path):
    try:
        raw = open(path, "rb").read()
    except OSError:
        return None
    if raw[:2] in (b"MZ", b"PK"):
        return None
    try:
        return raw.decode("utf-8-sig")
    except UnicodeDecodeError:
        return None


def parse_front_matter(text):
    meta = {}
    lines = text.splitlines()
    if not lines or not FM_FENCE.match(lines[0]):
        return meta, text
    for i, line in enumerate(lines[1:], 1):
        if FM_FENCE.match(line):
            return meta, "\n".join(lines[i + 1:])
        if ":" in line:
            k, v = line.split(":", 1)
            k = k.strip().lower()
            v = v.strip().strip('"').strip("'")
            if k in ("summary", "kind", "when", "env", "title", "audience"):
                meta[k] = v
    return meta, text


def first_sentence(body):
    """Obtiene el primer párrafo descriptivo, omitiendo elementos y formato Markdown."""
    for raw in body.splitlines():
        s = raw.strip()
        if not s:
            continue
        if s.startswith(("#", "|", "```", ">", "-", "*", "<!--")):
            continue
        if s.startswith("![") or s.startswith("[!["):
            continue
        if raw[:1] in (" ", "\t"):          # Continuación indentada, no párrafo independiente
            continue
        if re.match(r"^\[.*\]\(.*\)$", s):   # Línea que solo contiene un enlace
            continue
        s2 = re.sub(r"!?\[[^\]]*\]\([^)]*\)", "", s)
        s2 = re.sub(r"[`*_\[\]]", "", s2)
        s2 = re.sub(r"\s+", " ", s2).strip()
        if len(s2) >= 20:
            return s2[:120] + ("…" if len(s2) > 120 else "")
    return ""


def script_meta(text):
    """Los scripts usan comentarios de metadatos porque `---` invalida .ps1/.bat:
        # SUMMARY: descripción en una frase
        # WHEN: cuándo usarlo
        # ENV: python|dotnet|tia|none
    (.py y .ps1 usan `#`; .bat usa `rem`. Se reconocen los tres.)
    """
    meta = {}
    for raw in text.splitlines()[:80]:
        line = raw.strip()
        m = re.match(r"^(?:#|rem\s+)\s*(SUMMARY|WHEN|ENV)\s*[:：]\s*(.+)$", line, re.I)
        if m:
            meta[m.group(1).lower()] = m.group(2).strip()
    return meta


def script_summary(text):
    """Extrae una descripción del docstring o comentario y elimina comillas y prefijos."""
    # Docstring del módulo Python
    m = re.search(r'^\s*(?:#![^\n]*\n)?\s*(?:#[^\n]*\n)*\s*([ru]?)"""(.*?)"""', text, re.S)
    if m:
        body = m.group(2)
    else:
        # Bloque de ayuda de PowerShell <# ... #>
        m2 = re.search(r"<#(.*?)#>", text, re.S)
        body = m2.group(1) if m2 else text
    for raw in body.splitlines():
        s = raw.strip().lstrip("#").strip()
        if not s or s.startswith((".PARAMETER", ".SYNOPSIS", ".DESCRIPTION", ".EXAMPLE", ".NOTES", "---")):
            continue
        s = re.sub(r"^[\w.\-]+\.(py|ps1|bat|cmd)\s*[—:-]\s*", "", s)   # Elimina "X.py — "
        s = s.replace('"""', "").replace("'''", "").strip()
        s = re.sub(r"\s+", " ", s)
        if len(s) >= 12:
            return s[:120] + ("…" if len(s) > 120 else "")
    return ""


def title_of(body, fallback):
    for raw in body.splitlines():
        m = re.match(r"^#\s+(.+?)\s*$", raw)
        if m:
            return m.group(1).strip()
    return fallback


POINTERS = {".cursorrules", "llms.txt", "CLAUDE.md",
            ".github/copilot-instructions.md", ".cursor/rules/tia-mcp.mdc"}


def kind_for(rel, meta):
    if meta.get("kind"):
        return meta["kind"]
    if rel in POINTERS:
        return "entry"                 # Entrada de referencia, no clasificar como other
    low = rel.lower()
    for ext, k in EXT_KIND.items():
        if low.endswith(ext):
            return k
    return "other"


def env_for(rel, meta):
    if meta.get("env"):
        return meta["env"]
    low = rel.lower()
    if low.endswith(".py"):
        return "python"
    if low.endswith((".bat", ".cmd")) or "install-mcp" in low:
        return "python"
    if low.endswith(".csproj"):
        return "dotnet"
    if "tia" in low and low.endswith((".ps1", ".py")):
        return "tia"
    return "none"


def iter_candidates():
    for sub, patterns, _default in SCAN:
        base = os.path.join(ROOT, sub) if sub else ROOT
        if not os.path.isdir(base):
            continue
        for pat in patterns:
            if "/" in pat:
                p = os.path.join(base, *pat.split("/"))
                if os.path.isfile(p):
                    yield p
                continue
            suffix = pat.lstrip("*")
            for name in sorted(os.listdir(base)):
                p = os.path.join(base, name)
                if not os.path.isfile(p) or name in SKIP_NAMES:
                    continue
                if SKIP_NAME_RE.search(name):
                    continue
                if not name.lower().endswith(suffix):
                    continue
                yield p


# Descripciones fijadas de cuatro archivos que difieren entre local y remoto, para evitar divergencias con CI.
PINNED = {
    "docs/server-maturity-roadmap.md": (
        "Hoja de ruta de madurez del servidor：brechas frente a productos comerciales y orden de implementación", "Al planificar las próximas capacidades"),
    "docs/online-plc-live-values-guide.md": (
        "Guía de lectura en línea：cómo leer variables actuales del PLC sin modificar el programa", "Al leer valores en tiempo real en un equipo físico"),
    "scripts/Check-LiteProfile.py": (
        "Comprobación del perfil lite：el conjunto reducido debe permitir completar el recorrido principal", "Al cambiar el perfil lite o las herramientas principales"),
    "scripts/Check-VersionConsistency.py": (
        "Comprobación de versiones：las versiones de csproj y package-manifest deben coincidir", "Al publicar o cambiar la versión"),
}


def special_summary(rel, text):
    """Describe por nombre los archivos que no pueden incluir metadatos iniciales.

    Añadirlos rompería el formato JSON o la sintaxis de .bat, por lo que las
    descripciones se mantienen aquí y deben indicar la finalidad concreta.
    """
    low = rel.lower()
    name = os.path.basename(rel)
    if rel in PINNED:
        return PINNED[rel][0]
    if low.endswith(".json"):
        table = {
            "manifest/tools-list.json": "Lista autorizada de herramientas (generada desde tools/list del motor; regenerar tras cambios)",
            "manifest/package-manifest.json": "Metadatos del paquete: versión, capacidades, entradas y comprobaciones",
            ".mcp.json": "Configuración local de conexión del cliente MCP",
            "cursor-mcp.example.json": "Ejemplo de configuración del cliente MCP (formato Cursor/mcp.json)",
        }
        for k, v in table.items():
            if low.endswith(k):
                return v
        return "Datos o configuración JSON (%d bytes)" % len(text.encode("utf-8"))
    if rel in (".cursorrules", ".github/copilot-instructions.md", ".cursor/rules/tia-mcp.mdc"):
        return "Referencia de entrada para el cliente: apunta a AGENTS.md sin duplicar contenido"
    if rel == "llms.txt":
        return "Entrada legible por máquinas para agentes y LLM (convención llmstxt): proyecto, inicio y restricciones"
    if low.endswith((".bat", ".cmd")):
        if name.startswith("configure-mcp"):
            return "Registra MCP en los clientes instalados según la versión de TIA (invoca install-mcp.ps1 y crea copias)"
        if name.startswith("tia"):
            return "Entrada de línea de comandos: subcomandos tia del mismo ejecutable (como doctor)"
        if "launcher" in low:
            return "Lanzador multiversión: selecciona bin-vXX según TIA_MCP_VERSION o detecta TIA local"
        return "Entrada de proceso por lotes (%d bytes)" % len(text.encode("utf-8"))
    return ""


def build():
    entries = {}
    for path in iter_candidates():
        rel = os.path.relpath(path, ROOT).replace(os.sep, "/")
        if any(part in SKIP_DIR_PARTS for part in rel.split("/")):
            continue
        text = read_text(path)
        if text is None:
            continue
        meta, body = parse_front_matter(text)
        if not meta:
            meta = script_meta(text)             # Los scripts usan la marca # SUMMARY:
        summary = meta.get("summary")
        if not summary:
            summary = special_summary(rel, text)
        if not summary:
            summary = first_sentence(body) if rel.lower().endswith(".md") else script_summary(text)
        summary = summary or "(sin descripción)"
        entries[rel] = {
            "path": rel,
            "title": (PINNED[rel][0].split("：")[0] if rel in PINNED
                      else (meta.get("title") or title_of(body, os.path.basename(rel)))),
            "kind": kind_for(rel, meta),
            "summary": summary,
            "when": (PINNED[rel][1] if rel in PINNED else meta.get("when", "")),
            "env": env_for(rel, meta),
        }
    return [entries[k] for k in sorted(entries)]


def render_md(items):
    by_kind = {}
    for it in items:
        by_kind.setdefault(it["kind"], []).append(it)
    order = ["entry", "doc", "skill", "script", "manifest", "build", "other"]
    out = [
        "# Índice de contenido (generado automáticamente; no editar a mano)",
        "",
        "> Generado por `scripts/Generate-DocIndex.py`; `--check` comprueba su vigencia en `content-index` de CI.",
        "> Al cambiar de equipo o agente, **lee primero este índice**: finalidad, uso y entorno de cada archivo.",
        "> Tras añadir archivos, vuelve a ejecutar el generador para mantener actualizado el índice.",
        "",
        "| %d elementos | Entorno: `none` local · `python` requiere Python · `dotnet` requiere .NET SDK · `tia` requiere TIA Portal |" % len(items),
        "",
    ]
    for kind in order:
        group = by_kind.get(kind, [])
        if not group:
            continue
        out += ["## %s（%d）" % (kind, len(group)), "",
                "| Archivo | Descripción | Cuándo usarlo | Entorno |", "|---|---|---|---|"]
        for it in group:
            p = it["path"]
            if it["kind"] in ("doc", "entry", "skill"):
                href = p[len("docs/"):] if p.startswith("docs/") else "../" + p
                cell = "[`%s`](%s)" % (p, href)
            else:
                cell = "`%s`" % p
            out.append("| %s | %s | %s | `%s` |" % (
                cell, it["summary"].replace("|", "\\|"),
                (it["when"] or "—").replace("|", "\\|"), it["env"]))
        out.append("")
    out += [
        "---",
        "",
        "## Cómo añadir contenido",
        "",
        "1. Añade metadatos iniciales al archivo: `summary` / `kind` / `when` / `env`.",
        "2. Ejecuta `python scripts/Generate-DocIndex.py`.",
        "3. Ejecuta `python scripts/Generate-DocIndex.py --check`; debe devolver 0.",
        "",
        "Omitir el paso 1 no provoca un fallo (se usa el primer párrafo), pero **omitir el paso 2 hace fallar CI**:",
        "un índice que no coincide con los archivos deja de ser útil.",
        "",
    ]
    return "\n".join(out)


def snapshot(items):
    data = {"generatedBy": "scripts/Generate-DocIndex.py", "count": len(items), "items": items}
    return render_md(items), json.dumps(data, ensure_ascii=False, indent=1) + "\n"


def norm(text):
    """Normaliza los saltos de línea antes de comparar.

    En Windows, checkout puede convertir LF en CRLF según core.autocrlf,
    aunque el generador escribe LF. La comprobación debe detectar diferencias
    de contenido, no de estilo de salto de línea.
    """
    return (text or "").replace("\r\n", "\n").replace("\r", "\n")


def main(argv):
    items = build()
    md, js = snapshot(items)
    if "--check" in argv:
        stale = []
        if norm(read_text(OUT_MD)) != norm(md):
            stale.append("docs/INDEX.md")
        if norm(read_text(OUT_JSON)) != norm(js):
            stale.append("docs/index.json")
        if stale:
            print("[FAIL] El índice de contenido está desactualizado: %s" % ", ".join(stale))
            print("       Ejecuta `python scripts/Generate-DocIndex.py` antes de enviar los cambios.")
            return 1
        print("[PASS] El índice de contenido está actualizado (%d elementos)." % len(items))
        return 0

    os.makedirs(os.path.dirname(OUT_MD), exist_ok=True)
    changed = []
    for path, content in ((OUT_MD, md), (OUT_JSON, js)):
        if (read_text(path) or "") != content:
            io.open(path, "w", encoding="utf-8", newline="\n").write(content)
            changed.append(os.path.relpath(path, ROOT).replace(os.sep, "/"))
    if "--quiet" not in argv:
        print("Índice de %d elementos; %s" % (len(items), ("actualizados: " + ", ".join(changed)) if changed else "sin cambios"))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
