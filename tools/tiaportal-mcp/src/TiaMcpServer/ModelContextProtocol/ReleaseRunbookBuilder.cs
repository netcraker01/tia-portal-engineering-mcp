using System;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Generador del manual operativo de publicación.
    /// Explica a quien recibe el proyecto o paquete por primera vez qué ejecutar,
    /// cómo interpretar los informes y qué límites de seguridad debe respetar.
    /// </summary>
    public static class ReleaseRunbookBuilder
    {
        public static JsonObject Build(JsonObject suiteRoot, JsonObject diagnostics)
        {
            if (suiteRoot == null) throw new ArgumentNullException(nameof(suiteRoot));
            if (diagnostics == null) throw new ArgumentNullException(nameof(diagnostics));

            var workspaceRoot = suiteRoot["workspaceRoot"]?.ToString() ?? "";
            var mainReport = suiteRoot["markdownPath"]?.ToString() ?? "";
            var reportDirectory = "";
            if (!string.IsNullOrWhiteSpace(mainReport))
            {
                reportDirectory = System.IO.Path.GetDirectoryName(mainReport) ?? "";
            }
            if (string.IsNullOrWhiteSpace(reportDirectory))
            {
                reportDirectory = suiteRoot["suiteDirectory"]?.ToString() ?? "";
            }
            var nextActions = diagnostics["recommendedNextActions"] as JsonArray ?? new JsonArray();
            var observations = diagnostics["observations"]?["items"] as JsonArray ?? new JsonArray();

            return new JsonObject
            {
                ["format"] = "tia-mcp-release-runbook-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["workspaceRoot"] = workspaceRoot,
                ["suiteOk"] = suiteRoot["ok"]?.GetValue<bool>() == true,
                ["mainReport"] = mainReport,
                ["diagnosticReport"] = suiteRoot["diagnosticMarkdownPath"]?.ToString() ?? diagnostics["markdownPath"]?.ToString() ?? "",
                ["reportDirectory"] = reportDirectory,
                ["quickStartCommands"] = new JsonArray
                {
                    "dotnet build \"" + workspaceRoot + "\\tools\\tiaportal-mcp\\TiaMcpServer.sln\" -c Release",
                    "dotnet run --project \"" + workspaceRoot + "\\tools\\tiaportal-mcp\\src\\TiaMcpServer\\TiaMcpServer.csproj\" -c Release -- --tia-major-version 21 --run-offline-release-suite --offline-release-suite-report-directory \"" + workspaceRoot + "\\reports\\offline_release_suite\"",
                    "dotnet run --project \"" + workspaceRoot + "\\tools\\tiaportal-mcp\\src\\TiaMcpServer\\TiaMcpServer.csproj\" -c Release -- --tia-major-version 21 --run-online-monitoring-safety-self-test"
                },
                ["handoffChecklist"] = new JsonArray
                {
                    "Compruebe que D:\\app\\TIA21\\Portal V21\\PublicAPI\\V21\\net48 esté disponible.",
                    "Compruebe que el usuario actual de Windows pertenezca al grupo Siemens TIA Openness.",
                    "Ejecute primero la suite de publicación sin conexión y revise después el diagnóstico y el manual operativo.",
                    "Antes de escribir en un proyecto real, verifique la importación, la lectura posterior y los diagnósticos de SyntaxCheck/compilación en un proyecto TIA temporal.",
                    "Actualice el paquete de entrega únicamente cuando se autorice expresamente."
                },
                ["safetyRedlines"] = diagnostics["safetyRedlines"]?.DeepClone() ?? new JsonArray(),
                ["currentKnownBlocks"] = new JsonArray(observations
                    .OfType<JsonObject>()
                    .Where(x => x["blocking"]?.GetValue<bool>() == true)
                    .Select(x => new JsonObject
                    {
                        ["id"] = x["id"]?.ToString() ?? "",
                        ["status"] = x["status"]?.ToString() ?? "",
                        ["detail"] = x["detail"]?.ToString() ?? ""
                    })
                    .ToArray()),
                ["nextActions"] = nextActions.DeepClone(),
                ["ok"] = true
            };
        }

        public static string BuildMarkdown(JsonObject runbook, string jsonPath)
        {
            var md = new StringBuilder();
            md.AppendLine("# Manual operativo de publicación de TIA MCP");
            md.AppendLine();
            md.AppendLine("Generado: " + runbook["timestamp"]);
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Propósito");
            md.AppendLine("Este manual está dirigido a quien recibe el paquete por primera vez, ya sea un agente o un ingeniero. Explica los puntos de entrada verificados, los límites de seguridad y los bloqueos conocidos actuales sin requerir el contexto de conversaciones anteriores.");
            md.AppendLine();
            md.AppendLine("## Primeros pasos");
            md.AppendLine("- Espacio de trabajo: " + runbook["workspaceRoot"]);
            md.AppendLine("- Informe principal: " + runbook["mainReport"]);
            md.AppendLine("- Informe de diagnóstico: " + runbook["diagnosticReport"]);
            md.AppendLine("- Suite correcta: " + runbook["suiteOk"]);
            md.AppendLine();
            md.AppendLine("## Comandos rápidos");
            foreach (var command in runbook["quickStartCommands"] as JsonArray ?? new JsonArray())
            {
                md.AppendLine("```powershell");
                md.AppendLine(command?.ToString() ?? "");
                md.AppendLine("```");
            }
            md.AppendLine();
            md.AppendLine("## Lista de comprobación de la entrega");
            foreach (var item in runbook["handoffChecklist"] as JsonArray ?? new JsonArray())
            {
                md.AppendLine("- " + item);
            }
            md.AppendLine();
            md.AppendLine("## Límites de seguridad");
            foreach (var item in runbook["safetyRedlines"] as JsonArray ?? new JsonArray())
            {
                md.AppendLine("- " + item);
            }
            md.AppendLine();
            md.AppendLine("## Bloqueos conocidos actuales");
            var blocks = runbook["currentKnownBlocks"] as JsonArray ?? new JsonArray();
            if (blocks.Count == 0)
            {
                md.AppendLine("- No hay señales de bloqueo en el último informe de diagnóstico.");
            }
            foreach (var node in blocks)
            {
                if (node is not JsonObject block) continue;
                md.AppendLine("- " + block["id"] + ": " + block["status"] + " - " + block["detail"]);
            }
            md.AppendLine();
            md.AppendLine("## Próximas acciones");
            foreach (var item in runbook["nextActions"] as JsonArray ?? new JsonArray())
            {
                md.AppendLine("- " + item);
            }
            return md.ToString();
        }
    }
}
