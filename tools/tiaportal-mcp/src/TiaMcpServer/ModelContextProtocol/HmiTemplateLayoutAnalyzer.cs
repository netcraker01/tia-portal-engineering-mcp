using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    public static class HmiTemplateLayoutAnalyzer
    {
        public static JsonObject AnalyzeDirectory(string templateDirectory, Func<string, bool>? executionJsonCheck = null)
        {
            var files = Directory.Exists(templateDirectory)
                ? Directory.GetFiles(templateDirectory, "*.json", SearchOption.TopDirectoryOnly)
                    .Where(path => Path.GetFileName(path).StartsWith("unified_", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToArray()
                : Array.Empty<string>();
            var results = new JsonArray(files.Select(path => AnalyzeFile(path, executionJsonCheck)).ToArray());
            var failed = results.OfType<JsonObject>().Count(x => !string.Equals(x["status"]?.ToString(), "pass", StringComparison.OrdinalIgnoreCase));
            var warningCount = results.OfType<JsonObject>().Sum(x => (x["warnings"] as JsonArray)?.Count ?? 0);

            return new JsonObject
            {
                ["format"] = "tia-unified-hmi-template-layout-qa-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["templateDirectory"] = templateDirectory,
                ["templateCount"] = files.Length,
                ["failed"] = failed,
                ["warnings"] = warningCount,
                ["ok"] = failed == 0,
                ["policy"] = new JsonObject
                {
                    ["offlineOnly"] = true,
                    ["tiaConnection"] = "not-used",
                    ["blockingErrors"] = new JsonArray("json-parse-error", "missing-screen", "invalid-size", "duplicate-item-name", "item-out-of-screen", "execution-json-build-failed"),
                    ["nonBlockingWarnings"] = new JsonArray("layout-overlap", "dense-screen", "text-may-overflow", "missing-design-system-field")
                },
                ["results"] = results
            };
        }

        public static JsonObject AnalyzeFile(string templateFile, Func<string, bool>? executionJsonCheck = null)
        {
            var errors = new JsonArray();
            var warnings = new JsonArray();
            var row = new JsonObject
            {
                ["file"] = templateFile,
                ["templateName"] = Path.GetFileNameWithoutExtension(templateFile),
                ["status"] = "pass",
                ["width"] = 0,
                ["height"] = 0,
                ["itemCount"] = 0,
                ["designSystemName"] = "",
                ["paletteColorCount"] = 0,
                ["layoutGrid"] = 0,
                ["executionJsonChecked"] = false,
                ["errors"] = errors,
                ["warnings"] = warnings
            };

            JsonObject root;
            try
            {
                root = JsonNode.Parse(File.ReadAllText(templateFile)) as JsonObject
                    ?? throw new InvalidOperationException("la raíz no es un objeto");
            }
            catch (Exception ex)
            {
                errors.Add("json-parse-error: " + ex.Message);
                row["status"] = "fail";
                return row;
            }

            row["templateName"] = root["TemplateName"]?.ToString() ?? root["templateName"]?.ToString() ?? row["templateName"]?.ToString();
            var designSystem = root["DesignSystem"] as JsonObject ?? root["designSystem"] as JsonObject;
            if (designSystem == null)
            {
                warnings.Add("missing-design-system-field: DesignSystem");
            }
            else
            {
                row["designSystemName"] = designSystem["Name"]?.ToString() ?? "";
                var palette = designSystem["Palette"] as JsonObject ?? designSystem["palette"] as JsonObject;
                var layout = designSystem["Layout"] as JsonObject ?? designSystem["layout"] as JsonObject;
                row["paletteColorCount"] = palette?.Count ?? 0;
                row["layoutGrid"] = GetJsonInt(layout?["Grid"] ?? layout?["grid"], 0);
                if ((palette?.Count ?? 0) < 6) warnings.Add("missing-design-system-field: Palette debe contener al menos 6 colores con nombre.");
                if (GetJsonInt(layout?["Grid"] ?? layout?["grid"], 0) <= 0) warnings.Add("missing-design-system-field: Layout.Grid debe ser un número positivo.");
            }

            var screen = root["Screen"] as JsonObject ?? root["screen"] as JsonObject;
            if (screen == null)
            {
                errors.Add("missing-screen: el objeto Screen es obligatorio.");
                row["status"] = "fail";
                return row;
            }

            var screenWidth = GetJsonInt(screen["Width"] ?? screen["width"], 0);
            var screenHeight = GetJsonInt(screen["Height"] ?? screen["height"], 0);
            row["width"] = screenWidth;
            row["height"] = screenHeight;
            if (screenWidth < 320 || screenHeight < 240)
            {
                errors.Add("invalid-size: la pantalla debe medir al menos 320x240.");
            }

            var items = (root["Items"] as JsonArray ?? root["items"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToArray();
            row["itemCount"] = items.Length;
            if (items.Length == 0)
            {
                warnings.Add("empty-screen: no se encontraron elementos de pantalla.");
            }

            var boxes = new List<Dictionary<string, object>>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                var name = item["Name"]?.ToString() ?? item["name"]?.ToString() ?? "";
                var type = NormalizeUnifiedHmiItemType(item["Type"]?.ToString() ?? item["type"]?.ToString() ?? "");
                var left = GetJsonInt(item["Left"] ?? item["left"], 0);
                var top = GetJsonInt(item["Top"] ?? item["top"], 0);
                var width = GetJsonInt(item["Width"] ?? item["width"], 0);
                var height = GetJsonInt(item["Height"] ?? item["height"], 0);
                if (string.IsNullOrWhiteSpace(name)) warnings.Add("unnamed-item: " + type + " en " + left + "," + top);
                else if (!names.Add(name)) errors.Add("duplicate-item-name: " + name);

                if (width <= 0 || height <= 0)
                {
                    errors.Add("invalid-size: " + name + " tiene anchura o altura no positiva.");
                    continue;
                }

                if (left < 0 || top < 0 || left + width > screenWidth || top + height > screenHeight)
                {
                    errors.Add("item-out-of-screen: " + name + " bounds=" + left + "," + top + "," + width + "," + height);
                }

                if (type.IndexOf("Button", StringComparison.OrdinalIgnoreCase) >= 0 && (width < 72 || height < 40)) warnings.Add("small-button: " + name + " mide menos de 72x40.");
                if (type.IndexOf("IOField", StringComparison.OrdinalIgnoreCase) >= 0 && height < 28) warnings.Add("small-iofield: la altura de " + name + " es inferior a 28.");

                var props = item["Properties"] as JsonObject ?? item["properties"] as JsonObject ?? new JsonObject();
                var text = ExtractTemplateText(item["Text"] ?? item["text"]);
                if (!string.IsNullOrWhiteSpace(text) && LooksTextTooWide(text, width, GetJsonInt(props["FontSize"] ?? props["fontSize"], 16)))
                {
                    warnings.Add("text-may-overflow: la longitud del texto de " + name + " puede superar la anchura.");
                }

                boxes.Add(new Dictionary<string, object>
                {
                    ["name"] = string.IsNullOrWhiteSpace(name) ? type + "@" + left + "," + top : name,
                    ["type"] = type,
                    ["left"] = left,
                    ["top"] = top,
                    ["width"] = width,
                    ["height"] = height
                });
            }

            var severeOverlapCount = 0;
            for (var i = 0; i < boxes.Count; i++)
            {
                for (var j = i + 1; j < boxes.Count; j++)
                {
                    if (IsIntentionalHmiLayer(boxes[i], boxes[j], screenWidth, screenHeight)) continue;
                    var overlap = GetOverlapArea(boxes[i], boxes[j]);
                    if (overlap <= 0) continue;
                    var smaller = Math.Min((int)boxes[i]["width"] * (int)boxes[i]["height"], (int)boxes[j]["width"] * (int)boxes[j]["height"]);
                    if (smaller > 0 && overlap >= smaller * 0.55)
                    {
                        severeOverlapCount++;
                        if (severeOverlapCount <= 20) warnings.Add("layout-overlap: " + boxes[i]["name"] + " se superpone a " + boxes[j]["name"]);
                    }
                }
            }
            row["severeOverlapCount"] = severeOverlapCount;

            var totalItemArea = boxes.Sum(box => (int)box["width"] * (int)box["height"]);
            var screenArea = Math.Max(1, screenWidth * screenHeight);
            row["layoutDensity"] = Math.Round(totalItemArea / (double)screenArea, 3);
            if (totalItemArea / (double)screenArea > 1.35) warnings.Add("dense-screen: el área total de los elementos supera el 135% del área de la pantalla.");

            try
            {
                row["executionJsonChecked"] = executionJsonCheck == null
                    ? items.Length > 0 && errors.Count == 0
                    : executionJsonCheck(templateFile);
                if (!string.Equals(row["executionJsonChecked"]?.ToString(), "True", StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add("execution-json-build-failed: el número de elementos del JSON de ejecución generado no coincide.");
                }
            }
            catch (Exception ex)
            {
                errors.Add("execution-json-build-failed: " + ex.Message);
            }

            row["status"] = errors.Count == 0 ? "pass" : "fail";
            return row;
        }

        private static int GetJsonInt(JsonNode? node, int fallback)
        {
            if (node == null) return fallback;
            if (int.TryParse(node.ToString(), out var value)) return value;
            if (double.TryParse(node.ToString(), out var doubleValue)) return (int)Math.Round(doubleValue);
            return fallback;
        }

        private static string NormalizeUnifiedHmiItemType(string type)
        {
            if (string.IsNullOrWhiteSpace(type)) return "Rectangle";
            if (type.StartsWith("Hmi", StringComparison.OrdinalIgnoreCase)) return type.Substring(3);
            return type;
        }

        private static string ExtractTemplateText(JsonNode? node)
        {
            if (node == null) return "";
            if (node is JsonValue value) return StripHtmlText(value.ToString());
            if (node is JsonObject obj) return StripHtmlText(obj["zh-CN"]?.ToString() ?? obj["zh"]?.ToString() ?? obj.FirstOrDefault().Value?.ToString() ?? "");
            return StripHtmlText(node.ToString());
        }

        private static string StripHtmlText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            return Regex.Replace(text, "<[^>]+>", "").Replace("\\n", Environment.NewLine);
        }

        private static bool LooksTextTooWide(string text, int width, int fontSize)
        {
            if (width <= 0) return false;
            var compact = Regex.Replace(text, @"\s+", "");
            var estimated = compact.Length * Math.Max(8, fontSize) * 0.62;
            return estimated > width * 1.08;
        }

        private static int GetOverlapArea(Dictionary<string, object> a, Dictionary<string, object> b)
        {
            var left = Math.Max((int)a["left"], (int)b["left"]);
            var top = Math.Max((int)a["top"], (int)b["top"]);
            var right = Math.Min((int)a["left"] + (int)a["width"], (int)b["left"] + (int)b["width"]);
            var bottom = Math.Min((int)a["top"] + (int)a["height"], (int)b["top"] + (int)b["height"]);
            return Math.Max(0, right - left) * Math.Max(0, bottom - top);
        }

        private static bool IsIntentionalHmiLayer(Dictionary<string, object> a, Dictionary<string, object> b, int screenWidth, int screenHeight)
        {
            var aLarge = (int)a["width"] >= screenWidth * 0.75 || (int)a["height"] >= screenHeight * 0.35;
            var bLarge = (int)b["width"] >= screenWidth * 0.75 || (int)b["height"] >= screenHeight * 0.35;
            var aName = a["name"]?.ToString() ?? "";
            var bName = b["name"]?.ToString() ?? "";
            var aLooksContainer = aLarge || Regex.IsMatch(aName, "Header|Panel|Card|Module|Background|Group", RegexOptions.IgnoreCase);
            var bLooksContainer = bLarge || Regex.IsMatch(bName, "Header|Panel|Card|Module|Background|Group", RegexOptions.IgnoreCase);
            return aLooksContainer || bLooksContainer;
        }
    }
}
