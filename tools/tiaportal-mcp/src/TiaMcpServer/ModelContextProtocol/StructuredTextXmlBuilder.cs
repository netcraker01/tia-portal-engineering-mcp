using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Constructor de fragmentos XML SCL StructuredText/v4.
    /// La primera versión solo cubre IF/ELSE, asignaciones, variables locales, constantes y saltos de línea con sangría, para atender primero los casos mínimos verificables.
    /// </summary>
    public sealed class StructuredTextXmlBuilder
    {
        private int _uid;
        private readonly StringBuilder _xml = new StringBuilder();

        public StructuredTextXmlBuilder(int firstUid = 21)
        {
            _uid = firstUid;
        }

        public StructuredTextXmlBuilder Token(string text)
        {
            _xml.Append("<Token Text=\"").Append(Escape(text)).Append("\" UId=\"").Append(Next()).AppendLine("\" />");
            return this;
        }

        public StructuredTextXmlBuilder Blank(int count = 1)
        {
            if (count <= 1)
                _xml.Append("<Blank UId=\"").Append(Next()).AppendLine("\" />");
            else
                _xml.Append("<Blank Num=\"").Append(count).Append("\" UId=\"").Append(Next()).AppendLine("\" />");
            return this;
        }

        public StructuredTextXmlBuilder NewLine()
        {
            _xml.Append("<NewLine UId=\"").Append(Next()).AppendLine("\" />");
            return this;
        }

        public StructuredTextXmlBuilder LocalVariable(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("El nombre de la variable local SCL no puede estar vacío.", nameof(name));
            return LocalVariable(new[] { name });
        }

        // Ruta de varios segmentos de una variable local: sirve para salidas de FB multiinstancia (#trig.Q), miembros de STRUCT locales, etc.
        // El esquema de V21 exige separar los Component de un Symbol con <Token Text="."/>.
        public StructuredTextXmlBuilder LocalVariable(params string[] components)
        {
            if (components == null || components.Length == 0)
                throw new ArgumentException("El nombre de la variable local SCL no puede estar vacío.", nameof(components));
            foreach (var c in components)
            {
                if (string.IsNullOrWhiteSpace(c))
                    throw new ArgumentException("Un segmento de la ruta de la variable local SCL no puede estar vacío.", nameof(components));
                EnsureLocalSymbolSegment(c);
            }

            _xml.Append("<Access Scope=\"LocalVariable\" UId=\"").Append(Next()).AppendLine("\">");
            _xml.Append("<Symbol UId=\"").Append(Next()).AppendLine("\">");
            for (var i = 0; i < components.Length; i++)
            {
                if (i > 0)
                    _xml.Append("<Token Text=\".\" UId=\"").Append(Next()).AppendLine("\" />");
                _xml.Append("<Component Name=\"").Append(Escape(components[i])).Append("\" UId=\"").Append(Next()).AppendLine("\" />");
            }
            _xml.AppendLine("</Symbol>");
            _xml.AppendLine("</Access>");
            return this;
        }

        // Acceso a variable global: admite un solo segmento ("I_Start") o una ruta de varios segmentos ("DB_Motor.Speed" → ["DB_Motor","Speed"]).
        // El esquema de V21 exige separar los Component de un Symbol con <Token Text="."/>; las globales de un solo segmento suelen llevar
        // <BooleanAttribute Name="HasQuotes">true</BooleanAttribute> para indicar que se escriben entre comillas.
        public StructuredTextXmlBuilder GlobalVariable(params string[] components)
        {
            if (components == null || components.Length == 0)
                throw new ArgumentException("El nombre de la variable global SCL no puede estar vacío.", nameof(components));
            foreach (var c in components)
                if (string.IsNullOrWhiteSpace(c))
                    throw new ArgumentException("Un segmento de la ruta de la variable global SCL no puede estar vacío.", nameof(components));

            _xml.Append("<Access Scope=\"GlobalVariable\" UId=\"").Append(Next()).AppendLine("\">");
            _xml.Append("<Symbol UId=\"").Append(Next()).AppendLine("\">");
            for (var i = 0; i < components.Length; i++)
            {
                if (i > 0)
                    _xml.Append("<Token Text=\".\" UId=\"").Append(Next()).AppendLine("\" />");
                if (i == 0 && components.Length == 1)
                {
                    // Global de un solo segmento: incluye el marcador HasQuotes
                    _xml.Append("<Component Name=\"").Append(Escape(components[i])).Append("\" UId=\"").Append(Next()).AppendLine("\">");
                    _xml.Append("<BooleanAttribute Name=\"HasQuotes\" UId=\"").Append(Next()).AppendLine("\">true</BooleanAttribute>");
                    _xml.AppendLine("</Component>");
                }
                else
                {
                    _xml.Append("<Component Name=\"").Append(Escape(components[i])).Append("\" UId=\"").Append(Next()).AppendLine("\" />");
                }
            }
            _xml.AppendLine("</Symbol>");
            _xml.AppendLine("</Access>");
            return this;
        }

        // Symbol inteligente: decide el scope automáticamente según las convenciones de TIA. Formas de entrada admitidas:
        //   "I_Start"           → variable global, un segmento
        //   "DB.member"         → variable global, varios segmentos (todo entre comillas)
        //   "DB".member         → variable global, varios segmentos (solo el nombre del DB entre comillas; habitual en texto SCL de TIA)
        //   "DB.m1".m2          → variable global, varios segmentos (parcialmente entre comillas)
        //   var / #var          → variable local, un segmento
        //   #trig.Q / var.m     → variable local, varios segmentos
        // Regla: si la entrada original contiene ", se considera global; los puntos siempre separan segmentos.
        public StructuredTextXmlBuilder Symbol(string nameSpec)
        {
            if (string.IsNullOrWhiteSpace(nameSpec))
                throw new ArgumentException("El nombre de la variable SCL no puede estar vacío.", nameof(nameSpec));
            var trimmed = nameSpec.Trim();
            if (trimmed.StartsWith("#")) trimmed = trimmed.Substring(1);
            var hasQuote = trimmed.Contains('"');
            // Se eliminan todas las comillas y después se divide por .
            var stripped = trimmed.Replace("\"", "");
            var parts = stripped.Split('.');
            if (hasQuote) return GlobalVariable(parts);
            if (parts.Length > 1) return LocalVariable(parts);
            return LocalVariable(stripped);
        }

        // Salvaguarda: un segmento de variable local debe ser un identificador SCL válido. Todos los {sym} de condition / source / line pasan por esta validación,
        // para adelantar a la fase de dryRun sin conexión el error silencioso de «toda una expresión tomada como un único nombre de variable», que de otro modo aparecería al compilar en TIA.
        // Los nombres de símbolos globales (entre comillas) admiten espacios y caracteres especiales, por lo que solo se validan los segmentos locales y no se llama desde GlobalVariable.
        private static void EnsureLocalSymbolSegment(string segment)
        {
            var s = segment.Trim();
            bool valid = s.Length > 0 && (char.IsLetter(s[0]) || s[0] == '_');
            for (var i = 1; valid && i < s.Length; i++)
                if (!char.IsLetterOrDigit(s[i]) && s[i] != '_')
                    valid = false;

            if (!valid)
                throw new ArgumentException(
                    "Símbolo local SCL no válido: \"" + segment + "\". Contiene operadores, espacios o paréntesis y parece una expresión, no un único nombre de variable. " +
                    "condition / source / {sym} solo aceptan un único nombre de variable; para expresiones complejas usa op:\"line\" + items[]; " +
                    "para CASE/FOR/WHILE o llamadas a funciones (ABS/LIMIT/TON, etc.) usa SCL externo (ImportPlcExternalSource + GenerateBlocksFromExternalSource).",
                    nameof(segment));

            if (string.Equals(s, "TRUE", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "FALSE", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(
                    "El literal booleano SCL \"" + segment + "\" no puede usarse como símbolo. Para asignaciones usa literalValue/value; en línea usa {lit:\"" + s.ToUpperInvariant() + "\"}.",
                    nameof(segment));
        }

        public StructuredTextXmlBuilder LiteralConstant(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("La constante SCL no puede estar vacía.", nameof(value));

            _xml.Append("<Access Scope=\"LiteralConstant\" UId=\"").Append(Next()).AppendLine("\">");
            _xml.Append("<Constant UId=\"").Append(Next()).AppendLine("\">");
            _xml.Append("<ConstantValue UId=\"").Append(Next()).Append("\">").Append(Escape(value)).AppendLine("</ConstantValue>");
            _xml.AppendLine("</Constant>");
            _xml.AppendLine("</Access>");
            return this;
        }

        public StructuredTextXmlBuilder Assignment(string target, string literalValue, int indent = 0)
        {
            if (indent > 0) Blank(indent);
            // target determina el scope mediante Symbol ("x" global / x local)
            Symbol(target).Blank().Token(":=").Blank().LiteralConstant(literalValue).Token(";").NewLine();
            return this;
        }

        // Asignación símbolo -> símbolo, por ejemplo "Q_RunLamp4" := "Q_RunLamp3". target y source se identifican cada uno mediante Symbol.
        public StructuredTextXmlBuilder AssignFromSymbol(string target, string source, int indent = 0)
        {
            if (indent > 0) Blank(indent);
            Symbol(target).Blank().Token(":=").Blank().Symbol(source).Token(";").NewLine();
            return this;
        }

        public StructuredTextXmlBuilder IfHeader(string conditionVariable, int indent = 0)
        {
            if (indent > 0) Blank(indent);
            Token("IF").Blank().Symbol(conditionVariable).Blank().Token("THEN").NewLine();
            return this;
        }

        // Nuevo: ELSIF, de uso habitual en prioridades de varios tramos
        public StructuredTextXmlBuilder ElsIfHeader(string conditionVariable, int indent = 0)
        {
            if (indent > 0) Blank(indent);
            Token("ELSIF").Blank().Symbol(conditionVariable).Blank().Token("THEN").NewLine();
            return this;
        }

        public StructuredTextXmlBuilder ElseLine(int indent = 0)
        {
            if (indent > 0) Blank(indent);
            Token("ELSE").NewLine();
            return this;
        }

        public StructuredTextXmlBuilder EndIf(int indent = 0)
        {
            if (indent > 0) Blank(indent);
            Token("END_IF").Token(";").NewLine();
            return this;
        }

        public string BuildInnerXml()
        {
            return _xml.ToString();
        }

        public string BuildStructuredTextXml()
        {
            return "<StructuredText xmlns=\"http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v4\">" +
                   Environment.NewLine +
                   BuildInnerXml() +
                   "</StructuredText>";
        }

        public static JsonObject RunProbe(string fixtureDirectory, string reportDirectory)
        {
            Directory.CreateDirectory(reportDirectory);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var goldenPath = Path.Combine(fixtureDirectory, "FC_StartStop.xml");
            var generatedPath = Path.Combine(reportDirectory, "StructuredText_StartStop.generated_" + stamp + ".xml");
            var jsonPath = Path.Combine(reportDirectory, "structured_text_builder_probe_" + stamp + ".json");
            var mdPath = Path.Combine(reportDirectory, "structured_text_builder_probe_" + stamp + ".md");

            var generatedXml = new StructuredTextXmlBuilder()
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
                .BuildStructuredTextXml();

            File.WriteAllText(generatedPath, generatedXml, Encoding.UTF8);
            var golden = AnalyzeStructuredText(goldenPath);
            var generated = AnalyzeStructuredText(generatedPath);
            var semanticEqual = CompareSemantics(golden, generated);

            var root = new JsonObject
            {
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["mode"] = "offline-structured-text-builder-probe",
                ["goldenPath"] = goldenPath,
                ["generatedPath"] = generatedPath,
                ["safetyPolicy"] = new JsonObject
                {
                    ["tia"] = "Genera y analiza XML StructuredText sin conexión; no se conecta a TIA Portal ni importa bloques PLC.",
                    ["write"] = "Solo escribe las muestras generadas y los informes de la sonda en el directorio reports; no modifica TMP_EXPORT ni el paquete de entrega."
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

        public static JsonObject AnalyzeStructuredText(string path)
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
                var structuredText = doc.Descendants().FirstOrDefault(x => x.Name.LocalName == "StructuredText");
                var tokens = doc.Descendants().Where(x => x.Name.LocalName == "Token")
                    .Select(x => x.Attribute("Text")?.Value ?? "")
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .ToArray();
                var variables = doc.Descendants().Where(x => x.Name.LocalName == "Component")
                    .Select(x => x.Attribute("Name")?.Value ?? "")
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .ToArray();
                var constants = doc.Descendants().Where(x => x.Name.LocalName == "ConstantValue")
                    .Select(x => x.Value)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .ToArray();

                root["ok"] = structuredText != null && tokens.Length > 0;
                root["tokens"] = new JsonArray(tokens.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
                root["variables"] = new JsonArray(variables.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
                root["constants"] = new JsonArray(constants.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
                root["assignmentCount"] = tokens.Count(x => x == ":=");
                root["ifCount"] = tokens.Count(x => x == "IF");
                root["endIfCount"] = tokens.Count(x => x == "END_IF");
                return root;
            }
            catch (Exception ex)
            {
                root["ok"] = false;
                root["error"] = ex.Message;
                return root;
            }
        }

        private static bool CompareSemantics(JsonObject golden, JsonObject generated)
        {
            return NormalizeArray(golden, "tokens").SequenceEqual(NormalizeArray(generated, "tokens"), StringComparer.Ordinal) &&
                   NormalizeArray(golden, "variables").SequenceEqual(NormalizeArray(generated, "variables"), StringComparer.Ordinal) &&
                   NormalizeArray(golden, "constants").SequenceEqual(NormalizeArray(generated, "constants"), StringComparer.Ordinal) &&
                   golden["assignmentCount"]?.ToString() == generated["assignmentCount"]?.ToString() &&
                   golden["ifCount"]?.ToString() == generated["ifCount"]?.ToString() &&
                   golden["endIfCount"]?.ToString() == generated["endIfCount"]?.ToString();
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
            md.AppendLine("# Sonda del builder de StructuredText");
            md.AppendLine();
            md.AppendLine("Generado: " + root["timestamp"]);
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Seguridad");
            md.AppendLine("- Genera y analiza XML StructuredText sin conexión; no se conecta a TIA Portal ni importa bloques PLC.");
            md.AppendLine("- Solo escribe las muestras generadas y los informes de la sonda en el directorio reports; no modifica TMP_EXPORT ni el paquete de entrega.");
            md.AppendLine();
            md.AppendLine("## Resumen");
            md.AppendLine("- Correcto: " + root["ok"]);
            md.AppendLine("- Semánticamente igual al golden: " + root["semanticEqual"]);
            md.AppendLine("- Golden: " + root["goldenPath"]);
            md.AppendLine("- Generado: " + root["generatedPath"]);
            md.AppendLine();
            if (root["generated"] is JsonObject generated)
            {
                md.AppendLine("## Semántica generada");
                md.AppendLine("- Número de IF: " + generated["ifCount"]);
                md.AppendLine("- Número de END_IF: " + generated["endIfCount"]);
                md.AppendLine("- Número de asignaciones: " + generated["assignmentCount"]);
                md.AppendLine("- Variables: " + string.Join(", ", NormalizeArray(generated, "variables")));
                md.AppendLine("- Constantes: " + string.Join(", ", NormalizeArray(generated, "constants")));
            }

            return md.ToString();
        }

        private int Next()
        {
            return _uid++;
        }

        private static string Escape(string value)
        {
            return SecurityElement.Escape(value) ?? "";
        }
    }
}
