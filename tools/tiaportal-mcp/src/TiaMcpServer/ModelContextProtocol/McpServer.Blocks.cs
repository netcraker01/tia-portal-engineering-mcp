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
    // Partial: blocks. Extracted from McpServer.cs (god-file split); behavior unchanged.
    public static partial class McpServer
    {
        #region blocks

        [McpServerTool(Name = "GetBlockInfo"), Description("[L1][PLC-Software] Obtiene información detallada de un bloque (atributos, lenguaje, número y fecha de modificación). Requiere: Connect + OpenProject. blockPath debe ser una ruta completa: 'Group/Subgroup/BlockName'; obtenla de GetSoftwareTree o GetBlocksWithHierarchy. Devuelve: IsConsistent (false = es necesario compilar antes de exportar).")]
        public static ResponseBlockInfo GetBlockInfo(
            [Description("softwarePath: defines the path in the project structure to the plc software")] string softwarePath,
            [Description("blockPath: defines the path in the project structure to the block")] string blockPath)
        {
            try
            {
                var block = Portal.GetBlock(softwarePath, blockPath);
                if (block != null)
                {
                    block.Message = $"Block info retrieved from '{blockPath}' in '{softwarePath}'";
                    block.Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true
                    };
                    return block;
                }
                else
                {
                    throw new McpException($"Block not found at '{blockPath}' in '{softwarePath}'", McpErrorCode.InternalError);
                }
            }
            catch (Exception ex) when (ex is not McpException)
            {
throw McpError.WithRecovery(ex, $"Unexpected error retrieving block info from '{blockPath}' in '{softwarePath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "GetBlocks"), Description("[L1][PLC-Software] Obtiene una lista plana de todos los bloques del software PLC. Requiere: Connect + OpenProject. Utiliza GetBlocksWithHierarchy cuando necesites rutas de grupos o carpetas para ExportBlock. Devuelve: nombre, número y tipo de bloque (OB/FC/FB/GlobalDB/InstanceDB), y lenguaje de programación.")]
        public static ResponseBlocks GetBlocks(
            [Description("softwarePath: defines the path in the project structure to the plc software")] string softwarePath,
            [Description("regexName: defines the name or regular expression to find the block. Use empty string (default) to find all")] string regexName = "")
        {
            try
            {
                var list = Portal.GetBlocks(softwarePath, regexName);

                if (list != null)
                {
                    return new ResponseBlocks
                    {
                        Message = $"Blocks with regex '{regexName}' retrieved from '{softwarePath}'",
                        Items = list,
                        Meta = new JsonObject
                        {
                            ["timestamp"] = DateTime.Now,
                            ["success"] = true
                        }
                    };
                }
                else
                {
                    throw new McpException($"Failed retrieving blocks with regex '{regexName}' in '{softwarePath}'", McpErrorCode.InternalError);
                }
            }
            catch (Exception ex) when (ex is not McpException)
            {
throw McpError.WithRecovery(ex, $"Unexpected error retrieving blocks with regex '{regexName}' in '{softwarePath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "GetBlocksWithHierarchy"), Description("[L2][PLC-Software] Obtiene una lista de todos los bloques del software PLC con su jerarquía de grupos. Flujo de trabajo para IA: llama a esta herramienta (o a la versión compacta GetProjectSkeleton) PRIMERO para conocer la estructura y los números utilizados antes de crear o editar bloques; luego a SuggestBlockNumber antes de importar; y después a AnalyzeBlockImpact antes de cambiar un bloque.")]
        public static ResponseBlocksWithHierarchy GetBlocksWithHierarchy(
        [Description("softwarePath: defines the path in the project structure to the plc software")] string softwarePath)
        {
            try
            {
                var hierarchy = Portal.GetBlockHierarchy(softwarePath);
                if (hierarchy != null)
                {
                    return new ResponseBlocksWithHierarchy
                    {
                        Message = $"Block hierarchy retrieved from '{softwarePath}'",
                        Root = hierarchy,
                        Meta = new JsonObject
                        {
                            ["timestamp"] = DateTime.Now,
                            ["success"] = true
                        }
                    };
                }
                else
                {
                    // Specific failure: root group could not be resolved
                    throw new McpException($"Block root group not found for '{softwarePath}'", McpErrorCode.InternalError);
                }
            }
            catch (Exception ex) when (ex is not McpException)
            {
                // Generic unexpected failure wrapper
throw McpError.WithRecovery(ex, $"Unexpected error retrieving block hierarchy for '{softwarePath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }



        [McpServerTool(Name = "ExportBlock"), Description("[L2][PLC-Software] Exporta un bloque a un archivo XML SimaticML (NO a texto .s7dcl, que requiere V20+ y está deshabilitado en esta compilación V18). Requiere: Connect + OpenProject + que el bloque sea coherente (compila primero si IsConsistent=false). blockPath debe ser una ruta completa 'Group/Subgroup/Name' procedente de GetSoftwareTree; los nombres sin ruta devuelven InvalidParams con sugerencias. Elige la herramienta adecuada: por lotes → ExportBlocks; LÓGICA legible → DescribeBlockLogic; exportación editable para MODIFICAR el bloque → ExportBlockSourceUtf8.")]
        public static ResponseExportBlock ExportBlock(
            [Description("softwarePath: defines the path in the project structure to the plc software")] string softwarePath,
            [Description("blockPath: full path to the block in the project structure, e.g. 'Group/Subgroup/Name' (single names are ambiguous)")] string blockPath,
            [Description("exportPath: a DIRECTORY, not a file path. The block is written to '<exportPath>/<BlockName>.xml' (with preservePath=true the project group structure is recreated underneath). Passing a file-like name creates a directory with that name.")] string exportPath,
            [Description("preservePath: preserves the path/structure of the plc software")] bool preservePath = false)
        {
            try
            {
                var block = Portal.ExportBlock(softwarePath, blockPath, exportPath, preservePath);
                if (block != null)
                {
                    return new ResponseExportBlock
                    {
                        Message = $"Block exported from '{blockPath}' to '{exportPath}'",
                        Meta = new JsonObject
                        {
                            ["timestamp"] = DateTime.Now,
                            ["success"] = true
                        }
                    };
                }
                // Should not be reachable because Portal.ExportBlock throws on failure
                throw new McpException($"Failed exporting block from '{blockPath}' to '{exportPath}'", McpErrorCode.InternalError);
            }
            catch (TiaMcpServer.Siemens.PortalException pex)
            {
                // Map known portal errors to sharper MCP errors and messages.
                switch (pex.Code)
                {
                    case TiaMcpServer.Siemens.PortalErrorCode.NotFound:
                        {
                            var msg = ("Block not found." + BuildBlockDidYouMean(softwarePath, blockPath)).Trim();
                            throw new McpException(msg, McpErrorCode.InvalidParams);
                        }

                    case TiaMcpServer.Siemens.PortalErrorCode.ExportFailed:
                        {
                            // Relay underlying portal error with concise reason; log full details
                            var reason = pex.InnerException?.Message?.Trim();
                            var msg = "Failed to export block.";
                            if (!string.IsNullOrEmpty(reason)) msg += $" Reason: {reason}";

                            Logger?.LogError(pex, "MCP ExportBlock failed for {SoftwarePath} {BlockPath} -> {ExportPath}",
                                pex.Data?["softwarePath"], pex.Data?["blockPath"], pex.Data?["exportPath"]);

                            throw new McpException(msg, McpErrorCode.InternalError);
                        }

                    case TiaMcpServer.Siemens.PortalErrorCode.InvalidParams:
                    case TiaMcpServer.Siemens.PortalErrorCode.InvalidState:
                        {
                            throw new McpException(pex.Message, McpErrorCode.InvalidParams);
                        }
                }

                // Fallback
                throw new McpException(pex.Message, McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
throw McpError.WithRecovery(ex, $"Unexpected error exporting block from '{blockPath}' to '{exportPath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        // Un-exposed from MCP (tool consolidation): use ExportBlock with a caller-chosen directory. Method kept for internal use.
        public static ResponseTempExport ExportBlockToTemp(
            [Description("softwarePath: path to the PLC software")] string softwarePath,
            [Description("blockPath: full block path inside PLC software")] string blockPath,
            [Description("preservePath: keep hierarchy in temp dir")] bool preservePath = false)
        {
            try
            {
                var res = Portal.ExportBlockToTemp(softwarePath, blockPath, preservePath);
                if (res != null)
                {
                    return new ResponseTempExport
                    {
                        Message = "Block exported to temp directory",
                        TempDir = res.Value.TempDir,
                        Paths = res.Value.Paths,
                        Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
                    };
                }

                throw new McpException("Failed exporting block to temp", McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
throw McpError.WithRecovery(ex, $"Unexpected error exporting block to temp: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        private static string BuildBlockPathSuggestion(string softwarePath, string blockPath)
        {
            if (string.IsNullOrEmpty(blockPath) || blockPath.Contains('/')) return string.Empty;
            try
            {
                var escaped = Regex.Escape(blockPath);
                var blocks = Portal.GetBlocks(softwarePath, $"^{escaped}$");
                if (blocks == null || blocks.Count == 0)
                {
                    blocks = Portal.GetBlocks(softwarePath, escaped);
                }

                var candidates = (blocks ?? new List<ResponseBlockInfo>())
                    .Take(10)
                    .Select(b => b.Path ?? b.Name)
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                return candidates.Count > 0 ? $" Did you mean: {string.Join(", ", candidates)}?" : string.Empty;
            }
            catch
            {
                return string.Empty; // best effort only
            }
        }

        private static string BestEffortSuggestGroupPath(string softwarePath, string groupPath)
        {
            if (string.IsNullOrWhiteSpace(groupPath)) return string.Empty;

            try
            {
                // Suggest existing group paths based on blocks' Path (DTO has Path field from GetBlockHierarchy/GetBlocks).
                var blocks = Portal.GetBlocks(softwarePath, "");
                if (blocks == null) return string.Empty;

                var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var b in blocks.Take(300))
                {
                    var path = b?.Path;
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    // Extract group prefix from path: "Group/SubGroup/BlockName" → "Group/SubGroup"
                    var lastSlash = path.LastIndexOf('/');
                    if (lastSlash > 0)
                        groups.Add(path.Substring(0, lastSlash));
                }

                var key = groupPath.Trim().Trim('/').ToLowerInvariant();
                var candidates = groups
                    .Where(g => g.ToLowerInvariant().Contains(key) || key.Contains(g.ToLowerInvariant()))
                    .Take(10)
                    .ToList();

                return candidates.Count > 0 ? $" Did you mean groupPath: {string.Join(", ", candidates)}?" : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
        [McpServerTool(Name = "ImportBlock"), Description("[L1][PLC-Software] Importa un único archivo XML SimaticML de bloque al software PLC. Requiere: Connect + OpenProject. importPath debe ser una ruta absoluta a un archivo .xml. Después de importar, realiza una lectura posterior para confirmar que el bloque está presente (Meta.verified); llama a CompileAndDiagnosePlc para comprobar completamente la coherencia. Elige la herramienta adecuada: texto SCL/.s7dcl → ImportFromDocuments; varios archivos XML → ImportBlocksFromDirectory; un programa exportado completo (UDT + variables + bloques) → ImportPlcProgramFromDirectory; bloques generados a partir de JSON → PlcBuildAndImport.")]
        public static ResponseImportBlock ImportBlock(
            [Description("softwarePath: defines the path in the project structure to the plc software")] string softwarePath,
            [Description("groupPath: defines the path in the project structure to the group, where to import the block")] string groupPath,
            [Description("importPath: defines the path of the xml file from where to import the block")] string importPath,
            [Description("preferredNumber: if set, renumber the imported block to this number (overrides autoAssignNumber)")] int? preferredNumber = null,
            [Description("autoAssignNumber: if true, assign a free block number in the same bucket automatically")] bool autoAssignNumber = false)
        {
            try
            {
                Portal.ImportBlock(softwarePath, groupPath, importPath);

                // Read-back verification: confirm the block landed (name inferred from the XML file name).
                bool verified = false;
                string verifyDetail;
                List<ResponseBlockInfo> found = null;
                try
                {
                    var name = System.IO.Path.GetFileNameWithoutExtension(importPath);
                    var escaped = Regex.Escape(name);
                    found = Portal.GetBlocks(softwarePath, $"^{escaped}$");
                    if (found == null || found.Count == 0) found = Portal.GetBlocks(softwarePath, escaped);
                    verified = found != null && found.Count > 0;
                    verifyDetail = verified
                        ? $"block '{name}' present after import"
                        : $"block '{name}' NOT found after import (the XML's block name may differ from the file name)";
                }
                catch (Exception vex) { verifyDetail = "readback skipped: " + vex.Message; }

                // F2: optional auto / preferred block numbering right after import.
                int? assignedNumber = null; bool renumbered = false; string numberNote = "";
                if ((preferredNumber.HasValue || autoAssignNumber) && found != null && found.Count > 0)
                {
                    try
                    {
                        var imported = found.FirstOrDefault();
                        string bucket = BlockBucketType(imported.TypeName);
                        if (bucket != "UDT")
                        {
                            int target = FreeBlockNumber(softwarePath, bucket, preferredNumber);
                            int current = imported.Number ?? 0;
                            if (target != current)
                            {
                                // DTO is read-only; actual renumbering requires SetBlockNumber via Openness.
                                // For now, suggest the number and let the caller use SetBlockNumber explicitly.
                                assignedNumber = target;
                                renumbered = false;
                                numberNote = $"Suggested number {target} (current: {current}). Use SetBlockNumber to apply.";
                            }
                            else
                            {
                                assignedNumber = target;
                            }
                        }
                    }
                    catch (Exception ne) { numberNote = "auto-number skipped: " + ne.Message; }
                }

                return new ResponseImportBlock
                {
                    Message = $"Block imported from '{importPath}' to '{groupPath}'" + (verified ? " (verified)" : "") + (renumbered ? $" (auto-renumbered to {assignedNumber})" : ""),
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["verified"] = verified,
                        ["verifyDetail"] = verifyDetail,
                        ["assignedNumber"] = JsonValue.Create(assignedNumber),
                        ["renumbered"] = renumbered,
                        ["autoNumberNote"] = numberNote
                    }
                };
            }
            catch (PortalException pex) when (pex.Code == PortalErrorCode.NotFound)
            {
                var hint = BestEffortSuggestGroupPath(softwarePath, groupPath);
                throw new McpException($"{pex.Message}{hint}", McpErrorCode.InvalidParams);
            }
            catch (Exception ex) when (ex is not McpException)
            {
throw McpError.WithRecovery(ex, $"Failed importing block from '{importPath}' to '{groupPath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        #region F2 auto-numbering helpers (distinct names to avoid clashing with Optimizations.cs BucketType/SafeBlockNumber)
        private static string BlockBucketType(string typeName)
        {
            // Must stay consistent with DetectBlockSubtype (Portal.Helpers.cs); the previous
            // strict "FunctionBlock"/"DataBlock"/"OrganizationBlock" string checks mis-classified
            // blocks whose runtime type name is the short form (e.g. "FB") as "UDT", which made the
            // F2 auto-renumber guard `if (bucket != "UDT")` skip renumbering entirely.
            // net48-compatible: only string.Contains(string) / string.EndsWith(string) overloads.
            var t = typeName ?? string.Empty;
            if (t.Contains("FunctionBlock") || t.EndsWith("FB")) return "FB";
            if (t.Contains("Function") || t.EndsWith("FC")) return "FC";
            if (t.Contains("DataBlock") || t.EndsWith("DB")) return "DB";
            if (t.Contains("OrganizationBlock") || t.EndsWith("OB")) return "OB";
            return "UDT";
        }

        private static int FreeBlockNumber(string softwarePath, string bucket, int? preferredNumber)
        {
            // TIA Portal enforces GLOBAL block-number uniqueness (an FB and a DB cannot share a
            // number) — proven by SetBlockNumber's global collision pre-check in Portal.Helpers.cs.
            // So we MUST scan ALL buckets for used numbers, not just the target `bucket`; otherwise
            // we would return a number that is free within the bucket (e.g. 4 in the FB bucket) but
            // already taken globally (e.g. by DB4), and SetBlockNumber would then fail with
            // "number N is already used by block '<other>'".
            var blocks = Portal.GetBlocks(softwarePath, "");
            var used = new HashSet<int>();
            foreach (var b in blocks)
            { int n = b.Number ?? 0; if (n > 0) used.Add(n); }
            bool preferredOk = preferredNumber.HasValue && preferredNumber.Value > 0 && !used.Contains(preferredNumber.Value);
            int suggestion = preferredOk ? preferredNumber.Value : 1;
            while (used.Contains(suggestion)) suggestion++;
            return suggestion;
        }
        #endregion

        [McpServerTool(Name = "ImportBlocksFromDirectory"), Description("[L2][PLC-Software] Importa por lotes archivos .xml de bloques PLC (SimaticML) de un directorio a un grupo de bloques. Elige la herramienta adecuada: texto SCL/.s7dcl → ImportBlocksFromDocuments; programa mixto completo con UDT + tablas de variables + bloques ordenados automáticamente → ImportPlcProgramFromDirectory; un solo archivo XML → ImportBlock.")]
        public static ResponseImportBatch ImportBlocksFromDirectory(
            [Description("softwarePath: defines the path in the project structure to the plc software")] string softwarePath,
            [Description("groupPath: defines the path in the project structure to the group, where to import blocks")] string groupPath,
            [Description("dir: directory that contains block .xml files")] string dir,
            [Description("regexName: optional regex filter applied to filename without extension")] string regexName = "",
            [Description("overwrite: true=Override existing blocks. DEFAULT FALSE: an existing block is left untouched and reported instead of being replaced")] bool overwrite  = false)
        {
            try
            {
                var result = Portal.ImportBlocksFromDirectory(softwarePath, groupPath, dir, regexName, overwrite);
                return new ResponseImportBatch
                {
                    Message = $"Imported {result.Imported?.Count() ?? 0} blocks from '{dir}' into '{groupPath}'. Failed={result.Failed?.Count() ?? 0}",
                    Imported = result.Imported,
                    Failed = result.Failed,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = (result.Failed == null || !result.Failed.Any()) }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
throw McpError.WithRecovery(ex, $"Unexpected error importing blocks from '{dir}' to '{groupPath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "ImportPlcProgramFromDirectory"), Description("[L2][PLC-Software] Herramienta de importación por lotes de ALTO NIVEL. Escanea un directorio en recursivo buscando archivos XML de PLC, los clasifica automáticamente como UDT/TagTable/Block, importa en el orden correcto de dependencias (primero UDTs, luego tablas de variables, luego bloques) y opcionalmente compila. Requiere: Connect + OpenProject. Ideal para importar un programa PLC exportado completo o un conjunto de bloques XML generados.")]
        public static ResponsePlcProgramImport ImportPlcProgramFromDirectory(
            [Description("softwarePath: PLC software path, e.g. 'PLC_1'")] string softwarePath,
            [Description("sourceDir: root directory containing exported PLC XML files")] string sourceDir,
            [Description("typeGroupPath: PLC data type group path; use empty for root")] string typeGroupPath = "",
            [Description("tagFolderPath: PLC tag table group path; use empty for root")] string tagFolderPath = "",
            [Description("technologyFolderPath: PLC technology object group path; use empty for root")] string technologyFolderPath = "",
            [Description("blockGroupPath: PLC block group path; use empty for root Program blocks")] string blockGroupPath = "",
            [Description("regexName: optional regex filter applied to file name without extension")] string regexName = "",
            [Description("compileAfter: compile PLC software after imports")] bool compileAfter = true,
            [Description("stopOnImportFailure: skip remaining imports after first import failure")] bool stopOnImportFailure = false,
            [Description("dryRun: only classify and return discovered objects; do not import or compile")] bool dryRun = false)
        {
            var importedTypes = new List<string>();
            var importedTagTables = new List<string>();
            var importedTechnologyObjects = new List<string>();
            var importedBlocks = new List<string>();
            var failed = new List<ImportFailure>();
            ResponseCompile? compile = null;

            try
            {
                if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
                {
                    failed.Add(new ImportFailure { Path = sourceDir, Error = "Directory not found" });
                    return BuildPlcProgramImportResponse(sourceDir, dryRun, new List<string>(), new List<string>(), new List<string>(), new List<string>(), importedTypes, importedTagTables, importedTechnologyObjects, importedBlocks, failed, compile);
                }

                Regex? regex = null;
                if (!string.IsNullOrWhiteSpace(regexName))
                {
                    regex = new Regex(regexName, RegexOptions.IgnoreCase | RegexOptions.Compiled);
                }

                var files = Directory.GetFiles(sourceDir, "*.xml", SearchOption.AllDirectories)
                    .Where(f => regex == null || regex.IsMatch(Path.GetFileNameWithoutExtension(f)))
                    .Select(f =>
                    {
                        var kind = ClassifyPlcXml(f, out var subKind, out var objectName);
                        return new { File = f, Kind = kind, SubKind = subKind, ObjectName = objectName };
                    })
                    .Where(x => x.Kind != "unknown")
                    .GroupBy(x => $"{x.Kind}:{x.ObjectName}", StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.OrderBy(x => x.File.Count(c => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar))
                                  .ThenBy(x => x.File.Length)
                                  .First())
                    .ToList();

                var discoveredTypes = files.Where(x => x.Kind == "type").Select(x => x.ObjectName).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
                var discoveredTagTables = files.Where(x => x.Kind == "tagtable").Select(x => x.ObjectName).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
                var discoveredTechnologyObjects = files.Where(x => x.Kind == "technology").Select(x => x.ObjectName).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
                var discoveredBlocks = files.Where(x => x.Kind == "block").Select(x => x.ObjectName).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();

                if (dryRun)
                {
                    return BuildPlcProgramImportResponse(sourceDir, true, discoveredTypes, discoveredTagTables, discoveredTechnologyObjects, discoveredBlocks, importedTypes, importedTagTables, importedTechnologyObjects, importedBlocks, failed, compile);
                }

                foreach (var item in files.Where(x => x.Kind == "type").OrderBy(x => x.File, StringComparer.OrdinalIgnoreCase))
                {
                    if (stopOnImportFailure && failed.Any()) break;
                    try
                    {
                        Portal.ImportType(softwarePath, typeGroupPath, item.File);
                        importedTypes.Add(item.ObjectName);
                    }
                    catch (PortalException pex)
                    {
                        failed.Add(new ImportFailure { Path = item.File, Error = pex.Message });
                    }
                }

                foreach (var item in files.Where(x => x.Kind == "tagtable").OrderBy(x => x.File, StringComparer.OrdinalIgnoreCase))
                {
                    if (stopOnImportFailure && failed.Any()) break;
                    try
                    {
                        Portal.ImportPlcTagTable(softwarePath, tagFolderPath, item.File);
                        importedTagTables.Add(item.ObjectName);
                    }
                    catch (PortalException pex)
                    {
                        failed.Add(new ImportFailure { Path = item.File, Error = pex.Message });
                    }
                }

                foreach (var item in files.Where(x => x.Kind == "technology").OrderBy(x => x.File, StringComparer.OrdinalIgnoreCase))
                {
                    if (stopOnImportFailure && failed.Any()) break;
                    try
                    {
                        Portal.ImportTechnologyObject(softwarePath, technologyFolderPath, item.File);
                        importedTechnologyObjects.Add(item.ObjectName);
                    }
                    catch (PortalException pex)
                    {
                        failed.Add(new ImportFailure { Path = item.File, Error = pex.Message });
                    }
                }

                foreach (var item in files.Where(x => x.Kind == "block")
                                          .OrderBy(x => GetBlockImportOrder(x.SubKind))
                                          .ThenBy(x => x.File, StringComparer.OrdinalIgnoreCase))
                {
                    if (stopOnImportFailure && failed.Any()) break;
                    try
                    {
                        Portal.ImportBlock(softwarePath, blockGroupPath, item.File);
                        importedBlocks.Add(item.ObjectName);
                    }
                    catch (PortalException pex)
                    {
                        failed.Add(new ImportFailure { Path = item.File, Error = pex.Message });
                    }
                }

                if (compileAfter && !(stopOnImportFailure && failed.Any()))
                {
                    try
                    {
                        var snap = Portal.CollectCompilerResultOnSta(Portal.CompileSoftware(softwarePath));
                        compile = new ResponseCompile
                        {
                            Message = $"Software '{softwarePath}' compiled. State={snap.State} Errors={snap.ErrorCount} Warnings={snap.WarningCount}",
                            State = snap.State,
                            ErrorCount = snap.ErrorCount,
                            WarningCount = snap.WarningCount,
                            Messages = snap.Raw,
                            Meta = new JsonObject
                            {
                                ["timestamp"] = DateTime.Now,
                                ["success"] = !snap.State.Equals("Error", StringComparison.OrdinalIgnoreCase),
                                ["errorDetailCount"] = snap.Errors.Count,
                                ["warningDetailCount"] = snap.Warnings.Count
                            }
                        };
                    }
                    catch (PortalException pex)
                    {
                        failed.Add(new ImportFailure { Path = softwarePath, Error = $"[{pex.Code}] {pex.Message}" });
                    }
                }

                return BuildPlcProgramImportResponse(sourceDir, false, discoveredTypes, discoveredTagTables, discoveredTechnologyObjects, discoveredBlocks, importedTypes, importedTagTables, importedTechnologyObjects, importedBlocks, failed, compile);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                failed.Add(new ImportFailure { Path = sourceDir, Error = ex.ToString() });
                return BuildPlcProgramImportResponse(sourceDir, dryRun, new List<string>(), new List<string>(), new List<string>(), new List<string>(), importedTypes, importedTagTables, importedTechnologyObjects, importedBlocks, failed, compile);
            }
        }

        [McpServerTool(Name = "CompileAndDiagnosePlc"), Description("[L1][PLC-Software] Herramienta de compilación PREFERIDA. Compila el PLC y devuelve errores y advertencias estructurados recorriendo recursivamente CompilerResult.Messages (PublicAPI de V20/V21). Los diagnósticos de los nodos hoja incluyen Path + Description; Line/Column son opcionales mediante GetAttribute cuando están disponibles. Utilízala DESPUÉS de cada edición de bloques para verificar; los errores y advertencias devueltos alimentan ciclos de corrección automática. Forma compacta: GetCompileDiagnostics. Requiere: Connect + OpenProject.")]
        public static ResponseCompileDiagnose CompileAndDiagnosePlc(
            [Description("softwarePath: PLC software path, e.g. 'PLC_1'")] string softwarePath,
            [Description("password: optional safety password")] string password = "",
            [Description("timeoutSeconds: compile timeout guard in seconds (default 600; 0 or negative = use appsettings.json tia.compileTimeoutSeconds, default 600). On timeout an error is returned — the compiler keeps running in background, so wait before retrying")] int timeoutSeconds = 600)
            => CompileAndDiagnoseCore(softwarePath, password, timeoutSeconds);

        [McpServerTool(Name = "CompileAndDiagnoseHmi"), Description("[L1][HMI] Compila una HMI y devuelve errores y advertencias estructurados; es el equivalente de CompileAndDiagnosePlc para HMI. Utilízala después de generar pantallas y variables para leer los diagnósticos y corregirlos tú mismo en lugar de pedir al ingeniero que compile en la interfaz de TIA. WinCC Unified: HmiSoftware no se puede compilar por sí solo, por lo que se compila el dispositivo que lo contiene (igual que en la interfaz de TIA) y pueden aparecer diagnósticos de hardware junto con los de pantalla. Classic (Comfort/KTP): se compila el propio software HMI. Requiere: Connect + OpenProject. softwarePath procede de GetProjectTree, por ejemplo, 'HMI_RT_1'.")]
        public static ResponseCompileDiagnose CompileAndDiagnoseHmi(
            [Description("softwarePath: HMI software path, e.g. 'HMI_RT_1'")] string softwarePath,
            [Description("timeoutSeconds: compile timeout guard in seconds (default 600; 0 or negative = use appsettings.json tia.compileTimeoutSeconds, default 600). On timeout an error is returned — the compiler keeps running in background, so wait before retrying")] int timeoutSeconds = 600)
            => CompileAndDiagnoseCore(softwarePath, "", timeoutSeconds);

        /// <summary>
        /// Shared body of the compile-and-diagnose tools: compile one software and return the
        /// CompilerResult flattened into structured errors/warnings. The PLC and HMI tools differ
        /// only in the software they are pointed at, so they must not diverge here.
        /// </summary>
        private static ResponseCompileDiagnose CompileAndDiagnoseCore(string softwarePath, string password, int timeoutSeconds)
        {
            try
            {
                // The CompilerResult is an Openness COM object: every member read must happen on
                // the PortalSta thread (off-STA reads raise "Cross-thread operation is not valid
                // in Openness within STA" on V20+), so take a snapshot instead.
                var snap = Portal.CollectCompilerResultOnSta(Portal.CompileSoftware(softwarePath, password, timeoutSeconds));

                return new ResponseCompileDiagnose
                {
                    Message = $"Software '{softwarePath}' compiled. State={snap.State} Errors={snap.ErrorCount} Warnings={snap.WarningCount}",
                    State = snap.State,
                    ErrorCount = snap.ErrorCount,
                    WarningCount = snap.WarningCount,
                    Errors = snap.Errors,
                    Warnings = snap.Warnings,
                    Info = snap.Info,
                    RawMessages = snap.Raw,
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = !snap.State.Equals("Error", StringComparison.OrdinalIgnoreCase),
                        ["errorDetailCount"] = snap.Errors.Count,
                        ["warningDetailCount"] = snap.Warnings.Count
                    }
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, $"Failed compiling software '{softwarePath}' [{pex.Code}]: {pex.Message}");
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error compiling software '{softwarePath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "RepairAndReimportBlock"), Description("[L2][PLC-Software]Try import a block XML; if compile fails, return diagnostics and best-effort suggestions (no destructive actions).")]
        public static ResponseRepairAndCompile RepairAndReimportBlock(
            [Description("softwarePath: PLC software path, e.g. 'PLC_1'")] string softwarePath,
            [Description("importPath: block XML path")] string importPath,
            [Description("groupPath: block group path; use empty for root Program blocks")] string groupPath = "",
            [Description("compileAfter: compile PLC after import")] bool compileAfter = true)
        {
            var suggestions = new List<string>();
            try
            {
                // ImportBlock ahora informa el fallo con PortalException; si tiene éxito, ya está importado
                Portal.ImportBlock(softwarePath, groupPath, importPath);

                ResponseCompileDiagnose? compile = null;
                if (compileAfter)
                {
                    compile = CompileAndDiagnosePlc(softwarePath);
                    if (compile.Meta?["success"]?.GetValue<bool>() == false)
                    {
                        suggestions.Add("If errors mention missing symbols, ensure PLC tag table/UDTs are imported before blocks.");
                        suggestions.Add("If block/type is inconsistent, compile PLC software once to update consistency before exporting.");
                    }
                }

                return new ResponseRepairAndCompile
                {
                    Message = "Imported (best-effort) and compiled.",
                    Imported = true,
                    ImportError = null,
                    Compile = compile,
                    Suggestions = suggestions,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = compile == null || (compile.Meta?["success"]?.GetValue<bool>() ?? false) }
                };
            }
            catch (PortalException pex)
            {
                // Fallo de importación: devuelve diagnósticos en vez de lanzar (el contrato de esta herramienta es dar sugerencias de corrección)
                suggestions.Add("If groupPath is wrong, retry with empty groupPath for root Program blocks.");
                return new ResponseRepairAndCompile
                {
                    Message = "Import failed.",
                    Imported = false,
                    ImportError = $"[{pex.Code}] {pex.Message}",
                    Compile = null,
                    Suggestions = suggestions,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = false }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
throw McpError.WithRecovery(ex, $"Unexpected error repairing/reimporting block '{importPath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        private static ResponsePlcProgramImport BuildPlcProgramImportResponse(
            string sourceDir,
            bool dryRun,
            List<string> discoveredTypes,
            List<string> discoveredTagTables,
            List<string> discoveredTechnologyObjects,
            List<string> discoveredBlocks,
            List<string> importedTypes,
            List<string> importedTagTables,
            List<string> importedTechnologyObjects,
            List<string> importedBlocks,
            List<ImportFailure> failed,
            ResponseCompile? compile)
        {
            var compileOk = compile == null || (compile.Meta?["success"]?.GetValue<bool>() ?? false);
            var success = failed.Count == 0 && compileOk;
            return new ResponsePlcProgramImport
            {
                Message = dryRun
                    ? $"PLC program dry-run from '{sourceDir}': types={discoveredTypes.Count}, tagTables={discoveredTagTables.Count}, technologyObjects={discoveredTechnologyObjects.Count}, blocks={discoveredBlocks.Count}, failed={failed.Count}"
                    : $"PLC program import from '{sourceDir}': types={importedTypes.Count}, tagTables={importedTagTables.Count}, technologyObjects={importedTechnologyObjects.Count}, blocks={importedBlocks.Count}, failed={failed.Count}, compileState={compile?.State ?? "-"}",
                DryRun = dryRun,
                DiscoveredTypes = discoveredTypes,
                DiscoveredTagTables = discoveredTagTables,
                DiscoveredTechnologyObjects = discoveredTechnologyObjects,
                DiscoveredBlocks = discoveredBlocks,
                ImportedTypes = importedTypes,
                ImportedTagTables = importedTagTables,
                ImportedTechnologyObjects = importedTechnologyObjects,
                ImportedBlocks = importedBlocks,
                Failed = failed,
                Compile = compile,
                Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = success }
            };
        }

        private static string ClassifyPlcXml(string file, out string subKind, out string objectName)
        {
            subKind = "";
            objectName = Path.GetFileNameWithoutExtension(file);
            try
            {
                var doc = XDocument.Load(file);
                var obj = doc.Root?.Elements().FirstOrDefault(e =>
                    e.Name.LocalName.StartsWith("SW.Types.", StringComparison.OrdinalIgnoreCase) ||
                    e.Name.LocalName.StartsWith("SW.Tags.", StringComparison.OrdinalIgnoreCase) ||
                    e.Name.LocalName.StartsWith("SW.Blocks.", StringComparison.OrdinalIgnoreCase) ||
                    e.Name.LocalName.StartsWith("SW.TechnologicalObjects.", StringComparison.OrdinalIgnoreCase));

                var local = obj?.Name.LocalName ?? "";
                subKind = local;
                var name = obj?.Element("AttributeList")?.Element("Name")?.Value;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    objectName = name!.Trim();
                }
                if (local.StartsWith("SW.Types.", StringComparison.OrdinalIgnoreCase)) return "type";
                if (string.Equals(local, "SW.Tags.PlcTagTable", StringComparison.OrdinalIgnoreCase)) return "tagtable";
                if (local.StartsWith("SW.Blocks.", StringComparison.OrdinalIgnoreCase)) return "block";
                if (local.StartsWith("SW.TechnologicalObjects.", StringComparison.OrdinalIgnoreCase)) return "technology";
            }
            catch
            {
                subKind = "";
            }

            return "unknown";
        }

        private static int GetBlockImportOrder(string subKind)
        {
            return subKind switch
            {
                "SW.Blocks.GlobalDB" => 10,
                "SW.Blocks.FC" => 20,
                "SW.Blocks.FB" => 20,
                "SW.Blocks.InstanceDB" => 30,
                "SW.Blocks.OB" => 40,
                _ => 50
            };
        }

        [McpServerTool(Name = "ExportBlocks"), Description("[L2][PLC-Software] Exporta todos los bloques, o los filtrados por regexName, a un directorio como XML SimaticML (NO como texto .s7dcl, que requiere V20+ y está deshabilitado en esta compilación V18). Elige la herramienta adecuada: un solo bloque → ExportBlock; exportación editable para MODIFICAR un bloque → ExportBlockSourceUtf8; LÓGICA legible de un bloque → DescribeBlockLogic.")]
        public static async Task<ResponseExportBlocks> ExportBlocks(
            IMcpServer server,
            RequestContext<CallToolRequestParams> context,
            [Description("softwarePath: defines the path in the project structure to the plc software")] string softwarePath,
            [Description("exportPath: defines the path where to export the blocks")] string exportPath,
            [Description("regexName: defines the name or regular expression to find the block. Use empty string (default) to find all")] string regexName = "",
            [Description("preservePath: preserves the path/structure of the plc software")] bool preservePath = false)
        {
            var startTime = DateTime.Now;
            var progressToken = context.Params?.ProgressToken;
            
            try
            {
                // First, get the list of blocks to determine total count
                Logger?.LogInformation($"Starting export of blocks from '{softwarePath}' to '{exportPath}'");
                
                var allBlocks = await Task.Run(() => Portal.GetBlocks(softwarePath, regexName));
                var totalBlocks = allBlocks?.Count ?? 0;

                if (totalBlocks == 0)
                {
                    if (progressToken != null)
                    {
                        await server.SendNotificationAsync("notifications/progress", new
                        {
                            Progress = 0,
                            Total = 0,
                            Message = "No blocks found to export",
                            progressToken
                        });
                    }
                    
                    return new ResponseExportBlocks
                    {
                        Message = $"No blocks found with regex '{regexName}' in '{softwarePath}'",
                        Items = new List<ResponseBlockInfo>(),
                        Meta = new JsonObject
                        {
                            ["timestamp"] = DateTime.Now,
                            ["success"] = true,
                            ["totalBlocks"] = 0,
                            ["exportedBlocks"] = 0,
                            ["duration"] = (DateTime.Now - startTime).TotalSeconds
                        }
                    };
                }

                // Send initial progress notification
                if (progressToken != null)
                {
                    await server.SendNotificationAsync("notifications/progress", new
                    {
                        Progress = 0,
                        Total = totalBlocks,
                        Message = $"Starting export of {totalBlocks} blocks...",
                        progressToken
                    });
                }

                // TRUTH GATE: registra la instantánea de los archivos antes de exportar. La exportación solo dice «el motor cree que escribió bien»;
                // qué apareció realmente en disco, si es un archivo vacío y si el XML se puede analizar, hay que releerlo uno mismo.
                var diskBefore = SnapshotExportDir(exportPath);

                // Export blocks asynchronously
                var exportedBlocks = await Task.Run(() => Portal.ExportBlocks(softwarePath, exportPath, regexName, preservePath));

                // Build list of inconsistent (skipped) blocks for reporting
                var inconsistentInfos = new List<ResponseBlockInfo>();
                if (allBlocks != null)
                {
                    foreach (var b in allBlocks)
                    {
                        if (b != null && b.IsConsistent == false)
                        {
                            inconsistentInfos.Add(b);
                        }
                    }
                }
                
                // Send progress update after export completion
                if (exportedBlocks != null && progressToken != null)
                {
                    var exportedCount = exportedBlocks.Count();
                    await server.SendNotificationAsync("notifications/progress", new
                    {
                        Progress = exportedCount,
                        Total = totalBlocks,
                        Message = $"Exported {exportedCount} of {totalBlocks} blocks",
                        progressToken
                    });
                }

                if (exportedBlocks != null)
                {
                    var processedCount = exportedBlocks.Count;

                    // Send final progress notification
                    if (progressToken != null)
                    {
                        await server.SendNotificationAsync("notifications/progress", new
                        {
                            Progress = processedCount,
                            Total = totalBlocks,
                            Message = $"Export completed: {processedCount} blocks exported successfully",
                            progressToken
                        });
                    }

                    var duration = (DateTime.Now - startTime).TotalSeconds;
                    Logger?.LogInformation($"Export completed: {processedCount} blocks exported in {duration:F2} seconds");

                    var disk = VerifyExportDir(exportPath, diskBefore);
                    bool diskOk = disk.Written > 0 && disk.Empty.Count == 0 && disk.Unparsable.Count == 0;
                    string diskNote = disk.Written == 0
                        ? " BUT the target directory gained no files — treat this export as FAILED."
                        : (disk.Empty.Count + disk.Unparsable.Count > 0
                            ? $" WARNING: {disk.Empty.Count} empty and {disk.Unparsable.Count} unparsable file(s) on disk."
                            : "");

                    var emptyArr = new JsonArray();
                    foreach (var n in disk.Empty.Take(20)) emptyArr.Add(JsonValue.Create(n));
                    var badArr = new JsonArray();
                    foreach (var n in disk.Unparsable.Take(20)) badArr.Add(JsonValue.Create(n));

                    return new ResponseExportBlocks
                    {
                        Message = $"Export completed: {processedCount} blocks with regex '{regexName}' exported from '{softwarePath}' to '{exportPath}' — "
                                + $"disk shows {disk.Written} new file(s), {disk.TotalBytes} bytes.{diskNote}",
                        Items = exportedBlocks,
                        Inconsistent = inconsistentInfos,
                        Meta = new JsonObject
                        {
                            ["timestamp"] = DateTime.Now,
                            ["success"] = diskOk,
                            ["totalBlocks"] = totalBlocks,
                            ["exportedBlocks"] = processedCount,
                            ["inconsistentBlocks"] = inconsistentInfos.Count,
                            ["filesWritten"] = disk.Written,
                            ["emptyFiles"] = disk.Empty.Count,
                            ["unparsableFiles"] = disk.Unparsable.Count,
                            ["totalBytes"] = disk.TotalBytes,
                            ["emptyFileNames"] = emptyArr,
                            ["unparsableFileNames"] = badArr,
                            ["diskVerified"] = true,
                            ["duration"] = duration
                        }
                    };
                }
                else
                {
                    throw new McpException($"Failed exporting blocks with '{regexName}' from '{softwarePath}' to {exportPath}", McpErrorCode.InternalError);
                }
            }
            catch (Exception ex) when (ex is not McpException)
            {
                // Send error progress notification if we have a progress token
                if (progressToken != null)
                {
                    try
                    {
                        await server.SendNotificationAsync("notifications/progress", new
                        {
                            Progress = 0,
                            Total = 0,
                            Message = $"Export failed: {ex.Message}",
                            Error = true,
                            progressToken
                        });
                    }
                    catch
                    {
                        // Ignore notification errors during error handling
                    }
                }
                
                Logger?.LogError(ex, $"Failed exporting blocks with '{regexName}' from '{softwarePath}' to {exportPath}");
throw McpError.WithRecovery(ex, $"Unexpected error exporting blocks with '{regexName}' from '{softwarePath}' to {exportPath}: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        // Un-exposed from MCP (tool consolidation): use ExportBlocks with a caller-chosen directory. Method kept (used internally by CLI self-test).
        public static ResponseTempExport ExportBlocksToTemp(
            [Description("softwarePath: path to the PLC software")] string softwarePath,
            [Description("regexName: optional regex filter")] string regexName = "",
            [Description("preservePath: keep hierarchy in temp dir")] bool preservePath = false)
        {
            try
            {
                var res = Portal.ExportBlocksToTemp(softwarePath, regexName, preservePath);
                if (res != null)
                {
                    return new ResponseTempExport
                    {
                        Message = "Blocks exported to temp directory",
                        TempDir = res.Value.TempDir,
                        Paths = res.Value.Paths,
                        Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
                    };
                }
                throw new McpException("Failed exporting blocks to temp", McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
throw McpError.WithRecovery(ex, $"Unexpected error exporting blocks to temp: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "AnalyzeBlockImpact"), Description("[L2][PLC-Software] ANÁLISIS DE IMPACTO (vista global). Dado un bloque, informa de (1) sus pines de interfaz (Input/Output/Static/Constant/Return con sus tipos de datos) y (2) qué otros bloques lo LLAMAN, mediante la búsqueda de referencias <Call> en el SimaticML exportado de todos los bloques de código incluidos en el ámbito. Openness no tiene una API de índice inverso de llamadas, por lo que se reutiliza el método de exportación y análisis de XML probado por TraceTagCause. Ejecútalo SIEMPRE ANTES de editar un bloque para conocer el alcance completo del impacto, no solo el archivo exportado. Para obtener un grafo de llamadas directo (qué bloques LLAMA un bloque), utiliza GetCallChain direction=callees. Requiere: Connect + OpenProject en modo OFFLINE (Openness no puede exportar mientras TIA está en línea). La expresión regular blockScope limita los bloques examinados (vacía de forma predeterminada = examinar todos los bloques de código).")]
        public static ResponseJsonReport AnalyzeBlockImpact(
            [Description("softwarePath: path in project structure to the plc software")] string softwarePath,
            [Description("blockName: name (or Group/BlockName) of the block to analyze")] string blockName,
            [Description("blockScope: optional regex limiting which blocks are scanned for callers (default empty = all code blocks)")] string blockScope = "")
        {
            try
            {
                return Portal.AnalyzeBlockImpact(softwarePath, blockName, blockScope ?? "");
            }
            catch (Exception ex)
            {
throw McpError.WithRecovery(ex, $"Unexpected error analyzing block impact for '{blockName}' in '{softwarePath}': {ex.Message}");
            }
        }

        private static HashSet<string> SnapshotExportDir(string dir)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (Directory.Exists(dir))
                    foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                        set.Add(f);
            }
            catch { }
            return set;
        }

        private static (int Written, List<string> Empty, List<string> Unparsable, long TotalBytes)
            VerifyExportDir(string dir, HashSet<string> before)
        {
            var written = 0;
            var empty = new List<string>();
            var bad = new List<string>();
            long bytes = 0;
            try
            {
                if (!Directory.Exists(dir)) return (0, empty, bad, 0);
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    if (before.Contains(f)) continue;      // solo cuenta las adiciones de esta ejecución, para no incluir archivos antiguos
                    written++;
                    var fi = new FileInfo(f);
                    bytes += fi.Length;
                    if (fi.Length == 0) { empty.Add(Path.GetFileName(f)); continue; }
                    if (f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    {
                        try { System.Xml.Linq.XDocument.Load(f); }
                        catch { bad.Add(Path.GetFileName(f)); }
                    }
                }
            }
            catch { }
            return (written, empty, bad, bytes);
        }

        [McpServerTool(Name = "ExportBlockSourceUtf8"), Description("[L2][PLC-Software] Exportación editable de UN bloque SEGURA PARA V18. Exporta el bloque mediante Openness y después reescribe el archivo como UTF-8 CON BOM (segura respecto a la codificación: evita la corrupción habitual de caracteres en comentarios chinos). La salida es XML SimaticML (NO texto .s7dcl, que requiere V20+). Este es el procedimiento de V18 'exportar → editar → volver a importar': edita el archivo y luego llama a RegenerateBlockFromSource para volver a importarlo. Para añadir variables de interfaz sin reescribir la lógica, utiliza ImportBlockInterface. Utiliza esta herramienta, no ExportBlock, cuando tengas intención de MODIFICAR el código fuente del bloque. Requiere: Connect + OpenProject + bloque coherente (compila primero si IsConsistent=false; solo modo sin conexión, ya que la exportación falla en línea). blockPath debe ser una ruta completa 'Group/Subgroup/Name' procedente de GetSoftwareTree.")]
        public static ResponseExportBlock ExportBlockSourceUtf8(
            [Description("softwarePath: path to the PLC software")] string softwarePath,
            [Description("blockPath: fully qualified 'Group/Subgroup/Name' from GetSoftwareTree")] string blockPath,
            [Description("exportPath: directory to write the .xml into")] string exportPath,
            [Description("preservePath: mirror the block's group hierarchy inside exportPath")] bool preservePath = false)
        {
            try
            {
                var finalPath = Portal.ExportBlockSourceUtf8(softwarePath, blockPath, exportPath, preservePath);
                return new ResponseExportBlock
                {
                    Message = $"Block source exported (UTF-8+BOM) to '{finalPath}'. Edit it, then call RegenerateBlockFromSource to re-import.",
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true, ["exportedPath"] = finalPath }
                };
            }
            catch (TiaMcpServer.Siemens.PortalException pex)
            {
                var msg = pex.Code == TiaMcpServer.Siemens.PortalErrorCode.NotFound
                    ? ("Block not found." + BuildBlockDidYouMean(softwarePath, blockPath)).Trim()
                    : $"Export failed: {pex.Message}";
                throw new McpException(msg, pex.Code == TiaMcpServer.Siemens.PortalErrorCode.NotFound ? McpErrorCode.InvalidParams : McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
throw McpError.WithRecovery(ex, $"Unexpected error exporting block source from '{blockPath}': {ex.Message}");
            }
        }

        [McpServerTool(Name = "RegenerateBlockFromSource"), Description("[L2][PLC-Software] Reimporta el archivo fuente de un bloque (ya editado) — el paso 'editar → reimportar' de V18 que empareja con ExportBlockSourceUtf8. Normaliza primero el archivo a UTF-8 CON BOM (los comentarios chinos nunca salen ilegibles) y luego lo alimenta a ImportBlock. Acepta SimaticML .xml y texto SCL/.s7dcl. Tras reimportar, ejecuta CompileAndDiagnosePlc (o GetCompileDiagnostics) para verificar. Para añadir variables de interfaz, usa ImportBlockInterface en vez de editar a mano. Requiere: Connect + OpenProject. groupPath es donde debe vivir el bloque, p. ej. 'Program blocks' o su grupo actual.")]
        public static ResponseMessage RegenerateBlockFromSource(
            [Description("softwarePath: path to the PLC software")] string softwarePath,
            [Description("groupPath: group/folder where the block should live, e.g. 'Program blocks'")] string groupPath,
            [Description("sourceFilePath: path to the edited .xml/.scl/.s7dcl file")] string sourceFilePath)
        {
            try
            {
                var ok = Portal.RegenerateBlockFromSource(softwarePath, groupPath, sourceFilePath);
                return new ResponseMessage
                {
                    Message = ok
                        ? $"Block regenerated from '{sourceFilePath}'. Run CompileAndDiagnosePlc to verify."
                        : $"Regenerate reported no change for '{sourceFilePath}' (block may already match). Run CompileAndDiagnosePlc to verify.",
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = ok }
                };
            }
            catch (TiaMcpServer.Siemens.PortalException pex)
            {
                throw new McpException($"Regenerate failed: {pex.Message}", pex.Code == TiaMcpServer.Siemens.PortalErrorCode.InvalidParams ? McpErrorCode.InvalidParams : McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
throw McpError.WithRecovery(ex, $"Unexpected error regenerating block from '{sourceFilePath}': {ex.Message}");
            }
        }

        #endregion
    }
}
