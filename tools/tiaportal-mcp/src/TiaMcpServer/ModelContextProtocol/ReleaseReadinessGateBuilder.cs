using System;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Constructor de la compuerta de preparación comercial.
    /// Reúne la suite de validación sin conexión, el informe de diagnóstico, el manual de ejecución y el manifiesto de publicación en un informe de carencias entregable y auditable.
    /// </summary>
    public static class ReleaseReadinessGateBuilder
    {
        public static JsonObject Build(JsonObject suiteRoot, JsonObject diagnostics, JsonObject runbook, JsonObject manifest)
        {
            if (suiteRoot == null) throw new ArgumentNullException(nameof(suiteRoot));
            if (diagnostics == null) throw new ArgumentNullException(nameof(diagnostics));
            if (runbook == null) throw new ArgumentNullException(nameof(runbook));
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));

            var gates = new JsonArray
            {
                Gate("offline-release-suite", "La suite de publicación sin conexión debe superarse",
                    suiteRoot["ok"]?.GetValue<bool>() == true && diagnostics["suiteOk"]?.GetValue<bool>() == true,
                    "Primero hay que garantizar que la suite sin conexión, que no conecta con TIA ni modifica el proyecto, dé OK=true; es el punto mínimo de autocomprobación del paquete que se entrega."),
                Gate("no-failed-items", "El informe de diagnóstico no puede contener elementos fallidos",
                    (diagnostics["failedItems"] as JsonArray ?? new JsonArray()).Count == 0,
                    "Cualquier failedItems debe corregirse antes o documentarse expresamente como degradación; se prohíbe presentarlo como producto comercial completo con elementos fallidos."),
                Gate("online-monitoring-read-only", "Las funciones en línea solo permiten supervisión de solo lectura",
                    HasObservation(diagnostics, "online-safety", "pass"),
                    "La supervisión en línea de solo lectura es una línea roja de seguridad; no se pueden modificar objetos en línea mediante tablas de observación."),
                Gate("force-capability-disabled", "Se prohíben las funciones de Force/tabla de forzado",
                    SafetyRedlinesContain(diagnostics, "Force") && SafetyRedlinesContain(diagnostics, "forzado"),
                    "El paquete publicado no puede exponer, generar ni ejecutar funciones relacionadas con tablas de forzado."),
                Gate("hmi-plc-real-symbol-sync", "Los enlaces HMI deben sincronizarse con símbolos PLC reales",
                    !HasBlockingObservation(diagnostics, "hmi-plc-sync"),
                    "Todas las variables HMI, dinamizaciones de controles y destinos de eventos deben proceder de variables PLC o miembros de DB reales; no se pueden enlazar marcas M inventadas."),
                Gate("hmi-action-api-readback", "Las API de navegación/ventanas emergentes/eventos HMI deben descubrirse y leerse de vuelta en un proyecto temporal",
                    !HasBlockingObservation(diagnostics, "hmi-action-api-discovery"),
                    "Las API de eventos de WinCC Unified no pueden basarse solo en scripts supuestos; se necesitan pruebas de descubrimiento, aplicación, lectura posterior y SyntaxCheck en un proyecto temporal."),
                Gate("temporary-tia-project-proof", "Las funciones de escritura necesitan pruebas en un proyecto TIA temporal",
                    HasTemporaryProjectProof(suiteRoot, diagnostics, runbook),
                    "Antes de la entrega deben conservarse al menos pruebas de importación, lectura posterior, SyntaxCheck o diagnóstico de compilación en un proyecto TIA V21 temporal."),
                Gate("delivery-package-sync-controlled", "La sincronización del paquete de entrega requiere autorización explícita",
                    SafetyRedlinesContain(diagnostics, "paquete de entrega"),
                    "El código puede seguir optimizándose, pero sincronizarlo con la carpeta de entrega requiere un permiso explícito y volver a ejecutar la validación.")
            };

            var gaps = new JsonArray(gates
                .OfType<JsonObject>()
                .Where(x => x["passed"]?.GetValue<bool>() != true)
                .Select(x => new JsonObject
                {
                    ["id"] = x["id"]?.ToString() ?? "",
                    ["title"] = x["title"]?.ToString() ?? "",
                    ["requiredEvidence"] = x["requiredEvidence"]?.ToString() ?? "",
                    ["nextAction"] = BuildNextAction(x["id"]?.ToString() ?? "")
                })
                .ToArray());

            return new JsonObject
            {
                ["format"] = "tia-mcp-release-readiness-gate-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["offlineOnly"] = true,
                ["releaseReady"] = gaps.Count == 0 && manifest["releaseReady"]?.GetValue<bool>() == true,
                ["gateCount"] = gates.Count,
                ["passedGateCount"] = gates.OfType<JsonObject>().Count(x => x["passed"]?.GetValue<bool>() == true),
                ["failedGateCount"] = gaps.Count,
                ["gates"] = gates,
                ["gaps"] = gaps,
                ["safetyRedlines"] = diagnostics["safetyRedlines"]?.DeepClone() ?? new JsonArray(),
                ["ok"] = true
            };
        }

        public static string BuildMarkdown(JsonObject gateReport, string jsonPath)
        {
            var md = new StringBuilder();
            md.AppendLine("# Compuerta de preparación para publicación de TIA MCP");
            md.AppendLine();
            md.AppendLine("Generado: " + gateReport["timestamp"]);
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Resumen");
            md.AppendLine("- Listo para publicar: " + gateReport["releaseReady"]);
            md.AppendLine("- Compuertas: " + gateReport["gateCount"]);
            md.AppendLine("- Superadas: " + gateReport["passedGateCount"]);
            md.AppendLine("- Fallidas: " + gateReport["failedGateCount"]);
            md.AppendLine();
            md.AppendLine("## Compuertas");
            foreach (var node in gateReport["gates"] as JsonArray ?? new JsonArray())
            {
                if (node is not JsonObject gate) continue;
                md.AppendLine("- " + gate["id"] + ": " + (gate["passed"]?.GetValue<bool>() == true ? "SUPERADA" : "BLOQUEADA") + " - " + gate["title"]);
                md.AppendLine("  - pruebas: " + gate["requiredEvidence"]);
            }
            md.AppendLine();
            md.AppendLine("## Carencias");
            var gaps = gateReport["gaps"] as JsonArray ?? new JsonArray();
            if (gaps.Count == 0)
                md.AppendLine("- Ninguna.");
            foreach (var node in gaps)
            {
                if (node is not JsonObject gap) continue;
                md.AppendLine("- " + gap["id"] + ": " + gap["nextAction"]);
            }
            md.AppendLine();
            md.AppendLine("## Líneas rojas de seguridad");
            foreach (var redline in gateReport["safetyRedlines"] as JsonArray ?? new JsonArray())
            {
                md.AppendLine("- " + redline);
            }
            return md.ToString();
        }

        private static JsonObject Gate(string id, string title, bool passed, string requiredEvidence)
        {
            return new JsonObject
            {
                ["id"] = id,
                ["title"] = title,
                ["passed"] = passed,
                ["requiredEvidence"] = requiredEvidence
            };
        }

        private static bool HasObservation(JsonObject diagnostics, string id, string status)
        {
            return (diagnostics["observations"]?["items"] as JsonArray ?? new JsonArray())
                .OfType<JsonObject>()
                .Any(x => x["id"]?.ToString() == id && x["status"]?.ToString() == status);
        }

        private static bool HasBlockingObservation(JsonObject diagnostics, string id)
        {
            return (diagnostics["observations"]?["items"] as JsonArray ?? new JsonArray())
                .OfType<JsonObject>()
                .Any(x => x["id"]?.ToString() == id && x["blocking"]?.GetValue<bool>() == true);
        }

        private static bool SafetyRedlinesContain(JsonObject diagnostics, string text)
        {
            return (diagnostics["safetyRedlines"] as JsonArray ?? new JsonArray())
                .Any(x => (x?.ToString() ?? "").IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool HasTemporaryProjectProof(JsonObject suiteRoot, JsonObject diagnostics, JsonObject runbook)
        {
            var reportIndex = diagnostics["reportIndex"] as JsonArray ?? new JsonArray();
            var classicPreflightOk = reportIndex.OfType<JsonObject>().Any(x =>
                x["id"]?.ToString() == "classic-hmi-temporary-import-preflight" &&
                x["ok"]?.GetValue<bool>() == true);
            var suiteJson = suiteRoot.ToJsonString();
            var runbookJson = runbook.ToJsonString();
            return classicPreflightOk &&
                   (suiteJson.IndexOf("temporary", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    suiteJson.IndexOf("temporal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    runbookJson.IndexOf("temporary", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    runbookJson.IndexOf("temporal", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static string BuildNextAction(string id)
        {
            return id switch
            {
                "offline-release-suite" => "Vuelve a ejecutar la offline release suite y asegúrate de que dé OK=true antes de evaluar la entrega.",
                "no-failed-items" => "Corrige uno por uno los diagnostics.failedItems y, si es necesario, añade explicaciones de degradación y pruebas.",
                "online-monitoring-read-only" => "Vuelve a ejecutar la autoprueba de seguridad de supervisión en línea y confirma que no hay escritura de valores en línea, modificación de tablas de observación ni funciones de Force.",
                "force-capability-disabled" => "Completa la política de prohibición de Force/tablas de forzado y verifica en la autoprueba que no se exponen herramientas relacionadas.",
                "hmi-plc-real-symbol-sync" => "Proporciona a la plantilla HMI una asignación a variables PLC/miembros de DB reales y vuelve a ejecutar la comprobación previa de sincronización PLC-HMI.",
                "hmi-action-api-readback" => "Descubre las API de eventos de WinCC Unified en un proyecto TIA V21 temporal, léelas de vuelta tras aplicarlas y conserva las pruebas de SyntaxCheck.",
                "temporary-tia-project-proof" => "Ejecuta la importación, lectura posterior y diagnóstico de SyntaxCheck/compilación en un proyecto TIA temporal y guarda la ruta del informe.",
                "delivery-package-sync-controlled" => "Espera una autorización explícita antes de sincronizar el paquete de entrega y, tras sincronizarlo, vuelve a ejecutar la release suite.",
                _ => "Completa las pruebas que exige esta compuerta y vuelve a generar la readiness gate."
            };
        }
    }
}
