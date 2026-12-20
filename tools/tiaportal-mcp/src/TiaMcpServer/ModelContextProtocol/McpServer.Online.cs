using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using TiaMcpServer.Siemens;


namespace TiaMcpServer.ModelContextProtocol
{
    // Partial: online / download / watch-table / OPC-UA / alarms / technology-objects. Split out of McpServer.PlcSoftware.cs (god-file split); behavior unchanged.
    public static partial class McpServer
    {
        #region online

        [McpServerTool(Name = "GetPlcWatchTables"), Description("[L2][PLC-Software] Enumera los nombres de las tablas de observación o supervisión PLC (PlcWatchTable). Solo lectura.")]
        public static ResponseStringList GetPlcWatchTables(
            [Description("softwarePath: path in the project structure to the PLC software")] string softwarePath)
        {
            try
            {
                var items = Portal.GetPlcWatchTables(softwarePath);
                if (items != null)
                {
                    return new ResponseStringList
                    {
                        Message = $"PLC watch tables listed for '{softwarePath}'",
                        Items = items,
                        Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
                    };
                }

                throw new McpException($"PLC software not found at '{softwarePath}'.{Portal.AvailablePlcPathsSuffix()}", McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error listing PLC watch tables: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "GetPlcForceTables"), Description("[L2][PLC-Online][PreCondition:Connect+OpenProject] Enumera los nombres de todas las tablas de forzado del software PLC. Las tablas de forzado configuran las variables que se fuerzan continuamente a valores específicos mientras la CPU está en línea. La configuración de entradas de forzado NO se expone deliberadamente a la IA (el forzado prevalece sobre la lógica del PLC en funcionamiento): utiliza TIA Portal directamente y después pasa a modo en línea para que el forzado surta efecto.")]
        public static ResponseStringList GetPlcForceTables(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath)
        {
            try
            {
                var names = Portal.GetPlcForceTables(softwarePath);
                return new ResponseStringList
                {
                    Items = names ?? new List<string>(),
                    Message = names == null ? $"PLC software '{softwarePath}' not found." : $"{names.Count} force table(s) found.",
                    Meta = new JsonObject { ["softwarePath"] = softwarePath, ["timestamp"] = DateTime.Now }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error listing force tables for '{softwarePath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "SetWatchTableModifyValue"), Description("[L2][PLC-Online][ONLINE-WRITE][PreCondición:Connect+OpenProject+GoOnline] Configura una entrada de tabla de supervisión para escribir un valor en una variable del PLC una sola vez (o al dispararse). Este es un paso de CONFIGURACIÓN OFFLINE — el valor se escribe en el PLC solo cuando TIA Portal está en línea y se dispara el gatillo. Opciones de gatillo: Permanent (cada ciclo), PermanentAtStart (cada ciclo, al inicio del scan), OnceOnlyAtStart (escritura única al inicio del scan), PermanentAtEnd, OnceOnlyAtEnd, OnceOnlyAtStop. Usa GoOnline antes de llamar a esto para que la escritura llegue al PLC. NO usa Force — la variable vuelve a la lógica del PLC tras la modificación. Para mantener un valor de forma persistente, usa directamente la tabla de forzado de TIA Portal (la escritura forzada se expone deliberadamente NO a la IA). Ejemplo: SetWatchTableModifyValue('PLC_1', 'Debug_WT', 'DB1.DBX0.0', 'TRUE', 'OnceOnlyAtStart')")]
        public static ResponseMessage SetWatchTableModifyValue(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("tableName: name of the watch table to configure (created if not existing)")] string tableName,
            [Description("address: variable address, e.g. 'DB1.DBX0.0', '%M0.0', 'MyTag'")] string address,
            [Description("modifyValue: value to write, e.g. 'TRUE', '42', '3.14'")] string modifyValue,
            [Description("trigger: when to apply the write — Permanent | PermanentAtStart | OnceOnlyAtStart | PermanentAtEnd | OnceOnlyAtEnd | OnceOnlyAtStop (default: Permanent)")] string trigger = "Permanent")
        {
            try
            {
                return Portal.EnsureWatchTableEntry(softwarePath, tableName, address, modifyValue, trigger);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error setting watch table entry: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        // Force-write capability retained in the Portal layer but intentionally NOT exposed as an MCP tool:
        // forcing overrides live PLC logic and must not be AI-invocable. Online monitoring stays read-only
        // (see RunOnlineMonitoringSafetySelfTest / Test_OnlineMonitoringNoUnsafeToolNames). Use TIA Portal
        // directly for commissioning forces. Removed from the tool surface in 0.0.38.
        public static ResponseMessage SetForceTableEntry(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("tableName: name of the force table to configure (created if not existing)")] string tableName,
            [Description("address: variable address to force, e.g. 'DB1.DBX0.0', '%M0.0'")] string address,
            [Description("forceValue: value to force, e.g. 'TRUE', '42'")] string forceValue)
        {
            try
            {
                return Portal.EnsureForceTableEntry(softwarePath, tableName, address, forceValue);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error setting force table entry: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "ExportPlcWatchTable"), Description("[L2][PLC-Software] Exporta una tabla de observación o supervisión PLC (PlcWatchTable) a un archivo XML. Es de solo lectura respecto al proyecto de TIA.")]
        public static ResponseExportFile ExportPlcWatchTable(
            [Description("softwarePath: path in the project structure to the PLC software")] string softwarePath,
            [Description("watchTableName: PLC watch table name")] string watchTableName,
            [Description("exportPath: full file path to write to")] string exportPath)
        {
            try
            {
                var ok = Portal.ExportPlcWatchTable(softwarePath, watchTableName, exportPath);
                if (ok)
                {
                    return new ResponseExportFile
                    {
                        Message = $"PLC watch table '{watchTableName}' exported",
                        ExportPath = exportPath,
                        Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
                    };
                }

                throw new McpException($"Failed exporting PLC watch table '{watchTableName}' from '{softwarePath}'", McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error exporting PLC watch table: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "ExportPlcWatchTablesToDirectory"), Description("[L2][PLC-Software] Exporta todas las tablas de observación o supervisión PLC a archivos XML. Es de solo lectura respecto al proyecto de TIA.")]
        public static ResponseImportBatch ExportPlcWatchTablesToDirectory(
            [Description("softwarePath: path in the project structure to the PLC software")] string softwarePath,
            [Description("dir: output directory")] string dir,
            [Description("regexName: optional regex filter applied to table name")] string regexName = "")
        {
            try
            {
                var result = Portal.ExportPlcWatchTablesToDirectory(softwarePath, dir, regexName);
                return new ResponseImportBatch
                {
                    Message = $"Exported {result.Imported?.Count() ?? 0} PLC watch tables to '{dir}'. Failed={result.Failed?.Count() ?? 0}",
                    Imported = result.Imported,
                    Failed = result.Failed,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = (result.Failed == null || !result.Failed.Any()) }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error exporting PLC watch tables: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "ReadPlcWatchTableCurrentValuesReadOnly"), Description("[L2][PLC-Online] Lee solo las propiedades de valor actual/monitorización de una tabla de supervisión PLC existente. No crea/modifica tablas de supervisión, escribe valores PLC, se pone fuera de línea ni usa operaciones de forzado.")]
        public static ResponseJsonReport ReadPlcWatchTableCurrentValuesReadOnly(
            [Description("softwarePath: PLC software path resolved from GetProjectTree/ValidateAutomationContext.")] string softwarePath,
            [Description("watchTableName: existing PLC watch table path/name returned by GetPlcWatchTables.")] string watchTableName,
            [Description("maxEntries: maximum entries to inspect.")] int maxEntries = 50)
        {
            try
            {
                var result = Portal.ReadPlcWatchTableCurrentValuesReadOnly(softwarePath, watchTableName, maxEntries);
                result.Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = result.Ok == true };
                return result;
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error reading PLC watch table values read-only: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        private static ResponseJsonReport BuildOnlineMonitoringPlanResponse(bool ok, string softwarePath, string mode, JsonArray acceptedTags, JsonArray rejectedTags, JsonArray warnings, JsonArray policy, string message)
        {
            return new ResponseJsonReport
            {
                Ok = ok,
                Message = message,
                Data = new JsonObject
                {
                    ["softwarePath"] = softwarePath,
                    ["mode"] = mode,
                    ["readOnly"] = true,
                    ["connectsToTia"] = false,
                    ["goesOnlineOrOffline"] = false,
                    ["modifiesWatchTables"] = false,
                    ["writesPlcValues"] = false,
                    ["usesForce"] = false,
                    ["acceptedTags"] = acceptedTags,
                    ["rejectedTags"] = rejectedTags,
                    ["warnings"] = warnings,
                    ["policy"] = policy
                },
                Meta = new JsonObject
                {
                    ["timestamp"] = DateTime.Now,
                    ["success"] = ok
                }
            };
        }

        private static string? GetOnlineMonitoringTagRejectReason(string tagPath)
        {
            if (string.IsNullOrWhiteSpace(tagPath))
            {
                return "Tag path is empty.";
            }

            var forbiddenIntent = new[]
            {
                "force", "write", "modify", "update", "create",
                "delete", "remove", "import", "insert", "download", "activate", "start", "stop",
                "goonline", "gooffline", "watchtable", "forcetable"
            };
            var compact = Regex.Replace(tagPath, @"[\s_\-\.]+", string.Empty);
            var segments = Regex.Split(tagPath, @"[\.\s_\-]+").Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
            var forbidden = forbiddenIntent.FirstOrDefault(x =>
                compact.Equals(x, StringComparison.OrdinalIgnoreCase) ||
                segments.Any(segment => segment.StartsWith(x, StringComparison.OrdinalIgnoreCase)));
            if (forbidden != null)
            {
                return $"Tag path contains unsafe online/write/force/watch-table intent keyword '{forbidden}'.";
            }

            if (Regex.IsMatch(tagPath, @"^%?[MIQ][BWD]?\d+(\.\d+)?$", RegexOptions.IgnoreCase))
            {
                return "Absolute I/Q/M address is not accepted for HMI/online planning. Use a declared PLC symbol or DB member read back from the project.";
            }

            if (!Regex.IsMatch(tagPath, @"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)+$"))
            {
                return "Use a symbolic PLC path with at least one member separator, for example DB_HMI.MotorRun.";
            }

            return null;
        }

        [McpServerTool(Name = "GetTechnologyObjects"), Description("[L2][Drive][PreCondition:Connect+OpenProject] Enumera todos los objetos tecnológicos (TO) del software PLC: ejes, levas, entradas de medida, etc. Devuelve el Name, el tipo (OfSystemLibElement) y la versión de firmware (OfSystemLibVersion) de cada TO. Utilízala para descubrir los nombres de TO antes de ExportTechnologyObject. Los TO se almacenan como instancias TechnologicalInstanceDB en TechnologicalObjectGroup.")]
        public static ResponseTechnologyObjectList GetTechnologyObjects(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath)
        {
            try
            {
                var items = Portal.GetTechnologyObjects(softwarePath);
                var typed = items.Select(jo => new TechnologyObjectInfo
                {
                    Name = jo["Name"]?.GetValue<string>(),
                    OfSystemLibElement = jo["OfSystemLibElement"]?.GetValue<string>(),
                    OfSystemLibVersion = jo["OfSystemLibVersion"]?.GetValue<string>(),
                    TypeHint = jo["TypeHint"]?.GetValue<string>(),
                }).ToArray();

                return new ResponseTechnologyObjectList
                {
                    Ok = true,
                    SoftwarePath = softwarePath,
                    Count = typed.Length,
                    Items = typed,
                    Message = $"{typed.Length} technology object(s) found in '{softwarePath}'."
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error listing technology objects: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "ExportTechnologyObject"), Description("[L2][Drive][PreCondition:Connect+OpenProject] Exporta un único objeto tecnológico (eje, leva, entrada de medida, etc.) a un archivo XML. El XML se puede inspeccionar, modificar sin conexión y volver a importar con ImportTechnologyObject. Utiliza primero GetTechnologyObjects para confirmar el nombre exacto del TO.")]
        public static ResponseMessage ExportTechnologyObject(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("toName: exact name of the technology object, e.g. 'Axis_1'")] string toName,
            [Description("exportPath: full file path for the XML output, e.g. 'C:\\Temp\\Axis_1.xml'")] string exportPath)
        {
            try { return Portal.ExportTechnologyObject(softwarePath, toName, exportPath); }
            catch (Exception ex) when (ex is not McpException)
            { throw McpError.WithRecovery(ex, $"Unexpected error exporting technology object: {ex.Message}{McpHints.Recovery(ex)}"); }
        }

        [McpServerTool(Name = "ExportTechnologyObjectsToDirectory"), Description("[L2][Drive][PreCondition:Connect+OpenProject] Exporta por lotes todos los objetos tecnológicos, o los filtrados por expresión regular, a archivos XML en un directorio. Cada TO se guarda como '<TOName>.xml'. Devuelve listas de nombres exportados y de posibles errores. Utiliza regexName para filtrar por nombre de TO, por ejemplo, 'Axis_.*' para todos los ejes.")]
        public static ResponseImportBatch ExportTechnologyObjectsToDirectory(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("exportDir: directory to write XML files to, e.g. 'C:\\Temp\\TOs'")] string exportDir,
            [Description("regexName: optional regex filter on TO name; empty = export all")] string regexName = "")
        {
            try { return Portal.ExportTechnologyObjectsToDirectory(softwarePath, exportDir, regexName); }
            catch (Exception ex) when (ex is not McpException)
            { throw McpError.WithRecovery(ex, $"Unexpected error batch-exporting technology objects: {ex.Message}{McpHints.Recovery(ex)}"); }
        }

        [McpServerTool(Name = "ImportTechnologyObject"), Description("[L2][PLC-Software]Import one PLC Technology Object XML file into PLC software (best-effort)")]
        public static ResponseMessage ImportTechnologyObject(
            [Description("softwarePath: path in the project structure to the PLC software")] string softwarePath,
            [Description("folderPath: optional technology object group path (use empty for root)")] string folderPath,
            [Description("importPath: full file path of Technology Object XML")] string importPath)
        {
            try
            {
                Portal.ImportTechnologyObject(softwarePath, folderPath, importPath);
                return new ResponseMessage
                {
                    Message = $"Technology object imported from '{importPath}'",
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, $"Failed importing technology object from '{importPath}' [{pex.Code}]: {pex.Message}");
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error importing technology object: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "ImportTechnologyObjectsFromDirectory"), Description("[L2][PLC-Software] Importa por lotes archivos .xml de objetos tecnológicos PLC desde un directorio (con mejor esfuerzo)")]
        public static ResponseImportBatch ImportTechnologyObjectsFromDirectory(
            [Description("softwarePath: path in the project structure to the PLC software")] string softwarePath,
            [Description("folderPath: optional technology object group path (use empty for root)")] string folderPath,
            [Description("dir: directory containing technology object XML files")] string dir,
            [Description("regexName: optional regex filter applied to filename without extension")] string regexName = "",
            [Description("overwrite: true=Override existing objects. DEFAULT FALSE: existing objects are left alone and reported")] bool overwrite  = false)
        {
            try
            {
                var result = Portal.ImportTechnologyObjectsFromDirectory(softwarePath, folderPath, dir, regexName, overwrite);
                return new ResponseImportBatch
                {
                    Message = $"Imported {result.Imported?.Count() ?? 0} technology objects from '{dir}'. Failed={result.Failed?.Count() ?? 0}",
                    Imported = result.Imported,
                    Failed = result.Failed,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = (result.Failed == null || !result.Failed.Any()) }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error importing technology objects from '{dir}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "GetOpcUaConfig"), Description("[L2][PLC-OpcUA][PreCondition:Connect+OpenProject] Lee la configuración completa del servidor OPC UA de un PLC: interfaces de servidor, interfaces SIMATIC y espacios de nombres de referencia, cada uno con su Name, estado Enabled y propiedades principales. Utilízala para verificar qué interfaces OPC UA existen antes de habilitarlas o exportarlas. Enabled=true significa que la interfaz está activa y se descargará a la CPU.")]
        public static ResponseJsonReport GetOpcUaConfig(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath)
        {
            try { return Portal.GetOpcUaConfig(softwarePath); }
            catch (Exception ex) when (ex is not McpException)
            { throw McpError.WithRecovery(ex, $"Unexpected error reading OPC UA config: {ex.Message}{McpHints.Recovery(ex)}"); }
        }

        [McpServerTool(Name = "SetOpcUaInterfaceEnabled"), Description("[L2][PLC-OpcUA][PreCondición:Connect+OpenProject] Habilita o deshabilita una interfaz de servidor OPC UA, una interfaz SIMATIC o un espacio de nombres de referencia. Establecer Enabled=true activa la interfaz — se requiere descarga al PLC para que el cambio surta efecto en la CPU. Opciones de interfaceType: 'ServerInterface' (predeterminado), 'SimaticInterface', 'ReferenceNamespace'. Flujo: GetOpcUaConfig → SetOpcUaInterfaceEnabled → DownloadToPlc.")]
        public static ResponseMessage SetOpcUaInterfaceEnabled(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("interfaceName: exact name of the interface as shown in GetOpcUaConfig")] string interfaceName,
            [Description("enabled: true to enable, false to disable")] bool enabled,
            [Description("interfaceType: 'ServerInterface' (default), 'SimaticInterface', or 'ReferenceNamespace'")] string interfaceType = "ServerInterface")
        {
            try { return Portal.SetOpcUaInterfaceEnabled(softwarePath, interfaceName, enabled, interfaceType); }
            catch (Exception ex) when (ex is not McpException)
            { throw McpError.WithRecovery(ex, $"Unexpected error setting OPC UA interface enabled state: {ex.Message}{McpHints.Recovery(ex)}"); }
        }

        [McpServerTool(Name = "ExportOpcUaInterface"), Description("[L2][PLC-OpcUA][PreCondition:Connect+OpenProject] Exporta una interfaz de servidor OPC UA o un espacio de nombres de referencia a un archivo XML. El XML exportado se puede inspeccionar, modificar y volver a importar. interfaceType: 'ServerInterface' (predeterminado), 'SimaticInterface', 'ReferenceNamespace'.")]
        public static ResponseMessage ExportOpcUaInterface(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("interfaceName: exact name of the interface to export")] string interfaceName,
            [Description("exportPath: full file path for the XML output, e.g. 'C:\\Temp\\OpcUa_Interface.xml'")] string exportPath,
            [Description("interfaceType: 'ServerInterface' (default), 'SimaticInterface', or 'ReferenceNamespace'")] string interfaceType = "ServerInterface")
        {
            try { return Portal.ExportOpcUaInterface(softwarePath, interfaceName, exportPath, interfaceType); }
            catch (Exception ex) when (ex is not McpException)
            { throw McpError.WithRecovery(ex, $"Unexpected error exporting OPC UA interface: {ex.Message}{McpHints.Recovery(ex)}"); }
        }

        [McpServerTool(Name = "ImportOpcUaInterface"), Description("[L2][PLC-OpcUA][PreCondición:Connect+OpenProject] Importa una interfaz de servidor OPC UA o un espacio de nombres de referencia desde un archivo XML. Si ya existe una interfaz con el mismo nombre (derivado del nombre del archivo), se actualiza en el lugar. En caso contrario se crea una interfaz nueva. Descarga al PLC tras importar para aplicar los cambios en la CPU. interfaceType: 'ServerInterface' (predeterminado), 'ReferenceNamespace'.")]
        public static ResponseMessage ImportOpcUaInterface(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("importPath: full file path to the XML file")] string importPath,
            [Description("interfaceType: 'ServerInterface' (default) or 'ReferenceNamespace'")] string interfaceType = "ServerInterface")
        {
            try { return Portal.ImportOpcUaInterface(softwarePath, importPath, interfaceType); }
            catch (Exception ex) when (ex is not McpException)
            { throw McpError.WithRecovery(ex, $"Unexpected error importing OPC UA interface: {ex.Message}{McpHints.Recovery(ex)}"); }
        }

        [McpServerTool(Name = "ExportAlarmClasses"), Description("[L2][PLC-Alarms][PreCondition:Connect+OpenProject] Exporta las clases de alarma del PLC a un archivo. Las clases de alarma definen la gravedad, el comportamiento de reconocimiento y los colores de visualización de las alarmas. El archivo exportado se puede editar y volver a importar para actualizar la configuración de las clases de alarma. Utilízala antes de actualizar clases de alarma en bloque para crear una copia de seguridad.")]
        public static ResponseMessage ExportAlarmClasses(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("exportPath: full file path for the export, e.g. 'C:\\Temp\\AlarmClasses.xml'")] string exportPath)
        {
            try { return Portal.ExportAlarmClasses(softwarePath, exportPath); }
            catch (Exception ex) when (ex is not McpException)
            { throw McpError.WithRecovery(ex, $"Unexpected error exporting alarm classes: {ex.Message}{McpHints.Recovery(ex)}"); }
        }

        [McpServerTool(Name = "ImportAlarmClasses"), Description("[L2][PLC-Alarms][PreCondition:Connect+OpenProject] Importa clases de alarma del PLC desde un archivo exportado previamente. Sobrescribe las definiciones existentes de clases de alarma. Ejecuta CompileSoftware después de importar.")]
        public static ResponseMessage ImportAlarmClasses(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("importPath: full file path to import from")] string importPath)
        {
            try { return Portal.ImportAlarmClasses(softwarePath, importPath); }
            catch (Exception ex) when (ex is not McpException)
            { throw McpError.WithRecovery(ex, $"Unexpected error importing alarm classes: {ex.Message}{McpHints.Recovery(ex)}"); }
        }

        [McpServerTool(Name = "ExportAlarmTextLists"), Description("[L2][PLC-Alarms][PreCondition:Connect+OpenProject] Exporta todas las listas de textos de alarma del PLC a un archivo XLSX (Excel). Las listas de textos contienen las cadenas mostradas para cada condición de alarma. Admite proyectos multilingües: se exportan todos los idiomas configurados. Uso habitual: exportar → traducir en Excel → ImportAlarmTextLists.")]
        public static ResponseMessage ExportAlarmTextLists(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("exportPath: full file path for the XLSX output, e.g. 'C:\\Temp\\AlarmTexts.xlsx'")] string exportPath)
        {
            try { return Portal.ExportAlarmTextLists(softwarePath, exportPath); }
            catch (Exception ex) when (ex is not McpException)
            { throw McpError.WithRecovery(ex, $"Unexpected error exporting alarm text lists: {ex.Message}{McpHints.Recovery(ex)}"); }
        }

        [McpServerTool(Name = "ImportAlarmTextLists"), Description("[L2][PLC-Alarms][PreCondition:Connect+OpenProject] Importa listas de textos de alarma del PLC desde un archivo XLSX. El archivo debe coincidir con el formato exportado por ExportAlarmTextLists. Ejecuta CompileSoftware después de importar para validar la configuración de alarmas.")]
        public static ResponseMessage ImportAlarmTextLists(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("importPath: full file path to the XLSX file")] string importPath)
        {
            try { return Portal.ImportAlarmTextLists(softwarePath, importPath); }
            catch (Exception ex) when (ex is not McpException)
            { throw McpError.WithRecovery(ex, $"Unexpected error importing alarm text lists: {ex.Message}{McpHints.Recovery(ex)}"); }
        }

        [McpServerTool(Name = "ExportAlarmInstanceTexts"), Description("[L2][PLC-Alarms][PreCondition:Connect+OpenProject] Exporta los textos de instancia de alarmas del PLC a un archivo XLSX. Los textos de instancia son los mensajes de alarma asociados a instancias concretas de FB/FC (por ejemplo, Motor_01.AlarmText). Las opciones controlan qué columnas adicionales se incluyen en la exportación. Uso habitual: exportar → completar las descripciones de alarma → ImportInstanceTexts (aún no expuesto; edita mediante la interfaz de TIA Portal).")]
        public static ResponseMessage ExportAlarmInstanceTexts(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("exportPath: full file path for the XLSX output")] string exportPath,
            [Description("includeInfoText: include the Info Text column (default: true)")] bool includeInfoText = true,
            [Description("includeAdditionalTexts: include Additional Texts columns (default: true)")] bool includeAdditionalTexts = true,
            [Description("includeAlarmClass: include the Alarm Class column (default: true)")] bool includeAlarmClass = true)
        {
            try { return Portal.ExportAlarmInstanceTexts(softwarePath, exportPath, includeInfoText, includeAdditionalTexts, includeAlarmClass); }
            catch (Exception ex) when (ex is not McpException)
            { throw McpError.WithRecovery(ex, $"Unexpected error exporting alarm instance texts: {ex.Message}{McpHints.Recovery(ex)}"); }
        }

        [McpServerTool(Name = "GetOnlineState"), Description("[L1][PLC-Online][PreCondition:Connect+OpenProject] Lee el estado actual de la conexión en línea de un PLC (Offline/Connecting/Online/Incompatible/NotReachable/Protected/Disconnecting). NO cambia el estado: es una operación exclusivamente de lectura. Utilízala antes de GoOnline para comprobar el estado actual o después de DownloadToPlc para verificar que la CPU es accesible. State=Online significa que el PC se comunica con la CPU física. State=Incompatible significa que está en línea, pero hay una incompatibilidad de firmware o configuración y se requiere una descarga. State=NotReachable indica un problema de red o de configuración IP. NOTA: informa del estado de conexión de Openness, NO del modo de funcionamiento de la CPU (RUN/STOP). La API pública de TIA Portal no expone el modo de funcionamiento de la CPU: consulta los LED del panel frontal de la CPU o la HMI para conocer el estado RUN/STOP.")]
        public static ResponseOnlineState GetOnlineState(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath)
        {
            try
            {
                return Portal.GetOnlineState(softwarePath);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error reading online state for '{softwarePath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "GoOnline"), Description("[L1][PLC-Online][ONLINE-CONNECT][PreCondition:Connect+OpenProject] Establece una conexión en línea desde TIA Portal al PLC físico. Es necesaria antes de DownloadToPlc para confirmar que es accesible, o para futuras herramientas de supervisión en línea. Devuelve State=Online si tiene éxito. Si se omite ipAddress, utiliza la dirección IP establecida en la configuración de hardware del proyecto. Si se proporciona ipAddress, sustituye la IP configurada para esta sesión (útil para la puesta en marcha con una IP distinta). Fallos habituales: NotReachable (IP incorrecta o cable desconectado), Protected (la CPU requiere autenticación: proporciona password), Incompatible (firmware incompatible).")]
        public static ResponseOnlineState GoOnline(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("ipAddress: optional IP address override, e.g. '192.168.1.10'. Leave empty to use the project's configured IP.")] string ipAddress = "",
            [Description("password: optional CPU access password. Required when the CPU has read/write protection configured. Leave empty for unprotected CPUs.")] string password = "")
        {
            try
            {
                return Portal.GoOnline(
                    softwarePath,
                    string.IsNullOrWhiteSpace(ipAddress) ? null : ipAddress,
                    string.IsNullOrWhiteSpace(password) ? null : password);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error going online for '{softwarePath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "GoOffline"), Description("[L1][PLC-Online][PreCondition:Connect+OpenProject] Desconecta la sesión en línea entre TIA Portal y el PLC físico. Se puede llamar de forma segura aunque no esté en línea. Pasa siempre a modo sin conexión cuando termine la supervisión o la descarga.")]
        public static ResponseMessage GoOffline(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath)
        {
            try
            {
                return Portal.GoOffline(softwarePath);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error going offline for '{softwarePath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "GoOfflineAll"), Description("[L1][PLC-Online][PreCondition:Connect+OpenProject] Pasa TODOS los PLC del proyecto abierto a modo sin conexión en una sola llamada e informa del estado en línea de cada PLC antes y después. Utilízala siempre que CompileSoftware/Export*/Import* esté bloqueado por 'operation not permitted in online mode': GoOffline sobre un solo softwarePath NO libera una sesión en línea iniciada desde la interfaz ni un segundo PLC en línea. Es totalmente autónoma: nunca pidas al usuario que cambie entre los modos en línea y sin conexión en la interfaz de TIA ni utilices OCR sobre la barra de herramientas.")]
        public static ResponseJsonReport GoOfflineAll()
        {
            try
            {
                var data = Portal.GoOfflineAll();
                bool all = data["allOffline"]?.GetValue<bool>() ?? false;
                return new ResponseJsonReport
                {
                    Ok = all,
                    Message = data["message"]?.ToString() ?? "GoOfflineAll completed.",
                    Data = data,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = all }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"GoOfflineAll failed: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        // Autonomy helper: when a compile/export/import is blocked because TIA is in online mode,
        // take ALL PLCs offline via Openness and retry once — never hand the toggle back to the user.
        internal static bool IsOnlineModeError(Exception ex)
        {
            for (Exception? e = ex; e != null; e = e.InnerException)
            {
                var m = e.Message ?? string.Empty;
                if (m.IndexOf("online mode", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (m.IndexOf("not permitted", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    m.IndexOf("online", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        [McpServerTool(Name = "CompareSoftwareToOnline"), Description("[L2][PLC-Online][PreCondition:Connect+OpenProject+GoOnline] Compara el software PLC sin conexión del proyecto con el programa que se ejecuta actualmente en la CPU física. Utilízala después de editar bloques para confirmar las diferencias respecto a la CPU en ejecución antes de descargar, o después de una descarga para verificar la coherencia entre el estado sin conexión y en línea. Devuelve una lista de diferencias obtenida recorriendo el árbol (solo se notifican las entradas cuyo ComparisonResult no es 'Equal'). Requiere llamar primero a GoOnline; de lo contrario devuelve IsOnline=false con indicaciones.")]
        public static ResponseCompare CompareSoftwareToOnline(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("maxDepth: maximum tree depth to walk (default 4). Lower = faster but less detail.")] int maxDepth = 4,
            [Description("maxEntries: cap on differences returned (default 200). Truncated=true in response if reached.")] int maxEntries = 200)
        {
            try
            {
                return Portal.CompareSoftwareToOnline(softwarePath, maxDepth, maxEntries);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error comparing '{softwarePath}' to online: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "CheckDownloadReadiness"), Description("[L1][PLC-Online][PreCondition:Connect+OpenProject+CompileSoftware] Comprueba si un PLC está preparado para recibir una descarga de programa SIN descargar realmente. Verifica que el servicio DownloadProvider esté disponible y que exista una configuración de red/IP en la configuración de hardware. Devuelve Ready=true solo si se superan todas las comprobaciones. Utilízala antes de DownloadToPlc para detectar pronto los problemas (falta de IP, ausencia de configuración de hardware, etc.). NO compila: ejecuta primero CompileSoftware para garantizar la coherencia de los bloques.")]
        public static ResponseCheckDownload CheckDownloadReadiness(
            [Description("softwarePath: path to the PLC software in the project tree, e.g. 'PLC_1'")] string softwarePath)
        {
            try
            {
                return Portal.CheckDownloadReadiness(softwarePath);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error checking download readiness for '{softwarePath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "DownloadToPlc"), Description("[L1][PLC-Online][ONLINE-WRITE][PreCondition:Connect+OpenProject+CompileSoftware+CheckDownloadReadiness] Descarga el programa PLC compilado a la CPU física a través de la red. La CPU se detendrá brevemente durante la descarga y se reiniciará automáticamente (controlado por startAfterDownload). SEGURIDAD: comprueba que no haya personal cerca de la máquina antes de descargar. Esto cambia el comportamiento del PLC en funcionamiento. Flujo de trabajo: Connect → OpenProject → CompileSoftware → CheckDownloadReadiness → DownloadToPlc → GetOnlineState (o GetPlcRunStateS7). Si tiene éxito, State=Success o Warning. En caso de Error consulta Errors[] para obtener detalles. Las opciones predeterminadas (keepActualValues=true, consistentBlocksOnly=true) son seguras para la mayoría de los casos. Establece keepActualValues=false solo cuando sea necesario restablecer los valores iniciales de DB: esto es irreversible.")]
        public static ResponseDownload DownloadToPlc(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("consistentBlocksOnly: true=download only consistent blocks (safe default), false=download all blocks even inconsistent ones")] bool consistentBlocksOnly = true,
            [Description("keepActualValues: true=preserve current DB actual values (safe default), false=reset all DB values to initial values (irreversible)")] bool keepActualValues = true,
            [Description("startAfterDownload: true=automatically set CPU to RUN after download (default), false=leave CPU in STOP")] bool startAfterDownload = true,
            [Description("stopBeforeDownload: true=automatically stop CPU before download (required for most downloads), false=attempt online download without stopping")] bool stopBeforeDownload = true,
            [Description("password: optional CPU access password. Required when the CPU has download protection configured. Leave empty for unprotected CPUs.")] string password = "",
            [Description("pgPcInterface: optional PG/PC interface name filter, e.g. 'PLCSIM' to download to PLCSIM (Advanced) Softbus instead of a physical NIC. Empty = first available interface.")] string pgPcInterface = "",
            [Description("abortActiveTests: false (default) = do NOT cancel test/debug functions that are still active on the CPU; if one blocks the download the call fails with a clear message. true = allow the download to abort running tests/debug (AcceptAll).")] bool abortActiveTests = false)
        {
            try
            {
                var result = Portal.DownloadToPlc(
                    softwarePath,
                    consistentBlocksOnly,
                    keepActualValues,
                    startAfterDownload,
                    stopBeforeDownload,
                    string.IsNullOrWhiteSpace(password) ? null : password,
                    string.IsNullOrWhiteSpace(pgPcInterface) ? null : pgPcInterface,
                    abortActiveTests);

                if (result.Ok == false && result.Errors != null && result.Errors.Length > 0)
                    throw new McpException(
                        $"Download to '{softwarePath}' failed: {result.Message}",
                        McpErrorCode.InternalError);

                return result;
            }
            catch (McpException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error downloading to '{softwarePath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        #endregion
    }
}
