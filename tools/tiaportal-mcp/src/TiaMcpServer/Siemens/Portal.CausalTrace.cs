using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Siemens.Engineering;
using Siemens.Engineering.SW.Blocks;
using TiaMcpServer.Runtime;

namespace TiaMcpServer.Siemens
{
    // Orquestación del trazador causal estático: responde «por qué la variable X tiene este valor / qué
    // la modifica» analizando la lógica OFFLINE del proyecto. Es de solo lectura sobre el
    // proyecto y nunca toca la CPU en vivo. Los operandos de condición obtenidos pueden leerse
    // en vivo con ReadPlcLiveValuesS7 para ver qué condición está determinando ahora
    // el valor. El servicio de referencias cruzadas no está disponible aquí mediante Openness, así que
    // se exporta cada bloque de código a SimaticML y se analiza con CausalTraceParser.
    public partial class Portal
    {
        public ModelContextProtocol.ResponseJsonReport TraceTagCause(string softwarePath, string tag, string blockScope = "")
        {
            return _sta.Run(() =>
            {
            var data = new JsonObject
            {
                ["softwarePath"] = softwarePath,
                ["tag"] = tag,
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["readOnly"] = true
            };
            var warnings = new JsonArray();

            if (IsProjectNull())
                return new ModelContextProtocol.ResponseJsonReport { Ok = false, Message = "No project open. Attach first.", Data = data };
            if (string.IsNullOrWhiteSpace(tag))
                return new ModelContextProtocol.ResponseJsonReport { Ok = false, Message = "tag es obligatorio.", Data = data };

            string normTag = CausalTraceParser.NormalizeOperand(tag);

            List<PlcBlock> blocks;
            try { blocks = GetBlockRcwList(softwarePath, blockScope ?? ""); }
            catch (Exception ex) { return new ModelContextProtocol.ResponseJsonReport { Ok = false, Message = $"GetBlocks falló: {ex.Message}", Data = data }; }

            var codeBlocks = blocks.Where(b => !(b is DataBlock)).ToList();
            data["scannedBlockCount"] = codeBlocks.Count;

            var tmpDir = Path.Combine(Path.GetTempPath(), "tia_trace_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmpDir);

            var writeSites = new JsonArray();
            var readSites = new JsonArray();
            var allConditions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int analyzedOk = 0;

            try
            {
                foreach (var block in codeBlocks)
                {
                    string blockName = block.Name;
                    string blockPath = GetBlockPath(block);
                    if (!block.IsConsistent) { warnings.Add($"Se omitió el bloque incoherente '{blockName}' (compile primero)."); continue; }

                    string xmlPath = Path.Combine(tmpDir, blockName + ".xml");
                    try { block.Export(new FileInfo(xmlPath), ExportOptions.None); }
                    catch (Exception ex) { warnings.Add($"Error al exportar '{blockName}': {ex.Message}"); continue; }

                    XDocument doc;
                    try { doc = XDocument.Load(xmlPath); }
                    catch (Exception ex) { warnings.Add($"Error al analizar '{blockName}': {ex.Message}"); continue; }

                    CausalTraceParser.AnalyzeBlock(doc, blockName, blockPath, normTag, tag, writeSites, readSites, allConditions);
                    analyzedOk++;
                }
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }

            data["writeSites"] = writeSites;
            data["readSites"] = readSites;
            data["gatingConditions"] = new JsonArray(allConditions.OrderBy(x => x).Select(x => JsonValue.Create(x)).ToArray());
            data["analyzedBlockCount"] = analyzedOk;
            if (warnings.Count > 0) data["warnings"] = warnings;

            string summary;
            if (codeBlocks.Count > 0 && analyzedOk == 0)
            {
                bool onlineMode = warnings.Any(w => w!.ToString().IndexOf("online mode", StringComparison.OrdinalIgnoreCase) >= 0);
                summary = onlineMode
                    ? "NO CONCLUYENTE: no se pudo exportar ningún bloque porque TIA está conectado EN LÍNEA al PLC (Openness no puede exportar bloques en modo en línea). Pase a modo fuera de línea en TIA (En línea ▸ Ir a fuera de línea): el proyecto sigue abierto y la lectura en vivo S7 es una conexión directa independiente; después reintente."
                    : $"NO CONCLUYENTE: no se pudo exportar o analizar ninguno de los {codeBlocks.Count} bloque(s) de código (consulte las advertencias); no se realizó ningún rastreo.";
            }
            else if (writeSites.Count == 0)
                summary = $"Ningún bloque escribe '{tag}'. Puede establecerlo el HMI, la salida de una instrucción, un acceso indirecto u optimizado que este analizador no resuelve, o el nombre difiere del símbolo del proyecto.";
            else
                summary = $"'{tag}' se escribe en {writeSites.Count} punto(s). Se encontraron {allConditions.Count} operando(s) de condición de habilitación distintos. " +
                          "Léalos en vivo con ReadPlcLiveValuesS7 para ver cuál determina actualmente el valor.";

            return new ModelContextProtocol.ResponseJsonReport
            {
                Ok = true,
                Message = summary,
                Data = data,
                Warnings = warnings.Count > 0 ? warnings.Select(w => w!.ToString()).ToArray() : null,
                Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
            };
            });
        }

        // Variante en vivo: ejecuta el rastreo offline, resuelve cada operando de condición de habilitación
        // a una dirección absoluta mediante la tabla de variables PLC y lee en vivo los que se pueden resolver
        // por S7. Los operandos de miembros DB, optimizados o simbólicos no tienen dirección absoluta de variable PLC
        // y se devuelven sin resolver (léalos mediante OPC UA simbólico). Solo lectura.
        public ModelContextProtocol.ResponseJsonReport TraceTagCauseLive(
            string softwarePath, string tag, string ip, int rack = 0, int slot = 1,
            string blockScope = "", string expectModuleContains = "")
        {
            return _sta.Run(() =>
            {
            if (string.IsNullOrWhiteSpace(ip))
                return new ModelContextProtocol.ResponseJsonReport
                {
                    Ok = false,
                    Message = "ip es obligatorio para el rastreo en vivo. Para el rastreo solo offline, use TraceTagCause."
                };

            var trace = TraceTagCause(softwarePath, tag, blockScope);
            if (trace.Ok != true || trace.Data == null) return trace;

            var conditions = trace.Data["gatingConditions"] as JsonArray;
            var live = new JsonArray();
            var specToOperand = new Dictionary<string, string>();
            var specs = new List<string>();

            var plc = GetPlcSoftware(softwarePath);
            var map = plc != null
                ? BuildPlcTagAddressMap(plc)
                : new Dictionary<string, (string name, string address, string dataType)>();

            if (conditions != null)
            {
                foreach (var c in conditions)
                {
                    string operand = c?.ToString() ?? "";
                    if (operand.Length == 0) continue;
                    string key = CausalTraceParser.NormalizeOperand(operand);
                    if (map.TryGetValue(key, out var hit) && hit.address.StartsWith("%"))
                    {
                        string? spec = S7LiveReader.TiaTagToSpec(hit.address, hit.dataType);
                        if (spec != null)
                        {
                            if (!specToOperand.ContainsKey(spec)) { specs.Add(spec); specToOperand[spec] = operand; }
                            continue;
                        }
                    }
                    live.Add(new JsonObject
                    {
                        ["operand"] = operand,
                        ["resolved"] = false,
                        ["sin dirección absoluta de variable PLC (miembro DB / optimizado / simbólico): léalo mediante OPC UA simbólico o una tabla de observación"] = "no absolute PLC-tag address (DB member / optimized / symbolic) — read via OPC UA symbolic or a watch table"
                    });
                }
            }

            long elapsed = 0;
            if (specs.Count > 0)
            {
                var read = S7LiveReader.ReadItems(ip, rack, slot, specs,
                    string.IsNullOrWhiteSpace(expectModuleContains) ? null : expectModuleContains);
                elapsed = read.ElapsedMs;
                if (read.Error != null) trace.Data["liveReadError"] = read.Error;
                trace.Data["liveIdentity"] = new JsonObject
                {
                    ["moduleTypeName"] = read.Identity.ModuleTypeName,
                    ["szlError"] = read.Identity.SzlError
                };
                foreach (var it in read.Items)
                {
                    string op = specToOperand.TryGetValue(it.Spec, out var v) ? v : it.Spec;
                    var o = new JsonObject { ["operand"] = op, ["resolved"] = true, ["address"] = it.Spec, ["type"] = it.Type };
                    if (it.Error != null) o["error"] = it.Error;
                    else o["value"] = JsonValue.Create(it.Value);
                    live.Add(o);
                }
            }

            trace.Data["liveChannel"] = "S7 / ISO-on-TCP (solo lectura)";
            trace.Data["liveGatingConditions"] = live;
            trace.Data["liveElapsedMs"] = elapsed;
            trace.Data["safety"] = new JsonObject { ["readOnly"] = true, ["writesValues"] = false, ["usesForce"] = false, ["changesCpuMode"] = false };

            int total = conditions?.Count ?? 0;
            trace.Message = $"{trace.Message} Lectura en vivo de {specs.Count}/{total} condición(es) de habilitación por S7 ({total - specs.Count} sin resolver).";
            return trace;
            });
        }

        // nombre (normalizado) -> (nombre original, LogicalAddress absoluta, DataTypeName de TIA) de
        // cada variable PLC de las tablas de variables del software (recorriendo carpetas de grupos de usuario).
        // Reflexión de solo lectura; tolera diferencias de forma entre V20 y V21.
        private Dictionary<string, (string name, string address, string dataType)> BuildPlcTagAddressMap(object plc)
        {
            var map = new Dictionary<string, (string name, string address, string dataType)>(StringComparer.Ordinal);
            object? tables = TryGetPropertyValue(plc, "TagTables")
                ?? TryGetPropertyValue(TryGetPropertyValue(plc, "TagTableGroup", "TagTableFolder") ?? plc, "TagTables");
            CollectTagsFromTables(tables, map);
            CollectTagGroups(TryGetPropertyValue(plc, "TagTableGroup", "TagTableFolder"), map, new HashSet<object>());
            return map;
        }

        private void CollectTagGroups(object? group, Dictionary<string, (string name, string address, string dataType)> map, HashSet<object> visited)
        {
            _sta.Run(() =>
            {
            if (group == null || !visited.Add(group)) return;
            CollectTagsFromTables(TryGetPropertyValue(group, "TagTables"), map);
            var subs = TryGetPropertyValue(group, "Groups");
            if (subs is IEnumerable en && !(subs is string))
                foreach (var g in en) if (g != null) CollectTagGroups(g, map, visited);
            });
        }

        private void CollectTagsFromTables(object? tables, Dictionary<string, (string name, string address, string dataType)> map)
        {
            _sta.Run(() =>
            {
            if (!(tables is IEnumerable ten) || tables is string) return;
            foreach (var table in ten)
            {
                if (table == null) continue;
                var tags = TryGetPropertyValue(table, "Tags");
                if (!(tags is IEnumerable gen) || tags is string) continue;
                foreach (var tag in gen)
                {
                    if (tag == null) continue;
                    string name = TryGetPropertyValue(tag, "Name")?.ToString() ?? "";
                    if (name.Length == 0) continue;
                    string addr = TryGetPropertyValue(tag, "LogicalAddress")?.ToString() ?? "";
                    string dt = TryGetPropertyValue(tag, "DataTypeName")?.ToString() ?? "";
                    string keyNorm = CausalTraceParser.NormalizeOperand(name);
                    if (keyNorm.Length > 0 && !map.ContainsKey(keyNorm)) map[keyNorm] = (name, addr, dt);
                }
            }
            });
        }
    }
}
