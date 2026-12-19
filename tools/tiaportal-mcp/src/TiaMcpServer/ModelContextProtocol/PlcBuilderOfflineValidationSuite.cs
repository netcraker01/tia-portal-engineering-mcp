using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Suite de validación integral sin conexión de PLC Builder.
    /// Cada ampliación de un Builder debe incorporarse aquí para evitar funcionalidades sin probar.
    /// </summary>
    public static class PlcBuilderOfflineValidationSuite
    {
        public static JsonObject Run(string fixtureDirectory, string reportDirectory)
        {
            Directory.CreateDirectory(reportDirectory);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var suiteDir = Path.Combine(reportDirectory, "suite_" + stamp);
            Directory.CreateDirectory(suiteDir);

            var fixtureReportDir = Path.Combine(suiteDir, "fixture_readiness");
            var probeReportDir = Path.Combine(suiteDir, "builder_probes");

            var fixture = PlcBuilderFixtureReadinessAnalyzer.Analyze(fixtureDirectory);
            PlcBuilderFixtureReadinessAnalyzer.WriteReports(fixture, fixtureReportDir);

            var tagTable = PlcTagTableXmlBuilder.RunProbe(fixtureDirectory, probeReportDir);
            var udt = PlcUdtXmlBuilder.RunProbe(fixtureDirectory, probeReportDir);
            var structuredText = StructuredTextXmlBuilder.RunProbe(fixtureDirectory, probeReportDir);
            var fcBlock = PlcFcBlockXmlComposer.RunProbe(fixtureDirectory, probeReportDir);
            var globalDb = PlcGlobalDbXmlBuilder.RunProbe(fixtureDirectory, probeReportDir);
            var flgNetCall = FlgNetCallXmlBuilder.RunProbe(ResolveWorkspaceRoot(fixtureDirectory), probeReportDir);

            var items = new JsonArray(
                SuiteItem("fixture-readiness", "Comprobación de muestras de referencia de PLC Builder", fixture),
                SuiteItem("tag-table-builder", "Constructor de tablas de variables PLC", tagTable),
                SuiteItem("udt-builder", "Constructor de UDT PLC", udt),
                SuiteItem("structured-text-builder", "Constructor de StructuredText SCL", structuredText),
                SuiteItem("fc-block-composer", "Compositor de bloques FC PLC", fcBlock),
                SuiteItem("global-db-builder", "Constructor de DB global PLC", globalDb),
                SuiteItem("flgnet-call-builder", "Constructor de llamadas FlgNet LAD", flgNetCall));

            var root = new JsonObject
            {
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["mode"] = "offline-plc-builder-validation-suite",
                ["fixtureDirectory"] = fixtureDirectory,
                ["suiteDirectory"] = suiteDir,
                ["safetyPolicy"] = new JsonObject
                {
                    ["tia"] = "Validación integral sin conexión: no conecta con TIA Portal, no abre proyectos ni importa objetos PLC.",
                    ["write"] = "Solo escribe informes de la suite y muestras generadas en reports; no modifica TMP_EXPORT, proyectos de referencia ni paquetes de entrega."
                },
                ["items"] = items,
                ["ok"] = items.OfType<JsonObject>().All(x => x["ok"]?.GetValue<bool>() == true)
            };

            var jsonPath = Path.Combine(reportDirectory, "plc_builder_offline_suite_" + stamp + ".json");
            var mdPath = Path.Combine(reportDirectory, "plc_builder_offline_suite_" + stamp + ".md");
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

        private static JsonObject SuiteItem(string id, string title, JsonObject result)
        {
            return new JsonObject
            {
                ["id"] = id,
                ["title"] = title,
                ["ok"] = result["ok"]?.GetValue<bool>() == true,
                ["markdownPath"] = result["markdownPath"]?.ToString() ?? "",
                ["jsonPath"] = result["jsonPath"]?.ToString() ?? "",
                ["generatedPath"] = result["generatedPath"]?.ToString() ?? "",
                ["semanticEqual"] = result["semanticEqual"]?.GetValue<bool?>()
            };
        }

        private static string ResolveWorkspaceRoot(string fixtureDirectory)
        {
            var current = new DirectoryInfo(Path.GetFullPath(fixtureDirectory));
            while (current != null)
            {
                if (Directory.Exists(Path.Combine(current.FullName, "TMP_EXPORT")) &&
                    Directory.Exists(Path.Combine(current.FullName, "tools")))
                    return current.FullName;

                current = current.Parent;
            }

            return Path.GetFullPath(Path.Combine(fixtureDirectory, "..", ".."));
        }

        private static string BuildMarkdown(JsonObject root, string jsonPath)
        {
            var md = new StringBuilder();
            md.AppendLine("# Suite de validación sin conexión de PLC Builder");
            md.AppendLine();
            md.AppendLine("Generado: " + root["timestamp"]);
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Seguridad");
            md.AppendLine("- Validación integral sin conexión: no conecta con TIA Portal, no abre proyectos ni importa objetos PLC.");
            md.AppendLine("- Solo escribe informes y muestras generadas en reports; no modifica TMP_EXPORT, reference ni paquetes de entrega.");
            md.AppendLine();
            md.AppendLine("## Resumen");
            md.AppendLine("- OK: " + root["ok"]);
            md.AppendLine("- Directorio de muestras: " + root["fixtureDirectory"]);
            md.AppendLine("- Directorio de la suite: " + root["suiteDirectory"]);
            md.AppendLine();
            md.AppendLine("## Elementos");
            if (root["items"] is JsonArray items)
            {
                foreach (var item in items.OfType<JsonObject>())
                {
                    md.AppendLine("- " + item["title"] + ": " + (item["ok"]?.GetValue<bool>() == true ? "CORRECTO" : "FALLO"));
                    if (!string.IsNullOrWhiteSpace(item["markdownPath"]?.ToString()))
                    {
                        md.AppendLine("  - informe: " + item["markdownPath"]);
                    }
                    if (!string.IsNullOrWhiteSpace(item["generatedPath"]?.ToString()))
                    {
                        md.AppendLine("  - generado: " + item["generatedPath"]);
                    }
                    if (item["semanticEqual"] != null)
                    {
                        md.AppendLine("  - semanticEqual: " + item["semanticEqual"]);
                    }
                }
            }

            return md.ToString();
        }
    }
}
