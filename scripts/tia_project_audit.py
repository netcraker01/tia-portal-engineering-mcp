#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Auditoría de proyectos TIA (solo lectura) v0.2: recopilación, análisis e informe.

De extremo a extremo (inicia el motor; no debe haber otro TiaMcpServer en ejecución):
    python tia_project_audit.py --collect --project "<apXX>" --software <nombre_PLC> --out report.md
Sin conexión (utiliza JSON recopilados previamente; apto para CI):
    python tia_project_audit.py --skeleton s.json --hierarchy h.json --out report.md
Niveles: P1 uso incorrecto o retrabajo · P2 mantenibilidad · INFO hechos.
Cada hallazgo incluye pruebas, impacto y recomendaciones; el informe indica lo no cubierto.
"""
import argparse, json, os, re, subprocess, sys, time
from collections import Counter
from datetime import datetime

sys.stdout.reconfigure(encoding="utf-8")
SEV = {"P1": 0, "P2": 1, "INFO": 2}
ENGINE_DEFAULT = (r"C:\Users\106905\Downloads\TIA_MCP_V18_Work\TIA_MCP_Delivery_v2.3.0_20260704"
                  r"\tools\tiaportal-mcp\src\TiaMcpServer\bin-v20\Release\net48\TiaMcpServer.exe")


class McpClient:
    def __init__(self, engine):
        self.p = subprocess.Popen([engine], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                  stderr=subprocess.PIPE, text=True, encoding="utf-8",
                                  bufsize=1, cwd=os.path.dirname(engine))
        self.id = 0
        self._read(self._send("initialize", {"protocolVersion": "2024-11-05", "capabilities": {},
                                             "clientInfo": {"name": "tia-audit", "version": "1"}}), 60)
        self._send("notifications/initialized", notify=True)

    def _send(self, method, params=None, notify=False):
        msg = {"jsonrpc": "2.0", "method": method}
        if params is not None:
            msg["params"] = params
        if not notify:
            self.id += 1
            msg["id"] = self.id
        self.p.stdin.write(json.dumps(msg, ensure_ascii=False) + "\n"); self.p.stdin.flush()
        return None if notify else self.id

    def _read(self, want, timeout=300):
        t0 = time.time()
        while time.time() - t0 < timeout:
            line = self.p.stdout.readline()
            if not line:
                return {"__eof__": True}
            line = line.strip()
            if not line:
                continue
            try:
                o = json.loads(line)
            except Exception:
                continue
            if o.get("id") == want:
                return o
        return {"__timeout__": True}

    def call(self, tool, args, timeout=300):
        return self._read(self._send("tools/call", {"name": tool, "arguments": args}), timeout)

    @staticmethod
    def payload(resp):
        if "result" not in resp:
            raise RuntimeError("Error al llamar a la herramienta: " + json.dumps(resp.get("error", resp), ensure_ascii=False)[:400])
        c = resp["result"].get("content") or []
        if not c:
            return {}
        try:
            outer = json.loads(c[0].get("text", ""))
        except Exception:
            return {}
        if isinstance(outer, dict) and isinstance(outer.get("message"), str):
            try:
                return json.loads(outer["message"])
            except Exception:
                return outer
        return outer

    def close(self):
        try:
            self.p.stdin.close(); self.p.terminate(); self.p.wait(timeout=10)
        except Exception:
            pass


def collect(engine, project, software):
    """Recopila datos y falla ante cualquier error para no informar de éxito con datos vacíos."""
    name = os.path.splitext(os.path.basename(project))[0]
    c = McpClient(engine)
    try:
        att = c.call("AttachToOpenProject", {"projectName": name}, 120)
        if "result" not in att:
            op = c.call("OpenProject", {"path": project}, 300)
            if "result" not in op:
                raise RuntimeError("Error al abrir el proyecto: "
                                   + json.dumps(op.get("error", op), ensure_ascii=False)[:500]
                                   + " | También falló Attach: "
                                   + json.dumps(att.get("error", att), ensure_ascii=False)[:300])

        sk = c.payload(c.call("GetProjectSkeleton", {"softwarePath": software}, 180))
        meta = sk.get("meta", sk) or {}
        if not meta.get("blockCount"):
            reason = meta.get("unresolvedReason") or meta.get("diag_unresolvedReason")
            if meta.get("success") is False and reason:
                raise RuntimeError(f"No se resolvió el proyecto; se rechaza el informe (software='{software}'): {reason}"
                                   f"Respuesta original: {json.dumps(sk, ensure_ascii=False)[:500]}")
            raise RuntimeError(f"Se recopilaron 0 bloques; se rechaza el informe (software='{software}'). "
                               f"Respuesta original: {json.dumps(sk, ensure_ascii=False)[:500]}")

        hi = c.payload(c.call("GetBlocksWithHierarchy", {"softwarePath": software}, 300))
        if not (hi or {}).get("root"):
            raise RuntimeError("La jerarquía de bloques está vacía; se rechaza el informe (skeleton contiene bloques, pero hierarchy está vacío: comprueba softwarePath y el estado del proyecto)")
        return sk, hi
    finally:
        c.close()


def bucket(n):
    for lim, tag in ((100, "<100"), (1000, "100-999"), (10000, "1k-9.9k"), (100000, "10k-99k")):
        if n < lim:
            return tag
    return ">=100k"


def flatten(node, path="", out=None):
    out = out if out is not None else []
    for g in (node.get("groups") or []):
        flatten(g, path + "/" + (g.get("name") or ""), out)
    for b in (node.get("blocks") or []):
        out.append((path or "/", b.get("typeName"), b.get("name"), b))
    return out


def all_groups(node, path="", acc=None):
    acc = acc if acc is not None else []
    for g in (node.get("groups") or []):
        p = path + "/" + (g.get("name") or "")
        acc.append((p, len(g.get("blocks") or []), len(g.get("groups") or [])))
        all_groups(g, p, acc)
    return acc


PREFIX = re.compile(r"^(FB|FC|DB|OB)_", re.I)
BAD = re.compile(r"[\s\u3000\uFF00-\uFFEF]")


CALL_RE = re.compile(r'<CallInfo\b[^>]*\bName="([^"]+)"')
KIND_RE = re.compile(r"<SW\.Blocks\.(FB|FC|OB|GlobalDB|InstanceDB)\b")


def scan_block_dir(root_dir):
    """Analiza el directorio SimaticML de ExportBlocks y obtiene tipos y llamadas.

    Solo lee archivos, sin conectar con TIA ni modificar XML.
    Devuelve {nombre_del_bloque: {"kind": ..., "callees": set()}}.
    Ejemplo de referencia: <CallInfo UId="29" BlockType="FB" Name="UN_01_PackML_ModuleSum">.
    """
    out = {}
    for name in sorted(os.listdir(root_dir)):
        if not name.lower().endswith(".xml"):
            continue
        path = os.path.join(root_dir, name)
        try:
            with open(path, "r", encoding="utf-8", errors="replace") as fh:
                raw = fh.read()
        except Exception as ex:
            # Comunicar los errores de lectura para no confundir cero bloques analizados con ausencia de huérfanos.
            out[os.path.splitext(name)[0]] = {"kind": "?", "callees": set(), "error": str(ex)}
            continue
        kind_m = KIND_RE.search(raw)
        kind = kind_m.group(1) if kind_m else "?"
        callees = set(CALL_RE.findall(raw))
        out[os.path.splitext(name)[0]] = {"kind": kind, "callees": callees}
    return out


def audit(sk, hi, block_index=None, naming=False):
    meta = (sk or {}).get("meta", sk) or {}
    counts, total = meta.get("counts", {}) or {}, meta.get("blockCount", 0) or 0
    groups = meta.get("topLevelGroups", []) or []
    loose = meta.get("topLevelBlocks", []) or []
    nums = {"FB": meta.get("usedFbNumbers") or [], "FC": meta.get("usedFcNumbers") or [],
            "DB": meta.get("usedDbNumbers") or [], "OB": meta.get("usedObNumbers") or []}
    I = []

    def add(rule, sev, ev, imp, adv):
        I.append({"rule": rule, "severity": sev, "evidence": ev, "impact": imp, "advice": adv})

    if loose:
        add("R1 Bloques sueltos en la raíz", "P2", f"Hay {len(loose)} bloques directamente en la raíz: {', '.join(loose[:10])}",
            "Los bloques sueltos no pertenecen a grupos de dispositivos o tareas y pueden pasar desapercibidos.",
            "Usa MoveBlocksToGroup para asignarlos al grupo correspondiente (por ejemplo, VersionRecord → 50_Data).")

    for a, b in (("FB", "FC"), ("FB", "DB"), ("FC", "DB")):
        hit = sorted(set(nums[a]) & set(nums[b]))
        if hit:
            add(f"R2 Números compartidos entre tipos {a}/{b}", "INFO",
                f"{a} y {b} comparten {len(hit)} números: {', '.join(map(str, hit[:12]))}" + (" …" if len(hit) > 12 else ""),
                "TIA lo permite y no afecta a la compilación ni a la ejecución, pero puede confundirse el objeto al revisar referencias.",
                "No es obligatorio cambiarlo; si se hace, asigna intervalos por tipo solo a los bloques nuevos.")

    sc = {}
    for t, arr in nums.items():
        if arr:
            bk = Counter(bucket(x) for x in arr)
            if len(bk) >= 3:
                sc[t] = (len(arr), bk)
    if sc:
        add("R3 Numeración sin intervalos", "P2",
            "; ".join(f"{t}: {n} elementos abarcan {len(bk)} órdenes de magnitud (" + ", ".join(f"{k}={v}" for k, v in sorted(bk.items())) + ")"
                     for t, (n, bk) in sc.items()),
            "Los números de un mismo tipo abarcan varios órdenes de magnitud, lo que indica falta de una convención común.",
            "Define intervalos de numeración para los bloques nuevos; no se recomienda renumerar masivamente los existentes por sus referencias cruzadas.")

    bad = [g for g in groups if not re.match(r"^\d{2,3}_", g)]
    if naming and bad:
        add("R4 Grupos sin prefijo numérico", "P2", f"{len(bad)}/{len(groups)} grupos de primer nivel no cumplen 'NN_nombre': {', '.join(bad[:10])}",
            "Mezclar nombres con y sin número dificulta la ordenación y la comprensión de la jerarquía.", "Unifica los prefijos de dos dígitos.")

    for t, arr in nums.items():
        if len(arr) >= 10 and max(arr) >= 1000:
            d = len(arr) / max(arr)
            if d < 0.05:
                add(f"R5 Espacio de numeración disperso ({t})", "INFO", f"Número máximo {max(arr)}, {len(arr)} elementos, ocupación {d:.1%}",
                    "No afecta a la corrección; al añadir números pueden mezclarse intervalos.", "Prioriza los huecos al asignar números.")

    if hi:
        root = hi.get("root", {})
        blocks, grp = flatten(root), all_groups(root)

        # R0: el esqueleto y la jerarquía deben describir los mismos bloques.
        h_total = len(blocks)
        if total and h_total != total:
            add("R0 Las fuentes de datos no coinciden", "P1",
                f"El esqueleto indica blockCount={total}; la jerarquía contiene {h_total} bloques",
                "Las fuentes no describen los mismos objetos; sus conclusiones no son fiables.",
                "Recopila de nuevo el esqueleto y la jerarquía para el mismo proyecto y softwarePath.")
        hb = Counter(t for (_p, t, _n, _b) in blocks)
        pairs = {"FB": hb.get("FB", 0), "FC": hb.get("FC", 0), "OB": hb.get("OB", 0),
                 "DB": hb.get("GlobalDB", 0) + hb.get("InstanceDB", 0)}
        mism = {k: (counts.get(k, 0), v) for k, v in pairs.items() if counts and counts.get(k, 0) != v}
        if mism:
            add("R0b Los recuentos por tipo no coinciden", "P1",
                "; ".join(f"{k}: esqueleto {a} frente a jerarquía {b}" for k, (a, b) in sorted(mism.items())),
                "Los recuentos difieren entre fuentes, lo que indica diferencias de alcance o clasificación.",
                "Comprueba si faltan subgrupos o si DB se divide en InstanceDB/GlobalDB.")

        inc = [n for (_p, _t, n, b) in blocks if b.get("isConsistent") is False]
        if inc:
            add("R7 Hay bloques sin compilar", "P1",
                f"{len(inc)}/{len(blocks)} bloques tienen isConsistent=false; ejemplos: {', '.join(inc[:10])}",
                "Openness no puede exportar bloques sin compilar y la descarga se rechaza por inconsistencia.",
                "Ejecuta CompileAndDiagnosePlc y resuelve los errores antes de modificar estos bloques.")

        kp = [n for (_p, _t, n, b) in blocks if b.get("isKnowHowProtected") is True]
        if kp:
            add("R8 Bloques protegidos por know-how", "P2", f"{len(kp)} bloques protegidos; ejemplos: {', '.join(kp[:10])}",
                "Openness no puede leer la lógica interna ni exportar el código fuente; para modificarlos hay que desbloquearlos manualmente en TIA.",
                "Confirma si aún necesitan protección e indica quién custodia la contraseña en la documentación.")

        mm = [f"{n}({t})" for (_p, t, n, _b) in blocks
              if PREFIX.match(n or "") and t and PREFIX.match(n).group(1).upper() != t.upper()]
        if naming and mm:
            add("R9 El prefijo del bloque no coincide con su tipo", "P2", f"{len(mm)} bloques; ejemplos: {', '.join(mm[:10])}",
                "El prefijo no coincide con el tipo real, por lo que identificar el tipo por el nombre puede inducir a error.", "Renombra según el tipo sin cambiar los números.")

        # Solo bloques del usuario: TIA genera los nombres de OB del sistema y no pueden cambiarse.
        USER_TYPES = ("FB", "FC", "GlobalDB", "InstanceDB")
        bn = [n for (_p, t, n, _b) in blocks if t in USER_TYPES and BAD.search(n or "")]
        if naming and bn:
            add("R10 Nombres con espacios o caracteres de ancho completo", "P2", f"{len(bn)} bloques; ejemplos: {', '.join(bn[:10])}",
                "Los espacios en nombres de bloques deben escaparse en rutas de Openness y parámetros de scripts. "
                "(Los OB del sistema quedan excluidos: TIA genera sus nombres y no pueden modificarse.)",
                "Usa nombres con guiones bajos ('Valve Ctrl' → 'ValveCtrl').")

        emp = [p for (p, nb, ng) in grp if nb == 0 and ng == 0]
        if emp:
            add("R11 Grupos vacíos", "INFO", f"{len(emp)} grupos vacíos; ejemplos: {', '.join(emp[:8])}",
                "No afecta al funcionamiento, pero puede hacer pensar que falta contenido.", "Elimínalos después de confirmar que no se necesitan.")

        langs = Counter(b.get("programmingLanguage") or "?" for (_p, _t, _n, b) in blocks)
        if langs:
            add("R12 Distribución de lenguajes", "INFO", ", ".join(f"{k}={v}" for k, v in langs.most_common()),
                "La mezcla de lenguajes afecta a la mantenibilidad y al análisis automático (LAD es más difícil de analizar que SCL).", "Ténlo en cuenta; prioriza SCL para bloques nuevos.")

    if block_index:
        # No llamar blocks a este parámetro: la variable local de la jerarquía lo sobrescribiría.
        callers = {}
        for caller, info in block_index.items():
            for callee in info["callees"]:
                callers.setdefault(callee, set()).add(caller)
        # Considerar solo bloques presentes para no tratar bloques de biblioteca o sistema como huérfanos.
        known = {n for n, i in block_index.items() if i["kind"] in ("FB", "FC")}
        orphans = sorted(n for n in known if not (callers.get(n, set()) & known))
        if orphans:
            add("R13 Posibles bloques huérfanos (sin llamadores)", "P2",
                f"{len(orphans)}/{len(known)} bloques FB/FC no tienen llamadores en los bloques exportados: {', '.join(orphans[:12])}"
                + (" …" if len(orphans) > 12 else ""),
                "Pueden ser código sin usar, pero también tener referencias HMI / OPC o indirectas, "
                "o llamadores fuera de la exportación. Esta regla es heurística y no justifica por sí sola la eliminación.",
                "Comprueba cada caso con GetCrossReferences o referencias cruzadas en TIA; archiva antes de eliminar.")
        # La conclusión solo cubre los bloques exportados.
        add("R13b Cobertura del grafo de llamadas", "INFO",
            f"Se analizaron {len(block_index)} bloques exportados ({len(known)} FB/FC)",
            "La conclusión solo cubre estos bloques: los llamadores no exportados pueden inflar el número de huérfanos.",
            "Para una conclusión completa, exporta todos los bloques (aproximadamente 3-5 segundos por bloque; 363 bloques tardan 18-30 minutos).")

    if total >= 300:
        add("R6 Tamaño del proyecto", "INFO",
            f"{total} bloques (FB {counts.get('FB',0)} / FC {counts.get('FC',0)} / DB {counts.get('DB',0)} / OB {counts.get('OB',0)}), {len(groups)} grupos de primer nivel",
            "El tamaño justifica auditorías y documentación automáticas.", "Incluye auditorías periódicas y generación de documentación por bloque.")

    I.sort(key=lambda x: SEV.get(x["severity"], 9))
    return {"generated": datetime.now().strftime("%Y-%m-%d %H:%M"), "total": total, "counts": counts,
            "groups": len(groups), "has_hi": bool(hi), "issues": I}


def render(r, source):
    L = ["# Informe de auditoría de proyecto TIA\n",
         f"- Fecha de generación: {r['generated']}",
         f"- Fuente de datos: {source} (solo lectura, proyecto sin modificar)",
         f"- Tamaño: **{r['total']} bloques** · FB {r['counts'].get('FB',0)} / FC {r['counts'].get('FC',0)} / "
         f"DB {r['counts'].get('DB',0)} / OB {r['counts'].get('OB',0)} · {r['groups']} grupos de primer nivel",
         f"- Comprobación por bloque: {'activada' if r['has_hi'] else 'desactivada (solo se proporcionó skeleton)'}\n"]
    c = Counter(i["severity"] for i in r["issues"])
    L += ["## 1. Resumen de conclusiones\n", "| Nivel | Significado | Cantidad |", "|---|---|---|",
          f"| P1 | Puede causar uso incorrecto o retrabajo | {c.get('P1',0)} |", f"| P2 | Afecta a la mantenibilidad | {c.get('P2',0)} |",
          f"| INFO | Estadísticas | {c.get('INFO',0)} |", ""]
    need = c.get("P1", 0) + c.get("P2", 0)
    L.append(f"**Requieren atención: {need} elementos** (sin INFO)\n" if need else "**No se encontraron problemas estructurales.**\n")
    L.append("## 2. Lista de problemas\n")
    for n, i in enumerate(r["issues"], 1):
        L += [f"### {n}. [{i['severity']}] {i['rule']}\n", f"- **Pruebas**: {i['evidence']}",
              f"- **Impacto**: {i['impact']}", f"- **Recomendación**: {i['advice']}\n"]
    L += ["## 3. Cobertura de esta versión\n",
          "Cubierto: contraste de fuentes (R0/R0b), bloques sueltos, números compartidos, intervalos y dispersión, "
          "bloques sin compilar, protección know-how, grupos vacíos, lenguajes, tamaño y huérfanos (R13, heurístico, requiere --blocks).\n",
          "**No se comprueba por defecto** (depende del marco del usuario; activar con --naming-check): prefijos de grupos y bloques, tipos y caracteres especiales.\n",
          "**No cubierto** (próxima versión): variables sin usar, convenciones de tablas de variables y conformidad con AF/ISA-88; "
          "sin --blocks no se evalúan huérfanos y las conclusiones solo cubren los bloques exportados.\n"]
    return "\n".join(L)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--skeleton"); ap.add_argument("--hierarchy"); ap.add_argument("--blocks")
    ap.add_argument("--collect", action="store_true")
    ap.add_argument("--engine", default=ENGINE_DEFAULT)
    ap.add_argument("--project"); ap.add_argument("--software", default="PLC_1")
    ap.add_argument("--out")
    ap.add_argument("--naming-check", action="store_true",
                    help="Activa las comprobaciones de nombres (prefijos de grupos y bloques y caracteres especiales). Desactivadas por defecto: dependen del marco del usuario.")
    a = ap.parse_args()

    if a.collect:
        if not a.project:
            sys.exit("--collect requiere --project")
        try:
            sk, hi = collect(a.engine, a.project, a.software)
        except Exception as e:
            print(f"[Error de recopilación] {e}")
            sys.exit(2)
        src = f"Recopilación del motor ({a.project})"
        if a.out:
            base = os.path.splitext(a.out)[0]
            json.dump(sk, open(base + ".skeleton.json", "w", encoding="utf-8"), ensure_ascii=False)
            json.dump(hi, open(base + ".hierarchy.json", "w", encoding="utf-8"), ensure_ascii=False)
    else:
        if not a.skeleton:
            sys.exit("El análisis sin conexión requiere --skeleton")
        sk = json.load(open(a.skeleton, encoding="utf-8-sig"))
        hi = json.load(open(a.hierarchy, encoding="utf-8-sig")) if a.hierarchy else None
        src = a.skeleton + (f" + {a.hierarchy}" if a.hierarchy else "")
        if a.blocks:
            src += f" + {a.blocks} (directorio de bloques exportados)"

    blocks = scan_block_dir(a.blocks) if a.blocks else None
    if a.blocks and not blocks:
        sys.exit(f"El directorio --blocks no contiene archivos .xml analizables: {a.blocks}")
    r = audit(sk, hi, blocks, naming=a.naming_check)
    md = render(r, src)
    if a.out:
        open(a.out, "w", encoding="utf-8").write(md)
        print(f"Escrito en {a.out}")
        for i in r["issues"]:
            print(f"  [{i['severity']}] {i['rule']}")
    else:
        print(md)


if __name__ == "__main__":
    main()
