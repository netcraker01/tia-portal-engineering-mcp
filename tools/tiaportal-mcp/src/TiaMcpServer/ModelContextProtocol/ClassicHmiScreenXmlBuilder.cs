using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Constructor sin conexión del XML de pantallas de HMI Classic/Basic.
    /// Aquí solo se genera un XML básico de pantalla revisable y analizable; antes de importarlo en un proyecto TIA real sigue siendo obligatorio verificarlo leyéndolo de vuelta en un proyecto temporal.
    /// </summary>
    public static class ClassicHmiScreenXmlBuilder
    {
        public static JsonObject BuildFromJson(string designJson)
        {
            var design = JsonNode.Parse(designJson) as JsonObject
                ?? throw new ArgumentException("La raíz del JSON de diseño de HMI Classic debe ser un objeto.", nameof(designJson));
            var document = BuildDocument(design);
            var xml = ToXml(document);
            var analysis = AnalyzeXml(xml);
            return new JsonObject
            {
                ["format"] = "tia-classic-hmi-screen-xml-offline-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["offlineOnly"] = true,
                ["safetyPolicy"] = new JsonObject
                {
                    ["tia"] = "Solo se genera XML sin conexión; no hay conexión con TIA Portal.",
                    ["write"] = "No se modifica ningún proyecto, proyecto de referencia ni contenido del paquete de entrega.",
                    ["apply"] = "Importa este XML primero solo en un proyecto HMI Classic/Basic temporal y después lee de vuelta la pantalla y compila/diagnostica antes de usar un proyecto real."
                },
                ["ok"] = analysis["ok"]?.GetValue<bool>() == true,
                ["analysis"] = analysis,
                ["xml"] = xml
            };
        }

        public static XDocument BuildDocument(JsonObject design)
        {
            var screen = design["Screen"] as JsonObject ?? design["screen"] as JsonObject ?? design;
            var screenName = GetString(screen, "Name", "name", "Classic_Generated_Screen");
            var width = GetInt(screen, "Width", "width", 640);
            var height = GetInt(screen, "Height", "height", 480);
            if (width < 320 || height < 240)
                throw new ArgumentException("El tamaño de la pantalla de HMI Classic debe ser al menos de 320x240.");

            var items = (design["Items"] as JsonArray ?? design["items"] as JsonArray ?? new JsonArray())
                .OfType<JsonObject>()
                .ToArray();
            ValidateItems(items, width, height);

            var id = new ClassicIdAllocator();
            return new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                new XElement("Document",
                    new XElement("Engineering", new XAttribute("version", "V18")),
                    new XElement("DocumentInfo",
                        new XElement("Created", "2000-01-01T00:00:00.0000000Z"),
                        new XElement("ExportSetting", "WithDefaults"),
                        new XElement("InstalledProducts")),
                    new XElement("Hmi.Screen.Screen",
                        new XAttribute("ID", id.Next()),
                        new XElement("AttributeList",
                            new XElement("ActiveLayer", "0"),
                            new XElement("BackColor", NormalizeColor(GetString(screen, "BackColor", "backColor", "242, 246, 250"))),
                            new XElement("GridColor", "0, 0, 0"),
                            new XElement("Height", height),
                            new XElement("Name", screenName),
                            new XElement("Number", GetInt(screen, "Number", "number", 1)),
                            new XElement("Visible", "true"),
                            new XElement("Width", width)),
                        new XElement("ObjectList",
                            new XElement("MultilingualText",
                                new XAttribute("ID", id.Next()),
                                new XAttribute("CompositionName", "HelpText"),
                                BuildMultilingualTextItems(id, "")),
                            new XElement("Hmi.Screen.ScreenLayer",
                                new XAttribute("ID", id.Next()),
                                new XAttribute("CompositionName", "Layers"),
                                new XElement("AttributeList",
                                    new XElement("Index", "0"),
                                    new XElement("Name", ""),
                                    new XElement("VisibleES", "true")),
                                new XElement("ObjectList",
                                    items.Select(item => BuildItem(id, item))))))));
        }

        public static JsonObject AnalyzeXml(string xml)
        {
            var errors = new JsonArray();
            var warnings = new JsonArray();
            var root = new JsonObject
            {
                ["ok"] = false,
                ["screenName"] = "",
                ["width"] = 0,
                ["height"] = 0,
                ["itemCount"] = 0,
                ["dynamicBindingCount"] = 0,
                ["eventActionCount"] = 0,
                ["errors"] = errors,
                ["warnings"] = warnings
            };

            try
            {
                var doc = XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
                var screen = doc.Descendants("Hmi.Screen.Screen").FirstOrDefault();
                if (screen == null)
                {
                    errors.Add("missing-screen: se requiere el elemento Hmi.Screen.Screen.");
                    return root;
                }

                var attr = screen.Element("AttributeList");
                root["screenName"] = attr?.Element("Name")?.Value ?? "";
                root["width"] = ParseInt(attr?.Element("Width")?.Value, 0);
                root["height"] = ParseInt(attr?.Element("Height")?.Value, 0);
                var items = doc.Descendants()
                    .Where(x => (string?)x.Attribute("CompositionName") == "ScreenItems")
                    .ToArray();
                root["itemCount"] = items.Length;
                root["dynamicBindingCount"] = doc.Descendants("Hmi.Dynamic.TagConnectionDynamic").Count();
                root["eventActionCount"] = doc.Descendants("Hmi.Event.FunctionListEntry").Count();
                if (items.Length == 0) warnings.Add("empty-screen: no se han encontrado elementos de pantalla de HMI Classic.");

                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in items)
                {
                    var name = item.Element("AttributeList")?.Element("ObjectName")?.Value ?? "";
                    if (string.IsNullOrWhiteSpace(name)) warnings.Add("unnamed-item: " + item.Name.LocalName);
                    else if (!names.Add(name)) errors.Add("duplicate-item-name: " + name);
                }

                root["ok"] = errors.Count == 0;
                return root;
            }
            catch (Exception ex)
            {
                errors.Add("xml-parse-error: " + ex.Message);
                return root;
            }
        }

        public static JsonObject AnalyzeFile(string path)
        {
            if (!File.Exists(path))
            {
                return new JsonObject
                {
                    ["ok"] = false,
                    ["path"] = path,
                    ["errors"] = new JsonArray("file-not-found: " + path)
                };
            }

            var result = AnalyzeXml(File.ReadAllText(path, Encoding.UTF8));
            result["path"] = path;
            return result;
        }

        private static XElement BuildItem(ClassicIdAllocator id, JsonObject item)
        {
            var type = NormalizeItemType(GetString(item, "Type", "type", "Text"));
            var elementName = type switch
            {
                "Button" => "Hmi.Screen.Button",
                "IOField" => "Hmi.Screen.IOField",
                "Lamp" => "Hmi.Screen.Rectangle",
                "Rectangle" => "Hmi.Screen.Rectangle",
                _ => "Hmi.Screen.TextField"
            };

            var name = GetString(item, "Name", "name", elementName.Split('.').Last() + "_" + id.Peek());
            var text = ExtractText(item["Text"] ?? item["text"]);
            // Cada control de HMI Classic en V21 acepta un subconjunto de atributos estrictamente distinto. Aquí se aplica el principio de subconjunto común mínimo + extensión por tipo:
            //   Común: BackColor / BorderColor / BorderWidth / Width / Height / Left / Top / ObjectName
            //   Button / IOField: además Enabled / ForeColor / TabIndex / Visible
            //   TextField: solo ForeColor (sin Enabled / TabIndex / Visible; la etiqueta es un control pasivo)
            //   Rectangle: geometría pura, no se añade nada
            //   IOField: además Mode
            var attributes = new List<XElement>
            {
                new XElement("BackColor", NormalizeColor(GetString(item, "BackColor", "backColor", GetPropertyString(item, "BackColor", "255, 255, 255")))),
                new XElement("BorderColor", NormalizeColor(GetPropertyString(item, "BorderColor", "148, 163, 184"))),
                new XElement("BorderWidth", GetPropertyInt(item, "BorderWidth", 1)),
                new XElement("Height", GetInt(item, "Height", "height", 40)),
                new XElement("Left", GetInt(item, "Left", "left", 0)),
                new XElement("ObjectName", name),
                new XElement("Top", GetInt(item, "Top", "top", 0)),
                new XElement("Width", GetInt(item, "Width", "width", 120))
            };

            if (elementName == "Hmi.Screen.Button" || elementName == "Hmi.Screen.IOField")
            {
                attributes.Add(new XElement("Enabled", "true"));
                attributes.Add(new XElement("ForeColor", NormalizeColor(GetPropertyString(item, "ForeColor", "30, 41, 59"))));
                attributes.Add(new XElement("TabIndex", GetPropertyInt(item, "TabIndex", 0)));
                attributes.Add(new XElement("Visible", "true"));
            }
            else if (elementName == "Hmi.Screen.TextField")
            {
                attributes.Add(new XElement("ForeColor", NormalizeColor(GetPropertyString(item, "ForeColor", "30, 41, 59"))));
            }
            // Rectangle: no se añade ningún atributo adicional

            if (elementName == "Hmi.Screen.IOField")
            {
                attributes.Add(new XElement("Mode", GetPropertyString(item, "Mode", "InOutput")));
            }

            // Cada control de HMI Classic en V21 acepta una composition MultilingualText distinta:
            //   TextField → "Text" (uno solo)
            //   Button    → "TextOff" + "TextOn" (texto de dos estados; en un botón momentáneo basta con que ambos coincidan)
            //   IOField / Rectangle / Lamp → sin composition Text (IOField usa Tag binding y Rectangle es un gráfico)
            var objList = new XElement("ObjectList");
            // La composition Font solo es válida para Button / TextField / IOField; Rectangle es una figura geométrica sin fuente.
            if (elementName != "Hmi.Screen.Rectangle")
            {
                objList.Add(BuildFont(id, GetPropertyInt(item, "FontSize", 14)));
            }
            if (elementName == "Hmi.Screen.Button")
            {
                objList.Add(BuildMultilingualText(id, "TextOff", text));
                objList.Add(BuildMultilingualText(id, "TextOn", text));
            }
            else if (elementName == "Hmi.Screen.TextField")
            {
                objList.Add(BuildMultilingualText(id, "Text", text));
            }
            // IOField / Rectangle no añaden composition Text; se delega en el enlace dinámico de ProcessValue / color estático
            var pv = BuildProcessValueDynamic(id, item);
            if (pv != null) objList.Add(pv);
            var ea = BuildEventActions(id, item);
            if (ea != null) objList.Add(ea);

            return new XElement(elementName,
                new XAttribute("ID", id.Next()),
                new XAttribute("CompositionName", "ScreenItems"),
                new XElement("AttributeList", attributes),
                objList);
        }

        private static XElement? BuildProcessValueDynamic(ClassicIdAllocator id, JsonObject item)
        {
            var tag = GetItemTag(item);
            if (string.IsNullOrWhiteSpace(tag)) return null;

            return new XElement("Hmi.Screen.Property",
                new XAttribute("ID", id.Next()),
                new XAttribute("CompositionName", "Properties"),
                new XElement("AttributeList",
                    new XElement("Name", "ProcessValue")),
                new XElement("ObjectList",
                    new XElement("Hmi.Dynamic.TagConnectionDynamic",
                        new XAttribute("ID", id.Next()),
                        new XAttribute("CompositionName", "Dynamic"),
                        new XElement("AttributeList",
                            new XElement("Indirect", "false")),
                        new XElement("LinkList",
                            new XElement("Tag",
                                new XAttribute("TargetID", "@OpenLink"),
                                new XElement("Name", QuoteClassicTag(tag)))))));
        }

        private static IEnumerable<XElement> BuildEventActions(ClassicIdAllocator id, JsonObject item)
        {
            foreach (var action in item["Actions"] as JsonArray ?? item["actions"] as JsonArray ?? new JsonArray())
            {
                if (action is not JsonObject obj) continue;
                var eventName = NormalizeClassicEvent(GetString(obj, "Event", "event", ""));
                var functionName = NormalizeClassicFunction(GetString(obj, "ActionKind", "actionKind", ""));
                var tag = GetString(obj, "TargetTag", "targetTag", GetString(obj, "Tag", "tag", ""));
                if (string.IsNullOrWhiteSpace(eventName) || string.IsNullOrWhiteSpace(functionName) || string.IsNullOrWhiteSpace(tag))
                    continue;

                yield return new XElement("Hmi.Event.Event",
                    new XAttribute("ID", id.Next()),
                    new XAttribute("CompositionName", "Events"),
                    new XElement("AttributeList",
                        new XElement("Name", eventName)),
                    new XElement("ObjectList",
                        new XElement("Hmi.Event.FunctionListEventHandler",
                            new XAttribute("ID", id.Next()),
                            new XAttribute("CompositionName", "EventHandler"),
                            new XElement("ObjectList",
                                new XElement("Hmi.Event.FunctionListEntry",
                                    new XAttribute("ID", id.Next()),
                                    new XAttribute("CompositionName", "FunctionListEntries"),
                                    new XElement("AttributeList",
                                        new XElement("Name", functionName),
                                        new XElement("Type", "SystemFunction")),
                                    new XElement("ObjectList",
                                        new XElement("Hmi.Event.FunctionListEntryParameter",
                                            new XAttribute("ID", id.Next()),
                                            new XAttribute("CompositionName", "Parameters"),
                                            new XElement("AttributeList",
                                                new XElement("Name", "Tag")),
                                            new XElement("LinkList",
                                                new XElement("Value",
                                                    new XAttribute("TargetID", "@OpenLink"),
                                                    new XElement("Name", QuoteClassicTag(tag)))))))))));
            }
        }

        private static XElement BuildFont(ClassicIdAllocator id, int fontSize)
        {
            return new XElement("Hmi.Globalization.MultiLingualFont",
                new XAttribute("ID", id.Next()),
                new XAttribute("CompositionName", "Font"),
                new XElement("ObjectList",
                    new XElement("Hmi.Globalization.FontItem",
                        new XAttribute("ID", id.Next()),
                        new XAttribute("CompositionName", "Items"),
                        new XElement("AttributeList",
                            new XElement("Culture", "zh-CN"),
                            new XElement("FontFamily", "宋体"),
                            new XElement("FontSize", Math.Max(8, fontSize)),
                            new XElement("FontStyle", "Regular")))));
        }

        private static XElement BuildMultilingualText(ClassicIdAllocator id, string compositionName, string text)
        {
            return new XElement("MultilingualText",
                new XAttribute("ID", id.Next()),
                new XAttribute("CompositionName", compositionName),
                BuildMultilingualTextItems(id, text));
        }
        // Compatibilidad con la firma de llamada antigua (composition Text por defecto)
        private static XElement BuildMultilingualText(ClassicIdAllocator id, string text)
            => BuildMultilingualText(id, "Text", text);

        private static XElement BuildMultilingualTextItems(ClassicIdAllocator id, string text)
        {
            // HMI Classic en V21 espera que el texto no vacío vaya envuelto en HTML <body><p>...</p></body>; una cadena vacía mantiene Text vacío.
            var safe = text ?? "";
            XElement textElement;
            if (string.IsNullOrEmpty(safe))
            {
                textElement = new XElement("Text");
            }
            else
            {
                textElement = new XElement("Text",
                    new XElement("body",
                        new XElement("p", safe)));
            }
            return new XElement("ObjectList",
                new XElement("MultilingualTextItem",
                    new XAttribute("ID", id.Next()),
                    new XAttribute("CompositionName", "Items"),
                    new XElement("AttributeList",
                        new XElement("Culture", "zh-CN"),
                        textElement)));
        }

        private static void ValidateItems(JsonObject[] items, int screenWidth, int screenHeight)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                var name = GetString(item, "Name", "name", "");
                if (string.IsNullOrWhiteSpace(name))
                    throw new ArgumentException("Se requiere Name en el elemento de HMI Classic.");
                if (!names.Add(name))
                    throw new ArgumentException("Nombre de elemento de HMI Classic duplicado: " + name);

                var width = GetInt(item, "Width", "width", 120);
                var height = GetInt(item, "Height", "height", 40);
                var left = GetInt(item, "Left", "left", 0);
                var top = GetInt(item, "Top", "top", 0);
                if (width <= 0 || height <= 0)
                    throw new ArgumentException("El tamaño del elemento de HMI Classic debe ser positivo: " + name);
                if (left < 0 || top < 0 || left + width > screenWidth || top + height > screenHeight)
                    throw new ArgumentException("El elemento de HMI Classic queda fuera de la pantalla: " + name);
            }
        }

        private static string NormalizeItemType(string type)
        {
            if (string.IsNullOrWhiteSpace(type)) return "Text";
            if (type.StartsWith("Hmi", StringComparison.OrdinalIgnoreCase)) type = type.Substring(3);
            return type.Equals("TextField", StringComparison.OrdinalIgnoreCase) ? "Text" : type;
        }

        private static string NormalizeColor(string color)
        {
            if (string.IsNullOrWhiteSpace(color)) return "255, 255, 255";
            color = color.Trim();
            if (!color.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return color;
            var hex = color.Substring(color.Length == 10 ? 4 : 2);
            if (hex.Length != 6) return color;
            var r = Convert.ToInt32(hex.Substring(0, 2), 16);
            var g = Convert.ToInt32(hex.Substring(2, 2), 16);
            var b = Convert.ToInt32(hex.Substring(4, 2), 16);
            return r + ", " + g + ", " + b;
        }

        private static string ExtractText(JsonNode? node)
        {
            if (node == null) return "";
            if (node is JsonValue) return node.ToString();
            if (node is JsonObject obj)
                return obj["zh-CN"]?.ToString() ?? obj["zh"]?.ToString() ?? obj.FirstOrDefault().Value?.ToString() ?? "";
            return node.ToString();
        }

        private static string GetItemTag(JsonObject item)
        {
            var props = item["Properties"] as JsonObject ?? item["properties"] as JsonObject;
            return item["ProcessValueTag"]?.ToString()
                ?? item["processValueTag"]?.ToString()
                ?? item["HmiTag"]?.ToString()
                ?? item["hmiTag"]?.ToString()
                ?? item["Tag"]?.ToString()
                ?? item["tag"]?.ToString()
                ?? props?["ProcessValueTag"]?.ToString()
                ?? props?["processValueTag"]?.ToString()
                ?? props?["HmiTag"]?.ToString()
                ?? props?["hmiTag"]?.ToString()
                ?? props?["Tag"]?.ToString()
                ?? props?["tag"]?.ToString()
                ?? "";
        }

        private static string NormalizeClassicEvent(string eventName)
        {
            return (eventName ?? "").Trim().ToLowerInvariant() switch
            {
                "pressed" => "Press",
                "press" => "Press",
                "released" => "Release",
                "release" => "Release",
                "tapped" => "Click",
                "clicked" => "Click",
                "click" => "Click",
                _ => eventName ?? ""
            };
        }

        private static string NormalizeClassicFunction(string actionKind)
        {
            var kind = (actionKind ?? "").Trim().ToLowerInvariant();
            return kind switch
            {
                "set-bit" => "SetBit",
                "setbit" => "SetBit",
                "setbitintag" => "SetBit",
                "reset-bit" => "ResetBit",
                "resetbit" => "ResetBit",
                "resetbitintag" => "ResetBit",
                _ => ""
            };
        }

        private static string QuoteClassicTag(string tag)
        {
            tag = (tag ?? "").Trim();
            if (tag.StartsWith("\"", StringComparison.Ordinal) && tag.EndsWith("\"", StringComparison.Ordinal))
                return tag;
            return "\"" + tag.Replace("\"", "") + "\"";
        }

        private static string GetString(JsonObject obj, string pascal, string camel, string fallback)
        {
            return obj[pascal]?.ToString() ?? obj[camel]?.ToString() ?? fallback;
        }

        private static int GetInt(JsonObject obj, string pascal, string camel, int fallback)
        {
            return ParseInt(obj[pascal]?.ToString() ?? obj[camel]?.ToString(), fallback);
        }

        private static string GetPropertyString(JsonObject item, string name, string fallback)
        {
            var props = item["Properties"] as JsonObject ?? item["properties"] as JsonObject;
            return props?[name]?.ToString() ?? props?[char.ToLowerInvariant(name[0]) + name.Substring(1)]?.ToString() ?? fallback;
        }

        private static int GetPropertyInt(JsonObject item, string name, int fallback)
        {
            return ParseInt(GetPropertyString(item, name, fallback.ToString()), fallback);
        }

        private static int ParseInt(string? value, int fallback)
        {
            if (int.TryParse(value, out var result)) return result;
            if (double.TryParse(value, out var dbl)) return (int)Math.Round(dbl);
            return fallback;
        }

        private static string ToXml(XDocument document)
        {
            using var writer = new Utf8StringWriter();
            document.Save(writer, SaveOptions.None);
            return writer.ToString();
        }

        private sealed class ClassicIdAllocator
        {
            private int _next;
            public string Next() => (_next++).ToString("X");
            public string Peek() => _next.ToString("X");
        }

        private sealed class Utf8StringWriter : StringWriter
        {
            public override Encoding Encoding => Encoding.UTF8;
        }
    }
}
