using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Comprueba sin conexión que las muestras de referencia de PLC XML Builder estén completas, sean analizables y tengan una estructura utilizable.
    /// Solo lee TMP_EXPORT/_verify; no conecta con TIA ni importa proyectos.
    /// </summary>
    public static class PlcBuilderFixtureReadinessAnalyzer
    {
        private static readonly FixtureRule[] RequiredFixtures =
        {
            new FixtureRule("udt", "UDT_Fault.xml", Array.Empty<string>(), "Muestra de referencia de tipos de datos UDT/PLC", new[] { "SW.Types.PlcStruct" }),
            new FixtureRule("tag-table", "TagTable_StartStop.xml", Array.Empty<string>(), "Muestra de referencia de tabla de variables PLC", new[] { "SW.Tags.PlcTagTable", "SW.Tags.PlcTag" }),
            new FixtureRule("scl-fc", "FC_StartStop.xml", Array.Empty<string>(), "Muestra de referencia SCL FC", new[] { "SW.Blocks.FC", "StructuredText" }),
            new FixtureRule(
                "lad-flgnet",
                Path.Combine("..", "Source", "5T车", "Blocks", "01_手动控制", "FC控制", "05-故障保护.xml"),
                new[] { Path.Combine("Limit_Protect_roundtrip.xml", "Limit_Protect.xml") },
                "Muestra de referencia LAD/FlgNet",
                new[] { "SW.Blocks.FC", "FlgNet" }),
            new FixtureRule("global-db", Path.Combine("Sim_Data_roundtrip.xml", "Sim_Data.xml"), Array.Empty<string>(), "Muestra de referencia de DB global", new[] { "SW.Blocks.GlobalDB" })
        };

        public static JsonObject Analyze(string fixtureDirectory)
        {
            var root = new JsonObject
            {
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["mode"] = "offline-plc-builder-fixture-readiness",
                ["fixtureDirectory"] = fixtureDirectory,
                ["exists"] = Directory.Exists(fixtureDirectory),
                ["safetyPolicy"] = new JsonObject
                {
                    ["tia"] = "Comprobación de solo lectura y sin conexión: no conecta con TIA Portal, no abre proyectos ni importa objetos PLC.",
                    ["write"] = "Solo escribe informes de comprobación en reports; no modifica TMP_EXPORT, proyectos de referencia ni paquetes de entrega.",
                    ["purpose"] = "Primera comprobación de regresión de PLC XML Builder: confirma que las muestras estén completas y tengan una estructura reconocible."
                }
            };

            var results = RequiredFixtures.Select(rule => AnalyzeFixture(fixtureDirectory, rule)).ToList();
            root["fixtures"] = new JsonArray(results.Select(x => x.Json).ToArray());
            root["summary"] = new JsonObject
            {
                ["required"] = RequiredFixtures.Length,
                ["pass"] = results.Count(x => x.Ok),
                ["fail"] = results.Count(x => !x.Ok)
            };
            root["ok"] = Directory.Exists(fixtureDirectory) && results.All(x => x.Ok);
            root["nextBuilderScope"] = BuildNextBuilderScope(results);
            return root;
        }

        public static void WriteReports(JsonObject root, string reportDirectory)
        {
            Directory.CreateDirectory(reportDirectory);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var jsonPath = Path.Combine(reportDirectory, "plc_builder_fixture_readiness_" + stamp + ".json");
            var mdPath = Path.Combine(reportDirectory, "plc_builder_fixture_readiness_" + stamp + ".md");

            File.WriteAllText(jsonPath, root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), Encoding.UTF8);
            File.WriteAllText(mdPath, BuildMarkdown(root, jsonPath), Encoding.UTF8);

            root["jsonPath"] = jsonPath;
            root["markdownPath"] = mdPath;
        }

        public static string BuildMarkdown(JsonObject root, string jsonPath)
        {
            var md = new StringBuilder();
            md.AppendLine("# Disponibilidad de muestras de PLC Builder");
            md.AppendLine();
            md.AppendLine("Generado: " + root["timestamp"]);
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Seguridad");
            md.AppendLine("- Comprobación de solo lectura y sin conexión; no conecta con TIA Portal, no abre proyectos ni importa objetos PLC.");
            md.AppendLine("- Solo genera informes en reports; no modifica TMP_EXPORT, reference ni paquetes de entrega.");
            md.AppendLine();

            var summary = root["summary"] as JsonObject;
            md.AppendLine("## Resumen");
            md.AppendLine("- Directorio de muestras: " + root["fixtureDirectory"]);
            md.AppendLine("- OK: " + root["ok"]);
            md.AppendLine("- Requeridas: " + summary?["required"] + ", correctas: " + summary?["pass"] + ", fallidas: " + summary?["fail"]);
            md.AppendLine();

            md.AppendLine("## Muestras");
            if (root["fixtures"] is JsonArray fixtures)
            {
                foreach (var node in fixtures.OfType<JsonObject>())
                {
                    md.AppendLine("- " + node["id"] + " / " + node["title"] + ": " + node["status"]);
                    md.AppendLine("  - ruta: " + node["path"]);
                    md.AppendLine("  - marcadores requeridos: " + string.Join(", ", (node["requiredMarkers"] as JsonArray ?? new JsonArray()).Select(x => x?.ToString())));
                    md.AppendLine("  - marcadores detectados: " + string.Join(", ", (node["detectedMarkers"] as JsonArray ?? new JsonArray()).Select(x => x?.ToString())));
                    if (!string.IsNullOrWhiteSpace(node["error"]?.ToString()))
                    {
                        md.AppendLine("  - error: " + node["error"]);
                    }
                }
            }
            md.AppendLine();

            md.AppendLine("## Siguiente alcance del constructor");
            if (root["nextBuilderScope"] is JsonArray steps)
            {
                foreach (var step in steps)
                {
                    md.AppendLine("- " + step);
                }
            }

            return md.ToString();
        }

        private static FixtureResult AnalyzeFixture(string fixtureDirectory, FixtureRule rule)
        {
            var candidates = new[] { rule.RelativePath }.Concat(rule.AlternativeRelativePaths).ToArray();
            var path = ResolveFirstExistingFixturePath(fixtureDirectory, candidates);
            var attemptedPaths = candidates.Select(x => Path.GetFullPath(Path.Combine(fixtureDirectory, x))).ToArray();
            var json = new JsonObject
            {
                ["id"] = rule.Id,
                ["title"] = rule.Title,
                ["relativePath"] = rule.RelativePath,
                ["path"] = path,
                ["attemptedPaths"] = new JsonArray(attemptedPaths.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
                ["requiredMarkers"] = new JsonArray(rule.RequiredMarkers.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray())
            };

            if (!File.Exists(path))
            {
                json["status"] = Directory.Exists(path) ? "FAIL: expected XML file but found directory" : "FAIL: missing";
                json["error"] = Directory.Exists(path)
                    ? "La ruta es un directorio; debe apuntar a un archivo XML real dentro de él."
                    : "El archivo de muestra de referencia no existe.";
                json["detectedMarkers"] = new JsonArray();
                return new FixtureResult(false, json);
            }

            try
            {
                var text = File.ReadAllText(path, Encoding.UTF8);
                var doc = XDocument.Parse(text, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
                var localNames = (doc.Root == null
                        ? Enumerable.Empty<XElement>()
                        : doc.Root.DescendantsAndSelf())
                    .Select(x => x.Name.LocalName)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                var detected = rule.RequiredMarkers.Where(marker => HasMarker(text, localNames, marker)).ToArray();

                json["status"] = detected.Length == rule.RequiredMarkers.Length ? "PASS" : "FAIL: marker missing";
                json["length"] = new FileInfo(path).Length;
                json["sha256"] = Sha256(path);
                json["rootElement"] = doc.Root?.Name.LocalName ?? "";
                json["detectedMarkers"] = new JsonArray(detected.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
                json["elementCount"] = doc.Descendants().Count();
                json["networkSourceCount"] = doc.Descendants().Count(x => x.Name.LocalName == "NetworkSource");
                json["compileUnitCount"] = doc.Descendants().Count(x => x.Name.LocalName == "SW.Blocks.CompileUnit");

                if (detected.Length != rule.RequiredMarkers.Length)
                {
                    var missing = rule.RequiredMarkers.Except(detected, StringComparer.Ordinal).ToArray();
                    json["error"] = "Faltan marcadores estructurales: " + string.Join(", ", missing);
                }

                return new FixtureResult(detected.Length == rule.RequiredMarkers.Length, json);
            }
            catch (Exception ex)
            {
                json["status"] = "FAIL: XML parse error";
                json["error"] = ex.Message;
                json["detectedMarkers"] = new JsonArray();
                return new FixtureResult(false, json);
            }
        }

        private static JsonArray BuildNextBuilderScope(IReadOnlyCollection<FixtureResult> results)
        {
            if (results.Any(x => !x.Ok))
            {
                return new JsonArray
                {
                    "Completa o corrige primero las muestras fallidas para evitar desarrollar el Builder con muestras incorrectas.",
                    "Tras corregirlas, vuelve a ejecutar --generate-plc-builder-fixture-readiness y continúa con XML Builder solo cuando todas pasen."
                };
            }

            return new JsonArray
            {
                "Primero implementa BuildUdtXml o BuildPlcTagTableXml y usa las muestras UDT y de tablas de variables de este informe para las pruebas de regresión XML.",
                "Después implementa StructuredTextBuilder con un conjunto mínimo de asignaciones, IF, llamadas y acceso a variables.",
                "Por último, aborda FlgNetBuilder y verifica con muestras LAD/FlgNet que las referencias Wire, NameCon e IdentCon estén resueltas."
            };
        }

        private static bool HasMarker(string xmlText, IReadOnlyCollection<string> localNames, string marker)
        {
            if (marker.StartsWith("SW.", StringComparison.Ordinal))
            {
                return xmlText.IndexOf("<" + marker, StringComparison.Ordinal) >= 0 ||
                       xmlText.IndexOf("</" + marker, StringComparison.Ordinal) >= 0;
            }

            return localNames.Contains(marker);
        }

        private static string ResolveFirstExistingFixturePath(string fixtureDirectory, IEnumerable<string> relativePaths)
        {
            foreach (var relativePath in relativePaths)
            {
                var path = Path.GetFullPath(Path.Combine(fixtureDirectory, relativePath));
                if (File.Exists(path))
                {
                    return path;
                }
            }

            return Path.GetFullPath(Path.Combine(fixtureDirectory, relativePaths.First()));
        }

        private static string Sha256(string path)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(path);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private sealed class FixtureRule
        {
            public FixtureRule(string id, string relativePath, string[] alternativeRelativePaths, string title, string[] requiredMarkers)
            {
                Id = id;
                RelativePath = relativePath;
                AlternativeRelativePaths = alternativeRelativePaths;
                Title = title;
                RequiredMarkers = requiredMarkers;
            }

            public string Id { get; }
            public string RelativePath { get; }
            public string[] AlternativeRelativePaths { get; }
            public string Title { get; }
            public string[] RequiredMarkers { get; }
        }

        private sealed class FixtureResult
        {
            public FixtureResult(bool ok, JsonObject json)
            {
                Ok = ok;
                Json = json;
            }

            public bool Ok { get; }
            public JsonObject Json { get; }
        }
    }
}
