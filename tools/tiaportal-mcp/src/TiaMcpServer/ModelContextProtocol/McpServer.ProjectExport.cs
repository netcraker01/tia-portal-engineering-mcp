using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    public static partial class McpServer
    {
        private sealed class ProjectExportObjectManifest
        {
            public string Identity { get; set; } = "";
            public string Path { get; set; } = "";
            public string Type { get; set; } = "";
            public string Language { get; set; } = "";
            public bool? KnowHowProtected { get; set; }
            public string Status { get; set; } = "failed";
            public string? File { get; set; }
            public long? Size { get; set; }
            public string? Sha256 { get; set; }
            public string? Error { get; set; }
            public bool CrossReferencesAvailable { get; set; }
            public object? CrossReferences { get; set; }
        }

        [McpServerTool(Name = "ExportProjectPackage"), Description("[L1][Exports] Exporta en solo lectura el software PLC a un paquete ZIP con XML SimaticML nativo de bloques OB/FB/FC/DB e instancia, UDT y tablas de variables, un manifiesto JSON por objeto, jerarquía, metadatos y referencias cruzadas disponibles. No guarda ni modifica el proyecto, no compila y no se conecta online. Los errores se registran por objeto y no detienen el lote. Devuelve un packageId opaco y una ruta de descarga autenticada HTTP; el cliente programático puede descargar el ZIP directamente sin enviar sus bytes al contexto del modelo. V19: el código LAD/SCL y las interfaces se conservan dentro del XML nativo; la exportación de documentos .s7dcl no está disponible.")]
        public static ResponseMessage ExportProjectPackage(
            [Description("softwarePath: PLC software path returned by GetProjectTree")] string softwarePath,
            [Description("includeCrossReferences: collect available cross-reference data per block and UDT; errors are recorded per object")] bool includeCrossReferences = true)
        {
            if (string.IsNullOrWhiteSpace(softwarePath))
                throw new McpException("softwarePath cannot be empty.", null, McpErrorCode.InvalidParams);

            var packageId = Guid.NewGuid().ToString("N");
            var exportDirectory = ExportPackageStore.GetStorageDirectory();
            var root = Path.Combine(exportDirectory, "TiaMcpServer_ExportPackage_" + packageId);
            var work = Path.Combine(root, ".work");
            var contentRoot = Path.Combine(root, "content");
            var manifestsRoot = Path.Combine(root, "objects");
            var archive = root + ".zip";
            var stage = "initialize package directories";
            Directory.CreateDirectory(work);
            Directory.CreateDirectory(contentRoot);
            Directory.CreateDirectory(manifestsRoot);

            var entries = new List<ProjectExportObjectManifest>();
            var contentByHash = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
            stage = "read project metadata and inventory";
            var projectInfo = Portal.GetProjectInfo();
            var projectTree = Portal.GetProjectTree();
            var softwareInfo = GetSoftwareInfo(softwarePath);
            var blocks = Portal.GetBlocks(softwarePath) ?? new List<ResponseBlockInfo>();
            var types = Portal.GetTypes(softwarePath) ?? new List<ResponseTypeInfo>();
            var tables = Portal.GetPlcTagTablePaths(softwarePath);
            var externalSources = Portal.GetPlcExternalSources(softwarePath) ?? new List<string>();

            stage = "export PLC blocks";
            foreach (var block in blocks)
            {
                var path = block.Path ?? block.Name ?? "";
                var kind = NormalizeBlockKind(block.TypeName);
                var entry = new ProjectExportObjectManifest
                {
                    Identity = block.Name ?? path,
                    Path = path,
                    Type = kind,
                    Language = block.ProgrammingLanguage ?? "",
                    KnowHowProtected = block.IsKnowHowProtected
                };
                ExportObject(work, contentRoot, manifestsRoot, contentByHash, entries, entry,
                    dir =>
                    {
                        if (Portal.ExportBlock(softwarePath, StripRootGroup(path), dir, false)?.Name == null) return null;
                        return Directory.GetFiles(dir, "*.xml", SearchOption.AllDirectories).SingleOrDefault();
                    });
                if (includeCrossReferences)
                {
                    AddCrossReferences(entry, softwarePath, path, "Block");
                    WriteObjectManifest(manifestsRoot, entry, entries.Count - 1);
                }
            }

            stage = "export PLC UDTs";
            foreach (var type in types)
            {
                var path = type.Path ?? type.Name ?? "";
                var entry = new ProjectExportObjectManifest
                {
                    Identity = type.Name ?? path,
                    Path = path,
                    Type = type.TypeName ?? "UDT",
                    Language = "UDT",
                    KnowHowProtected = type.IsKnowHowProtected
                };
                ExportObject(work, contentRoot, manifestsRoot, contentByHash, entries, entry,
                    dir =>
                    {
                        if (Portal.ExportType(softwarePath, StripRootGroup(path), dir, false)?.Name == null) return null;
                        return Directory.GetFiles(dir, "*.xml", SearchOption.AllDirectories).SingleOrDefault();
                    });
                if (includeCrossReferences)
                {
                    AddCrossReferences(entry, softwarePath, path, "Type");
                    WriteObjectManifest(manifestsRoot, entry, entries.Count - 1);
                }
            }

            stage = "export PLC tag tables";
            foreach (var table in tables)
            {
                var entry = new ProjectExportObjectManifest
                {
                    Identity = table,
                    Path = table,
                    Type = "PlcTagTable",
                    Language = "declaration-xml"
                };
                ExportObject(work, contentRoot, manifestsRoot, contentByHash, entries, entry,
                    dir =>
                    {
                        var target = Path.Combine(dir, SafeName(table) + ".xml");
                        return Portal.ExportPlcTagTableByPath(softwarePath, table, target) ? target : null;
                    });
            }

            stage = "record unsupported external sources";
            foreach (var source in externalSources)
            {
                var entry = new ProjectExportObjectManifest
                {
                    Identity = source,
                    Path = source,
                    Type = "ExternalSource",
                    Language = Path.GetExtension(source).TrimStart('.'),
                    Status = "unsupported",
                    Error = "TIA Portal V19 has no existing export operation for external-source objects in this MCP; no unsupported Openness API was assumed."
                };
                WriteObjectManifest(manifestsRoot, entry, entries.Count);
                entries.Add(entry);
            }

            try { Directory.Delete(work, true); } catch { }
            stage = "serialize global manifest";
            var projectInfoType = projectInfo?.GetType();
            var global = new
            {
                format = "tia-mcp-plc-export-v1",
                createdUtc = DateTime.UtcNow,
                project = projectInfo == null ? null : new
                {
                    name = projectInfoType?.GetProperty("Name")?.GetValue(projectInfo)?.ToString(),
                    path = projectInfoType?.GetProperty("Path")?.GetValue(projectInfo)?.ToString(),
                    type = projectInfoType?.GetProperty("Type")?.GetValue(projectInfo)?.ToString(),
                    isMultiuserProject = projectInfoType?.GetProperty("IsMultiuserProject")?.GetValue(projectInfo),
                    isLocalSession = projectInfoType?.GetProperty("IsLocalSession")?.GetValue(projectInfo),
                    isLocalProject = projectInfoType?.GetProperty("IsLocalProject")?.GetValue(projectInfo)
                },
                softwarePath,
                software = new
                {
                    name = softwareInfo?.Name,
                    description = softwareInfo?.Description
                },
                hierarchy = projectTree,
                objects = entries,
                counts = new
                {
                    total = entries.Count,
                    exported = entries.Count(x => x.Status == "exported"),
                    partial = entries.Count(x => x.Status == "partial"),
                    failed = entries.Count(x => x.Status == "failed"),
                    unsupported = entries.Count(x => x.Status == "unsupported"),
                    uniqueFiles = contentByHash.Count
                }
            };
            File.WriteAllText(Path.Combine(root, "manifest.json"),
                JsonSerializer.Serialize(global, new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));

            stage = "create ZIP archive";
            using (var stream = new FileStream(archive, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, false, Encoding.UTF8))
            {
                foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                    .Where(x => !x.StartsWith(work + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                {
                    var rel = file.Substring(root.Length + 1).Replace('\\', '/');
                    var item = zip.CreateEntry(rel, CompressionLevel.Optimal);
                    using (var input = File.OpenRead(file))
                    using (var output = item.Open()) input.CopyTo(output);
                }
            }

            // The ZIP is the retained artifact. Remove the duplicate plaintext XML tree immediately.
            try { Directory.Delete(root, true); } catch { }
            stage = "register downloadable package";
            var id = ExportPackageStore.Register(archive, Path.GetFileName(archive));
            var archiveInfo = new FileInfo(archive);
            var archiveHash = HashFile(archive);
            return new ResponseMessage
            {
                Message = $"Export package created in read-only mode: {entries.Count(x => x.Status == "exported")} objects exported; {entries.Count(x => x.Status == "failed")} failed; {entries.Count(x => x.Status == "unsupported")} unsupported.",
                Meta = new JsonObject
                {
                    ["success"] = entries.All(x => x.Status == "exported" || x.Status == "unsupported"),
                    ["packageId"] = id,
                    ["downloadPath"] = "/mcp/files/" + id,
                    ["fileName"] = Path.GetFileName(archive),
                    ["size"] = archiveInfo.Length,
                    ["sha256"] = archiveHash,
                    ["objectCount"] = entries.Count,
                    ["exportedCount"] = entries.Count(x => x.Status == "exported"),
                    ["partialCount"] = entries.Count(x => x.Status == "partial"),
                    ["failedCount"] = entries.Count(x => x.Status == "failed"),
                    ["unsupportedCount"] = entries.Count(x => x.Status == "unsupported"),
                    ["downloadExpiresUtc"] = DateTime.UtcNow.AddHours(24).ToString("O")
                }
            };
            }
            catch (Exception ex)
            {
                Logger?.LogError(ex, "ExportProjectPackage failed during {ExportStage} for package {PackageId}",
                    stage, packageId);
                throw;
            }
        }

        private static void ExportObject(
            string work,
            string contentRoot,
            string manifestsRoot,
            IDictionary<string, string> contentByHash,
            IList<ProjectExportObjectManifest> entries,
            ProjectExportObjectManifest entry,
            Func<string, string?> export)
        {
            var objectWork = Path.Combine(work, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(objectWork);
            try
            {
                // Existing export helpers write under the supplied directory; keep each call isolated
                // so same-named objects in different groups cannot overwrite one another.
                var exported = export(objectWork);

                if (string.IsNullOrWhiteSpace(exported) || !File.Exists(exported))
                    throw new IOException("TIA did not create the expected native XML file.");
                XDocument.Load(exported);

                var exportedPath = exported!;
                var hash = HashFile(exportedPath);
                var size = new FileInfo(exportedPath).Length;
                if (!contentByHash.TryGetValue(hash, out var relative))
                {
                    var group = entry.Type == "UDT" || entry.Type == "PlcStruct" ? "types"
                        : entry.Type == "PlcTagTable" ? "tag-tables" : "blocks";
                    var directory = Path.Combine(contentRoot, group);
                    Directory.CreateDirectory(directory);
                    var name = SafeName(entry.Identity) + "-" + hash.Substring(0, 12) + ".xml";
                    var dest = Path.Combine(directory, name);
                    File.Copy(exportedPath, dest, false);
                    relative = "content/" + group + "/" + name;
                    contentByHash[hash] = relative;
                }

                entry.Status = "exported";
                entry.File = relative;
                entry.Size = size;
                entry.Sha256 = hash;
            }
            catch (Exception ex)
            {
                entry.Status = "failed";
                entry.Error = ex.GetType().Name + ": " + ex.Message;
            }
            finally
            {
                try { Directory.Delete(objectWork, true); } catch { }
            }

            WriteObjectManifest(manifestsRoot, entry, entries.Count);
            entries.Add(entry);
        }

        private static void AddCrossReferences(ProjectExportObjectManifest entry, string softwarePath, string path, string kind)
        {
            try
            {
                var refs = Portal.GetCrossReferences(softwarePath, StripRootGroup(path), kind, "AllObjects");
                entry.CrossReferencesAvailable = refs != null;
                entry.CrossReferences = refs;
                if (refs == null && entry.Status == "exported")
                {
                    entry.Status = "partial";
                    entry.Error = "Cross-reference data was requested but the API returned no data.";
                }
            }
            catch (Exception ex)
            {
                entry.CrossReferencesAvailable = false;
                entry.Error = string.IsNullOrEmpty(entry.Error)
                    ? "Cross references: " + ex.GetType().Name + ": " + ex.Message
                    : entry.Error + " | Cross references: " + ex.Message;
                if (entry.Status == "exported") entry.Status = "partial";
            }
        }

        private static void WriteObjectManifest(string manifestsRoot, ProjectExportObjectManifest entry, int index)
        {
            var group = SafeName(entry.Type);
            var folder = Path.Combine(manifestsRoot, group);
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, index.ToString("D6") + "-" + SafeName(entry.Identity) + ".json");
            File.WriteAllText(file, JsonSerializer.Serialize(entry, new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));
        }

        private static string NormalizeBlockKind(string? typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName)) return "Block";
            return typeName!.IndexOf("DB", StringComparison.OrdinalIgnoreCase) >= 0 ? "DB" : typeName;
        }

        private static string StripRootGroup(string path)
        {
            foreach (var prefix in new[] { "Program blocks/", "Bloques de programa/" })
                if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return path.Substring(prefix.Length);
            foreach (var prefix in new[] { "PLC data types/", "Tipos de datos PLC/" })
                if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return path.Substring(prefix.Length);
            return path;
        }

        private static string SafeName(string? value)
        {
            var text = string.IsNullOrWhiteSpace(value) ? "object" : value!.Trim();
            foreach (var c in Path.GetInvalidFileNameChars()) text = text.Replace(c, '_');
            text = text.Replace('/', '_').Replace('\\', '_');
            return text.Length > 120 ? text.Substring(0, 120) : text;
        }

        private static string HashFile(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
    }
}
