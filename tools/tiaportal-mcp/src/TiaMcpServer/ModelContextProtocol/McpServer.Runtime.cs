using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using TiaMcpServer.Runtime;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    // Runtime (live-value) read-only tools. These use direct CPU protocols
    // (S7 / OPC UA), NOT TIA Openness — Openness is an engineering API and cannot
    // read live values. All tools here are strictly read-only: no writes, no force,
    // no CPU mode change.
    public static partial class McpServer
    {
        internal static List<string> ParseItemSpecs(string itemsJson)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(itemsJson)) return list;
            string s = itemsJson.Trim();
            if (s.StartsWith("["))
            {
                try
                {
                    var arr = JsonNode.Parse(s) as JsonArray;
                    if (arr != null)
                    {
                        foreach (var n in arr)
                        {
                            var v = n?.ToString();
                            if (!string.IsNullOrWhiteSpace(v)) list.Add(v!.Trim());
                        }
                        return list;
                    }
                }
                catch { /* fall through to delimiter split */ }
            }
            foreach (var part in s.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var v = part.Trim();
                if (v.Length > 0) list.Add(v);
            }
            return list;
        }

        [McpServerTool(Name = "ProbeS7CpuIdentity"), Description("[L2][PLC-Online] Solo lectura: conecta a una CPU física por el protocolo S7 (ISO-on-TCP, puerto 102) y lee su identificación (tipo de módulo, serie, nombres). NO escribe, fuerza ni cambia el modo de la CPU. Úsalo primero para confirmar que la IP pertenece al PLC previsto antes de leer valores. S7-1200/1500 usan rack 0, ranura 1.")]
        public static ResponseJsonReport ProbeS7CpuIdentity(
            [Description("ip: dirección IP de la CPU, por ejemplo, '192.0.2.32'.")] string ip,
            [Description("rack: hardware rack number. S7-1200/1500 = 0.")] int rack = 0,
            [Description("slot: hardware slot number. S7-1200/1500 = 1; S7-300/400 often 2.")] int slot = 1)
        {
            try
            {
                var id = S7LiveReader.ProbeIdentity(ip, rack, slot);
                var data = new JsonObject
                {
                    ["ip"] = ip,
                    ["rack"] = rack,
                    ["slot"] = slot,
                    ["connected"] = id.Connected,
                    ["moduleTypeName"] = id.ModuleTypeName,
                    ["asName"] = id.AsName,
                    ["moduleName"] = id.ModuleName,
                    ["serialNumber"] = id.SerialNumber,
                    ["pduLength"] = id.PduLength,
                    ["channel"] = "S7 / ISO-on-TCP (read-only)"
                };
                if (id.Error != null) data["error"] = id.Error;
                if (id.SzlError != null) data["szlError"] = id.SzlError;
                bool ok = id.Connected && id.Error == null;
                string idText = string.IsNullOrWhiteSpace(id.ModuleTypeName)
                    ? "connected (CPU model not reported by SZL — normal on S7-1200)"
                    : id.ModuleTypeName;
                return new ResponseJsonReport
                {
                    Ok = ok,
                    Message = ok ? $"S7 CPU at {ip}: {idText}" : (id.Error ?? "Could not connect to CPU."),
                    Data = data,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = ok }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"S7 identity probe failed: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "ReadPlcLiveValuesS7"), Description("[L2][PLC-Online] Valores en vivo RÁPIDOS de solo lectura desde una CPU física por el protocolo S7 (puerto 102), independientes de TIA Openness. Da direcciones S7 absolutas (DB10.DBD0:REAL, DB1.DBX2.3, M0.0, MW12, DB5.DBD8:DINT). Devuelve los valores actuales en una sola ida y vuelta (típicamente decenas de ms). NUNCA escribe/fuerza. Precondiciones para S7-1200/1500: habilita 'Permit PUT/GET access' en la CPU y lee DBs NO optimizadas (M/I/Q no tienen restricciones). Usa expectModuleContains para blindar la identidad del destino.")]
        public static ResponseJsonReport ReadPlcLiveValuesS7(
            [Description("ip: dirección IP de la CPU, por ejemplo, '192.0.2.32'.")] string ip,
            [Description("itemsJson: JSON array or comma-separated list of absolute S7 addresses, e.g. [\"DB10.DBD0:REAL\",\"DB10.DBD4:REAL\",\"M0.0\"].")] string itemsJson,
            [Description("rack: hardware rack. S7-1200/1500 = 0.")] int rack = 0,
            [Description("slot: hardware slot. S7-1200/1500 = 1.")] int slot = 1,
            [Description("expectModuleContains: optional identity guard. If set (e.g. '1211C'), the read aborts unless the CPU module type contains this substring.")] string expectModuleContains = "",
            [Description("devicePath: optional device name (e.g. 'PLC_1') for a PUT/GET precheck. When set, the read is skipped with a clear, actionable message if the CPU has remote PUT/GET access disabled, instead of failing with a TCP timeout.")] string devicePath = "")
        {
            try
            {
                var specs = ParseItemSpecs(itemsJson);
                if (specs.Count == 0)
                    return new ResponseJsonReport { Ok = false, Message = "No addresses supplied in itemsJson." };

                // Dependency check: an S7 DB read is impossible if the CPU forbids remote PUT/GET.
                // Surface that as an actionable result rather than a bare TCP timeout.
                if (!string.IsNullOrWhiteSpace(devicePath))
                {
                    try
                    {
                        var pg = Portal.GetPutGetAccess(devicePath);
                        if ((pg["found"]?.GetValue<bool>() ?? false) && !(pg["enabled"]?.GetValue<bool>() ?? false))
                        {
                            return new ResponseJsonReport
                            {
                                Ok = false,
                                Message = $"PUT/GET access is DISABLED on '{devicePath}' (attribute '{pg["attributeName"]}'). S7 absolute DB reads will fail. " +
                                          $"Enable it: SetPutGetAccess(devicePath:'{devicePath}', enable:true) then DownloadToPlc — or read M/I/Q which are unrestricted.",
                                Data = new JsonObject { ["putGetAccess"] = pg, ["precheck"] = "putget-disabled" },
                                Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = false }
                            };
                        }
                    }
                    catch { /* precheck is best-effort; fall through to the read */ }
                }

                var r = S7LiveReader.ReadItems(ip, rack, slot, specs, string.IsNullOrWhiteSpace(expectModuleContains) ? null : expectModuleContains);

                var items = new JsonArray();
                foreach (var it in r.Items)
                {
                    var o = new JsonObject
                    {
                        ["spec"] = it.Spec,
                        ["area"] = it.Area,
                        ["type"] = it.Type
                    };
                    if (it.Area == "DB") o["db"] = it.Db;
                    o["byte"] = it.ByteOffset;
                    if (it.Type == "BOOL") o["bit"] = it.BitOffset;
                    if (it.Error != null) o["error"] = it.Error;
                    else o["value"] = JsonValue.Create(it.Value);
                    items.Add(o);
                }

                var data = new JsonObject
                {
                    ["ip"] = ip,
                    ["rack"] = rack,
                    ["slot"] = slot,
                    ["channel"] = "S7 / ISO-on-TCP (read-only)",
                    ["elapsedMs"] = r.ElapsedMs,
                    ["identityConfirmed"] = r.IdentityConfirmed,
                    ["identity"] = new JsonObject
                    {
                        ["moduleTypeName"] = r.Identity.ModuleTypeName,
                        ["asName"] = r.Identity.AsName,
                        ["moduleName"] = r.Identity.ModuleName,
                        ["serialNumber"] = r.Identity.SerialNumber,
                        ["szlError"] = r.Identity.SzlError
                    },
                    ["items"] = items,
                    ["safety"] = new JsonObject { ["readOnly"] = true, ["writesValues"] = false, ["usesForce"] = false, ["changesCpuMode"] = false }
                };
                if (r.Error != null) data["error"] = r.Error;

                bool ok = r.Ok && r.Error == null && r.Items.All(i => i.Error == null);
                return new ResponseJsonReport
                {
                    Ok = ok,
                    Message = r.Error != null
                        ? r.Error + "  HINT: if the CPU IS reachable, this is commonly because remote PUT/GET access is disabled " +
                          "(TIA: CPU > Protection & Security > Connection mechanisms > 'Permit access with PUT/GET communication'), or a wrong rack/slot."
                        : (ok
                            ? $"Read {r.Items.Count} live value(s) from {ip} in {r.ElapsedMs} ms."
                            : $"Connected to {ip}, but one or more items failed — a DB read failing here usually means the DB is OPTIMIZED " +
                              "(no absolute access) or PUT/GET is disabled; M/I/Q are unrestricted. See items[].error."),
                    Data = data,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = ok }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"S7 live read failed: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "SamplePlcLiveValuesS7"), Description("[L2][PLC-Online] Muestreo de TENDENCIA de solo lectura por el protocolo S7 (puerto 102): sobre una conexión abierta, lee un conjunto de direcciones S7 absolutas cada intervalMs hasta durationMs (límite duro de 120 s / 5000 muestras), devolviendo una serie temporal por dirección más mín/máx/prom de las numéricas. Ideal para capturar la respuesta a un escalón de un PID o vigilar cómo se mueve una señal en el tiempo. NUNCA escribe/fuerza. La llamada BLOQUEA durante ~durationMs mientras muestrea. Misma sintaxis de direcciones y guarda de identidad que ReadPlcLiveValuesS7.")]
        public static ResponseJsonReport SamplePlcLiveValuesS7(
            [Description("ip: dirección IP de la CPU, por ejemplo, '192.0.2.32'.")] string ip,
            [Description("itemsJson: JSON array or comma-separated list of absolute S7 addresses, e.g. [\"DB10.DBD0:REAL\",\"M0.0\"].")] string itemsJson,
            [Description("intervalMs: sampling period in ms (clamped to >= 20).")] int intervalMs = 100,
            [Description("durationMs: total sampling window in ms (clamped to <= 120000).")] int durationMs = 5000,
            [Description("maxSamples: hard cap on sample count (default 600, max 5000).")] int maxSamples = 600,
            [Description("rack: hardware rack. S7-1200/1500 = 0.")] int rack = 0,
            [Description("slot: hardware slot. S7-1200/1500 = 1.")] int slot = 1,
            [Description("expectModuleContains: optional identity guard substring (e.g. '1211C').")] string expectModuleContains = "")
        {
            try
            {
                var specs = ParseItemSpecs(itemsJson);
                if (specs.Count == 0)
                    return new ResponseJsonReport { Ok = false, Message = "No addresses supplied in itemsJson." };

                var r = S7LiveReader.SampleItems(ip, rack, slot, specs, intervalMs, durationMs, maxSamples,
                    string.IsNullOrWhiteSpace(expectModuleContains) ? null : expectModuleContains);

                var series = new JsonArray();
                foreach (var s in r.Series)
                {
                    var o = new JsonObject { ["spec"] = s.Spec, ["area"] = s.Area, ["type"] = s.Type };
                    if (s.Area == "DB") o["db"] = s.Db;
                    if (s.Error != null) o["error"] = s.Error;
                    else
                    {
                        var vals = new JsonArray();
                        foreach (var v in s.Values) vals.Add(v == null ? null : JsonValue.Create(v));
                        o["values"] = vals;
                        if (s.Min != null) { o["min"] = s.Min; o["max"] = s.Max; o["avg"] = s.Avg; }
                    }
                    series.Add(o);
                }
                var tsArr = new JsonArray();
                foreach (var t in r.TimestampsMs) tsArr.Add(t);

                var data = new JsonObject
                {
                    ["ip"] = ip,
                    ["channel"] = "S7 / ISO-on-TCP (read-only trend)",
                    ["sampleCount"] = r.SampleCount,
                    ["requestedIntervalMs"] = r.RequestedIntervalMs,
                    ["actualElapsedMs"] = r.ActualElapsedMs,
                    ["identityConfirmed"] = r.IdentityConfirmed,
                    ["timestampsMs"] = tsArr,
                    ["series"] = series,
                    ["safety"] = new JsonObject { ["readOnly"] = true, ["writesValues"] = false, ["usesForce"] = false, ["changesCpuMode"] = false }
                };
                if (r.Error != null) data["error"] = r.Error;

                bool ok = r.Ok && r.Error == null && r.Series.All(s => s.Error == null);
                return new ResponseJsonReport
                {
                    Ok = ok,
                    Message = r.Error ?? $"Sampled {r.Series.Count} signal(s) x {r.SampleCount} samples over {r.ActualElapsedMs} ms from {ip}.",
                    Data = data,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = ok }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"S7 trend sampling failed: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "TraceTagCause"), Description("[L2][PLC-Online] Responde a 'por qué la variable X tiene este valor / qué la establece' mediante análisis estático del proyecto OFFLINE. Solo lectura: exporta bloques de código a SimaticML y encuentra toda red que ESCRIBE la variable (bobinas S/R/= de LAD, o asignaciones ':=' de StructuredText) junto a los operandos de condición de habilitación en esas redes. No se necesita el servicio de referencia cruzada. Luego lee en vivo las gatingConditions devueltas con ReadPlcLiveValuesS7 para ver qué condición está moviendo actualmente el valor. Consejo: pasa blockScope para limitar qué bloques se escanean (más rápido). NOTA: la exportación de bloques necesita el proyecto FUERA DE LÍNEA en TIA — Openness no puede exportar bloques mientras está conectado en línea al PLC.")]
        public static ResponseJsonReport TraceTagCause(
            [Description("softwarePath: ruta del software PLC devuelta por GetProjectTree, p. ej. 'ExamplePLC'.")] string softwarePath,
            [Description("tag: símbolo que se rastreará. Acepta una ruta completa o un nombre de miembro. Se ignoran comillas y espacios.")] string tag,
            [Description("blockScope: optional regex to limit scanned code blocks by name (e.g. 'FC|Main'). Empty scans all code blocks.")] string blockScope = "")
        {
            try
            {
                var result = Portal.TraceTagCause(softwarePath, tag, blockScope);
                result.Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = result.Ok == true };
                return result;
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"TraceTagCause failed: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "TraceTagCauseLive"), Description("[L2][PLC-Online] Live causal trace: runs the offline TraceTagCause to find what writes a tag and its gating conditions, then resolves each gating operand to an absolute address via the PLC tag table and LIVE-READS the resolvable ones over S7 (port 102) — so you see which interlock/condition is currently TRUE and driving the value. Read-only. Operands that are DB members / optimized / symbolic have no absolute PLC-tag address and are returned unresolved (read those via OPC UA). Requires the CPU ip; for the offline-only trace use TraceTagCause. NOTE: the offline block export needs the project OFFLINE in TIA (Openness cannot export in online mode); the S7 live-read is a separate direct connection, unaffected by going offline.")]
        public static ResponseJsonReport TraceTagCauseLive(
            [Description("softwarePath: ruta del software PLC devuelta por GetProjectTree, p. ej. 'ExamplePLC'.")] string softwarePath,
            [Description("tag: símbolo que se rastreará (ruta completa o nombre de miembro; se ignoran comillas y espacios).")] string tag,
            [Description("ip: dirección IP de la CPU para la lectura en vivo, por ejemplo, '192.0.2.32'.")] string ip,
            [Description("rack: hardware rack. S7-1200/1500 = 0.")] int rack = 0,
            [Description("slot: hardware slot. S7-1200/1500 = 1.")] int slot = 1,
            [Description("blockScope: optional regex to limit scanned code blocks by name. Empty scans all.")] string blockScope = "",
            [Description("expectModuleContains: optional identity guard substring (e.g. '1211C').")] string expectModuleContains = "")
        {
            try
            {
                var result = Portal.TraceTagCauseLive(softwarePath, tag, ip, rack, slot, blockScope, expectModuleContains);
                result.Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = result.Ok == true };
                return result;
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"TraceTagCauseLive failed: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "ReadPlcLiveValuesOpcUa"), Description("[L2][PLC-Online] Read-only live values from a CPU's OPC UA server (default opc.tcp port 4840), independent of TIA Openness. Anonymous, no-security session; reads the Value attribute of each node. NEVER writes or calls methods. Node IDs use OPC UA syntax, e.g. 'ns=3;s=\"DB10\".\"X\"' or 'i=2258'. Precondition: the CPU's OPC UA server must be enabled and the variables exposed (Runtime license on S7-1200/1500). If the server is off, connection is refused (reported cleanly).")]
        public static ResponseJsonReport ReadPlcLiveValuesOpcUa(
            [Description("endpointUrl: OPC UA endpoint, e.g. 'opc.tcp://192.168.0.10:4840'.")] string endpointUrl,
            [Description("nodeIdsJson: JSON array or comma-separated list of OPC UA NodeIds, e.g. [\"ns=3;s=\\\"DB10\\\".\\\"X\\\"\",\"ns=3;s=\\\"DB10\\\".\\\"Y\\\"\"].")] string nodeIdsJson,
            [Description("timeoutMs: overall read timeout in milliseconds.")] int timeoutMs = 5000)
        {
            try
            {
                var ids = ParseItemSpecs(nodeIdsJson);
                if (ids.Count == 0)
                    return new ResponseJsonReport { Ok = false, Message = "No node IDs supplied in nodeIdsJson." };

                var r = OpcUaLiveReader.ReadNodes(endpointUrl, ids, timeoutMs);
                var items = new JsonArray();
                foreach (var it in r.Items)
                {
                    var o = new JsonObject { ["nodeId"] = it.NodeId };
                    if (it.Error != null) o["error"] = it.Error;
                    else o["value"] = JsonValue.Create(it.Value?.ToString());
                    if (it.StatusCode != null) o["statusCode"] = it.StatusCode;
                    items.Add(o);
                }

                var data = new JsonObject
                {
                    ["endpoint"] = endpointUrl,
                    ["channel"] = "OPC UA (read-only, anonymous, no-security)",
                    ["elapsedMs"] = r.ElapsedMs,
                    ["reusedSession"] = r.ReusedSession,
                    ["items"] = items,
                    ["safety"] = new JsonObject { ["readOnly"] = true, ["writesValues"] = false, ["callsMethods"] = false }
                };
                if (r.Error != null) data["error"] = r.Error;

                bool ok = r.Ok && r.Error == null && r.Items.All(i => i.Error == null);
                return new ResponseJsonReport
                {
                    Ok = ok,
                    Message = r.Error ?? (ok
                        ? $"Read {r.Items.Count} node(s) from {endpointUrl} in {r.ElapsedMs} ms."
                        : $"Connected to {endpointUrl}, but one or more nodes failed (see items[].error)."),
                    Data = data,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = ok }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"OPC UA live read failed: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "GetPlcRunStateS7"), Description("[L2][PLC-Online] Solo lectura: lee el modo de funcionamiento de la CPU (RUN / STOP / UNKNOWN) mediante el protocolo S7 (puerto 102), algo que TIA Openness no puede hacer. También devuelve el reloj de la CPU y, según las posibilidades disponibles, un volcado sin procesar del búfer de diagnóstico (identificadores de evento en hexadecimal y bytes sin procesar; el texto completo de los eventos requiere la base de datos de textos de TIA y SZL puede no estar disponible en algunas CPU S7-1200, lo que se notifica de forma clara). Nunca escribe, fuerza valores ni cambia el modo.")]
        public static ResponseJsonReport GetPlcRunStateS7(
            [Description("ip: dirección IP de la CPU, por ejemplo, '192.0.2.32'.")] string ip,
            [Description("rack: hardware rack. S7-1200/1500 = 0.")] int rack = 0,
            [Description("slot: hardware slot. S7-1200/1500 = 1.")] int slot = 1,
            [Description("maxDiagEntries: max diagnostic-buffer records to return (default 20; 0 = all returned by CPU).")] int maxDiagEntries = 20,
            [Description("expectModuleContains: optional identity guard substring (e.g. '1211C').")] string expectModuleContains = "")
        {
            try
            {
                var r = S7LiveReader.ReadRunState(ip, rack, slot, maxDiagEntries,
                    string.IsNullOrWhiteSpace(expectModuleContains) ? null : expectModuleContains);

                var diag = new JsonArray();
                foreach (var e in r.DiagEntries)
                    diag.Add(new JsonObject { ["index"] = e.Index, ["eventId"] = e.EventId, ["raw"] = e.Raw });

                var data = new JsonObject
                {
                    ["ip"] = ip,
                    ["channel"] = "S7 / ISO-on-TCP (read-only)",
                    ["runState"] = r.Status,
                    ["plcDateTime"] = r.PlcDateTime,
                    ["moduleTypeName"] = r.Identity.ModuleTypeName,
                    ["szlError"] = r.Identity.SzlError,
                    ["diagnosticRecordCount"] = r.DiagRecordCount,
                    ["diagnosticEntries"] = diag,
                    ["diagnosticNote"] = r.DiagNote,
                    ["elapsedMs"] = r.ElapsedMs,
                    ["safety"] = new JsonObject { ["readOnly"] = true, ["writesValues"] = false, ["usesForce"] = false, ["changesCpuMode"] = false }
                };
                if (r.Error != null) data["error"] = r.Error;

                bool ok = r.Connected && r.Error == null;
                return new ResponseJsonReport
                {
                    Ok = ok,
                    Message = r.Error ?? $"CPU at {ip} is {r.Status}" + (r.DiagRecordCount > 0 ? $"; {r.DiagRecordCount} diagnostic record(s)." : "."),
                    Data = data,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = ok }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"GetPlcRunStateS7 failed: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "MonitorWatchTableLiveS7"), Description("[L2][PLC-Online] Solo lectura: monitoriza en vivo una tabla de supervisión TIA existente. Lee las direcciones de entrada de la tabla (Openness, solo lectura) y las lee en vivo por el protocolo S7 (puerto 102). Devuelve filas nombre/dirección/valor. Nunca edita la tabla de supervisión, escribe ni fuerza. Las entradas con dirección absoluta (p. ej. %DB1.DBW0, %MW4) se leen; las entradas simbólicas/optimizadas se listan como no resueltas (usa OPC UA para esas). Guarda de identidad mediante expectModuleContains. Usa GetPlcWatchTables para listar nombres de tablas.")]
        public static ResponseJsonReport MonitorWatchTableLiveS7(
            [Description("softwarePath: ruta del software PLC, p. ej. 'ExamplePLC'.")] string softwarePath,
            [Description("watchTableName: existing watch table name from GetPlcWatchTables.")] string watchTableName,
            [Description("ip: dirección IP de la CPU, por ejemplo, '192.0.2.32'.")] string ip,
            [Description("rack: hardware rack. S7-1200/1500 = 0.")] int rack = 0,
            [Description("slot: hardware slot. S7-1200/1500 = 1.")] int slot = 1,
            [Description("expectModuleContains: optional identity guard (e.g. '1211C'); aborts on a positive module-type mismatch.")] string expectModuleContains = "")
        {
            try
            {
                var result = Portal.MonitorWatchTableLiveS7(softwarePath, watchTableName, ip, rack, slot, expectModuleContains);
                result.Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = result.Ok == true };
                return result;
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"MonitorWatchTableLiveS7 failed: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }
    }
}
