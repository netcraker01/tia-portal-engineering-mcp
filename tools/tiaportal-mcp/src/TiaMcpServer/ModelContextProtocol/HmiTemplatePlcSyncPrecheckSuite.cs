using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Suite de comprobación previa de sincronización de plantillas Unified HMI y símbolos PLC.
    /// Solo lee y genera informes sin conexión para impedir enlaces a variables inventadas.
    /// </summary>
    public static class HmiTemplatePlcSyncPrecheckSuite
    {
        public static JsonObject Run(string templateDirectory, string plcXmlPath, string reportDirectory, string mappingFilePath = "")
        {
            if (string.IsNullOrWhiteSpace(templateDirectory))
                throw new ArgumentException("El directorio de plantillas es obligatorio.", nameof(templateDirectory));
            if (string.IsNullOrWhiteSpace(plcXmlPath))
                throw new ArgumentException("La ruta XML del PLC es obligatoria.", nameof(plcXmlPath));
            if (string.IsNullOrWhiteSpace(reportDirectory))
                throw new ArgumentException("El directorio de informes es obligatorio.", nameof(reportDirectory));

            templateDirectory = Path.GetFullPath(templateDirectory);
            plcXmlPath = Path.GetFullPath(plcXmlPath);
            Directory.CreateDirectory(reportDirectory);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

            var templateAnalysis = HmiTemplateReferenceAnalyzer.Analyze(templateDirectory, "", "");
            var manifest = PlcSymbolManifestBuilder.BuildFromXmlPath(plcXmlPath);
            var mapping = LoadMapping(mappingFilePath);
            var precheck = BuildPrecheck(templateAnalysis["templates"] as JsonArray ?? new JsonArray(), manifest, mapping);
            var selfTest = RunEmbeddedSelfTest(reportDirectory, stamp);

            var readyCount = precheck.OfType<JsonObject>().Count(x => x["status"]?.ToString() == "ready");
            var blockedCount = precheck.OfType<JsonObject>().Count(x => x["status"]?.ToString() == "blocked");
            var root = new JsonObject
            {
                ["format"] = "tia-hmi-template-plc-sync-precheck-suite-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["offlineOnly"] = true,
                ["templateDirectory"] = templateDirectory,
                ["plcXmlPath"] = plcXmlPath,
                ["mappingFilePath"] = mappingFilePath ?? "",
                ["ok"] = Directory.Exists(templateDirectory)
                         && (manifest["symbolCount"]?.GetValue<int>() ?? 0) > 0
                         && selfTest["ok"]?.GetValue<bool>() == true,
                ["safetyPolicy"] = new JsonObject
                {
                    ["tia"] = "Comprobación de sincronización sin conexión: no conecta con TIA Portal, no abre proyectos ni importa objetos PLC/HMI.",
                    ["write"] = "Solo escribe informes en reports; no modifica plantillas, reference, paquetes de entrega ni proyectos reales.",
                    ["binding"] = "El enlace solo se marca como ready si existe el símbolo PLC completo y su tipo es compatible; si falta o es incompatible debe bloquearse."
                },
                ["templateCount"] = precheck.Count,
                ["readyTemplateCount"] = readyCount,
                ["blockedTemplateCount"] = blockedCount,
                ["plcSymbolCount"] = manifest["symbolCount"]?.GetValue<int>() ?? 0,
                ["mappingLoaded"] = mapping["loaded"]?.GetValue<bool>() == true,
                ["templates"] = precheck,
                ["plcManifest"] = manifest,
                ["mapping"] = mapping,
                ["selfTest"] = selfTest
            };

            var jsonPath = Path.Combine(reportDirectory, "hmi_template_plc_sync_precheck_" + stamp + ".json");
            var mdPath = Path.Combine(reportDirectory, "hmi_template_plc_sync_precheck_" + stamp + ".md");
            File.WriteAllText(jsonPath, root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), Encoding.UTF8);
            File.WriteAllText(mdPath, BuildMarkdown(root, jsonPath), Encoding.UTF8);
            root["jsonPath"] = jsonPath;
            root["markdownPath"] = mdPath;
            return root;
        }

        public static JsonArray BuildPrecheck(JsonArray templates, JsonObject plcManifest, JsonObject? mapping = null)
        {
            var symbolMap = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in plcManifest["symbols"] as JsonArray ?? new JsonArray())
            {
                if (node is not JsonObject symbol) continue;
                var name = NormalizeSymbol(symbol["symbol"]?.ToString() ?? "");
                if (!string.IsNullOrWhiteSpace(name) && !symbolMap.ContainsKey(name))
                    symbolMap[name] = symbol;
            }

            var mappingMap = BuildMappingMap(mapping);
            var result = new JsonArray();
            foreach (var templateNode in templates)
            {
                if (templateNode is not JsonObject template) continue;
                var templateName = template["templateName"]?.ToString() ?? "";
                var bindingChecks = new JsonArray();
                var missing = new JsonArray();
                var typeMismatches = new JsonArray();

                foreach (var tagNode in template["requiredTags"] as JsonArray ?? new JsonArray())
                {
                    if (tagNode is not JsonObject tag) continue;
                    var hmiTag = tag["Name"]?.ToString() ?? "";
                    var requestedPlcTag = NormalizeSymbol(tag["PlcTag"]?.ToString() ?? "");
                    var mappedPlcTag = ResolveMappedPlcTag(mappingMap, templateName, hmiTag);
                    var effectivePlcTag = string.IsNullOrWhiteSpace(mappedPlcTag) ? requestedPlcTag : mappedPlcTag;
                    var hmiType = NormalizeDataType(tag["DataType"]?.ToString() ?? "");
                    symbolMap.TryGetValue(effectivePlcTag, out var plcSymbol);
                    var plcType = NormalizeDataType(plcSymbol?["dataType"]?.ToString() ?? "");
                    var symbolFound = plcSymbol != null;
                    var typeCompatible = !symbolFound || string.IsNullOrWhiteSpace(plcType) || AreDataTypesCompatible(hmiType, plcType);

                    var check = new JsonObject
                    {
                        ["hmiTag"] = hmiTag,
                        ["requestedPlcTag"] = requestedPlcTag,
                        ["mappedPlcTag"] = mappedPlcTag,
                        ["effectivePlcTag"] = effectivePlcTag,
                        ["hmiDataType"] = hmiType,
                        ["plcDataType"] = plcType,
                        ["symbolFound"] = symbolFound,
                        ["dataTypeCompatible"] = typeCompatible,
                        ["mappingRequired"] = !string.IsNullOrWhiteSpace(mappedPlcTag),
                        ["status"] = symbolFound && typeCompatible ? "ready" : "blocked",
                        ["reason"] = !symbolFound
                            ? "El símbolo PLC completo no existe; se prohíbe el enlace."
                            : !typeCompatible
                                ? "El tipo de datos PLC no es compatible con el tipo de la variable HMI; se prohíbe el enlace."
                                : "El símbolo PLC completo existe y su tipo es compatible."
                    };
                    bindingChecks.Add(check);
                    if (!symbolFound) missing.Add(check.DeepClone());
                    else if (!typeCompatible) typeMismatches.Add(check.DeepClone());
                }

                var actionMissing = template["missingRequiredTagsForActions"] as JsonArray ?? new JsonArray();
                var blocked = missing.Count > 0 || typeMismatches.Count > 0 || actionMissing.Count > 0;
                result.Add(new JsonObject
                {
                    ["templateName"] = templateName,
                    ["requiredTagCount"] = (template["requiredTags"] as JsonArray)?.Count ?? 0,
                    ["bindingChecks"] = bindingChecks,
                    ["missingPlcSymbols"] = missing,
                    ["dataTypeMismatches"] = typeMismatches,
                    ["missingRequiredTagsForActions"] = actionMissing.DeepClone(),
                    ["status"] = blocked ? "blocked" : "ready",
                    ["gate"] = blocked ? "do-not-apply" : "ready-for-temporary-project-validation",
                    ["note"] = blocked
                        ? "La plantilla aún puede usarse para analizar el diseño, pero no para crear variables HMI, enlaces dinámicos ni escrituras de eventos."
                        : "La comprobación de símbolos sin conexión ha pasado; aún se requiere importar, leer y diagnosticar en un proyecto TIA temporal."
                });
            }

            return result;
        }

        private static JsonObject RunEmbeddedSelfTest(string reportDirectory, string stamp)
        {
            var fixtureDir = Path.Combine(reportDirectory, "sync_precheck_fixture_" + stamp);
            Directory.CreateDirectory(fixtureDir);
            File.WriteAllText(Path.Combine(fixtureDir, "template.json"), @"{
  ""Format"": ""tia-unified-screen-v1"",
  ""TemplateName"": ""sync-fixture"",
  ""RequiredTags"": [
    { ""Name"": ""Motor_Run"", ""DataType"": ""Bool"", ""PlcTag"": ""DB1_MotorData.Motor.Run"" },
    { ""Name"": ""Speed_Set"", ""DataType"": ""Int"", ""PlcTag"": ""DB1_MotorData.SpeedSet"" }
  ],
  ""Items"": []
}", Encoding.UTF8);
            File.WriteAllText(Path.Combine(fixtureDir, "DB1_MotorData.xml"), @"<?xml version=""1.0"" encoding=""utf-8""?>
<Document>
  <SW.Blocks.GlobalDB ID=""0"">
    <AttributeList>
      <Interface>
        <Sections xmlns=""http://www.siemens.com/automation/Openness/SW/Interface/v5"">
          <Section Name=""Static"">
            <Member Name=""Motor"" Datatype=""&quot;UDT_Motor&quot;"">
              <Member Name=""Run"" Datatype=""Bool"" />
            </Member>
            <Member Name=""SpeedSet"" Datatype=""Int"" />
          </Section>
        </Sections>
      </Interface>
      <Name>DB1_MotorData</Name>
    </AttributeList>
  </SW.Blocks.GlobalDB>
</Document>", Encoding.UTF8);

            var templates = HmiTemplateReferenceAnalyzer.Analyze(fixtureDir, "", "")["templates"] as JsonArray ?? new JsonArray();
            var manifest = PlcSymbolManifestBuilder.BuildFromXmlPath(fixtureDir);
            var positive = BuildPrecheck(templates, manifest);

            var badManifest = PlcSymbolManifestBuilder.BuildFromXmlPath(Path.Combine(fixtureDir, "DB1_MotorData.xml"));
            var symbols = badManifest["symbols"] as JsonArray ?? new JsonArray();
            for (var i = symbols.Count - 1; i >= 0; i--)
            {
                if (symbols[i]?["symbol"]?.ToString() == "DB1_MotorData.SpeedSet")
                    symbols.RemoveAt(i);
            }
            badManifest["symbolCount"] = symbols.Count;
            badManifest["symbolNames"] = new JsonArray(symbols.OfType<JsonObject>().Select(x => JsonValue.Create(x["symbol"]?.ToString() ?? "")).ToArray());
            var negative = BuildPrecheck(templates, badManifest);

            var positiveReady = positive.OfType<JsonObject>().All(x => x["status"]?.ToString() == "ready");
            var negativeBlocked = negative.OfType<JsonObject>().Any(x => x["status"]?.ToString() == "blocked");
            return new JsonObject
            {
                ["ok"] = positiveReady && negativeBlocked,
                ["fixtureDirectory"] = fixtureDir,
                ["positiveReady"] = positiveReady,
                ["negativeBlocked"] = negativeBlocked,
                ["positive"] = positive,
                ["negative"] = negative
            };
        }

        private static JsonObject LoadMapping(string mappingFilePath)
        {
            var root = new JsonObject
            {
                ["path"] = mappingFilePath ?? "",
                ["loaded"] = false,
                ["entries"] = new JsonArray(),
                ["warnings"] = new JsonArray()
            };
            if (string.IsNullOrWhiteSpace(mappingFilePath)) return root;
            if (!File.Exists(mappingFilePath))
            {
                (root["warnings"] as JsonArray)?.Add("mapping-file-not-found");
                return root;
            }

            try
            {
                var json = JsonNode.Parse(File.ReadAllText(mappingFilePath, Encoding.UTF8)) as JsonObject
                    ?? throw new InvalidOperationException("La raíz del mapeo debe ser un objeto JSON.");
                var entries = root["entries"] as JsonArray ?? new JsonArray();
                foreach (var templateNode in json["Templates"] as JsonArray ?? new JsonArray())
                {
                    if (templateNode is not JsonObject template) continue;
                    var templateName = template["TemplateName"]?.ToString() ?? "";
                    foreach (var mappingNode in template["Mappings"] as JsonArray ?? new JsonArray())
                    {
                        if (mappingNode is not JsonObject mapping) continue;
                        entries.Add(new JsonObject
                        {
                            ["templateName"] = templateName,
                            ["hmiTag"] = mapping["HmiTag"]?.ToString() ?? "",
                            ["mappedPlcTag"] = NormalizeSymbol(mapping["MappedPlcTag"]?.ToString() ?? "")
                        });
                    }
                }
                root["loaded"] = true;
            }
            catch (Exception ex)
            {
                (root["warnings"] as JsonArray)?.Add("mapping-parse-error: " + ex.Message);
            }
            return root;
        }

        private static Dictionary<string, string> BuildMappingMap(JsonObject? mapping)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in mapping?["entries"] as JsonArray ?? new JsonArray())
            {
                if (node is not JsonObject entry) continue;
                var key = (entry["templateName"]?.ToString() ?? "") + "\u001f" + (entry["hmiTag"]?.ToString() ?? "");
                var mapped = NormalizeSymbol(entry["mappedPlcTag"]?.ToString() ?? "");
                if (!string.IsNullOrWhiteSpace(mapped))
                    result[key] = mapped;
            }
            return result;
        }

        private static string ResolveMappedPlcTag(Dictionary<string, string> map, string templateName, string hmiTag)
        {
            return map.TryGetValue(templateName + "\u001f" + hmiTag, out var mapped) ? mapped : "";
        }

        private static bool AreDataTypesCompatible(string hmiType, string plcType)
        {
            hmiType = NormalizeDataType(hmiType);
            plcType = NormalizeDataType(plcType);
            if (string.IsNullOrWhiteSpace(hmiType) || string.IsNullOrWhiteSpace(plcType)) return true;
            if (string.Equals(hmiType, plcType, StringComparison.OrdinalIgnoreCase)) return true;
            var ints = new HashSet<string>(new[] { "SInt", "USInt", "Byte", "Int", "UInt", "Word", "DInt", "UDInt", "DWord", "LInt", "ULInt", "LWord" }, StringComparer.OrdinalIgnoreCase);
            var reals = new HashSet<string>(new[] { "Real", "LReal" }, StringComparer.OrdinalIgnoreCase);
            return (ints.Contains(hmiType) && ints.Contains(plcType)) || (reals.Contains(hmiType) && reals.Contains(plcType));
        }

        private static string NormalizeDataType(string value)
        {
            return (value ?? "").Trim().Trim('"').Replace("&quot;", "").Replace("&QUOT;", "");
        }

        private static string NormalizeSymbol(string value)
        {
            return (value ?? "").Trim().Trim('"');
        }

        private static string BuildMarkdown(JsonObject root, string jsonPath)
        {
            var md = new StringBuilder();
            md.AppendLine("# Comprobación previa de sincronización PLC de plantillas HMI");
            md.AppendLine();
            md.AppendLine("Generado: " + root["timestamp"]);
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Seguridad");
            md.AppendLine("- Comprobación sin conexión: no conecta con TIA Portal ni abre o modifica proyectos.");
            md.AppendLine("- Solo genera informes en reports; no modifica plantillas, reference ni paquetes de entrega.");
            md.AppendLine("- Debe bloquearse el enlace HMI si el símbolo PLC completo no existe o su tipo es incompatible.");
            md.AppendLine();
            md.AppendLine("## Resumen");
            md.AppendLine("- OK: " + root["ok"]);
            md.AppendLine("- Plantillas: " + root["templateCount"]);
            md.AppendLine("- Preparadas: " + root["readyTemplateCount"]);
            md.AppendLine("- Bloqueadas: " + root["blockedTemplateCount"]);
            md.AppendLine("- Símbolos PLC: " + root["plcSymbolCount"]);
            md.AppendLine("- Autocomprobación integrada: " + root["selfTest"]?["ok"]);
            md.AppendLine();
            md.AppendLine("## Plantillas");
            foreach (var node in root["templates"] as JsonArray ?? new JsonArray())
            {
                if (node is not JsonObject template) continue;
                md.AppendLine("- " + template["templateName"] + ": " + template["status"] +
                              ", gate=" + template["gate"] +
                              ", requiredTags=" + template["requiredTagCount"] +
                              ", missing=" + ((template["missingPlcSymbols"] as JsonArray)?.Count ?? 0) +
                              ", typeMismatch=" + ((template["dataTypeMismatches"] as JsonArray)?.Count ?? 0));
            }
            return md.ToString();
        }
    }
}
