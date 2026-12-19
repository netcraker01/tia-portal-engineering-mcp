using System;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Genera un manifiesto de publicación legible por máquina con capacidades
    /// verificadas, rutas de informes, límites de seguridad y bloqueos pendientes.
    /// </summary>
    public static class ReleaseManifestBuilder
    {
        public static JsonObject Build(JsonObject suiteRoot, JsonObject diagnostics, JsonObject runbook)
        {
            if (suiteRoot == null) throw new ArgumentNullException(nameof(suiteRoot));
            if (diagnostics == null) throw new ArgumentNullException(nameof(diagnostics));
            if (runbook == null) throw new ArgumentNullException(nameof(runbook));

            var reportIndex = diagnostics["reportIndex"] as JsonArray ?? new JsonArray();
            var knownBlocks = runbook["currentKnownBlocks"] as JsonArray ?? new JsonArray();
            var suiteOk = suiteRoot["ok"]?.GetValue<bool>() == true;
            var noFailedItems = (diagnostics["failedItems"] as JsonArray ?? new JsonArray()).Count == 0;
            var hasKnownBlocks = knownBlocks.Count > 0;

            var manifest = new JsonObject
            {
                ["format"] = "tia-mcp-release-manifest-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["suiteOk"] = suiteOk,
                ["releaseReady"] = suiteOk && noFailedItems && !hasKnownBlocks,
                ["releaseReadinessReason"] = suiteOk && noFailedItems && !hasKnownBlocks
                    ? "Todas las comprobaciones de publicación son satisfactorias y no quedan señales de bloqueo conocidas."
                    : "Las comprobaciones sin conexión son utilizables, pero quedan señales de bloqueo conocidas; no declare que la publicación está lista hasta resolverlas y superar la validación en un proyecto TIA temporal.",
                ["workspaceRoot"] = suiteRoot["workspaceRoot"]?.ToString() ?? "",
                ["reports"] = new JsonObject
                {
                    ["main"] = suiteRoot["markdownPath"]?.ToString() ?? "",
                    ["mainJson"] = suiteRoot["jsonPath"]?.ToString() ?? "",
                    ["diagnostics"] = diagnostics["markdownPath"]?.ToString() ?? suiteRoot["diagnosticMarkdownPath"]?.ToString() ?? "",
                    ["diagnosticsJson"] = diagnostics["jsonPath"]?.ToString() ?? suiteRoot["diagnosticJsonPath"]?.ToString() ?? "",
                    ["runbook"] = runbook["markdownPath"]?.ToString() ?? suiteRoot["runbookMarkdownPath"]?.ToString() ?? "",
                    ["runbookJson"] = runbook["jsonPath"]?.ToString() ?? suiteRoot["runbookJsonPath"]?.ToString() ?? ""
                },
                ["verifiedCapabilities"] = new JsonArray(reportIndex
                    .OfType<JsonObject>()
                    .Where(x => x["ok"]?.GetValue<bool>() == true)
                    .Select(x => new JsonObject
                    {
                        ["id"] = x["id"]?.ToString() ?? "",
                        ["title"] = x["title"]?.ToString() ?? "",
                        ["summary"] = x["summary"]?.ToString() ?? "",
                        ["report"] = x["markdownPath"]?.ToString() ?? ""
                    })
                    .ToArray()),
                ["knownBlocks"] = knownBlocks.DeepClone(),
                ["safetyRedlines"] = diagnostics["safetyRedlines"]?.DeepClone() ?? new JsonArray(),
                ["requiredBeforeDeliveryPackageSync"] = new JsonArray
                {
                    "Ejecute la suite de publicación sin conexión y mantenga OK=true.",
                    "Revise el diagnóstico y el manual operativo.",
                    "Resuelva o documente explícitamente todos los bloqueos conocidos.",
                    "Para los flujos de escritura, verifique la importación, lectura posterior, SyntaxCheck y diagnósticos de compilación en un proyecto TIA V21 temporal.",
                    "Solo entonces sincronice el contenido modificado con el paquete de entrega, si se autoriza expresamente."
                },
                ["quickStartCommands"] = runbook["quickStartCommands"]?.DeepClone() ?? new JsonArray(),
                ["ok"] = true
            };

            manifest["releaseReadinessGate"] = ReleaseReadinessGateBuilder.Build(suiteRoot, diagnostics, runbook, manifest);
            return manifest;
        }

        public static string BuildMarkdown(JsonObject manifest, string jsonPath)
        {
            var md = new StringBuilder();
            md.AppendLine("# Manifiesto de publicación de TIA MCP");
            md.AppendLine();
            md.AppendLine("Generado: " + manifest["timestamp"]);
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Preparación");
            md.AppendLine("- Suite correcta: " + manifest["suiteOk"]);
            md.AppendLine("- Publicación lista: " + manifest["releaseReady"]);
            md.AppendLine("- Motivo: " + manifest["releaseReadinessReason"]);
            if (manifest["releaseReadinessGate"] is JsonObject gate)
            {
                md.AppendLine("- Comprobaciones de preparación fallidas: " + gate["failedGateCount"]);
            }
            md.AppendLine();
            md.AppendLine("## Informes");
            var reports = manifest["reports"] as JsonObject ?? new JsonObject();
            md.AppendLine("- Principal: " + reports["main"]);
            md.AppendLine("- Diagnóstico: " + reports["diagnostics"]);
            md.AppendLine("- Manual operativo: " + reports["runbook"]);
            md.AppendLine();
            md.AppendLine("## Capacidades verificadas");
            foreach (var node in manifest["verifiedCapabilities"] as JsonArray ?? new JsonArray())
            {
                if (node is not JsonObject item) continue;
                md.AppendLine("- " + item["id"] + ": " + item["summary"]);
            }
            md.AppendLine();
            md.AppendLine("## Bloqueos conocidos");
            var blocks = manifest["knownBlocks"] as JsonArray ?? new JsonArray();
            if (blocks.Count == 0)
                md.AppendLine("- Ninguno.");
            foreach (var node in blocks)
            {
                if (node is not JsonObject block) continue;
                md.AppendLine("- " + block["id"] + ": " + block["status"] + " - " + block["detail"]);
            }
            md.AppendLine();
            md.AppendLine("## Carencias para la publicación");
            var gaps = manifest["releaseReadinessGate"]?["gaps"] as JsonArray ?? new JsonArray();
            if (gaps.Count == 0)
                md.AppendLine("- Ninguna.");
            foreach (var node in gaps)
            {
                if (node is not JsonObject gap) continue;
                md.AppendLine("- " + gap["id"] + ": " + gap["nextAction"]);
            }
            md.AppendLine();
            md.AppendLine("## Antes de sincronizar el paquete de entrega");
            foreach (var item in manifest["requiredBeforeDeliveryPackageSync"] as JsonArray ?? new JsonArray())
            {
                md.AppendLine("- " + item);
            }
            return md.ToString();
        }
    }
}
