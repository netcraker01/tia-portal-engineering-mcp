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
    /// Compositor XML de bloques PLC FC.
    /// La primera versión solo compone SCL FC: interfaz y una CompileUnit StructuredText.
    /// </summary>
    public static class PlcFcBlockXmlComposer
    {
        private static readonly XNamespace InterfaceNs = "http://www.siemens.com/automation/Openness/SW/Interface/v5";
        private static readonly XNamespace StructuredTextNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v4";

        public static XDocument Compose(
            string blockName,
            int blockNumber,
            IEnumerable<PlcBlockMemberDefinition> inputMembers,
            IEnumerable<PlcBlockMemberDefinition> outputMembers,
            string structuredTextInnerXml,
            string blockCommentZhCn = "",
            string blockTitleZhCn = "",
            string networkCommentZhCn = "",
            string networkTitleZhCn = "")
        {
            if (string.IsNullOrWhiteSpace(blockName))
                throw new ArgumentException("El nombre del bloque FC no puede estar vacío.", nameof(blockName));
            if (blockNumber <= 0)
                throw new ArgumentException("El número del bloque FC debe ser mayor que 0.", nameof(blockNumber));
            if (string.IsNullOrWhiteSpace(structuredTextInnerXml))
                throw new ArgumentException("El contenido de StructuredText no puede estar vacío.", nameof(structuredTextInnerXml));

            var inputs = inputMembers?.ToArray() ?? throw new ArgumentNullException(nameof(inputMembers));
            var outputs = outputMembers?.ToArray() ?? throw new ArgumentNullException(nameof(outputMembers));
            ValidateMembers(inputs.Concat(outputs).ToArray());

            // Usa un nodo XText para incrustar structuredTextInnerXml de forma segura, sin concatenar.
            // Así se evita la inyección de XML si structuredTextInnerXml contiene contenido mal formado.
            var stContainer = new XElement(StructuredTextNs + "StructuredText");
            // Analiza el XML interno y lo agrega como elementos hijos (conserva la estructura y evita la inyección)
            if (!string.IsNullOrWhiteSpace(structuredTextInnerXml))
            {
                try
                {
                    // Se envuelve en una raíz temporal para analizar fragmentos
                    var wrapper = XElement.Parse("<root xmlns:st=\"" + StructuredTextNs + "\">" + structuredTextInnerXml + "</root>");
                    foreach (var child in wrapper.Elements())
                    {
                        stContainer.Add(child);
                    }
                }
                catch (System.Xml.XmlException)
                {
                    // Si innerXml no es XML válido, se trata como contenido de texto (con escape seguro)
                    stContainer.Add(new XText(structuredTextInnerXml));
                }
            }
            var st = stContainer;

            // ObjectList de CompileUnit: Comment y Title de la red.
            var compileUnitObjList = new XElement("ObjectList",
                PlcBlockXmlHelpers.BuildMultilingualText("4", "5", "Comment", networkCommentZhCn),
                PlcBlockXmlHelpers.BuildMultilingualText("6", "7", "Title", networkTitleZhCn));
            var compileUnit = new XElement("SW.Blocks.CompileUnit",
                new XAttribute("ID", "3"),
                new XAttribute("CompositionName", "CompileUnits"),
                new XElement("AttributeList",
                    new XElement("NetworkSource", st),
                    new XElement("ProgrammingLanguage", "SCL")),
                compileUnitObjList);
            // ObjectList del bloque: Comment → CompileUnit → Title, en el orden de exportación de TIA.
            var blockObjList = new XElement("ObjectList",
                PlcBlockXmlHelpers.BuildMultilingualText("1", "2", "Comment", blockCommentZhCn),
                compileUnit,
                PlcBlockXmlHelpers.BuildMultilingualText("8", "9", "Title", blockTitleZhCn));

            return new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                new XElement("Document",
                    new XElement("Engineering", new XAttribute("version", "V21")),
                    new XElement("DocumentInfo",
                        new XElement("Created", "2000-01-01T00:00:00.0000000Z"),
                        new XElement("ExportSetting", "None"),
                        new XElement("InstalledProducts")),
                    new XElement("SW.Blocks.FC",
                        new XAttribute("ID", "0"),
                        new XElement("AttributeList",
                            new XElement("Interface",
                                new XElement(InterfaceNs + "Sections",
                                    BuildSection("Input", inputs),
                                    BuildSection("Output", outputs),
                                    BuildSection("InOut", Array.Empty<PlcBlockMemberDefinition>()),
                                    BuildSection("Temp", Array.Empty<PlcBlockMemberDefinition>()),
                                    BuildSection("Constant", Array.Empty<PlcBlockMemberDefinition>()),
                                    BuildSection("Return", new[] { new PlcBlockMemberDefinition("Ret_Val", "Void") }))),
                            new XElement("MemoryLayout", "Optimized"),
                            new XElement("Name", blockName),
                            new XElement("Namespace"),
                            new XElement("Number", blockNumber),
                            new XElement("ProgrammingLanguage", "SCL"),
                            new XElement("SetENOAutomatically", "false")),
                        blockObjList)));
        }

        public static string ComposeXml(
            string blockName,
            int blockNumber,
            IEnumerable<PlcBlockMemberDefinition> inputMembers,
            IEnumerable<PlcBlockMemberDefinition> outputMembers,
            string structuredTextInnerXml,
            string blockCommentZhCn = "",
            string blockTitleZhCn = "",
            string networkCommentZhCn = "",
            string networkTitleZhCn = "")
        {
            using var writer = new Utf8StringWriter();
            Compose(blockName, blockNumber, inputMembers, outputMembers, structuredTextInnerXml,
                blockCommentZhCn, blockTitleZhCn, networkCommentZhCn, networkTitleZhCn).Save(writer, SaveOptions.None);
            return writer.ToString();
        }

        public static JsonObject RunProbe(string fixtureDirectory, string reportDirectory)
        {
            Directory.CreateDirectory(reportDirectory);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var goldenPath = Path.Combine(fixtureDirectory, "FC_StartStop.xml");
            var generatedPath = Path.Combine(reportDirectory, "FC_StartStop.composed_" + stamp + ".xml");
            var jsonPath = Path.Combine(reportDirectory, "plc_fc_block_composer_probe_" + stamp + ".json");
            var mdPath = Path.Combine(reportDirectory, "plc_fc_block_composer_probe_" + stamp + ".md");

            var st = new StructuredTextXmlBuilder()
                .IfHeader("EStop")
                .Assignment("Run", "FALSE", indent: 2)
                .ElseLine()
                .IfHeader("Stop", indent: 2)
                .Assignment("Run", "FALSE", indent: 4)
                .EndIf(indent: 2)
                .IfHeader("Start", indent: 2)
                .Assignment("Run", "TRUE", indent: 4)
                .EndIf(indent: 2)
                .Token("END_IF").Token(";")
                .BuildInnerXml();

            var xml = ComposeXml(
                "FC_StartStop",
                1,
                new[]
                {
                    new PlcBlockMemberDefinition("Start", "Bool"),
                    new PlcBlockMemberDefinition("Stop", "Bool"),
                    new PlcBlockMemberDefinition("EStop", "Bool")
                },
                new[] { new PlcBlockMemberDefinition("Run", "Bool") },
                st);
            File.WriteAllText(generatedPath, xml, Encoding.UTF8);

            var golden = AnalyzeFcBlock(goldenPath);
            var generated = AnalyzeFcBlock(generatedPath);
            var semanticEqual = CompareSemantics(golden, generated);

            var root = new JsonObject
            {
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["mode"] = "offline-plc-fc-block-composer-probe",
                ["goldenPath"] = goldenPath,
                ["generatedPath"] = generatedPath,
                ["safetyPolicy"] = new JsonObject
                {
                    ["tia"] = "Genera y analiza XML FC sin conexión; no conecta con TIA Portal ni importa bloques PLC.",
                    ["write"] = "Solo escribe muestras e informes de sondeo en reports; no modifica TMP_EXPORT ni paquetes de entrega."
                },
                ["golden"] = golden,
                ["generated"] = generated,
                ["semanticEqual"] = semanticEqual,
                ["ok"] = golden["ok"]?.GetValue<bool>() == true &&
                       generated["ok"]?.GetValue<bool>() == true &&
                       semanticEqual
            };

            File.WriteAllText(jsonPath, root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), Encoding.UTF8);
            File.WriteAllText(mdPath, BuildProbeMarkdown(root, jsonPath), Encoding.UTF8);
            root["jsonPath"] = jsonPath;
            root["markdownPath"] = mdPath;
            return root;
        }

        public static JsonObject AnalyzeFcBlock(string path)
        {
            var root = new JsonObject
            {
                ["path"] = path,
                ["exists"] = File.Exists(path)
            };
            if (!File.Exists(path))
            {
                root["ok"] = false;
                root["error"] = "El archivo no existe.";
                return root;
            }

            try
            {
                var doc = XDocument.Load(path, LoadOptions.PreserveWhitespace);
                var fc = doc.Descendants().FirstOrDefault(x => x.Name.LocalName == "SW.Blocks.FC");
                var attrs = fc?.Element("AttributeList");
                var members = doc.Descendants()
                    .Where(x => x.Name.LocalName == "Section")
                    .SelectMany(section => section.Elements().Where(x => x.Name.LocalName == "Member")
                        .Select(member => new JsonObject
                        {
                            ["section"] = section.Attribute("Name")?.Value ?? "",
                            ["name"] = member.Attribute("Name")?.Value ?? "",
                            ["datatype"] = member.Attribute("Datatype")?.Value ?? ""
                        }))
                    .ToArray();
                var st = StructuredTextXmlBuilder.AnalyzeStructuredText(path);

                root["ok"] = fc != null && attrs != null && st["ok"]?.GetValue<bool>() == true;
                root["blockName"] = attrs?.Element("Name")?.Value ?? "";
                root["number"] = attrs?.Element("Number")?.Value ?? "";
                root["programmingLanguage"] = attrs?.Element("ProgrammingLanguage")?.Value ?? "";
                root["memoryLayout"] = attrs?.Element("MemoryLayout")?.Value ?? "";
                root["compileUnitCount"] = doc.Descendants().Count(x => x.Name.LocalName == "SW.Blocks.CompileUnit");
                root["members"] = new JsonArray(members);
                root["structuredText"] = st;
                return root;
            }
            catch (Exception ex)
            {
                root["ok"] = false;
                root["error"] = ex.Message;
                return root;
            }
        }

        private static XElement BuildSection(string name, IReadOnlyCollection<PlcBlockMemberDefinition> members)
        {
            if (members.Count == 0)
                return new XElement(InterfaceNs + "Section", new XAttribute("Name", name));
            var section = new XElement(InterfaceNs + "Section", new XAttribute("Name", name));
            foreach (var m in members)
            {
                var memEl = new XElement(InterfaceNs + "Member",
                    new XAttribute("Name", m.Name),
                    new XAttribute("Datatype", m.Datatype));
                PlcBlockXmlHelpers.AppendMemberCommentIfAny(memEl, m.CommentZhCn);
                section.Add(memEl);
            }
            return section;
        }

        private static bool CompareSemantics(JsonObject golden, JsonObject generated)
        {
            return golden["blockName"]?.ToString() == generated["blockName"]?.ToString() &&
                   golden["number"]?.ToString() == generated["number"]?.ToString() &&
                   golden["programmingLanguage"]?.ToString() == generated["programmingLanguage"]?.ToString() &&
                   golden["memoryLayout"]?.ToString() == generated["memoryLayout"]?.ToString() &&
                   golden["compileUnitCount"]?.ToString() == generated["compileUnitCount"]?.ToString() &&
                   NormalizeMembers(golden).SequenceEqual(NormalizeMembers(generated), StringComparer.Ordinal) &&
                   CompareStructuredText(golden, generated);
        }

        private static bool CompareStructuredText(JsonObject golden, JsonObject generated)
        {
            var a = golden["structuredText"] as JsonObject ?? new JsonObject();
            var b = generated["structuredText"] as JsonObject ?? new JsonObject();
            return NormalizeArray(a, "tokens").SequenceEqual(NormalizeArray(b, "tokens"), StringComparer.Ordinal) &&
                   NormalizeArray(a, "variables").SequenceEqual(NormalizeArray(b, "variables"), StringComparer.Ordinal) &&
                   NormalizeArray(a, "constants").SequenceEqual(NormalizeArray(b, "constants"), StringComparer.Ordinal);
        }

        private static string[] NormalizeMembers(JsonObject root)
        {
            return (root["members"] as JsonArray ?? new JsonArray())
                .OfType<JsonObject>()
                .Select(x => x["section"] + "|" + x["name"] + "|" + x["datatype"])
                .ToArray();
        }

        private static string[] NormalizeArray(JsonObject root, string name)
        {
            return (root[name] as JsonArray ?? new JsonArray())
                .Select(x => x?.ToString() ?? "")
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToArray();
        }

        private static string BuildProbeMarkdown(JsonObject root, string jsonPath)
        {
            var md = new StringBuilder();
            md.AppendLine("# Sondeo del compositor de bloques PLC FC");
            md.AppendLine();
            md.AppendLine("Generado: " + root["timestamp"]);
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Seguridad");
            md.AppendLine("- Genera y analiza XML FC sin conexión; no conecta con TIA Portal ni importa bloques PLC.");
            md.AppendLine("- Solo escribe muestras e informes de sondeo en reports; no modifica TMP_EXPORT ni paquetes de entrega.");
            md.AppendLine();
            md.AppendLine("## Resumen");
            md.AppendLine("- OK: " + root["ok"]);
            md.AppendLine("- Equivalencia semántica con la referencia: " + root["semanticEqual"]);
            md.AppendLine("- Referencia: " + root["goldenPath"]);
            md.AppendLine("- Generado: " + root["generatedPath"]);
            md.AppendLine();
            if (root["generated"] is JsonObject generated)
            {
                md.AppendLine("## Bloque generado");
                md.AppendLine("- Nombre: " + generated["blockName"]);
                md.AppendLine("- Número: " + generated["number"]);
                md.AppendLine("- Lenguaje: " + generated["programmingLanguage"]);
                md.AppendLine("- Unidades de compilación: " + generated["compileUnitCount"]);
            }

            return md.ToString();
        }

        private static void ValidateMembers(IReadOnlyCollection<PlcBlockMemberDefinition> members)
        {
            var duplicates = members.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Where(x => x.Count() > 1)
                .Select(x => x.Key)
                .ToArray();
            if (duplicates.Length > 0)
                throw new ArgumentException("Nombres de miembros de la interfaz FC duplicados: " + string.Join(", ", duplicates));

            foreach (var member in members)
            {
                if (string.IsNullOrWhiteSpace(member.Name))
                    throw new ArgumentException("El nombre del miembro de la interfaz FC no puede estar vacío.");
                if (string.IsNullOrWhiteSpace(member.Datatype))
                    throw new ArgumentException("El tipo de datos del miembro de la interfaz FC no puede estar vacío: " + member.Name);
            }
        }

        private sealed class Utf8StringWriter : StringWriter
        {
            public override Encoding Encoding => Encoding.UTF8;
        }
    }

    public sealed class PlcBlockMemberDefinition
    {
        public PlcBlockMemberDefinition(string name, string datatype, string commentZhCn = "")
        {
            Name = name;
            Datatype = datatype;
            CommentZhCn = commentZhCn ?? "";
        }

        public string Name { get; }
        public string Datatype { get; }
        public string CommentZhCn { get; }
    }

    /// <summary>
    /// Funciones compartidas de XML PLC: comentarios de miembros y MultilingualText de títulos y comentarios en chino de bloques y redes.
    /// </summary>
    internal static class PlcBlockXmlHelpers
    {
        public static readonly System.Xml.Linq.XNamespace InterfaceNs =
            "http://www.siemens.com/automation/Openness/SW/Interface/v5";

        // Añadir un comentario zh-CN al elemento Member si no está vacío.
        public static void AppendMemberCommentIfAny(System.Xml.Linq.XElement member, string commentZhCn)
        {
            if (string.IsNullOrWhiteSpace(commentZhCn)) return;
            member.Add(new System.Xml.Linq.XElement(InterfaceNs + "Comment",
                new System.Xml.Linq.XElement(InterfaceNs + "MultiLanguageText",
                    new System.Xml.Linq.XAttribute("Lang", "zh-CN"),
                    commentZhCn)));
        }

        // Construir nodos MultilingualText de bloque o red en ObjectList (CompositionName=Comment / Title).
        public static System.Xml.Linq.XElement BuildMultilingualText(string id, string itemId, string compositionName, string textZhCn)
        {
            return new System.Xml.Linq.XElement("MultilingualText",
                new System.Xml.Linq.XAttribute("ID", id),
                new System.Xml.Linq.XAttribute("CompositionName", compositionName),
                new System.Xml.Linq.XElement("ObjectList",
                    new System.Xml.Linq.XElement("MultilingualTextItem",
                        new System.Xml.Linq.XAttribute("ID", itemId),
                        new System.Xml.Linq.XAttribute("CompositionName", "Items"),
                        new System.Xml.Linq.XElement("AttributeList",
                            new System.Xml.Linq.XElement("Culture", "zh-CN"),
                            new System.Xml.Linq.XElement("Text", textZhCn ?? "")))));
        }
    }
}
