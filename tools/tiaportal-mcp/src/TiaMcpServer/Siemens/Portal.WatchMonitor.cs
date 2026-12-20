using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using TiaMcpServer.Runtime;

namespace TiaMcpServer.Siemens
{
    // Monitorización en vivo de tablas de observación: toma una tabla de observación existente de TIA, lee las direcciones
    // de sus entradas (solo lectura, mediante Openness) y lee en vivo esas direcciones por el
    // canal de tiempo de ejecución S7. Solo lectura de extremo a extremo: sin editar tablas de observación, sin escrituras ni
    // forzado. Las entradas simbólicas y los miembros de DB optimizados que no tienen dirección absoluta
    // se notifican como sin resolver (léalos mediante OPC UA).
    public partial class Portal
    {
        public ModelContextProtocol.ResponseJsonReport MonitorWatchTableLiveS7(
            string softwarePath, string watchTableName, string ip, int rack = 0, int slot = 1, string expectModuleContains = "")
        {
            return _sta.Run(() =>
            {
            var data = new JsonObject
            {
                ["softwarePath"] = softwarePath,
                ["watchTableName"] = watchTableName,
                ["ip"] = ip,
                ["channel"] = "tabla de observación (Openness, solo lectura) + lectura en vivo S7",
                ["safety"] = new JsonObject { ["readOnly"] = true, ["modifiesWatchTables"] = false, ["writesValues"] = false, ["usesForce"] = false }
            };

            if (IsProjectNull())
                return new ModelContextProtocol.ResponseJsonReport { Ok = false, Message = "No project open. Attach first.", Data = data };
            var plc = GetPlcSoftware(softwarePath);
            if (plc == null)
                return new ModelContextProtocol.ResponseJsonReport { Ok = false, Message = $"No se encontró el software PLC en '{softwarePath}'.", Data = data };

            var group = ResolvePlcWatchAndForceTableGroup(plc);
            if (group == null)
                return new ModelContextProtocol.ResponseJsonReport { Ok = false, Message = "No se encontró WatchAndForceTableGroup.", Data = data };

            var tables = EnumeratePlcWatchTables(group);
            data["availableWatchTables"] = new JsonArray(tables.Select(x => JsonValue.Create(x.Name)).ToArray());
            var table = tables.FirstOrDefault(x =>
                string.Equals(x.Path, watchTableName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(x.Name, watchTableName, StringComparison.OrdinalIgnoreCase)).Table;
            if (table == null)
                return new ModelContextProtocol.ResponseJsonReport { Ok = false, Message = $"No se encontró la tabla de observación '{watchTableName}'.", Data = data };

            // Extrae las filas de entrada (dirección + nombre + formato de visualización).
            var rows = new List<(string name, string address, string fmt)>();
            var entries = TryGetPropertyValue(table, "Entries", "WatchTableEntries", "Rows", "Items");
            if (entries is IEnumerable en && !(entries is string))
            {
                foreach (var e in en)
                {
                    if (e == null) continue;
                    string addr = ReadEntryAttr(e, "Address");
                    string name = ReadEntryAttr(e, "Name").Trim().Trim('"');
                    string fmt = ReadEntryAttr(e, "DisplayFormat", "MonitorDisplayFormat", "Format");
                    if (string.IsNullOrWhiteSpace(addr) && string.IsNullOrWhiteSpace(name)) continue;
                    rows.Add((name, addr, fmt));
                }
            }
            data["entryCount"] = rows.Count;

            if (rows.Count == 0)
            {
                data["note"] = "Esta tabla de observación no expuso entradas a través de Openness. Puede estar vacía, o Openness no puede leer filas creadas en la interfaz de TIA (limitación conocida). Lea los valores directamente con ReadPlcLiveValuesS7 usando direcciones explícitas.";
                return new ModelContextProtocol.ResponseJsonReport { Ok = true, Message = "La tabla de observación tiene 0 entradas legibles mediante Openness.", Data = data };
            }

            // Genera las especificaciones S7 para las direcciones absolutas resolubles.
            var specs = new List<string>();
            var specToRow = new Dictionary<string, (string name, string address)>();
            var unresolved = new JsonArray();
            foreach (var r in rows)
            {
                string? spec = S7LiveReader.TiaAddressToSpec(r.address, r.fmt);
                if (spec == null)
                {
                    unresolved.Add(new JsonObject { ["name"] = r.name, ["address"] = r.address, ["reason"] = "symbolic / optimized / no absolute address — use OPC UA" });
                    continue;
                }
                if (!specToRow.ContainsKey(spec)) { specs.Add(spec); specToRow[spec] = (r.name, r.address); }
            }

            var outRows = new JsonArray();
            long elapsed = 0;
            if (specs.Count > 0)
            {
                var read = S7LiveReader.ReadItems(ip, rack, slot, specs,
                    string.IsNullOrWhiteSpace(expectModuleContains) ? null : expectModuleContains);
                elapsed = read.ElapsedMs;
                data["identity"] = new JsonObject
                {
                    ["moduleTypeName"] = read.Identity.ModuleTypeName,
                    ["szlError"] = read.Identity.SzlError
                };
                if (read.Error != null) data["readError"] = read.Error;
                foreach (var it in read.Items)
                {
                    string rowName = "", rowAddr = it.Spec;
                    if (specToRow.TryGetValue(it.Spec, out var ri)) { rowName = ri.name; rowAddr = ri.address; }
                    var o = new JsonObject { ["name"] = rowName, ["address"] = rowAddr, ["spec"] = it.Spec, ["type"] = it.Type };
                    if (it.Error != null) o["error"] = it.Error;
                    else o["value"] = JsonValue.Create(it.Value);
                    outRows.Add(o);
                }
            }

            data["values"] = outRows;
            data["unresolved"] = unresolved;
            data["elapsedMs"] = elapsed;

            bool ok = specs.Count > 0 && outRows.OfType<JsonObject>().All(o => o["error"] == null);
            return new ModelContextProtocol.ResponseJsonReport
            {
                Ok = ok,
                Message = ok
                    ? $"Se monitorizaron {outRows.Count} valor(es) en vivo de la tabla de observación '{watchTableName}' en {elapsed} ms ({unresolved.Count} sin resolver)."
                    : $"Tabla de observación '{watchTableName}': {rows.Count} entradas, {specs.Count} absolutas, {unresolved.Count} sin resolver. Consulte values/unresolved.",
                Data = data,
                Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = ok }
            };
            });
        }

        private static string ReadEntryAttr(object entry, params string[] names)
        {
            // Prueba primero una propiedad y después GetAttribute(name).
            var prop = TryGetPropertyValue(entry, names);
            if (prop != null) return prop.ToString() ?? "";
            var getAttr = entry.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "GetAttribute" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string));
            if (getAttr != null)
            {
                foreach (var n in names)
                {
                    try { var v = getAttr.Invoke(entry, new object[] { n }); if (v != null) return v.ToString() ?? ""; }
                    catch { }
                }
            }
            return "";
        }
    }
}
