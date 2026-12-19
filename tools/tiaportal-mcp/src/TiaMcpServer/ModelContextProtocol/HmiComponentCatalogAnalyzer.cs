using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TiaMcpServer.ModelContextProtocol
{
    public static class HmiComponentCatalogAnalyzer
    {
        private static readonly (string Id, string Title, string[] Needles)[] ComponentRules =
        {
            ("layout", "Estructura de diseño", new[] { "Screenlayout", "Header", "Navigation", "SubNavigation", "ThirdNavigation" }),
            ("dashboard", "Paneles y vista general", new[] { "Dashboard", "Overview", "Tile", "Value Overview", "ListView" }),
            ("popup", "Ventanas emergentes y paneles de opciones", new[] { "Popup", "OptionPanel", "Option Panel", "Alerts", "Parameter Settings" }),
            ("notification", "Notificaciones y alarmas", new[] { "Notification", "Alarm", "Warning", "Error", "Alerts" }),
            ("command", "Paneles de comandos y funciones", new[] { "Function Panel", "Functions", "Command", "Button" }),
            ("wizard", "Pasos del asistente", new[] { "Wizard", "Progress", "Steps" }),
            ("value-input", "Entrada e incremento de valores", new[] { "ValueStepper", "IO", "Parameter", "Setting" }),
            ("chart", "Gráficos y tendencias", new[] { "PieChart", "Trend", "Chart" }),
            ("status-graphic", "Gráficos de estado", new[] { "Graphics", "NoError", "Error", "Ok", "NotOk", "Status" }),
            ("machine-module", "Módulos de equipo", new[] { "Machine_Modules", "Module", "Motor", "Drive" })
        };

        private static readonly (string Id, string Title, string[] Needles, string SafePolicy)[] EventRules =
        {
            ("navigate", "Navegación entre pantallas", new[] { "Navigation", "Navigate", "Screen" }, "Solo cambia de pantalla; no escribe en el PLC."),
            ("open-popup", "Abrir ventana emergente", new[] { "Popup", "OptionPanel", "Open" }, "Solo abre una ventana o panel de parámetros; la escritura requiere un botón de confirmación."),
            ("close-popup", "Cerrar ventana emergente", new[] { "Close", "Cancel", "Back" }, "Cerrar la ventana no escribe en el PLC."),
            ("set-bit", "Activar comando momentáneo", new[] { "SetBitInTag", "Cmd_", "Start", "Stop", "Reset" }, "Solo se permite enlazar variables de comando PLC verificadas; no se deben inventar puntos M."),
            ("set-value", "Escritura de parámetros", new[] { "ValueStepper", "Parameter", "SetValue", "Write" }, "En línea debe haber permisos, límites, confirmación y notificación de errores."),
            ("wizard-step", "Paso anterior o siguiente del asistente", new[] { "Wizard", "Next", "Previous", "Step" }, "Los eventos solo cambian el estado interno del HMI; la escritura final requiere confirmación centralizada."),
            ("acknowledge", "Confirmación de alarmas", new[] { "Alarm", "Acknowledge", "Notification_OK" }, "Usar el servicio de alarmas WinCC, sin modificar directamente bits de alarma PLC.")
        };

        public static JsonObject Analyze(string globalLibraryProbeJsonPath, string templateDirectory)
        {
            var root = new JsonObject
            {
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["globalLibraryProbeJsonPath"] = globalLibraryProbeJsonPath,
                ["templateDirectory"] = templateDirectory,
                ["safetyPolicy"] = new JsonObject
                {
                    ["mode"] = "Análisis sin conexión: solo lee informes de sondeo de bibliotecas globales y plantillas HMI locales.",
                    ["tia"] = "No conecta con TIA Portal, no abre proyectos ni importa objetos de bibliotecas globales.",
                    ["write"] = "No modifica proyectos de referencia, bibliotecas globales, tablas de observación o forzado ni paquetes de entrega.",
                    ["binding"] = "Los enlaces de controles HMI deben verificarse frente a variables PLC, miembros DB o variables internas HMI; no se permiten enlaces inventados a puntos M."
                }
            };

            var libraryPaths = LoadLibraryPaths(globalLibraryProbeJsonPath);
            var templateFacts = LoadTemplateFacts(templateDirectory);
            var componentCatalog = BuildComponentCatalog(libraryPaths, templateFacts);
            var eventCatalog = BuildEventCatalog(libraryPaths, templateFacts);

            root["libraryPathCount"] = libraryPaths.Count;
            root["templateCount"] = templateFacts.Count;
            root["componentCatalog"] = componentCatalog;
            root["eventCatalog"] = eventCatalog;
            root["templateCoverage"] = BuildTemplateCoverage(componentCatalog, eventCatalog, templateFacts);
            root["recommendedScreenBlueprint"] = BuildRecommendedBlueprint();
            root["nextImplementationSteps"] = BuildNextSteps(componentCatalog, eventCatalog);
            root["ok"] = File.Exists(globalLibraryProbeJsonPath) && Directory.Exists(templateDirectory) && libraryPaths.Count > 0 && templateFacts.Count > 0;

            return root;
        }

        public static string BuildMarkdown(JsonObject root, string jsonPath)
        {
            var md = new StringBuilder();
            md.AppendLine("# Catálogo de componentes HMI");
            md.AppendLine();
            md.AppendLine("Generado: " + root["timestamp"]);
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Seguridad");
            md.AppendLine("- Análisis sin conexión: no conecta con TIA, no escribe en proyectos de referencia ni sincroniza paquetes de entrega.");
            md.AppendLine("- Todos los enlaces de controles HMI deben verificarse frente a variables PLC, miembros DB o variables internas HMI explícitas.");
            md.AppendLine("- La supervisión en línea es de solo lectura; las tablas de forzado y las modificaciones en línea siguen prohibidas.");
            md.AppendLine();

            md.AppendLine("## Catálogo de componentes");
            if (root["componentCatalog"] is JsonArray components)
            {
                foreach (var node in components.OfType<JsonObject>())
                {
                    md.AppendLine("- " + node["title"] + ": libraryHits=" + node["libraryHitCount"] + ", templateHits=" + node["templateHitCount"] + ", status=" + node["status"]);
                    var samples = node["sampleLibraryPaths"] as JsonArray ?? new JsonArray();
                    foreach (var sample in samples.Take(3))
                    {
                        md.AppendLine("  - " + sample);
                    }
                }
            }
            md.AppendLine();

            md.AppendLine("## Catálogo de eventos");
            if (root["eventCatalog"] is JsonArray events)
            {
                foreach (var node in events.OfType<JsonObject>())
                {
                    md.AppendLine("- " + node["title"] + ": libraryHints=" + node["libraryHintCount"] + ", templateActions=" + node["templateActionCount"]);
                    md.AppendLine("  - safety: " + node["safePolicy"]);
                }
            }
            md.AppendLine();

            md.AppendLine("## Cobertura de plantillas");
            if (root["templateCoverage"] is JsonArray coverage)
            {
                foreach (var node in coverage.OfType<JsonObject>())
                {
                    md.AppendLine("- " + node["templateName"] + ": " + node["summary"]);
                }
            }
            md.AppendLine();

            md.AppendLine("## Diseño recomendado de pantalla");
            if (root["recommendedScreenBlueprint"] is JsonArray blueprint)
            {
                foreach (var node in blueprint.OfType<JsonObject>())
                {
                    md.AppendLine("- " + node["area"] + ": " + node["components"] + " - " + node["purpose"]);
                }
            }
            md.AppendLine();

            md.AppendLine("## Próximos pasos de implementación");
            if (root["nextImplementationSteps"] is JsonArray steps)
            {
                foreach (var step in steps)
                {
                    md.AppendLine("- " + step);
                }
            }

            return md.ToString();
        }

        public static void WriteReports(JsonObject root, string reportDir)
        {
            Directory.CreateDirectory(reportDir);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var jsonPath = Path.Combine(reportDir, "hmi_component_catalog_" + stamp + ".json");
            var mdPath = Path.Combine(reportDir, "hmi_component_catalog_" + stamp + ".md");
            File.WriteAllText(jsonPath, root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), Encoding.UTF8);
            File.WriteAllText(mdPath, BuildMarkdown(root, jsonPath), Encoding.UTF8);
        }

        private static List<string> LoadLibraryPaths(string path)
        {
            var paths = new List<string>();
            if (!File.Exists(path)) return paths;

            var json = JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject;
            var probe = json?["probe"] as JsonObject;
            foreach (var key in new[] { "masterCopies", "libraryTypes" })
            {
                if (probe?[key] is not JsonArray arr) continue;
                paths.AddRange(arr.Select(x => x?.ToString() ?? "").Where(x => !string.IsNullOrWhiteSpace(x)));
            }

            return paths.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static List<TemplateFact> LoadTemplateFacts(string templateDirectory)
        {
            var facts = new List<TemplateFact>();
            if (!Directory.Exists(templateDirectory)) return facts;

            foreach (var file in Directory.EnumerateFiles(templateDirectory, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var json = JsonNode.Parse(File.ReadAllText(file, Encoding.UTF8)) as JsonObject;
                    if (json == null) continue;

                    var fact = new TemplateFact
                    {
                        File = file,
                        TemplateName = json["TemplateName"]?.ToString() ?? Path.GetFileNameWithoutExtension(file),
                        Purpose = json["Purpose"]?.ToString() ?? ""
                    };

                    if (json["Components"] is JsonArray components)
                    {
                        fact.Components.AddRange(components.OfType<JsonObject>().Select(x => x["Kind"]?.ToString() ?? x["Name"]?.ToString() ?? "").Where(x => !string.IsNullOrWhiteSpace(x)));
                    }

                    if (json["Items"] is JsonArray items)
                    {
                        foreach (var itemNode in items.OfType<JsonObject>())
                        {
                            fact.ItemTypes.Add(itemNode["Type"]?.ToString() ?? "");
                            fact.ItemNames.Add(itemNode["Name"]?.ToString() ?? "");
                            if (itemNode["Actions"] is JsonArray actions)
                            {
                                foreach (var action in actions.OfType<JsonObject>())
                                {
                                    fact.Events.Add(action["Event"]?.ToString() ?? "");
                                    fact.Scripts.Add(action["Script"]?.ToString() ?? "");
                                }
                            }
                        }
                    }

                    if (json["Events"] is JsonArray events)
                    {
                        fact.Events.AddRange(events.OfType<JsonObject>().Select(x => x["Event"]?.ToString() ?? x["Kind"]?.ToString() ?? "").Where(x => !string.IsNullOrWhiteSpace(x)));
                    }

                    facts.Add(fact);
                }
                catch (Exception ex)
                {
                    facts.Add(new TemplateFact
                    {
                        File = file,
                        TemplateName = Path.GetFileNameWithoutExtension(file),
                        Purpose = "Parse error: " + ex.Message
                    });
                }
            }

            return facts;
        }

        private static JsonArray BuildComponentCatalog(List<string> libraryPaths, List<TemplateFact> templateFacts)
        {
            var result = new JsonArray();
            foreach (var rule in ComponentRules)
            {
                var libraryHits = libraryPaths.Where(path => ContainsAny(path, rule.Needles)).ToList();
                var templateHits = templateFacts.Where(t => t.ContainsAny(rule.Needles)).Select(t => t.TemplateName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                result.Add(new JsonObject
                {
                    ["id"] = rule.Id,
                    ["title"] = rule.Title,
                    ["libraryHitCount"] = libraryHits.Count,
                    ["templateHitCount"] = templateHits.Count,
                    ["status"] = templateHits.Count > 0 ? "covered-by-current-templates" : libraryHits.Count > 0 ? "candidate-from-global-library" : "not-found",
                    ["sampleLibraryPaths"] = new JsonArray(libraryHits.Take(8).Select(x => JsonValue.Create(x)).ToArray()),
                    ["coveredTemplates"] = new JsonArray(templateHits.Select(x => JsonValue.Create(x)).ToArray())
                });
            }

            return result;
        }

        private static JsonArray BuildEventCatalog(List<string> libraryPaths, List<TemplateFact> templateFacts)
        {
            var result = new JsonArray();
            foreach (var rule in EventRules)
            {
                var libraryHits = libraryPaths.Where(path => ContainsAny(path, rule.Needles)).ToList();
                var templateActionCount = templateFacts.Sum(t => t.CountEventHints(rule.Needles));
                result.Add(new JsonObject
                {
                    ["id"] = rule.Id,
                    ["title"] = rule.Title,
                    ["libraryHintCount"] = libraryHits.Count,
                    ["templateActionCount"] = templateActionCount,
                    ["safePolicy"] = rule.SafePolicy,
                    ["sampleLibraryPaths"] = new JsonArray(libraryHits.Take(6).Select(x => JsonValue.Create(x)).ToArray())
                });
            }

            return result;
        }

        private static JsonArray BuildTemplateCoverage(JsonArray componentCatalog, JsonArray eventCatalog, List<TemplateFact> templateFacts)
        {
            var result = new JsonArray();
            var componentNames = ComponentRules.Select(x => x.Title).ToArray();
            var eventNames = EventRules.Select(x => x.Title).ToArray();
            foreach (var fact in templateFacts)
            {
                var coveredComponents = ComponentRules.Where(rule => fact.ContainsAny(rule.Needles)).Select(rule => rule.Title).ToList();
                var coveredEvents = EventRules.Where(rule => fact.CountEventHints(rule.Needles) > 0).Select(rule => rule.Title).ToList();
                var missingComponents = componentNames.Except(coveredComponents).Take(5).ToList();
                var missingEvents = eventNames.Except(coveredEvents).Take(4).ToList();
                result.Add(new JsonObject
                {
                    ["templateName"] = fact.TemplateName,
                    ["file"] = fact.File,
                    ["coveredComponents"] = new JsonArray(coveredComponents.Select(x => JsonValue.Create(x)).ToArray()),
                    ["coveredEvents"] = new JsonArray(coveredEvents.Select(x => JsonValue.Create(x)).ToArray()),
                    ["recommendedComponentGaps"] = new JsonArray(missingComponents.Select(x => JsonValue.Create(x)).ToArray()),
                    ["recommendedEventGaps"] = new JsonArray(missingEvents.Select(x => JsonValue.Create(x)).ToArray()),
                    ["summary"] = $"components={coveredComponents.Count}, events={coveredEvents.Count}, recommendedGaps={missingComponents.Count + missingEvents.Count}"
                });
            }

            return result;
        }

        private static JsonArray BuildRecommendedBlueprint()
        {
            return new JsonArray
            {
                new JsonObject { ["area"] = "Barra superior", ["components"] = "Header + indicador de estado + usuario/hora actuales", ["purpose"] = "Ofrecer una identidad uniforme y acceso al estado de funcionamiento." },
                new JsonObject { ["area"] = "Navegación principal", ["components"] = "MainNavigation + SubNavigation", ["purpose"] = "Organizar las pantallas por vista general, equipos, alarmas, parámetros y diagnóstico." },
                new JsonObject { ["area"] = "Vista general", ["components"] = "Dashboard Tiles + Value Overview + Status Graphics", ["purpose"] = "Mostrar rápidamente estados clave como marcha, automático, fallo, producción y velocidad." },
                new JsonObject { ["area"] = "Tarjetas de equipos", ["components"] = "Machine Module + Function Panel", ["purpose"] = "Exponer estados, comandos y acceso al detalle de cada equipo." },
                new JsonObject { ["area"] = "Parámetros", ["components"] = "ValueStepper + OptionPanel + Confirm/Cancel", ["purpose"] = "La entrada de parámetros debe incluir límites, confirmación, cancelación y mensajes de error." },
                new JsonObject { ["area"] = "Alarmas", ["components"] = "Notification + Alarm/Alert Popup", ["purpose"] = "Presentar por niveles el resumen, la confirmación y el detalle de alarmas." },
                new JsonObject { ["area"] = "Asistente", ["components"] = "Wizard + Progress Indicator", ["purpose"] = "Guiar paso a paso procesos de cambio de formato, movimiento manual y puesta en marcha." }
            };
        }

        private static JsonArray BuildNextSteps(JsonArray componentCatalog, JsonArray eventCatalog)
        {
            return new JsonArray
            {
                "Amplía las plantillas existentes con contratos de componentes como Header, Navigation, Dashboard, CommandPanel, AlarmBanner, PopupLauncher y ValueStepper.",
                "Declara Event, ActionKind, TargetTag o TargetScreen en cada evento de botón y comprueba que la variable correspondiente exista en RequiredTags.",
                "Añade Min/Max/Unit/ConfirmRequired/ErrorTag a los controles de escritura de parámetros para evitar escrituras directas sin protección desde HMI al PLC.",
                "Antes de aplicar la plantilla, comprueba la sincronización PLC/HMI: si no se verifican las variables PLC o miembros DB, genera solo un informe sin modificar el proyecto.",
                "Usa las rutas de biblioteca global como referencia de diseño y nombres; verifica las escrituras reales mediante lectura y compilación en TIA y exportación HMI."
            };
        }

        private static bool ContainsAny(string value, IEnumerable<string> needles)
        {
            return needles.Any(needle => value.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private sealed class TemplateFact
        {
            public string File { get; set; } = "";
            public string TemplateName { get; set; } = "";
            public string Purpose { get; set; } = "";
            public List<string> Components { get; } = new List<string>();
            public List<string> ItemTypes { get; } = new List<string>();
            public List<string> ItemNames { get; } = new List<string>();
            public List<string> Events { get; } = new List<string>();
            public List<string> Scripts { get; } = new List<string>();

            public bool ContainsAny(IEnumerable<string> needles)
            {
                var joined = string.Join(" ", new[] { TemplateName, Purpose }.Concat(Components).Concat(ItemTypes).Concat(ItemNames).Concat(Events).Concat(Scripts));
                return HmiComponentCatalogAnalyzer.ContainsAny(joined, needles);
            }

            public int CountEventHints(IEnumerable<string> needles)
            {
                var values = Events.Concat(Scripts).ToList();
                return values.Count(value => HmiComponentCatalogAnalyzer.ContainsAny(value, needles));
            }
        }
    }
}
