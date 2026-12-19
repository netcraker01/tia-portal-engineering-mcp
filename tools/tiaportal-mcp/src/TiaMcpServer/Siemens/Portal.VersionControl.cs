#if !TIA_V18 && !TIA_V19
using Microsoft.Extensions.Logging;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Tags;
using Siemens.Engineering.SW.Types;
using Siemens.Engineering.VersionControl;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// Partial: interfaz de control de versiones (VCI) de TIA Portal, usada a través de Openness en lugar de desde la interfaz gráfica.
    ///
    /// Por qué hace falta: un proyecto de TIA es un gran bloque binario y Git no puede hacer diff de él. VCI lo descompone: un *workspace*
    /// es una carpeta normal en disco, con un archivo de texto (.s7dcl / .xml) por cada objeto mapeado, que se puede comparar y confirmar (commit).
    /// Openness puede crear workspaces y sincronizar en ambos sentidos, de modo que toda la cadena «exportar → confirmar → revisar → restaurar» puede ejecutarse sin supervisión.
    ///
    /// 🔴 **Exclusivo de V20+**: el `Siemens.Engineering.dll` de la compilación V18 de este repositorio **no tiene** la API completa de VCI
    /// (comprobado: V18 carece de `MappedObject` / `MappedObjects` / `GetSupportedFileFormats` / `ExportObject` /
    /// `ConnectObject` / `FileNameWithoutExtension`; V20 los tiene todos). Por eso todo el archivo está protegido con `#if !TIA_V18`,
    /// con la misma convención que las 23 herramientas Unified del repositorio.
    ///
    /// ✅ **Comprobado en ejecución con V20 (2026-09-23)**: en una instancia aislada con un proyecto vacío recién creado, `GetVersionControlWorkspaces`
    /// **se devuelve con éxito** directamente ("0 workspaces", en lugar de "sin VersionControlInterface"); después,
    /// crear workspace → listar (`mappedObjects=0 | language=zh-CN`) → estado → sincronizar/mapear con dryRun: toda la cadena pasa.
    /// Por tanto la frase del proyecto original "VCI requires TIA Portal V21 or later" **no es cierta** (solo apuntaba a V21 y no se verificó en V20),
    /// y no debe usarse para restringir esta familia de nuevo a V21.
    ///
    /// ⚠️ Adaptación de este repositorio: la versión original **no envuelve** en `_sta.Run` (su modelo de hilos es distinto); en este repositorio todo acceso a Openness debe
    /// hacerse dentro del hilo PortalSta y **no debe sacar RCW fuera**. Por eso aquí cada método público se envuelve por completo en `_sta.Run` y solo devuelve datos normales.
    /// </summary>
    public partial class Portal
    {
        // El servicio VCI y los objetos proxy obtenidos a través de él deben mantenerse vivos durante toda la sesión: cuando se recolecta la instancia del servicio,
        // Openness invalida también los objetos obtenidos mediante ella, de modo que «el workspace obtenido en la llamada anterior lanza Access to a disposed object al usarlo ahora».
        // Solo se accede dentro de _sta.Run (siempre el mismo hilo PortalSta), por lo que no se viola «los RCW no se filtran».
        private static object? _vciOwnerProject;
        private static VersionControlInterface? _vciCached;
        private static readonly List<object> _vciKeepAlive = new List<object>();

        private static T KeepVci<T>(T o) where T : class
        {
            if (o != null) _vciKeepAlive.Add(o);
            return o!;
        }

        /// <summary>Obtiene (y almacena en caché) el servicio VCI de este proyecto. **Debe llamarse dentro de _sta.Run.**</summary>
        private VersionControlInterface RequireVciOnSta()
        {
            if (IsProjectNull())
            {
                _vciOwnerProject = null;
                _vciCached = null;
                _vciKeepAlive.Clear();
                throw new PortalException(PortalErrorCode.InvalidState,
                    "No hay ningún proyecto abierto. Primero usa Connect y después AttachToOpenProject / OpenProject.");
            }

            var project = _project;
            if (_vciCached != null && ReferenceEquals(_vciOwnerProject, project))
                return _vciCached;

            var vci = (project as IEngineeringServiceProvider)?.GetService<VersionControlInterface>();
            if (vci == null)
                throw new PortalException(PortalErrorCode.InvalidState,
                    "Este proyecto no expone ninguna VersionControlInterface (VCI). El TIA Portal en ejecución no "
                    + "ofrece VCI para este proyecto: VCI es una opción con licencia y requiere una compilación que la incluya.");

            _vciKeepAlive.Clear();
            _vciOwnerProject = project;
            _vciCached = vci;
            KeepVci(vci);
            return vci;
        }

        /// <summary>Todos los workspaces, incluidos los grupos de usuario anidados. Se evita deliberadamente yield: un iterador haría que los grupos intermedios se recolecten entre llamadas a MoveNext.</summary>
        private static List<Workspace> AllVciWorkspaces(VersionControlInterface vci)
        {
            var found = new List<Workspace>();
            var pending = new Stack<WorkspaceGroup>();
            pending.Push(KeepVci(vci.WorkspaceGroup));
            while (pending.Count > 0)
            {
                var g = pending.Pop();
                foreach (var w in KeepVci(g.Workspaces)) found.Add(KeepVci(w));
                foreach (var sub in KeepVci(g.Groups)) pending.Push(KeepVci(sub));
            }
            return found;
        }

        private static Workspace FindVciWorkspace(VersionControlInterface vci, string name)
        {
            var all = AllVciWorkspaces(vci);
            if (all.Count == 0)
                throw new PortalException(PortalErrorCode.NotFound,
                    "Este proyecto aún no tiene ningún workspace de control de versiones. Crea uno con "
                    + "CreateVersionControlWorkspace y después mapea objetos en él con ConnectProjectToWorkspace.");
            if (string.IsNullOrWhiteSpace(name)) return all[0];
            var hit = all.FirstOrDefault(w => string.Equals(w.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (hit == null)
                throw new PortalException(PortalErrorCode.NotFound,
                    "No hay ningún workspace llamado '" + name + "'. Disponibles: " + string.Join(", ", all.Select(w => w.Name)));
            return hit;
        }

        // ── Métodos públicos (todos con _sta.Run, devuelven datos normales) ──────────────

        public (List<string> Lines, string Message) ListVciWorkspaces()
        {
            return _sta.Run(() =>
            {
                var vci = RequireVciOnSta();
                var lines = new List<string>();
                foreach (var w in AllVciWorkspaces(vci))
                {
                    int mapped = 0;
                    try { mapped = w.MappedObjects.Count; } catch { }
                    string root = "";
                    try { root = w.RootPath?.FullName ?? ""; } catch { }
                    string lang = "-";
                    try { lang = w.WorkspaceLanguage?.ToString() ?? "-"; } catch { }
                    lines.Add(string.Format("{0} | folder={1} | mappedObjects={2} | language={3}",
                        w.Name, root, mapped, lang));
                }
                return (lines, lines.Count == 0
                    ? "Todavía no existe ningún workspace de control de versiones en este proyecto. Crea uno con "
                      + "CreateVersionControlWorkspace y después mapea objetos en él con ConnectProjectToWorkspace."
                    : lines.Count + " workspace(s) de control de versiones.");
            });
        }

        public string CreateVciWorkspace(string workspaceName, string folderPath)
        {
            return _sta.Run(() =>
            {
                if (string.IsNullOrWhiteSpace(workspaceName))
                    throw new PortalException(PortalErrorCode.InvalidParams, "CreateVersionControlWorkspace: workspaceName es obligatorio.");
                if (string.IsNullOrWhiteSpace(folderPath))
                    throw new PortalException(PortalErrorCode.InvalidParams, "CreateVersionControlWorkspace: folderPath es obligatorio.");

                var dir = new DirectoryInfo(folderPath.Trim());
                if (!dir.Exists)
                    throw new PortalException(PortalErrorCode.NotFound,
                        "CreateVersionControlWorkspace: folderPath no existe: " + dir.FullName + ". Crea primero la carpeta (o clona el repositorio).");

                var vci = RequireVciOnSta();
                var existing = AllVciWorkspaces(vci)
                    .FirstOrDefault(w => string.Equals(w.Name, workspaceName.Trim(), StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                    throw new PortalException(PortalErrorCode.InvalidState,
                        "Ya existe un workspace llamado '" + workspaceName + "'. Usa GetVersionControlWorkspaces para inspeccionarlo.");

                var group = KeepVci(vci.WorkspaceGroup);
                var ws = KeepVci(KeepVci(group.Workspaces).Create(workspaceName.Trim(), dir));
                return "Workspace '" + ws.Name + "' creado en " + dir.FullName
                     + ". Siguiente: ConnectProjectToWorkspace para mapear en él los objetos del proyecto y después "
                     + "SyncVersionControlWorkspace para escribirlos.";
            });
        }

        public (List<string> Lines, string Message) GetVciStatus(string workspaceName, bool changedOnly)
        {
            return _sta.Run(() =>
            {
                var vci = RequireVciOnSta();
                var ws = FindVciWorkspace(vci, workspaceName);

                var lines = new List<string>();
                int total = 0, differing = 0;
                foreach (var mo in KeepVci(ws.MappedObjects))
                {
                    total++;
                    string status;
                    // GetStatus() devuelve IndividualObjectCompareResult; su ToString() solo da el nombre del tipo,
                    // el veredicto real está en CompareState (Equal / Unequal / WorkspaceFileMissing).
                    try { status = mo.GetStatus().CompareState.ToString(); }
                    catch (Exception ex) { status = "Unknown(" + ex.Message + ")"; }
                    bool inSync = string.Equals(status, "Equal", StringComparison.OrdinalIgnoreCase);
                    if (!inSync) differing++;
                    if (changedOnly && inSync) continue;
                    string file = "?";
                    try
                    {
                        string d = "";
                        try { d = mo.DirectoryPath?.FullName ?? ""; } catch { }
                        string f = mo.FileNameWithoutExtension ?? "";
                        file = string.IsNullOrEmpty(d) ? f : d.TrimEnd('\\', '/') + "\\" + f;
                    }
                    catch { }
                    string fmt = "";
                    try { fmt = " | format=" + mo.FileFormat; } catch { }
                    string nm = "?";
                    try { nm = mo.FileNameWithoutExtension ?? "?"; } catch { }
                    lines.Add(string.Format("{0} | {1} | file={2}{3}", nm, status, file, fmt));
                }

                return (lines, string.Format(
                    "Workspace '{0}': {1} objeto(s) mapeado(s), {2} difieren de los archivos del workspace.{3}",
                    ws.Name, total, differing,
                    differing == 0
                        ? " El proyecto y el workspace están sincronizados: no hay nada que confirmar (commit)."
                        : " Llama a SyncVersionControlWorkspace(direction='ProjectToWorkspace') para escribir los cambios y después confirma (commit)."));
            });
        }

        public (List<string> Lines, string Message, bool Ok) SyncVciWorkspace(
            string direction, string workspaceName, bool dryRun, bool changedOnly)
        {
            return _sta.Run(() =>
            {
                SynchronizationMode mode;
                string d = (direction ?? "").Trim();
                if (d.Equals("ProjectToWorkspace", StringComparison.OrdinalIgnoreCase)) mode = SynchronizationMode.ProjectToWorkspace;
                else if (d.Equals("WorkspaceToProject", StringComparison.OrdinalIgnoreCase)) mode = SynchronizationMode.WorkspaceToProject;
                else
                    throw new PortalException(PortalErrorCode.InvalidParams,
                        "direction debe ser 'ProjectToWorkspace' (exportar para confirmar) o "
                        + "'WorkspaceToProject' (importar para restaurar); se recibió '" + direction + "'.");

                var vci = RequireVciOnSta();
                var ws = FindVciWorkspace(vci, workspaceName);

                // Openness rechaza sincronizar los mapeos con compare status = Equal ("Synchronize cannot be called on a
                // workspace mapping that has a compare status of equal"), por lo que no existe «forzar todo»;
                // los Equal siempre se omiten, y changedOnly solo decide si se intenta con los objetos de estado desconocido.
                var targets = new List<MappedObject>();
                int skippedEqual = 0;
                foreach (var mo in KeepVci(ws.MappedObjects))
                {
                    string st;
                    try { st = mo.GetStatus().CompareState.ToString(); } catch { st = "Unknown"; }
                    if (string.Equals(st, "Equal", StringComparison.OrdinalIgnoreCase)) { skippedEqual++; continue; }
                    if (changedOnly && string.Equals(st, "Unknown", StringComparison.OrdinalIgnoreCase)) continue;
                    targets.Add(mo);
                }

                string wsRoot = "?";
                try { wsRoot = ws.RootPath?.FullName ?? "?"; } catch { }

                if (targets.Count == 0)
                    return (new List<string>(),
                        "Workspace '" + ws.Name + "': no hay nada que sincronizar; todos los objetos mapeados ya están sincronizados.", true);

                string SafeName(MappedObject mo)
                {
                    try { return mo.FileNameWithoutExtension ?? "?"; } catch { return "?"; }
                }

                var lines = new List<string>();
                if (dryRun)
                {
                    foreach (var mo in targets) lines.Add(SafeName(mo) + " | se sincronizaría " + mode);
                    return (lines, string.Format(
                        "SIMULACIÓN (dryRun): no se ha escrito nada. {0} objeto(s) se sincronizarían ({1}) en el workspace '{2}' (carpeta {3}). "
                        + "Vuelve a llamar con dryRun=false para ejecutarlo.",
                        targets.Count, mode, ws.Name, wsRoot), true);
                }

                int ok = 0, failed = 0;
                foreach (var mo in targets)
                {
                    try { mo.Synchronize(mode); ok++; lines.Add(SafeName(mo) + " | sincronizado"); }
                    catch (Exception ex) { failed++; lines.Add(SafeName(mo) + " | ERROR: " + ex.Message); }
                }

                return (lines, string.Format(
                    "Workspace '{0}' ({1}): {2} sincronizado(s), {3} con error, {6} ya iguales (omitidos). Carpeta: {4}.{5}",
                    ws.Name, mode, ok, failed, wsRoot,
                    mode == SynchronizationMode.ProjectToWorkspace
                        ? " Los archivos de texto están actualizados: ejecuta `git add -A && git commit` desde esa carpeta."
                        : " El proyecto contiene ahora la versión del workspace: compila y guarda para conservarla.",
                    skippedEqual), failed == 0);
            });
        }

        // ── Mapeo automático de todo el proyecto ──────────────────────────────────

        private sealed class VcNode
        {
            public IEngineeringObject Obj = null!;
            public string Label = "";
            public string RelDir = "";
            public bool Descendable;
        }

        private static string FlattenVci(string s)
            => (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();

        private static string VciObjName(IEngineeringObject o)
        {
            try
            {
                var v = o.GetAttribute("Name");
                var text = v?.ToString();
                if (!string.IsNullOrWhiteSpace(text)) return text!;
            }
            catch { }
            return o.GetType().Name;
        }

        private static string SanitizeVciPathPart(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "_";
            var bad = Path.GetInvalidFileNameChars();
            return new string(s.Trim().Select(c => bad.Contains(c) ? '_' : c).ToArray());
        }

        /// <summary>Elige, entre los formatos que ofrece VCI, el más adecuado para Git (prioridad: s7dcl → simatic → xml).</summary>
        private static string? PreferredVciFormat(IList<string> formats)
        {
            return formats.FirstOrDefault(f => f.IndexOf("s7dcl", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? formats.FirstOrDefault(f => f.IndexOf("simatic", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? formats.FirstOrDefault(f => f.IndexOf("xml", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? formats.FirstOrDefault();
        }

        /// <summary>
        /// Subnodos fuertemente tipados de un nodo. Se evita deliberadamente el puente de reflexión genérico (GetComposition): devuelve
        /// proxies temporales que Openness recolecta de inmediato, y los objetos obtenidos con él lanzan "Access to a disposed object" al usarlos por primera vez. Las composiciones fuertemente tipadas son estables.
        /// </summary>
        private static List<VcNode> VciTypedChildren(VcNode node)
        {
            var kids = new List<VcNode>();
            string dir = node.RelDir ?? "";

            void Add(IEngineeringObject o, string subDir, bool descendable)
            {
                kids.Add(new VcNode { Obj = o, Label = node.Label + "/" + VciObjName(o), RelDir = subDir, Descendable = descendable });
            }

            string Under(string name)
            {
                string part = SanitizeVciPathPart(name);
                if (string.IsNullOrEmpty(dir)) return part;
                if (string.Equals(Path.GetFileName(dir), part, StringComparison.OrdinalIgnoreCase)) return dir;
                return Path.Combine(dir, part);
            }

            switch (node.Obj)
            {
                case Project proj:
                    foreach (var dv in proj.Devices) Add(dv, dir, true);
                    foreach (var g in proj.DeviceGroups) Add(g, dir, true);
                    break;
                case DeviceUserGroup dg:
                    foreach (var dv in dg.Devices) Add(dv, Under(VciObjName(dg)), true);
                    foreach (var g in dg.Groups) Add(g, Under(VciObjName(dg)), true);
                    break;
                case Device dev:
                    foreach (var di in dev.DeviceItems) Add(di, Under(VciObjName(dev)), true);
                    break;
                case DeviceItem di2:
                    foreach (var sub in di2.DeviceItems) Add(sub, dir, true);
                    var sc = di2.GetService<SoftwareContainer>();
                    if (sc?.Software is IEngineeringObject sw) Add(sw, dir, true);
                    break;
                case PlcSoftware plc:
                    Add(plc.BlockGroup, Under(VciObjName(plc)), true);
                    Add(plc.TagTableGroup, Under(VciObjName(plc)), true);
                    Add(plc.TypeGroup, Under(VciObjName(plc)), true);
                    break;
                case PlcBlockGroup bg:
                    foreach (var b in bg.Blocks) Add(b, dir, false);
                    foreach (var g in bg.Groups) Add(g, Under(VciObjName(bg)), true);
                    break;
                case PlcTagTableGroup tg:
                    foreach (var t in tg.TagTables) Add(t, dir, false);
                    foreach (var g in tg.Groups) Add(g, Under(VciObjName(tg)), true);
                    break;
                case PlcTypeGroup ty:
                    foreach (var t in ty.Types) Add(t, dir, false);
                    foreach (var g in ty.Groups) Add(g, Under(VciObjName(ty)), true);
                    break;
            }
            return kids;
        }

        public (List<string> Lines, string Message, bool Ok) ConnectProjectToVciWorkspace(
            string workspaceName, bool dryRun, string deviceFilter, int maxObjects, bool walkTrace)
        {
            return _sta.Run(() =>
            {
                if (IsProjectNull())
                    throw new PortalException(PortalErrorCode.InvalidState, "ConnectProjectToWorkspace: no hay ningún proyecto abierto.");

                var ws = FindVciWorkspace(RequireVciOnSta(), workspaceName);
                string wsName = ws.Name;
                string wsRootPath;
                try { wsRootPath = ws.RootPath?.FullName ?? "?"; } catch { wsRootPath = "?"; }

                // Una llamada de Openness que lanza una excepción **invalida** los objetos implicados: tras un "The Object is not supported"
                // el propio identificador del workspace queda inutilizable. Y «preguntar por un objeto no admitido» es lo normal durante el recorrido, así que tras cada fallo se vuelve a obtener el identificador.
                Workspace ReAcquire()
                {
                    _vciCached = null;
                    _vciOwnerProject = null;
                    _vciKeepAlive.Clear();
                    return FindVciWorkspace(RequireVciOnSta(), wsName);
                }

                var lines = new List<string>();
                int mapped = 0, already = 0, failed = 0, unsupported = 0, visited = 0;
                bool truncated = false;

                var stack = new Stack<VcNode>();
                stack.Push(new VcNode
                {
                    Obj = (IEngineeringObject)_project!,
                    Label = VciObjName((IEngineeringObject)_project!),
                    RelDir = "",
                    Descendable = true,
                });

                while (stack.Count > 0)
                {
                    if (visited >= maxObjects) { truncated = true; break; }
                    var node = stack.Pop();
                    visited++;

                    if (walkTrace) _logger?.LogInformation("[VCI-walk] #{0} {1} :: {2}", visited, node.Obj.GetType().Name, node.Label);

                    if (!string.IsNullOrWhiteSpace(deviceFilter)
                        && node.Obj is Device
                        && !string.Equals(VciObjName(node.Obj), deviceFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                        continue;

                    IList<string> formats;
                    try
                    {
                        var f = ws.GetSupportedFileFormats(node.Obj);
                        formats = f == null ? new List<string>() : f.ToList();
                    }
                    catch (Exception ex)
                    {
                        formats = new List<string>();
                        if (walkTrace) _logger?.LogInformation("[VCI-walk]     la consulta lanzó una excepción: {0}", FlattenVci(ex.Message));
                        ws = ReAcquire();
                    }

                    if (formats.Count > 0)
                    {
                        string fmt = PreferredVciFormat(formats) ?? formats[0];
                        string name = SanitizeVciPathPart(VciObjName(node.Obj));

                        MappedObject? existing = null;
                        try { existing = ws.MappedObjects.Find(node.Obj); }
                        catch { ws = ReAcquire(); }

                        if (existing != null)
                        {
                            already++;
                            lines.Add(node.Label + " | ya mapeado");
                            continue;
                        }

                        if (dryRun)
                        {
                            mapped++;
                            lines.Add(node.Label + " | se mapearía | format=" + fmt
                                      + " | dir=" + (string.IsNullOrEmpty(node.RelDir) ? "<raíz>" : node.RelDir));
                        }
                        else
                        {
                            try
                            {
                                // La acción de «mapear» es ExportObject, no ConnectObject: escribe el archivo de texto
                                // y establece el mapeo. ConnectObject solo enlaza el objeto con un archivo **ya existente** (si no, "Missing
                                // Mandatory files") y rechaza las rutas relativas. En esta versión se rechazan los subdirectorios
                                // ("Relative Directory Path is Invalid"), por lo que se recurre a una disposición plana bajo la raíz del workspace,
                                // incorporando la ruta del proyecto al nombre de archivo para evitar colisiones de nombres.
                                string rel = node.RelDir ?? "";
                                bool flat = false;
                                if (!string.IsNullOrEmpty(rel))
                                {
                                    string abs = Path.Combine(wsRootPath, rel);
                                    try
                                    {
                                        Directory.CreateDirectory(abs);
                                        ws.ExportObject(node.Obj, new DirectoryInfo(abs), name, fmt);
                                    }
                                    catch (Exception subEx)
                                    {
                                        if (walkTrace) _logger?.LogInformation("[VCI-walk]     subdirectorio rechazado ({0}) -> disposición plana", FlattenVci(subEx.Message));
                                        ws = ReAcquire();
                                        flat = true;
                                    }
                                }
                                else flat = true;

                                if (flat)
                                {
                                    string flatName = SanitizeVciPathPart(
                                        (string.IsNullOrEmpty(rel) ? "" : rel.Replace(Path.DirectorySeparatorChar, '_') + "_")
                                        + VciObjName(node.Obj));
                                    ws.ExportObject(node.Obj, new DirectoryInfo(wsRootPath), flatName, fmt);
                                    name = flatName;
                                }
                                mapped++;
                                lines.Add(node.Label + " | mapeado | format=" + fmt
                                          + " | dir=" + (string.IsNullOrEmpty(node.RelDir) ? "<raíz>" : node.RelDir));
                            }
                            catch (Exception ex)
                            {
                                failed++;
                                lines.Add(node.Label + " | ERROR: " + FlattenVci(ex.Message)
                                          + (ex.InnerException != null ? " || interna: " + FlattenVci(ex.InnerException.Message) : ""));
                                ws = ReAcquire();
                            }
                        }
                        continue;   // primero lo más grueso: el objeto mapeado cubre también todo su subárbol
                    }

                    if (!node.Descendable)
                    {
                        unsupported++;
                        lines.Add(node.Label + " | no admitido por VCI (" + node.Obj.GetType().Name + ")");
                        continue;
                    }

                    List<VcNode> kids;
                    try { kids = VciTypedChildren(node); }
                    catch (Exception ex)
                    {
                        kids = new List<VcNode>();
                        lines.Add(node.Label + " | no se pudieron enumerar los hijos: " + FlattenVci(ex.Message));
                    }
                    foreach (var kid in kids) stack.Push(kid);
                }

                string head = dryRun
                    ? string.Format("SIMULACIÓN (dryRun): no se ha mapeado nada. {0} objeto(s) se mapearían en el workspace '{1}' ({2}); "
                                    + "{3} ya mapeado(s), {4} no admitido(s) por VCI, {5} nodos del árbol visitados.{6} "
                                    + "Vuelve a llamar con dryRun=false para mapearlos.",
                                    mapped, wsName, wsRootPath, already, unsupported, visited,
                                    truncated ? " ** detenido en maxObjects: aumenta maxObjects para una cobertura completa **" : "")
                    : string.Format("Workspace '{0}' ({1}): {2} recién mapeado(s), {3} ya mapeado(s), {4} con error, "
                                    + "{5} no admitido(s) por VCI, {6} nodos del árbol visitados.{7} "
                                    + "Siguiente: SyncVersionControlWorkspace(direction='ProjectToWorkspace', dryRun=false) y después git commit. "
                                    + "Guarda el proyecto para conservar los mapeos.",
                                    wsName, wsRootPath, mapped, already, failed, unsupported, visited,
                                    truncated ? " ** detenido en maxObjects: aumenta maxObjects para una cobertura completa **" : "");

                return (lines, head, failed == 0);
            });
        }
    }
}
#endif
