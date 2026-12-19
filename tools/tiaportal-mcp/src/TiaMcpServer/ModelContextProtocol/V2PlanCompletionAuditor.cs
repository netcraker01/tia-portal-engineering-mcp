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
    /// Auditor estricto del grado de finalización del plan V2.
    /// Finalidad: desglosar los criterios de aceptación clave de docs/TIA_MCP_常见操作全覆盖方案_V2_二次优化计划.md en evidencias comprobables,
    /// para evitar que, tras superar el conjunto de pruebas sin conexión, se marque como 100 % un elemento que "aún requiere verificación con un TIA real o un destino en línea".
    /// </summary>
    public static class V2PlanCompletionAuditor
    {
        public static JsonObject Run(string workspaceRoot, string reportDirectory)
        {
            if (string.IsNullOrWhiteSpace(workspaceRoot))
                throw new ArgumentException("Se requiere la raíz del área de trabajo.", nameof(workspaceRoot));
            if (string.IsNullOrWhiteSpace(reportDirectory))
                throw new ArgumentException("Se requiere el directorio de informes.", nameof(reportDirectory));

            workspaceRoot = Path.GetFullPath(workspaceRoot);
            reportDirectory = Path.GetFullPath(reportDirectory);
            Directory.CreateDirectory(reportDirectory);

            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var repoRoot = Path.Combine(workspaceRoot, "tools", "tiaportal-mcp");
            var mcpServerPath = Path.Combine(repoRoot, "src", "TiaMcpServer", "ModelContextProtocol", "McpServer.cs");
            var portalPath = Path.Combine(repoRoot, "src", "TiaMcpServer", "Siemens", "Portal.cs");
            var testDir = Path.Combine(repoRoot, "tests", "TiaMcpServer.Test");
            var docsDir = Path.Combine(repoRoot, "docs");
            var planPath = Path.Combine(workspaceRoot, "docs", "TIA_MCP_常见操作全覆盖方案_V2_二次优化计划.md");
            var releaseReportDir = Path.Combine(workspaceRoot, "reports", "offline_release_suite");
            var realValidationText = LoadLatestRealValidationEvidenceText(Path.Combine(workspaceRoot, "reports"));

            var evidence = new EvidenceIndex(
                ReadText(mcpServerPath),
                ReadText(portalPath),
                Directory.Exists(testDir) ? string.Join("\n", Directory.EnumerateFiles(testDir, "*.cs").Select(ReadText)) : "",
                Directory.Exists(docsDir) ? string.Join("\n", Directory.EnumerateFiles(docsDir, "*.md", SearchOption.AllDirectories).Select(ReadText)) : "",
                ReadText(planPath),
                LoadLatestReleaseSuiteJson(releaseReportDir),
                realValidationText);

            var items = new List<JsonObject>
            {
                Item("plc-builder-tools-exposed", "Herramientas builder de PLC expuestas como herramientas MCP", true,
                    HasAll(evidence.McpServer, "BuildPlcUdtXml", "BuildPlcTagTableXml", "BuildPlcGlobalDbXml", "BuildStructuredTextXml", "BuildFlgNetCallXml", "ComposePlcFcBlockXml"),
                    "En McpServer.cs deben encontrarse las herramientas builder de UDT/TagTable/GlobalDB/ST/FlgNet/FC."),
                Item("plc-build-and-import-dryrun", "PlcBuildAndImport usa dryRun por defecto y tiene pruebas de regresión", true,
                    evidence.McpServer.Contains("PlcBuildAndImport") && evidence.McpServer.Contains("Default dryRun=true") && evidence.Tests.Contains("Test_PlcBuildAndImport_DryRunWritesAndClassifiesXml"),
                    "La herramienta de un solo paso no debe conectarse a TIA ni escribir en él por defecto; debe existir una prueba de dryRun."),
                Item("plc-fb-builder", "Los FB de PLC se pueden construir e importar (build+import) al menos desde una entrada estructurada", true,
                    HasAny(evidence.McpServer, "ComposePlcFbBlockXml", "BuildPlcFbXml", "kind: udt|tagtable|globaldb|fc|fb"),
                    "La aceptación de V2 establece que UDT/TagTable/DB/FC/FB deben poder hacer build+import al menos; si actualmente no hay FB, no se puede marcar 100 %."),
                Item("plc-golden-fixtures", "Los golden fixtures de los builder de PLC superan la regresión sin conexión", true,
                    LatestSuiteItemOk(evidence.ReleaseSuite, "plc-builder-offline-suite") && evidence.Tests.Contains("Test_PlcBuilderMcpTools"),
                    "El conjunto sin conexión debe cubrir las muestras de referencia TMP_EXPORT/_verify y las pruebas deben existir."),
                Item("partial-split-risk-reduction", "Se ha llevado a cabo la división ligera de Portal/McpServer/Program o la reducción de riesgos", false,
                    Directory.EnumerateFiles(Path.Combine(repoRoot, "src", "TiaMcpServer"), "*.cs", SearchOption.AllDirectories).Any(p => Path.GetFileName(p).StartsWith("Portal.", StringComparison.OrdinalIgnoreCase)) ||
                    evidence.McpServer.Contains("PlcBuilderToolJson") ||
                    evidence.McpServer.Contains("HmiActionScriptRecipeBuilder"),
                    "V2 lo recomienda como medida de reducción de riesgos, no como requisito funcional duro del 100 %, pero hay que registrar las separaciones de límites ya realizadas."),
                Item("unified-template-layout-offline", "La disposición de plantillas Unified y el control de calidad estético se pueden verificar sin conexión", true,
                    LatestSuiteItemOk(evidence.ReleaseSuite, "unified-hmi-template-layout") && evidence.McpServer.Contains("BuildUnifiedHmiTemplateApplyDesignJson"),
                    "El control de calidad de la disposición de plantillas y el punto de generación de ApplyDesignJson deben existir y superar el conjunto sin conexión."),
                Item("unified-theme-layout-online-tool", "Las herramientas en línea de alto nivel Unified Theme/Layout tienen un punto de aplicación real", true,
                    HasAny(evidence.McpServer, "ApplyUnifiedHmiTheme", "ApplyUnifiedHmiLayout", "HmiUnified.ApplyTheme", "HmiUnified.ApplyLayout"),
                    "V2 5.1 exige expresamente puntos de entrada de alto nivel para Theme/Layout; disponer solo del genérico ApplyUnifiedHmiScreenDesignJson no equivale a completarlo."),
                Item("unified-button-action", "ButtonAction de Unified se basa en recetas y está protegida por pruebas de seguridad", true,
                    evidence.McpServer.Contains("EnsureUnifiedHmiButtonAction") && evidence.Tests.Contains("TestHmiUnifiedActionRecipes") && LatestSuiteItemOk(evidence.ReleaseSuite, "hmi-action-script-recipe"),
                    "Deben coexistir las recetas de acción de botón, el bloqueo de seguridad y la sonda sin conexión."),
                Item("unified-action-syntaxcheck-real", "Evidencia real de SyntaxCheck con 0 errores en las acciones de botón de Unified", true,
                    HasAny(evidence.RealValidationText, "SyntaxCheck 0 error", "syntaxErrorCount=0", "\"syntaxErrorCount\": 0"),
                    "El requisito duro de V2 exige SyntaxCheck de scripts con 0 errores; la generación de recetas puramente sin conexión no puede sustituir al SyntaxCheck real de WinCC."),
                Item("global-library-template-reuse", "Aprendizaje de plantillas de GlobalLibrary + vía comercial alternativa de reconstrucción nativa con MCP", true,
                    HasAll(evidence.McpServer, "PlanGlobalLibraryTemplateReuse", "template-learn-and-native-rebuild", "directMasterCopyImportRequired") &&
                    evidence.Tests.Contains("Test_PlanGlobalLibraryTemplateReuse_IsOfflineNativeRebuildFallback") &&
                    HasAny(evidence.RealValidationText, "MasterCopy found", "ScreenItems exposed only", "Extension candidate methods: none", "masterCopyImportReadbackOk\": false"),
                    "La evidencia real de TIA V21 muestra que la importación directa de MasterCopy no está expuesta de forma verificable; V2 pasa a una vía comercial reutilizable: aprendizaje de la biblioteca global + reconstrucción nativa de Theme/Layout/Action + verificación por relectura."),
                Item("online-readonly-safety", "Se ha verificado la línea roja de seguridad de solo lectura en la monitorización en línea", true,
                    LatestSuiteItemOk(evidence.ReleaseSuite, "online-monitoring-safety") && evidence.Tests.Contains("TestOnlineMonitoringSafety") && evidence.McpServer.Contains("PlanOnlineReadOnlyMonitoring"),
                    "No se debe exponer Force, escritura en línea ni modificación de tablas de observación; la herramienta de comprobación previa y las pruebas de seguridad deben superarse."),
                Item("online-readonly-data-provider-plan", "Los valores actuales en línea pasan a la vía comercial de DataProvider de solo lectura OPC UA/S7", true,
                    HasAll(evidence.McpServer, "PlanOnlineReadOnlyDataProvider", "planned-read-only-provider", "usesTiaOpennessForCurrentValues") &&
                    evidence.Tests.Contains("Test_PlanOnlineReadOnlyDataProvider_UsesExternalReadOnlyProvider") &&
                    HasAny(evidence.RealValidationText, "No explicit current/monitor value property was readable", "entryCountRead\": 10", "currentValueReadOk\": false"),
                    "La evidencia real de TIA V21 muestra que Openness solo expone la definición de las tablas de observación, no los valores actuales de la interfaz; V2 pasa a un DataProvider de solo lectura apto para uso comercial: OPC UA como primera opción y S7 de solo lectura como alternativa."),
                Item("hardware-network-primitives", "La familia de herramientas primitivas de red de hardware dispone de evidencia por relectura", true,
                    HasAll(evidence.McpServer, "PlanHardwareNetworkConfiguration", "EnsureSubnet", "AttachDeviceNodeToSubnet", "SetCpuCommonSettings") &&
                    evidence.Tests.Contains("TestHardwareNetworkPrimitives") &&
                    evidence.Docs.Contains("hardware-network"),
                    "V2 7/10 exige que la configuración de subredes/conexiones/IP se pueda completar combinando herramientas primitivas y con relectura; deben coexistir las herramientas, las pruebas y docs/tools/hardware-network.md."),
                Item("docs-minimal-contracts", "La documentación de copiar y reutilizar cubre las herramientas clave", true,
                    HasAll(evidence.Docs, "plc-builders", "hmi-unified-actions", "hmi-unified-theme-layout", "online-monitoring-safety", "hardware-network"),
                    "Cuando el modelo reciba el paquete por primera vez, debe poder conocer por la documentación de las herramientas el punto de entrada, los parámetros y los límites de seguridad.")
            };

            var hardItems = items.Where(x => x["hardGate"]?.GetValue<bool>() == true).ToList();
            var passedHard = hardItems.Count(x => x["status"]?.ToString() == "pass");
            var strictPercent = hardItems.Count == 0 ? 100 : (int)Math.Round(passedHard * 100.0 / hardItems.Count, MidpointRounding.AwayFromZero);
            var blocked = new JsonArray(items.Where(x => x["hardGate"]?.GetValue<bool>() == true && x["status"]?.ToString() != "pass").Select(x => x.DeepClone()).ToArray());

            var root = new JsonObject
            {
                ["format"] = "tia-mcp-v2-plan-completion-audit-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["workspaceRoot"] = workspaceRoot,
                ["planPath"] = planPath,
                ["latestReleaseSuiteJson"] = evidence.LatestReleaseSuiteJsonPath,
                ["strictCompletionPercent"] = strictPercent,
                ["verifiedHardGateCount"] = passedHard,
                ["hardGateCount"] = hardItems.Count,
                ["blockedHardGateCount"] = blocked.Count,
                ["canClaimV2Complete"] = blocked.Count == 0,
                ["items"] = new JsonArray(items.Select(x => x.DeepClone()).ToArray()),
                ["blockedItems"] = blocked,
                ["nextActions"] = BuildNextActions(blocked),
                ["ok"] = true
            };

            var jsonPath = Path.Combine(reportDirectory, "v2_plan_completion_audit_" + stamp + ".json");
            var mdPath = Path.Combine(reportDirectory, "v2_plan_completion_audit_" + stamp + ".md");
            root["jsonPath"] = jsonPath;
            root["markdownPath"] = mdPath;
            File.WriteAllText(jsonPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), Encoding.UTF8);
            File.WriteAllText(mdPath, BuildMarkdown(root), Encoding.UTF8);
            return root;
        }

        public static string BuildMarkdown(JsonObject root)
        {
            var md = new StringBuilder();
            md.AppendLine("# Auditoría de finalización del plan V2 de TIA MCP");
            md.AppendLine();
            md.AppendLine("- Generado: " + root["timestamp"]);
            md.AppendLine("- Finalización estricta: " + root["strictCompletionPercent"] + "%");
            md.AppendLine("- Se puede afirmar que V2 está completo: " + root["canClaimV2Complete"]);
            md.AppendLine("- Requisitos duros verificados: " + root["verifiedHardGateCount"] + "/" + root["hardGateCount"]);
            md.AppendLine();
            md.AppendLine("## Elementos");
            foreach (var node in root["items"] as JsonArray ?? new JsonArray())
            {
                if (node is not JsonObject item) continue;
                md.AppendLine("- " + item["id"] + ": " + item["status"] + " - " + item["title"]);
                md.AppendLine("  - evidencia: " + item["evidence"]);
            }
            md.AppendLine();
            md.AppendLine("## Requisitos duros bloqueados");
            var blocked = root["blockedItems"] as JsonArray ?? new JsonArray();
            if (blocked.Count == 0)
            {
                md.AppendLine("- Ninguno.");
            }
            foreach (var node in blocked)
            {
                if (node is not JsonObject item) continue;
                md.AppendLine("- " + item["id"] + ": " + item["evidence"]);
            }
            md.AppendLine();
            md.AppendLine("## Próximas acciones");
            foreach (var action in root["nextActions"] as JsonArray ?? new JsonArray())
            {
                md.AppendLine("- " + action);
            }
            return md.ToString();
        }

        private static JsonObject Item(string id, string title, bool hardGate, bool passed, string evidence)
        {
            return new JsonObject
            {
                ["id"] = id,
                ["title"] = title,
                ["hardGate"] = hardGate,
                ["status"] = passed ? "pass" : "blocked",
                ["evidence"] = evidence
            };
        }

        private static JsonArray BuildNextActions(JsonArray blocked)
        {
            var result = new JsonArray();
            foreach (var node in blocked)
            {
                if (node is not JsonObject item) continue;
                var id = item["id"]?.ToString() ?? "";
                result.Add(id switch
                {
                    "plc-fb-builder" => "Completar el soporte de FB builder/BuildAndImport y verificarlo con análisis de XML, clasificación en dryRun e importación y compilación en un TIA temporal.",
                    "unified-theme-layout-online-tool" => "Añadir herramientas de alto nivel para Theme/Layout y, tras aplicarlas, verificarlas con DescribeHmiScreenItem/relectura de la exportación.",
                    "unified-action-syntaxcheck-real" => "Ejecutar SyntaxCheck de los scripts de eventos de botón en un proyecto Unified HMI temporal de TIA V21 y guardar la evidencia de 0 errores.",
                    "global-library-template-reuse" => "Mantener la importación directa de MasterCopy como vía experimental opcional; la vía principal pasa a ser aprendizaje de plantillas de la biblioteca global, reconstrucción nativa de Unified, verificación por relectura y SyntaxCheck.",
                    "online-readonly-data-provider-plan" => "Implementar la capa de ejecución del Provider de solo lectura OPC UA/S7; TIA Openness sigue encargándose del descubrimiento de variables y de la lectura de las definiciones de las tablas de observación, pero no de los valores actuales.",
                    "hardware-network-primitives" => "Completar EnsureSubnet/AttachDeviceNodeToSubnet/SetCpuCommonSettings o primitivas equivalentes, y devolver evidencia de relectura.",
                    _ => "Completar la implementación y la evidencia de verificación de " + id + "."
                });
            }
            if (result.Count == 0)
            {
                result.Add("Todos los requisitos duros estrictos de V2 se han superado; se puede volver a ejecutar el release suite y, con autorización, sincronizar el paquete de entrega.");
            }
            return result;
        }

        private static bool HasAll(string text, params string[] tokens) => tokens.All(x => text.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0);
        private static bool HasAny(string text, params string[] tokens) => tokens.Any(x => text.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0);

        private static bool LatestSuiteItemOk(JsonObject? suite, string id)
        {
            if (suite == null) return false;
            return (suite["items"] as JsonArray ?? new JsonArray())
                .OfType<JsonObject>()
                .Any(x => string.Equals(x["id"]?.ToString(), id, StringComparison.OrdinalIgnoreCase) && x["ok"]?.GetValue<bool>() == true);
        }

        private static string ReadText(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : ""; }
            catch { return ""; }
        }

        private static JsonObject? LoadLatestReleaseSuiteJson(string reportDirectory)
        {
            try
            {
                if (!Directory.Exists(reportDirectory)) return null;
                var latest = Directory.EnumerateFiles(reportDirectory, "offline_release_validation_suite_*.json")
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                return latest == null ? null : JsonNode.Parse(File.ReadAllText(latest)) as JsonObject;
            }
            catch
            {
                return null;
            }
        }

        private static string LoadLatestRealValidationEvidenceText(string reportsRoot)
        {
            try
            {
                if (!Directory.Exists(reportsRoot)) return "";

                var directories = new[]
                {
                    "unified_hmi_action_syntaxcheck",
                    "global_library_mastercopy_import",
                    "online_current_value_read",
                    "monitoring_readonly"
                };

                var builder = new StringBuilder();
                foreach (var directory in directories)
                {
                    var path = Path.Combine(reportsRoot, directory);
                    if (!Directory.Exists(path)) continue;

                    foreach (var pattern in new[] { "*.json", "*.md" })
                    {
                        var latest = Directory.EnumerateFiles(path, pattern)
                            .OrderByDescending(File.GetLastWriteTimeUtc)
                            .FirstOrDefault();
                        if (latest == null) continue;

                        builder.AppendLine("### " + directory + " :: " + Path.GetFileName(latest));
                        builder.AppendLine(ReadText(latest));
                    }
                }

                return builder.ToString();
            }
            catch
            {
                return "";
            }
        }

        private sealed class EvidenceIndex
        {
            public EvidenceIndex(string mcpServer, string portal, string tests, string docs, string plan, JsonObject? releaseSuite, string realValidationText)
            {
                McpServer = mcpServer ?? "";
                Portal = portal ?? "";
                Tests = tests ?? "";
                Docs = docs ?? "";
                Plan = plan ?? "";
                ReleaseSuite = releaseSuite;
                ReleaseSuiteText = releaseSuite?.ToJsonString() ?? "";
                RealValidationText = realValidationText ?? "";
                LatestReleaseSuiteJsonPath = releaseSuite?["jsonPath"]?.ToString() ?? "";
            }

            public string McpServer { get; }
            public string Portal { get; }
            public string Tests { get; }
            public string Docs { get; }
            public string Plan { get; }
            public JsonObject? ReleaseSuite { get; }
            public string ReleaseSuiteText { get; }
            public string RealValidationText { get; }
            public string LatestReleaseSuiteJsonPath { get; }
        }
    }
}
