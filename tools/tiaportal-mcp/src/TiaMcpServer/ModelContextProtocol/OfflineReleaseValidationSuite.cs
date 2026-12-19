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
    /// Suite integral de aceptación sin conexión para versiones.
    /// Valida las capacidades esenciales y las restricciones de seguridad antes de la entrega; no conecta con TIA Portal ni modifica proyectos.
    /// </summary>
    public static class OfflineReleaseValidationSuite
    {
        public static JsonObject Run(string workspaceRoot, string reportDirectory)
        {
            if (string.IsNullOrWhiteSpace(workspaceRoot))
                throw new ArgumentException("La raíz del espacio de trabajo es obligatoria.", nameof(workspaceRoot));
            if (string.IsNullOrWhiteSpace(reportDirectory))
                throw new ArgumentException("El directorio de informes es obligatorio.", nameof(reportDirectory));

            workspaceRoot = Path.GetFullPath(workspaceRoot);
            Directory.CreateDirectory(reportDirectory);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var suiteDir = Path.Combine(reportDirectory, "suite_" + stamp);
            Directory.CreateDirectory(suiteDir);

            var plcFixtureDir = Path.Combine(workspaceRoot, "TMP_EXPORT", "_verify");
            var hmiTemplateDir = Path.Combine(workspaceRoot, "docs", "hmi_templates");
            var hmiTemplateMappingPath = Path.Combine(workspaceRoot, "docs", "hmi_template_mappings", "tia-hmi-template-plc-mapping.release.json");

            var plcSuite = PlcBuilderOfflineValidationSuite.Run(plcFixtureDir, Path.Combine(suiteDir, "plc_builder"));
            var classicSuite = ClassicHmiOfflineValidationSuite.Run(Path.Combine(suiteDir, "classic_hmi"));
            var classicImportPreflight = ClassicHmiTemporaryImportPreflightSuite.Run(workspaceRoot, Path.Combine(suiteDir, "classic_hmi_temporary_import_preflight"));
            var plcSymbolProbe = PlcSymbolManifestBuilder.RunProbe(Path.Combine(suiteDir, "plc_symbol_manifest"));
            var hmiLayout = HmiTemplateLayoutAnalyzer.AnalyzeDirectory(hmiTemplateDir);
            WriteJsonAndMarkdown(
                hmiLayout,
                Path.Combine(suiteDir, "hmi_template_layout", "hmi_template_layout_release_" + stamp + ".json"),
                Path.Combine(suiteDir, "hmi_template_layout", "hmi_template_layout_release_" + stamp + ".md"),
                BuildHmiLayoutMarkdown);
            var hmiAction = HmiActionScriptRecipeBuilder.RunProbe(hmiTemplateDir, Path.Combine(suiteDir, "hmi_action_script_recipe"));
            var hmiPlcSync = HmiTemplatePlcSyncPrecheckSuite.Run(hmiTemplateDir, plcFixtureDir, Path.Combine(suiteDir, "hmi_template_plc_sync_precheck"), hmiTemplateMappingPath);
            var safety = BuildSafetyResult();

            var items = new JsonArray(
                SuiteItem("plc-builder-offline-suite", "Suite sin conexión de PLC Builder", plcSuite),
                SuiteItem("classic-hmi-offline-suite", "Suite sin conexión de Classic HMI", classicSuite),
                SuiteItem("classic-hmi-temporary-import-preflight", "Comprobación previa de importación temporal de Classic HMI", classicImportPreflight),
                SuiteItem("plc-symbol-manifest-probe", "Sondeo de extracción del manifiesto de símbolos PLC", plcSymbolProbe),
                SuiteItem("unified-hmi-template-layout", "Control de calidad del diseño de plantillas Unified HMI", hmiLayout),
                SuiteItem("hmi-action-script-recipe", "Sondeo de recetas de scripts de acciones HMI", hmiAction),
                SuiteItem("hmi-template-plc-sync-precheck", "Comprobación previa de sincronización de símbolos PLC de plantillas Unified HMI", hmiPlcSync),
                SuiteItem("online-monitoring-safety", "Autocomprobación de seguridad de supervisión en línea", safety));

            var ok = items.OfType<JsonObject>().All(x => x["ok"]?.GetValue<bool>() == true);
            var root = new JsonObject
            {
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["mode"] = "tia-mcp-offline-release-validation-suite",
                ["offlineOnly"] = true,
                ["workspaceRoot"] = workspaceRoot,
                ["suiteDirectory"] = suiteDir,
                ["ok"] = ok,
                ["safetyPolicy"] = new JsonObject
                {
                    ["tia"] = "Aceptación de versión sin conexión: no conecta con TIA Portal, no abre proyectos ni importa objetos PLC/HMI.",
                    ["write"] = "Solo escribe archivos de suite e informes en reports; no modifica proyectos, reference ni paquetes de entrega.",
                    ["online"] = "La supervisión en línea solo ejecuta una autocomprobación estática de seguridad para confirmar que no hay herramientas Force y preservar la restricción de solo lectura."
                },
                ["items"] = items,
                ["plcSuite"] = plcSuite,
                ["classicSuite"] = classicSuite,
                ["classicImportPreflight"] = classicImportPreflight,
                ["plcSymbolProbe"] = plcSymbolProbe,
                ["hmiLayout"] = hmiLayout,
                ["hmiAction"] = hmiAction,
                ["hmiTemplatePlcSyncPrecheck"] = hmiPlcSync,
                ["onlineSafety"] = safety
            };

            var diagnostics = ReleaseDiagnosticReportBuilder.Build(root);
            root["diagnostics"] = diagnostics;

            var jsonPath = Path.Combine(reportDirectory, "offline_release_validation_suite_" + stamp + ".json");
            var mdPath = Path.Combine(reportDirectory, "offline_release_validation_suite_" + stamp + ".md");
            var diagJsonPath = Path.Combine(reportDirectory, "offline_release_diagnostics_" + stamp + ".json");
            var diagMdPath = Path.Combine(reportDirectory, "offline_release_diagnostics_" + stamp + ".md");
            var runbookJsonPath = Path.Combine(reportDirectory, "offline_release_runbook_" + stamp + ".json");
            var runbookMdPath = Path.Combine(reportDirectory, "offline_release_runbook_" + stamp + ".md");
            var manifestJsonPath = Path.Combine(reportDirectory, "offline_release_manifest_" + stamp + ".json");
            var manifestMdPath = Path.Combine(reportDirectory, "offline_release_manifest_" + stamp + ".md");
            var readinessGateJsonPath = Path.Combine(reportDirectory, "offline_release_readiness_gate_" + stamp + ".json");
            var readinessGateMdPath = Path.Combine(reportDirectory, "offline_release_readiness_gate_" + stamp + ".md");
            root["jsonPath"] = jsonPath;
            root["markdownPath"] = mdPath;
            File.WriteAllText(diagJsonPath, diagnostics.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), Encoding.UTF8);
            File.WriteAllText(diagMdPath, ReleaseDiagnosticReportBuilder.BuildMarkdown(diagnostics, diagJsonPath), Encoding.UTF8);
            diagnostics["jsonPath"] = diagJsonPath;
            diagnostics["markdownPath"] = diagMdPath;
            root["diagnosticJsonPath"] = diagJsonPath;
            root["diagnosticMarkdownPath"] = diagMdPath;

            var runbook = ReleaseRunbookBuilder.Build(root, diagnostics);
            File.WriteAllText(runbookJsonPath, runbook.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), Encoding.UTF8);
            File.WriteAllText(runbookMdPath, ReleaseRunbookBuilder.BuildMarkdown(runbook, runbookJsonPath), Encoding.UTF8);
            runbook["jsonPath"] = runbookJsonPath;
            runbook["markdownPath"] = runbookMdPath;
            root["runbook"] = runbook;

            root["runbookJsonPath"] = runbookJsonPath;
            root["runbookMarkdownPath"] = runbookMdPath;
            var manifest = ReleaseManifestBuilder.Build(root, diagnostics, runbook);
            File.WriteAllText(manifestJsonPath, manifest.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), Encoding.UTF8);
            File.WriteAllText(manifestMdPath, ReleaseManifestBuilder.BuildMarkdown(manifest, manifestJsonPath), Encoding.UTF8);
            manifest["jsonPath"] = manifestJsonPath;
            manifest["markdownPath"] = manifestMdPath;
            root["manifest"] = manifest;
            root["manifestJsonPath"] = manifestJsonPath;
            root["manifestMarkdownPath"] = manifestMdPath;

            var readinessGate = manifest["releaseReadinessGate"] as JsonObject
                ?? ReleaseReadinessGateBuilder.Build(root, diagnostics, runbook, manifest);
            File.WriteAllText(readinessGateJsonPath, readinessGate.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), Encoding.UTF8);
            File.WriteAllText(readinessGateMdPath, ReleaseReadinessGateBuilder.BuildMarkdown(readinessGate, readinessGateJsonPath), Encoding.UTF8);
            readinessGate["jsonPath"] = readinessGateJsonPath;
            readinessGate["markdownPath"] = readinessGateMdPath;
            root["releaseReadinessGate"] = readinessGate.DeepClone();
            root["releaseReadinessGateJsonPath"] = readinessGateJsonPath;
            root["releaseReadinessGateMarkdownPath"] = readinessGateMdPath;

            File.WriteAllText(jsonPath, root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), Encoding.UTF8);
            File.WriteAllText(mdPath, BuildMarkdown(root, jsonPath), Encoding.UTF8);
            return root;
        }

        private static JsonObject SuiteItem(string id, string title, JsonObject result)
        {
            return new JsonObject
            {
                ["id"] = id,
                ["title"] = title,
                ["ok"] = result["ok"]?.GetValue<bool>() == true,
                ["summary"] = BuildSummary(result),
                ["markdownPath"] = result["markdownPath"]?.ToString() ?? "",
                ["jsonPath"] = result["jsonPath"]?.ToString() ?? ""
            };
        }

        private static string BuildSummary(JsonObject result)
        {
            if (result["items"] is JsonArray items) return "items=" + items.Count;
            if (result["symbolCount"] != null) return "symbolCount=" + result["symbolCount"];
            if (result["templateCount"] != null) return "templateCount=" + result["templateCount"] + ", failed=" + (result["failed"]?.ToString() ?? "0");
            if (result["generatedActionCount"] != null) return "generatedActionCount=" + result["generatedActionCount"];
            if (result["checkedTools"] != null) return "checkedTools=" + result["checkedTools"];
            return "ok=" + result["ok"];
        }

        private static JsonObject BuildSafetyResult()
        {
            var response = McpServer.RunOnlineMonitoringSafetySelfTest();
            return new JsonObject
            {
                ["format"] = "online-monitoring-safety-self-test-summary-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["ok"] = response.Ok == true,
                ["message"] = response.Message ?? "",
                ["checkedTools"] = response.Meta?["checkedTools"]?.GetValue<int>() ?? 0,
                ["policy"] = new JsonArray((response.Policy ?? Array.Empty<string>()).Select(x => JsonValue.Create(x)).ToArray()),
                ["items"] = new JsonArray((response.Items ?? Array.Empty<CapabilitySelfTestItem>()).Select(x => new JsonObject
                {
                    ["id"] = x.Id ?? "",
                    ["name"] = x.Name ?? "",
                    ["status"] = x.Status ?? "",
                    ["detail"] = x.Detail ?? ""
                }).ToArray())
            };
        }

        private static void WriteJsonAndMarkdown(JsonObject root, string jsonPath, string mdPath, Func<JsonObject, string, string> markdownBuilder)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(jsonPath) ?? Directory.GetCurrentDirectory());
            File.WriteAllText(jsonPath, root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), Encoding.UTF8);
            File.WriteAllText(mdPath, markdownBuilder(root, jsonPath), Encoding.UTF8);
            root["jsonPath"] = jsonPath;
            root["markdownPath"] = mdPath;
        }

        private static string BuildHmiLayoutMarkdown(JsonObject root, string jsonPath)
        {
            var md = new StringBuilder();
            md.AppendLine("# Control de calidad de diseño de plantillas Unified HMI para la versión");
            md.AppendLine();
            md.AppendLine("Generado: " + root["timestamp"]);
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Resumen");
            md.AppendLine("- OK: " + root["ok"]);
            md.AppendLine("- Número de plantillas: " + root["templateCount"]);
            md.AppendLine("- Fallidas: " + root["failed"]);
            md.AppendLine("- Advertencias: " + root["warnings"]);
            return md.ToString();
        }

        private static string BuildMarkdown(JsonObject root, string jsonPath)
        {
            var md = new StringBuilder();
            md.AppendLine("# Suite de validación de versiones TIA MCP sin conexión");
            md.AppendLine();
            md.AppendLine("Generado: " + root["timestamp"]);
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Seguridad");
            md.AppendLine("- Aceptación de versión sin conexión: no conecta con TIA Portal, no abre proyectos ni importa objetos PLC/HMI.");
            md.AppendLine("- Solo escribe archivos de suite e informes en reports; no modifica proyectos, reference ni paquetes de entrega.");
            md.AppendLine("- La supervisión en línea solo ejecuta una autocomprobación estática para confirmar la ausencia de herramientas Force y preservar la restricción de solo lectura.");
            md.AppendLine();
            md.AppendLine("## Resumen");
            md.AppendLine("- OK: " + root["ok"]);
            md.AppendLine("- Directorio de la suite: " + root["suiteDirectory"]);
            md.AppendLine("- Informe de diagnóstico: " + root["diagnosticMarkdownPath"]);
            md.AppendLine("- Guía operativa: " + root["runbookMarkdownPath"]);
            md.AppendLine("- Manifiesto: " + root["manifestMarkdownPath"]);
            md.AppendLine();
            md.AppendLine("## Elementos");
            foreach (var node in root["items"] as JsonArray ?? new JsonArray())
            {
                if (node is not JsonObject item) continue;
                md.AppendLine("- " + item["title"] + ": " + (item["ok"]?.GetValue<bool>() == true ? "CORRECTO" : "FALLO") + " (" + item["summary"] + ")");
                if (!string.IsNullOrWhiteSpace(item["markdownPath"]?.ToString()))
                    md.AppendLine("  - informe: " + item["markdownPath"]);
            }
            md.AppendLine();
            md.AppendLine("## Siguiente validación");
            md.AppendLine("- Tras superar la suite, aún hay que importar, leer y compilar en un proyecto TIA temporal para completar la validación real de Openness.");
            return md.ToString();
        }
    }
}
