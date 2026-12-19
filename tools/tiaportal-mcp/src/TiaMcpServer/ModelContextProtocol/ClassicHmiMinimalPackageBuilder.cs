using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Constructor del paquete mínimo sin conexión de HMI Classic/Basic.
    /// Combina el XML de pantalla y el XML de la tabla de variables, y comprueba sin conexión si las variables HMI referenciadas por los controles están declaradas.
    /// </summary>
    public static class ClassicHmiMinimalPackageBuilder
    {
        public static JsonObject BuildFromJson(string packageJson)
        {
            var root = JsonNode.Parse(packageJson) as JsonObject
                ?? throw new ArgumentException("La raíz del JSON del paquete de HMI Classic debe ser un objeto.", nameof(packageJson));
            var screenDesign = root["ScreenDesign"] as JsonObject ?? root["screenDesign"] as JsonObject ?? root["Screen"] as JsonObject ?? root["screen"] as JsonObject
                ?? throw new ArgumentException("El paquete de HMI Classic requiere ScreenDesign.");
            var tagTable = root["TagTable"] as JsonObject ?? root["tagTable"] as JsonObject
                ?? throw new ArgumentException("El paquete de HMI Classic requiere TagTable.");

            var screenResult = ClassicHmiScreenXmlBuilder.BuildFromJson(screenDesign.ToJsonString());
            var tagResult = ClassicHmiTagTableXmlBuilder.BuildFromJson(tagTable.ToJsonString());
            var readiness = BuildReadiness(screenDesign, tagTable, screenResult, tagResult);
            var ok = screenResult["ok"]?.GetValue<bool>() == true &&
                     tagResult["ok"]?.GetValue<bool>() == true &&
                     readiness["ok"]?.GetValue<bool>() == true;

            return new JsonObject
            {
                ["format"] = "tia-classic-hmi-minimal-package-offline-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["offlineOnly"] = true,
                ["packageName"] = root["Name"]?.ToString() ?? root["name"]?.ToString() ?? "Classic_HMI_Minimal_Package",
                ["ok"] = ok,
                ["safetyPolicy"] = new JsonObject
                {
                    ["tia"] = "Solo se genera el paquete sin conexión; no hay conexión con TIA Portal.",
                    ["write"] = "No se modifica ningún proyecto, proyecto de referencia ni contenido del paquete de entrega.",
                    ["binding"] = "Los símbolos del lado del PLC y las importaciones de HMI Classic no se verifican hasta que una importación/lectura posterior en un proyecto TIA temporal sea correcta.",
                    ["apply"] = "Importa primero la tabla de variables y después el XML de pantalla en un proyecto HMI Classic/Basic temporal. Lee de vuelta las variables HMI, los elementos de pantalla, las conexiones y las variables del controlador, y compila/diagnostica antes de usar un proyecto real."
                },
                ["importOrder"] = new JsonArray("Generar/importar el XML de la tabla de variables HMI", "Generar/importar el XML de la pantalla HMI", "Leer de vuelta las variables HMI y los elementos de pantalla", "Compilar/diagnosticar el HMI Classic", "Guardar solo después de una lectura posterior y un diagnóstico correctos"),
                ["readiness"] = readiness,
                ["tagTable"] = tagResult,
                ["screen"] = screenResult
            };
        }

        public static JsonObject WriteFiles(string packageJson, string outputDirectory)
        {
            if (string.IsNullOrWhiteSpace(outputDirectory))
                throw new ArgumentException("Se requiere el directorio de salida.", nameof(outputDirectory));

            Directory.CreateDirectory(outputDirectory);
            var package = BuildFromJson(packageJson);
            var packageName = SanitizeFileName(package["packageName"]?.ToString() ?? "Classic_HMI_Minimal_Package");
            var tagTablePath = Path.Combine(outputDirectory, packageName + "_TagTable.xml");
            var screenPath = Path.Combine(outputDirectory, packageName + "_Screen.xml");
            var manifestPath = Path.Combine(outputDirectory, packageName + "_manifest.json");

            var tagXml = package["tagTable"]?["xml"]?.ToString() ?? "";
            var screenXml = package["screen"]?["xml"]?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(tagXml) || string.IsNullOrWhiteSpace(screenXml))
                throw new InvalidOperationException("El paquete de HMI Classic no ha generado tanto el XML de pantalla como el XML de la tabla de variables.");

            File.WriteAllText(tagTablePath, tagXml, Encoding.UTF8);
            File.WriteAllText(screenPath, screenXml, Encoding.UTF8);

            var manifest = new JsonObject
            {
                ["format"] = "tia-classic-hmi-minimal-package-files-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["offlineOnly"] = true,
                ["packageName"] = package["packageName"]?.ToString() ?? "",
                ["ok"] = package["ok"]?.GetValue<bool>() == true,
                ["outputDirectory"] = outputDirectory,
                ["tagTableXmlPath"] = tagTablePath,
                ["screenXmlPath"] = screenPath,
                ["importOrder"] = package["importOrder"]?.DeepClone(),
                ["readiness"] = package["readiness"]?.DeepClone(),
                ["screenAnalysis"] = package["screen"]?["analysis"]?.DeepClone(),
                ["tagTableAnalysis"] = package["tagTable"]?["analysis"]?.DeepClone(),
                ["nextValidation"] = new JsonArray(
                    "Importa primero tagTableXmlPath en un proyecto HMI Classic/Basic temporal.",
                    "Importa screenXmlPath después de que la importación de la tabla de variables sea correcta.",
                    "Lee de vuelta las variables HMI, los enlaces con el controlador, los elementos de pantalla, los enlaces dinámicos y los eventos de botones.",
                    "Compila/diagnostica el HMI y usa los archivos en un proyecto real solo después de que la validación temporal sea correcta.")
            };

            File.WriteAllText(manifestPath, manifest.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), Encoding.UTF8);

            manifest["manifestPath"] = manifestPath;
            manifest["files"] = new JsonArray(tagTablePath, screenPath, manifestPath);
            manifest["fileCount"] = 3;
            manifest["tagTableXmlBytes"] = new FileInfo(tagTablePath).Length;
            manifest["screenXmlBytes"] = new FileInfo(screenPath).Length;
            manifest["manifestBytes"] = new FileInfo(manifestPath).Length;
            return manifest;
        }

        /// <summary>
        /// Valida sin conexión el paquete mínimo de archivos de HMI Classic/Basic ya escrito.
        /// Este paso sirve como autocomprobación previa a la entrega: solo lee manifest/XML, no se conecta a TIA ni modifica el proyecto.
        /// </summary>
        public static JsonObject ValidateFiles(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Se requiere la ruta del paquete de HMI Classic.", nameof(path));

            var resolved = Path.GetFullPath(path);
            var manifestPath = Directory.Exists(resolved)
                ? Directory.GetFiles(resolved, "*_manifest.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
                : resolved;
            if (string.IsNullOrWhiteSpace(manifestPath) || !File.Exists(manifestPath))
            {
                return new JsonObject
                {
                    ["format"] = "tia-classic-hmi-minimal-package-file-validation-v1",
                    ["timestamp"] = DateTime.Now.ToString("O"),
                    ["offlineOnly"] = true,
                    ["ok"] = false,
                    ["inputPath"] = path,
                    ["manifestPath"] = manifestPath ?? "",
                    ["errors"] = new JsonArray("manifest-not-found: " + path),
                    ["warnings"] = new JsonArray()
                };
            }

            var errors = new JsonArray();
            var warnings = new JsonArray();
            JsonObject manifest;
            try
            {
                manifest = JsonNode.Parse(File.ReadAllText(manifestPath, Encoding.UTF8)) as JsonObject
                    ?? throw new InvalidOperationException("la raíz del manifest no es un objeto JSON.");
            }
            catch (Exception ex)
            {
                errors.Add("manifest-parse-error: " + ex.Message);
                return BuildValidationResult(path, manifestPath, "", "", errors, warnings, null, null, Array.Empty<string>(), Array.Empty<string>());
            }

            var baseDir = Path.GetDirectoryName(manifestPath) ?? Directory.GetCurrentDirectory();
            var tagPath = ResolveManifestPath(baseDir, manifest["tagTableXmlPath"]?.ToString() ?? "");
            var screenPath = ResolveManifestPath(baseDir, manifest["screenXmlPath"]?.ToString() ?? "");
            if (string.IsNullOrWhiteSpace(tagPath)) errors.Add("manifest-missing-tagTableXmlPath");
            else if (!File.Exists(tagPath)) errors.Add("tag-table-file-not-found: " + tagPath);
            if (string.IsNullOrWhiteSpace(screenPath)) errors.Add("manifest-missing-screenXmlPath");
            else if (!File.Exists(screenPath)) errors.Add("screen-file-not-found: " + screenPath);

            JsonObject? tagAnalysis = null;
            JsonObject? screenAnalysis = null;
            string[] declaredTags = Array.Empty<string>();
            string[] referencedTags = Array.Empty<string>();
            if (File.Exists(tagPath))
            {
                var xml = File.ReadAllText(tagPath, Encoding.UTF8);
                tagAnalysis = ClassicHmiTagTableXmlBuilder.AnalyzeXml(xml);
                declaredTags = ExtractDeclaredTags(xml);
                if (tagAnalysis["ok"]?.GetValue<bool>() != true)
                    errors.Add("tag-table-analysis-failed");
            }

            if (File.Exists(screenPath))
            {
                var xml = File.ReadAllText(screenPath, Encoding.UTF8);
                screenAnalysis = ClassicHmiScreenXmlBuilder.AnalyzeXml(xml);
                referencedTags = ExtractReferencedTagsFromScreenXml(xml);
                if (screenAnalysis["ok"]?.GetValue<bool>() != true)
                    errors.Add("screen-analysis-failed");
            }

            var declaredSet = declaredTags.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missingTags = referencedTags.Where(x => !declaredSet.Contains(x)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var tag in missingTags)
                errors.Add("missing-referenced-hmi-tag: " + tag);

            var referencedSet = referencedTags.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unusedTags = declaredTags.Where(x => !referencedSet.Contains(x)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var tag in unusedTags)
                warnings.Add("unused-hmi-tag: " + tag);

            return BuildValidationResult(path, manifestPath, tagPath, screenPath, errors, warnings, tagAnalysis, screenAnalysis, declaredTags, referencedTags);
        }

        /// <summary>
        /// Valida sin conexión si el paquete de archivos de HMI Classic/Basic está sincronizado con la lista de símbolos del PLC.
        /// La lista de símbolos del PLC puede proceder de la lectura posterior de un proyecto temporal, de un informe de exportación o de una lista blanca preparada por el llamador; aquí no se suponen variables PLC.
        /// </summary>
        public static JsonObject ValidateFilesWithPlcSymbols(string path, string plcSymbolsJson)
        {
            var fileValidation = ValidateFiles(path);
            var errors = CloneJsonArray(fileValidation["errors"] as JsonArray);
            var warnings = CloneJsonArray(fileValidation["warnings"] as JsonArray);
            var tagPath = fileValidation["tagTableXmlPath"]?.ToString() ?? "";
            var plcSymbols = ParsePlcSymbols(plcSymbolsJson);
            if (plcSymbols.Count == 0)
                errors.Add("plc-symbol-list-empty: proporciona los símbolos PLC exactos exportados o leídos de vuelta del PLC de destino.");

            var controllerTags = File.Exists(tagPath)
                ? ExtractControllerTagsFromTagTableXml(File.ReadAllText(tagPath, Encoding.UTF8))
                : Array.Empty<string>();
            var plcSet = plcSymbols.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missingPlcSymbols = controllerTags.Where(x => !plcSet.Contains(x)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var symbol in missingPlcSymbols)
                errors.Add("missing-plc-symbol: " + symbol);

            var usedSet = controllerTags.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unusedPlcSymbols = plcSymbols.Where(x => !usedSet.Contains(x)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var symbol in unusedPlcSymbols)
                warnings.Add("unused-plc-symbol: " + symbol);

            return new JsonObject
            {
                ["format"] = "tia-classic-hmi-plc-symbol-sync-validation-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["offlineOnly"] = true,
                ["ok"] = errors.Count == 0,
                ["inputPath"] = path,
                ["baseFileValidationOk"] = fileValidation["ok"]?.GetValue<bool>() == true,
                ["safetyPolicy"] = new JsonObject
                {
                    ["tia"] = "Validación sin conexión de sincronización PLC-HMI: no se conecta a TIA Portal, no abre el proyecto ni importa archivos HMI.",
                    ["write"] = "Solo lee el paquete de archivos HMI y la lista de símbolos PLC proporcionada por el llamador; no modifica el proyecto, la referencia ni el paquete de entrega.",
                    ["binding"] = "Exige que los ControllerTag/PlcTag de la tag table HMI existan exactamente en la lista de símbolos PLC; si falta alguno, se bloquea la importación en el proyecto real."
                },
                ["declaredHmiTagCount"] = fileValidation["declaredTagCount"]?.GetValue<int>() ?? 0,
                ["referencedHmiTagCount"] = fileValidation["referencedTagCount"]?.GetValue<int>() ?? 0,
                ["missingHmiTagCount"] = fileValidation["missingTagCount"]?.GetValue<int>() ?? 0,
                ["controllerTagCount"] = controllerTags.Length,
                ["plcSymbolCount"] = plcSymbols.Count,
                ["missingPlcSymbolCount"] = missingPlcSymbols.Length,
                ["unusedPlcSymbolCount"] = unusedPlcSymbols.Length,
                ["controllerTags"] = new JsonArray(controllerTags.Select(x => JsonValue.Create(x)).ToArray()),
                ["plcSymbols"] = new JsonArray(plcSymbols.Select(x => JsonValue.Create(x)).ToArray()),
                ["missingPlcSymbols"] = new JsonArray(missingPlcSymbols.Select(x => JsonValue.Create(x)).ToArray()),
                ["unusedPlcSymbols"] = new JsonArray(unusedPlcSymbols.Select(x => JsonValue.Create(x)).ToArray()),
                ["fileValidation"] = fileValidation,
                ["errors"] = errors,
                ["warnings"] = warnings,
                ["nextValidation"] = errors.Count == 0
                    ? "La autocomprobación sin conexión de sincronización PLC-HMI se ha superado. El siguiente paso sigue siendo importar en un proyecto temporal, leer de vuelta los ControllerTag de las variables HMI y compilar/diagnosticar."
                    : "Primero completa los símbolos PLC o corrige los enlaces de la tabla de variables HMI; no importes en el proyecto real."
            };
        }

        private static JsonObject BuildReadiness(JsonObject screenDesign, JsonObject tagTable, JsonObject screenResult, JsonObject tagResult)
        {
            var declaredTags = GetDeclaredTags(tagTable);
            var referencedTags = GetReferencedTags(screenDesign);
            var missing = referencedTags.Where(x => !declaredTags.Contains(x)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
            var unused = declaredTags.Where(x => !referencedTags.Contains(x)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
            var screenOk = screenResult["ok"]?.GetValue<bool>() == true;
            var tagsOk = tagResult["ok"]?.GetValue<bool>() == true;
            var ok = screenOk && tagsOk && missing.Length == 0;

            return new JsonObject
            {
                ["ok"] = ok,
                ["screenOk"] = screenOk,
                ["tagTableOk"] = tagsOk,
                ["declaredTagCount"] = declaredTags.Count,
                ["referencedTagCount"] = referencedTags.Count,
                ["missingTagCount"] = missing.Length,
                ["unusedTagCount"] = unused.Length,
                ["missingTags"] = new JsonArray(missing.Select(x => JsonValue.Create(x)).ToArray()),
                ["unusedTags"] = new JsonArray(unused.Select(x => JsonValue.Create(x)).ToArray()),
                ["recommendedNextAction"] = ok
                    ? "Importa la tabla de variables y el XML de pantalla en un proyecto HMI Classic/Basic temporal y después lee de vuelta variables/elementos y compila/diagnostica."
                    : "Corrige el XML de pantalla, el XML de la tabla de variables o las declaraciones de variables HMI que faltan antes de intentar una importación en un proyecto temporal."
            };
        }

        private static HashSet<string> GetDeclaredTags(JsonObject tagTable)
        {
            return (tagTable["Tags"] as JsonArray ?? tagTable["tags"] as JsonArray ?? new JsonArray())
                .OfType<JsonObject>()
                .Select(x => x["Name"]?.ToString() ?? x["name"]?.ToString() ?? "")
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        private static HashSet<string> GetReferencedTags(JsonObject screenDesign)
        {
            var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in screenDesign["Items"] as JsonArray ?? screenDesign["items"] as JsonArray ?? new JsonArray())
            {
                if (item is not JsonObject obj) continue;
                AddTag(tags, obj["Tag"] ?? obj["tag"] ?? obj["HmiTag"] ?? obj["hmiTag"] ?? obj["ProcessValueTag"] ?? obj["processValueTag"]);
                var props = obj["Properties"] as JsonObject ?? obj["properties"] as JsonObject;
                if (props != null)
                {
                    AddTag(tags, props["Tag"] ?? props["tag"] ?? props["HmiTag"] ?? props["hmiTag"] ?? props["ProcessValueTag"] ?? props["processValueTag"]);
                }

                foreach (var action in obj["Actions"] as JsonArray ?? obj["actions"] as JsonArray ?? new JsonArray())
                {
                    if (action is not JsonObject actionObj) continue;
                    AddTag(tags, actionObj["TargetTag"] ?? actionObj["targetTag"] ?? actionObj["Tag"] ?? actionObj["tag"]);
                }
            }
            return tags;
        }

        private static void AddTag(HashSet<string> tags, JsonNode? node)
        {
            var value = node?.ToString() ?? "";
            if (!string.IsNullOrWhiteSpace(value)) tags.Add(value.Trim());
        }

        private static string SanitizeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars().ToHashSet();
            var chars = (name ?? "Classic_HMI_Minimal_Package")
                .Select(ch => invalid.Contains(ch) ? '_' : ch)
                .ToArray();
            var value = new string(chars).Trim();
            return string.IsNullOrWhiteSpace(value) ? "Classic_HMI_Minimal_Package" : value;
        }

        private static JsonObject BuildValidationResult(
            string inputPath,
            string manifestPath,
            string tagPath,
            string screenPath,
            JsonArray errors,
            JsonArray warnings,
            JsonObject? tagAnalysis,
            JsonObject? screenAnalysis,
            string[] declaredTags,
            string[] referencedTags)
        {
            var declaredSet = declaredTags.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missingTags = referencedTags.Where(x => !declaredSet.Contains(x)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
            var referencedSet = referencedTags.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unusedTags = declaredTags.Where(x => !referencedSet.Contains(x)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();

            return new JsonObject
            {
                ["format"] = "tia-classic-hmi-minimal-package-file-validation-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["offlineOnly"] = true,
                ["inputPath"] = inputPath,
                ["manifestPath"] = manifestPath,
                ["tagTableXmlPath"] = tagPath,
                ["screenXmlPath"] = screenPath,
                ["ok"] = errors.Count == 0,
                ["safetyPolicy"] = new JsonObject
                {
                    ["tia"] = "Validación sin conexión del paquete de archivos: no se conecta a TIA Portal, no abre el proyecto ni ejecuta importaciones.",
                    ["write"] = "Solo lee archivos manifest/XML; no modifica el proyecto, la referencia ni el paquete de entrega.",
                    ["binding"] = "Comprueba si las variables HMI referenciadas por controles/eventos HMI están declaradas en el XML de la tabla de variables; los símbolos reales del lado del PLC siguen necesitando confirmación mediante importación y lectura posterior en un proyecto temporal."
                },
                ["fileChecks"] = new JsonObject
                {
                    ["manifestExists"] = File.Exists(manifestPath),
                    ["tagTableXmlExists"] = !string.IsNullOrWhiteSpace(tagPath) && File.Exists(tagPath),
                    ["screenXmlExists"] = !string.IsNullOrWhiteSpace(screenPath) && File.Exists(screenPath)
                },
                ["declaredTagCount"] = declaredTags.Length,
                ["referencedTagCount"] = referencedTags.Length,
                ["missingTagCount"] = missingTags.Length,
                ["unusedTagCount"] = unusedTags.Length,
                ["declaredTags"] = new JsonArray(declaredTags.Select(x => JsonValue.Create(x)).ToArray()),
                ["referencedTags"] = new JsonArray(referencedTags.Select(x => JsonValue.Create(x)).ToArray()),
                ["missingTags"] = new JsonArray(missingTags.Select(x => JsonValue.Create(x)).ToArray()),
                ["unusedTags"] = new JsonArray(unusedTags.Select(x => JsonValue.Create(x)).ToArray()),
                ["tagTableAnalysis"] = tagAnalysis?.DeepClone(),
                ["screenAnalysis"] = screenAnalysis?.DeepClone(),
                ["errors"] = errors,
                ["warnings"] = warnings,
                ["nextValidation"] = errors.Count == 0
                    ? "La autocomprobación sin conexión del paquete de archivos se ha superado. El siguiente paso sigue siendo importar en un proyecto HMI Classic/Basic temporal, leer de vuelta tags/items/bindings/events y compilar/diagnosticar."
                    : "Primero corrige los problemas del manifest, del XML o de las referencias a variables HMI; no importes en el proyecto real."
            };
        }

        private static string ResolveManifestPath(string baseDir, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            return Path.IsPathRooted(value) ? value : Path.GetFullPath(Path.Combine(baseDir, value));
        }

        private static string[] ExtractDeclaredTags(string tagXml)
        {
            var doc = XDocument.Parse(tagXml, LoadOptions.PreserveWhitespace);
            return doc.Descendants("Hmi.Tag.Tag")
                .Select(x => x.Element("AttributeList")?.Element("Name")?.Value ?? "")
                .Select(CleanClassicTagName)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static string[] ExtractControllerTagsFromTagTableXml(string tagXml)
        {
            var doc = XDocument.Parse(tagXml, LoadOptions.PreserveWhitespace);
            return doc.Descendants("Hmi.Tag.Tag")
                .Select(x => x.Element("LinkList")?.Element("ControllerTag")?.Element("Name")?.Value ?? "")
                .Select(CleanClassicTagName)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static string[] ExtractReferencedTagsFromScreenXml(string screenXml)
        {
            var doc = XDocument.Parse(screenXml, LoadOptions.PreserveWhitespace);
            var names = doc.Descendants()
                .Where(x => x.Name.LocalName == "Name" &&
                    (x.Parent?.Name.LocalName == "Tag" || x.Parent?.Name.LocalName == "Value"))
                .Select(x => CleanClassicTagName(x.Value))
                .Where(x => !string.IsNullOrWhiteSpace(x));
            return names
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static string CleanClassicTagName(string value)
        {
            value = (value ?? "").Trim();
            if (value.Length >= 2 && value.StartsWith("\"", StringComparison.Ordinal) && value.EndsWith("\"", StringComparison.Ordinal))
                value = value.Substring(1, value.Length - 2);
            return value.Trim();
        }

        private static HashSet<string> ParsePlcSymbols(string plcSymbolsJson)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(plcSymbolsJson)) return result;
            var node = JsonNode.Parse(plcSymbolsJson);
            if (node is JsonArray array)
            {
                foreach (var item in array)
                    AddPlcSymbol(result, item);
            }
            else if (node is JsonObject obj)
            {
                var symbols = obj["Symbols"] as JsonArray ?? obj["symbols"] as JsonArray ?? obj["PlcSymbols"] as JsonArray ?? obj["plcSymbols"] as JsonArray;
                if (symbols != null)
                {
                    foreach (var item in symbols)
                        AddPlcSymbol(result, item);
                }
                else
                {
                    AddPlcSymbol(result, obj);
                }
            }
            return result;
        }

        private static void AddPlcSymbol(HashSet<string> result, JsonNode? node)
        {
            var value = "";
            if (node is JsonObject obj)
            {
                value = obj["Symbol"]?.ToString()
                    ?? obj["symbol"]?.ToString()
                    ?? obj["Name"]?.ToString()
                    ?? obj["name"]?.ToString()
                    ?? obj["Path"]?.ToString()
                    ?? obj["path"]?.ToString()
                    ?? "";
            }
            else
            {
                value = node?.ToString() ?? "";
            }

            value = CleanClassicTagName(value);
            if (!string.IsNullOrWhiteSpace(value)) result.Add(value);
        }

        private static JsonArray CloneJsonArray(JsonArray? source)
        {
            if (source == null) return new JsonArray();
            return new JsonArray(source.Select(x => x?.DeepClone()).ToArray());
        }
    }
}
