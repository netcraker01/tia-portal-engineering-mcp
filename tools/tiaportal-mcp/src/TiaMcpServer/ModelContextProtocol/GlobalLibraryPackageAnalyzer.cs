using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    public static class GlobalLibraryPackageAnalyzer
    {
        public static JsonObject Analyze(string libraryPath)
        {
            var rootDir = Directory.Exists(libraryPath)
                ? libraryPath
                : Path.GetDirectoryName(libraryPath) ?? libraryPath;
            var info = new JsonObject
            {
                ["inputPath"] = libraryPath,
                ["rootDir"] = rootDir,
                ["exists"] = Directory.Exists(rootDir)
            };

            if (!Directory.Exists(rootDir))
            {
                info["ok"] = false;
                info["error"] = "No se encontró el directorio de la biblioteca global.";
                info["recommendations"] = new JsonArray("Confirma que la ruta apunta al directorio de la biblioteca global o indica el directorio raíz de la biblioteca que contiene los subdirectorios System/XRef.");
                return info;
            }

            var alFiles = Directory.EnumerateFiles(rootDir, "*.al*", SearchOption.TopDirectoryOnly)
                .Select(x => new FileInfo(x))
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var systemDir = Path.Combine(rootDir, "System");
            var xrefDir = Path.Combine(rootDir, "XRef");
            var peDataPlf = Path.Combine(systemDir, "PEData.plf");
            var peDataIdx = Path.Combine(systemDir, "PEData.idx");
            var xrefDb = Path.Combine(xrefDir, "XRef.db");

            info["libraryFiles"] = new JsonArray(alFiles.Select(f => FileInfoToJson(rootDir, f, includeSha256: true)).ToArray());
            info["topLevel"] = AnalyzeDirectorySummary(rootDir, 40);
            info["sections"] = new JsonObject
            {
                ["System"] = AnalyzeDirectorySummary(systemDir, 20),
                ["XRef"] = AnalyzeDirectorySummary(xrefDir, 20),
                ["src"] = AnalyzeDirectorySummary(Path.Combine(rootDir, "src"), 20),
                ["UserFiles"] = AnalyzeDirectorySummary(Path.Combine(rootDir, "UserFiles"), 20),
                ["AdditionalFiles"] = AnalyzeDirectorySummary(Path.Combine(rootDir, "AdditionalFiles"), 20)
            };

            info["requiredFiles"] = new JsonObject
            {
                ["PEData.plf"] = File.Exists(peDataPlf) ? FileInfoToJson(rootDir, new FileInfo(peDataPlf), includeSha256: false) : new JsonObject { ["exists"] = false, ["path"] = peDataPlf },
                ["PEData.idx"] = File.Exists(peDataIdx) ? FileInfoToJson(rootDir, new FileInfo(peDataIdx), includeSha256: false) : new JsonObject { ["exists"] = false, ["path"] = peDataIdx },
                ["XRef.db"] = File.Exists(xrefDb) ? FileInfoToJson(rootDir, new FileInfo(xrefDb), includeSha256: false) : new JsonObject { ["exists"] = false, ["path"] = xrefDb }
            };

            info["xref"] = AnalyzeSqliteDatabaseHeader(xrefDb);
            info["stringHints"] = AnalyzeLibraryStringHints(rootDir, 150);

            var hasCoreFiles = File.Exists(peDataPlf) && File.Exists(peDataIdx) && File.Exists(xrefDb);
            info["ok"] = hasCoreFiles;
            info["recommendations"] = BuildRecommendations(info);
            return info;
        }

        public static string BuildMarkdown(JsonObject root, string jsonPath)
        {
            var md = new StringBuilder();
            md.AppendLine("# Análisis del paquete de biblioteca global");
            md.AppendLine();
            md.AppendLine("Generado: " + root["timestamp"]?.ToString());
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Seguridad");
            md.AppendLine("- Solo análisis sin conexión del sistema de archivos.");
            md.AppendLine("- No se conecta ni se abre TIA Portal.");
            md.AppendLine("- No se importa, modifica ni escribe contenido de la biblioteca global.");
            md.AppendLine();
            md.AppendLine("## Resumen");
            md.AppendLine("- Entrada: " + root["inputPath"]);
            md.AppendLine("- Raíz: " + root["rootDir"]);
            md.AppendLine("- Existe: " + root["exists"]);
            md.AppendLine("- OK: " + root["ok"]);
            md.AppendLine();

            md.AppendLine("## Archivos de la biblioteca");
            if (root["libraryFiles"] is JsonArray libraryFiles && libraryFiles.Count > 0)
            {
                foreach (var item in libraryFiles)
                {
                    var obj = item as JsonObject;
                    var hashText = obj?["sha256Status"]?.ToString() == "ok"
                        ? "sha256=" + obj?["sha256"]
                        : "sha256 no disponible: " + obj?["sha256Error"];
                    md.AppendLine("- " + obj?["relativePath"] + " (" + obj?["bytes"] + " bytes, " + hashText + ")");
                }
            }
            else
            {
                md.AppendLine("- No se encontró ningún archivo `.al*` en el nivel superior.");
            }
            md.AppendLine();

            md.AppendLine("## Archivos obligatorios");
            if (root["requiredFiles"] is JsonObject requiredFiles)
            {
                foreach (var kv in requiredFiles)
                {
                    var obj = kv.Value as JsonObject;
                    md.AppendLine("- " + kv.Key + ": exists=" + obj?["exists"] + ", bytes=" + obj?["bytes"] + ", path=" + obj?["relativePath"]);
                }
            }
            md.AppendLine();

            md.AppendLine("## Secciones");
            AppendSectionSummary(md, root, "System", "System");
            AppendSectionSummary(md, root, "XRef", "XRef");
            AppendSectionSummary(md, root, "src", "src");
            AppendSectionSummary(md, root, "UserFiles", "UserFiles");
            AppendSectionSummary(md, root, "AdditionalFiles", "AdditionalFiles");
            md.AppendLine();

            md.AppendLine("## XRef");
            var xref = root["xref"] as JsonObject;
            md.AppendLine("- Existe: " + xref?["exists"]);
            md.AppendLine("- SQLite: " + xref?["isSqlite"]);
            md.AppendLine("- Cabecera: `" + xref?["header"] + "`");
            md.AppendLine();

            md.AppendLine("## Recomendaciones");
            if (root["recommendations"] is JsonArray recs)
            {
                foreach (var rec in recs)
                {
                    md.AppendLine("- " + rec);
                }
            }
            return md.ToString();
        }

        private static JsonObject FileInfoToJson(string rootDir, FileInfo file, bool includeSha256)
        {
            var obj = new JsonObject
            {
                ["exists"] = file.Exists,
                ["name"] = file.Name,
                ["path"] = file.FullName,
                ["relativePath"] = MakeRelativePath(rootDir, file.FullName),
                ["bytes"] = file.Exists ? file.Length : 0,
                ["lastWriteTime"] = file.Exists ? file.LastWriteTime.ToString("O") : ""
            };
            if (includeSha256 && file.Exists)
            {
                var hash = TryComputeSha256(file.FullName);
                obj["sha256Status"] = hash.Ok ? "ok" : "unavailable";
                obj["sha256"] = hash.Sha256 ?? "";
                obj["sha256Error"] = hash.Error ?? "";
            }
            return obj;
        }

        private static (bool Ok, string? Sha256, string? Error) TryComputeSha256(string file)
        {
            try
            {
                using var sha = SHA256.Create();
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return (true, BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant(), null);
            }
            catch (Exception ex)
            {
                return (false, null, ex.Message);
            }
        }

        private static JsonObject AnalyzeDirectorySummary(string dir, int sampleLimit)
        {
            var obj = new JsonObject
            {
                ["path"] = dir,
                ["exists"] = Directory.Exists(dir)
            };

            if (!Directory.Exists(dir))
            {
                obj["fileCount"] = 0;
                obj["totalBytes"] = 0;
                obj["samples"] = new JsonArray();
                return obj;
            }

            var files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.Length)
                .ToList();

            obj["fileCount"] = files.Count;
            obj["totalBytes"] = files.Sum(f => f.Length);
            obj["samples"] = new JsonArray(files.Take(sampleLimit).Select(f => new JsonObject
            {
                ["name"] = f.Name,
                ["relativePath"] = MakeRelativePath(dir, f.FullName),
                ["bytes"] = f.Length
            }).ToArray());
            return obj;
        }

        private static JsonObject AnalyzeSqliteDatabaseHeader(string dbPath)
        {
            var info = new JsonObject
            {
                ["path"] = dbPath,
                ["exists"] = File.Exists(dbPath),
                ["isSqlite"] = false
            };
            if (!File.Exists(dbPath)) return info;

            try
            {
                var header = new byte[16];
                using (var stream = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    _ = stream.Read(header, 0, header.Length);
                }
                var headerText = Encoding.ASCII.GetString(header);
                info["header"] = headerText.TrimEnd('\0');
                info["isSqlite"] = headerText.StartsWith("SQLite format 3", StringComparison.Ordinal);

                var bytes = ReadAllBytesShared(dbPath);
                var text = ExtractPrintableAscii(bytes, 4, 80);
                info["stringSamples"] = new JsonArray(text.Take(80).Select(x => JsonValue.Create(x)).ToArray());
                info["tableNameHints"] = new JsonArray(text
                    .Where(x => x.IndexOf("sqlite_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                x.IndexOf("xref", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                x.IndexOf("object", StringComparison.OrdinalIgnoreCase) >= 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(40)
                    .Select(x => JsonValue.Create(x))
                    .ToArray());
            }
            catch (Exception ex)
            {
                info["error"] = ex.Message;
            }

            return info;
        }

        private static JsonObject AnalyzeLibraryStringHints(string rootDir, int limit)
        {
            var patterns = new[] { "MasterCopy", "Library", "Faceplate", "Screen", "Template", "Unified", "WinCC", "Type", "HMI", "Siemens" };
            var hits = new JsonObject();
            foreach (var pattern in patterns) hits[pattern] = 0;

            var examples = new JsonArray();
            var files = Directory.EnumerateFiles(rootDir, "*", SearchOption.AllDirectories)
                .Select(x => new FileInfo(x))
                .Where(x => x.Length <= 20 * 1024 * 1024 || x.Name.Equals("XRef.db", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.Length)
                .Take(200);

            foreach (var file in files)
            {
                try
                {
                    var text = Encoding.UTF8.GetString(ReadAllBytesShared(file.FullName));
                    foreach (var pattern in patterns)
                    {
                        var count = CountOccurrences(text, pattern);
                        if (count <= 0) continue;
                        hits[pattern] = (int)(hits[pattern]?.GetValue<int>() ?? 0) + count;
                        if (examples.Count < limit)
                        {
                            examples.Add(new JsonObject
                            {
                                ["file"] = MakeRelativePath(rootDir, file.FullName),
                                ["pattern"] = pattern,
                                ["count"] = count
                            });
                        }
                    }
                }
                catch
                {
                    // Las bibliotecas globales son en su mayoría binarias; la búsqueda de cadenas indicativas es solo un escaneo de mejor esfuerzo.
                }
            }

            return new JsonObject { ["patternCounts"] = hits, ["examples"] = examples };
        }

        private static byte[] ReadAllBytesShared(string file)
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }

        private static int CountOccurrences(string text, string pattern)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(pattern, index, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                count++;
                index += pattern.Length;
            }
            return count;
        }

        private static List<string> ExtractPrintableAscii(byte[] bytes, int minLength, int maxItems)
        {
            var result = new List<string>();
            var sb = new StringBuilder();
            foreach (var b in bytes)
            {
                if (b >= 32 && b <= 126)
                {
                    sb.Append((char)b);
                    continue;
                }

                Flush();
                if (result.Count >= maxItems) break;
            }
            Flush();
            return result;

            void Flush()
            {
                if (sb.Length >= minLength) result.Add(sb.ToString());
                sb.Clear();
            }
        }

        private static JsonArray BuildRecommendations(JsonObject info)
        {
            var list = new JsonArray
            {
                "El escaneo sin conexión solo puede demostrar que existen la estructura del paquete de biblioteca y los archivos principales; no demuestra que TIA Openness pueda enumerar o importar los objetos de la biblioteca.",
                "El siguiente paso es ejecutar ProbeGlobalLibrary con TIA conectado para listar en solo lectura MasterCopies/Types/Folders.",
                "Hasta que ProbeGlobalLibrary no lea de vuelta la jerarquía de objetos, no prometas importar en bloque plantillas HMI u objetos de panel desde la biblioteca global.",
                "Las funciones de importación deben verificarse primero en un proyecto temporal: importar, leer de vuelta, compilar/validar y guardar el informe; solo después pueden habilitarse para proyectos reales."
            };
            if (info["ok"]?.GetValue<bool>() != true)
            {
                list.Add("Al paquete de biblioteca actual le falta PEData.plf, PEData.idx o XRef.db; comprueba primero que la ruta de la biblioteca de referencia esté completa.");
            }
            return list;
        }

        private static void AppendSectionSummary(StringBuilder md, JsonObject? parent, string key, string title)
        {
            var sections = parent?["sections"] as JsonObject;
            var section = sections?[key] as JsonObject;
            if (section == null) return;

            md.AppendLine();
            md.AppendLine("### " + title);
            md.AppendLine("- Existe: " + section["exists"]);
            md.AppendLine("- Número de archivos: " + section["fileCount"]);
            md.AppendLine("- Bytes totales: " + section["totalBytes"]);
            if (section["samples"] is JsonArray samples && samples.Count > 0)
            {
                md.AppendLine("- Muestras más grandes:");
                foreach (var item in samples.Take(5))
                {
                    var obj = item as JsonObject;
                    md.AppendLine("  - " + obj?["relativePath"] + " (" + obj?["bytes"] + " bytes)");
                }
            }
        }

        private static string MakeRelativePath(string baseDir, string fullPath)
        {
            try
            {
                var baseUri = new Uri(AppendDirectorySeparatorChar(Path.GetFullPath(baseDir)));
                var fileUri = new Uri(Path.GetFullPath(fullPath));
                var relative = Uri.UnescapeDataString(baseUri.MakeRelativeUri(fileUri).ToString());
                return relative.Replace('/', Path.DirectorySeparatorChar);
            }
            catch
            {
                return fullPath;
            }
        }

        private static string AppendDirectorySeparatorChar(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            return path.EndsWith(Path.DirectorySeparatorChar.ToString()) || path.EndsWith(Path.AltDirectorySeparatorChar.ToString())
                ? path
                : path + Path.DirectorySeparatorChar;
        }
    }
}
