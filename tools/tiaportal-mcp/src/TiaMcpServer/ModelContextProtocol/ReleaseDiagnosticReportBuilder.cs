using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Constructor del informe de diagnóstico de publicación.
    /// Resume el JSON de la validación global sin conexión en un índice de informes útil para la entrega, la resolución de problemas y la aceptación comercial.
    /// </summary>
    public static class ReleaseDiagnosticReportBuilder
    {
        public static JsonObject Build(JsonObject suiteRoot)
        {
            if (suiteRoot == null) throw new ArgumentNullException(nameof(suiteRoot));

            var items = suiteRoot["items"] as JsonArray ?? new JsonArray();
            var reportIndex = BuildReportIndex(items);
            var failedItems = new JsonArray(reportIndex
                .OfType<JsonObject>()
                .Where(x => x["ok"]?.GetValue<bool>() != true)
                .Select(x => x.DeepClone())
                .ToArray());
            var observations = BuildObservations(suiteRoot);
            var collectedSignals = new JsonArray();
            CollectSignals(suiteRoot, "$", collectedSignals, 80);

            return new JsonObject
            {
                ["format"] = "tia-mcp-release-diagnostic-report-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["offlineOnly"] = suiteRoot["offlineOnly"]?.GetValue<bool>() == true,
                ["suiteOk"] = suiteRoot["ok"]?.GetValue<bool>() == true,
                ["suiteDirectory"] = suiteRoot["suiteDirectory"]?.ToString() ?? "",
                ["summary"] = new JsonObject
                {
                    ["itemCount"] = reportIndex.Count,
                    ["passedItemCount"] = reportIndex.OfType<JsonObject>().Count(x => x["ok"]?.GetValue<bool>() == true),
                    ["failedItemCount"] = failedItems.Count,
                    ["blockingSignalCount"] = observations["blockingSignalCount"]?.GetValue<int>() ?? 0,
                    ["collectedSignalCount"] = collectedSignals.Count
                },
                ["safetyRedlines"] = new JsonArray
                {
                    "La supervisión en línea solo puede leer el estado actual; se prohíbe modificar objetos en línea mediante tablas de observación.",
                    "No se exponen, generan ni ejecutan funciones relacionadas con tablas de forzado/Force.",
                    "Los enlaces HMI deben proceder de variables PLC o miembros de DB reales; se prohíbe enlazar marcas M inventadas.",
                    "Las escrituras de alto riesgo deben pasar validación de rango, confirmación del operador, comprobación de permisos, SyntaxCheck y lectura posterior.",
                    "El paquete de entrega no se modifica automáticamente sin un permiso explícito."
                },
                ["reportIndex"] = reportIndex,
                ["failedItems"] = failedItems,
                ["observations"] = observations,
                ["collectedSignals"] = collectedSignals,
                ["recommendedNextActions"] = BuildRecommendedNextActions(suiteRoot, failedItems, observations),
                ["ok"] = true
            };
        }

        public static string BuildMarkdown(JsonObject diagnostics, string jsonPath)
        {
            var md = new StringBuilder();
            md.AppendLine("# Diagnóstico de publicación de TIA MCP");
            md.AppendLine();
            md.AppendLine("Generado: " + diagnostics["timestamp"]);
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Resumen");
            var summary = diagnostics["summary"] as JsonObject ?? new JsonObject();
            md.AppendLine("- Suite correcta: " + diagnostics["suiteOk"]);
            md.AppendLine("- Elementos: " + summary["itemCount"]);
            md.AppendLine("- Superados: " + summary["passedItemCount"]);
            md.AppendLine("- Fallidos: " + summary["failedItemCount"]);
            md.AppendLine("- Señales bloqueantes: " + summary["blockingSignalCount"]);
            md.AppendLine("- Directorio de la suite: " + diagnostics["suiteDirectory"]);
            md.AppendLine();

            md.AppendLine("## Líneas rojas de seguridad");
            foreach (var redline in diagnostics["safetyRedlines"] as JsonArray ?? new JsonArray())
            {
                md.AppendLine("- " + redline);
            }
            md.AppendLine();

            md.AppendLine("## Índice de informes");
            foreach (var node in diagnostics["reportIndex"] as JsonArray ?? new JsonArray())
            {
                if (node is not JsonObject item) continue;
                md.AppendLine("- " + item["id"] + ": " + (item["ok"]?.GetValue<bool>() == true ? "SUPERADO" : "FALLIDO") + " (" + item["summary"] + ")");
                if (!string.IsNullOrWhiteSpace(item["markdownPath"]?.ToString()))
                    md.AppendLine("  - informe: " + item["markdownPath"]);
            }
            md.AppendLine();

            md.AppendLine("## Observaciones");
            foreach (var node in diagnostics["observations"]?["items"] as JsonArray ?? new JsonArray())
            {
                if (node is not JsonObject item) continue;
                md.AppendLine("- " + item["id"] + ": " + item["status"] + " - " + item["detail"]);
            }
            md.AppendLine();

            md.AppendLine("## Próximas acciones");
            foreach (var action in diagnostics["recommendedNextActions"] as JsonArray ?? new JsonArray())
            {
                md.AppendLine("- " + action);
            }
            return md.ToString();
        }

        private static JsonArray BuildReportIndex(JsonArray items)
        {
            return new JsonArray(items
                .OfType<JsonObject>()
                .Select(item => new JsonObject
                {
                    ["id"] = item["id"]?.ToString() ?? "",
                    ["title"] = item["title"]?.ToString() ?? "",
                    ["ok"] = item["ok"]?.GetValue<bool>() == true,
                    ["summary"] = item["summary"]?.ToString() ?? "",
                    ["markdownPath"] = item["markdownPath"]?.ToString() ?? "",
                    ["jsonPath"] = item["jsonPath"]?.ToString() ?? ""
                })
                .ToArray());
        }

        private static JsonObject BuildObservations(JsonObject root)
        {
            var items = new JsonArray();
            var blocking = 0;

            void Add(string id, string status, string detail, bool isBlocking)
            {
                if (isBlocking) blocking++;
                items.Add(new JsonObject
                {
                    ["id"] = id,
                    ["status"] = status,
                    ["detail"] = detail,
                    ["blocking"] = isBlocking
                });
            }

            var hmiAction = root["hmiAction"] as JsonObject ?? new JsonObject();
            var applyBlocked = ToInt(hmiAction["applyBlockedCount"]);
            var apiDiscovery = ToInt(hmiAction["apiDiscoveryRequiredCount"]);
            var safeCandidates = ToInt(hmiAction["safeDeterministicApplyCandidateCount"]);
            Add("hmi-action-apply-blocks", applyBlocked > 0 ? "blocked-by-design" : "clear", "applyBlockedCount=" + applyBlocked, false);
            Add("hmi-action-api-discovery", apiDiscovery > 0 ? "needs-api-discovery" : "clear", "apiDiscoveryRequiredCount=" + apiDiscovery, apiDiscovery > 0);
            Add("hmi-action-safe-candidates", safeCandidates > 0 ? "ready" : "none", "safeDeterministicApplyCandidateCount=" + safeCandidates, false);

            var hmiPlcSync = root["hmiTemplatePlcSyncPrecheck"] as JsonObject ?? new JsonObject();
            var blockedTemplates = ToInt(hmiPlcSync["blockedTemplateCount"]);
            var readyTemplates = ToInt(hmiPlcSync["readyTemplateCount"]);
            Add("hmi-plc-sync", blockedTemplates > 0 ? "blocked" : "ready", "readyTemplateCount=" + readyTemplates + ", blockedTemplateCount=" + blockedTemplates, blockedTemplates > 0);

            var onlineSafety = root["onlineSafety"] as JsonObject ?? new JsonObject();
            Add("online-safety", onlineSafety["ok"]?.GetValue<bool>() == true ? "pass" : "fail", "checkedTools=" + onlineSafety["checkedTools"], onlineSafety["ok"]?.GetValue<bool>() != true);

            return new JsonObject
            {
                ["blockingSignalCount"] = blocking,
                ["items"] = items
            };
        }

        private static JsonArray BuildRecommendedNextActions(JsonObject suiteRoot, JsonArray failedItems, JsonObject observations)
        {
            var result = new JsonArray();
            if (failedItems.Count > 0)
            {
                result.Add("Primero resuelve los elementos fallidos de failedItems; se prohíbe usar una suite global fallida como versión publicable.");
            }
            if ((observations["items"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Any(x => x["id"]?.ToString() == "hmi-plc-sync" && x["blocking"]?.GetValue<bool>() == true))
            {
                result.Add("Completa la asignación explícita de la plantilla HMI a variables PLC/miembros de DB reales y vuelve a ejecutar la comprobación previa de sincronización PLC.");
            }
            if ((observations["items"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Any(x => x["id"]?.ToString() == "hmi-action-api-discovery" && x["blocking"]?.GetValue<bool>() == true))
            {
                result.Add("Descubre y lee de vuelta las API de eventos de navegación/ventanas emergentes de WinCC Unified en un proyecto TIA V21 temporal y después levanta el bloqueo de las recetas relacionadas.");
            }
            if (failedItems.Count == 0)
            {
                result.Add("La suite de publicación sin conexión se ha superado; en la siguiente fase debe verificarse la importación, lectura posterior y diagnóstico de SyntaxCheck/compilación en un proyecto TIA temporal.");
            }
            result.Add("Mantén la línea roja de supervisión en línea de solo lectura; cualquier función que escriba en el PLC debe pasar por la doble compuerta y el registro de auditoría.");
            return result;
        }

        private static void CollectSignals(JsonNode? node, string path, JsonArray output, int limit)
        {
            if (node == null || output.Count >= limit) return;
            if (node is JsonObject obj)
            {
                foreach (var kv in obj)
                {
                    if (output.Count >= limit) return;
                    var childPath = path + "." + kv.Key;
                    if (IsSignalKey(kv.Key) && kv.Value is JsonArray arr && arr.Count > 0)
                    {
                        output.Add(new JsonObject
                        {
                            ["path"] = childPath,
                            ["kind"] = kv.Key,
                            ["count"] = arr.Count,
                            ["preview"] = PreviewArray(arr, 5)
                        });
                    }
                    else if (IsSignalKey(kv.Key) && kv.Value != null && !string.IsNullOrWhiteSpace(kv.Value.ToString()))
                    {
                        output.Add(new JsonObject
                        {
                            ["path"] = childPath,
                            ["kind"] = kv.Key,
                            ["count"] = 1,
                            ["preview"] = kv.Value.ToString()
                        });
                    }
                    CollectSignals(kv.Value, childPath, output, limit);
                }
            }
            else if (node is JsonArray arr)
            {
                for (var i = 0; i < arr.Count && output.Count < limit; i++)
                    CollectSignals(arr[i], path + "[" + i + "]", output, limit);
            }
        }

        private static bool IsSignalKey(string key)
        {
            var k = key ?? "";
            return k.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0
                   || k.IndexOf("warning", StringComparison.OrdinalIgnoreCase) >= 0
                   || k.IndexOf("missing", StringComparison.OrdinalIgnoreCase) >= 0
                   || k.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0
                   || k.IndexOf("blocked", StringComparison.OrdinalIgnoreCase) >= 0
                   || k.IndexOf("mismatch", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static JsonArray PreviewArray(JsonArray arr, int max)
        {
            return new JsonArray(arr.Take(max).Select(x => x?.DeepClone()).ToArray());
        }

        private static int ToInt(JsonNode? node)
        {
            if (node == null) return 0;
            if (int.TryParse(node.ToString(), out var value)) return value;
            return 0;
        }
    }
}
