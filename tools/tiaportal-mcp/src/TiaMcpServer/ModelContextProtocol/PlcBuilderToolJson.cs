using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Capa de adaptación JSON de las herramientas MCP de PLC Builder.
    /// Aquí se centralizan la validación de campos y la localización de errores, para que la capa de herramientas no siga acumulando lógica de análisis dispersa.
    /// </summary>
    internal static class PlcBuilderToolJson
    {
        public static JsonObject BuildUdt(string json)
        {
            var root = ParseObject(json, "$");
            var udtName = ReadString(root, "$.name", "name", "udtName");
            var members = ReadArray(root, "members", "$.members")
                .Select((x, i) => new PlcUdtMemberDefinition(
                    ReadString(AsObject(x, "$.members[" + i + "]"), "$.members[" + i + "].name", "name"),
                    ReadString(AsObject(x, "$.members[" + i + "]"), "$.members[" + i + "].datatype", "datatype", "dataType"),
                    ReadBool(AsObject(x, "$.members[" + i + "]"), "externalWritable", defaultValue: false),
                    ReadOptionalString(AsObject(x, "$.members[" + i + "]"), "commentZhCn", "comment", "commentZh")))
                .ToArray();

            var xml = PlcUdtXmlBuilder.BuildXml(udtName, members);
            return BuildResult("plc-build-udt-xml", xml, new JsonObject
            {
                ["udtName"] = udtName,
                ["memberCount"] = members.Length
            });
        }

        public static JsonObject BuildTagTable(string json)
        {
            var root = ParseObject(json, "$");
            var tableName = ReadString(root, "$.tableName", "tableName", "name");
            var tags = ReadArray(root, "tags", "$.tags")
                .Select((x, i) =>
                {
                    var tag = AsObject(x, "$.tags[" + i + "]");
                    return new PlcTagDefinition(
                        ReadString(tag, "$.tags[" + i + "].name", "name"),
                        ReadString(tag, "$.tags[" + i + "].dataTypeName", "dataTypeName", "datatype", "dataType"),
                        ReadString(tag, "$.tags[" + i + "].logicalAddress", "logicalAddress", "address"));
                })
                .ToArray();

            var xml = PlcTagTableXmlBuilder.BuildXml(tableName, tags);
            return BuildResult("plc-build-tag-table-xml", xml, new JsonObject
            {
                ["tableName"] = tableName,
                ["tagCount"] = tags.Length
            });
        }

        public static JsonObject BuildGlobalDb(string json)
        {
            var root = ParseObject(json, "$");
            var dbName = ReadString(root, "$.dbName", "dbName", "name");
            var dbNumber = ReadInt(root, "$.dbNumber", "dbNumber", "number");
            var membersNode = root["staticMembers"] as JsonArray ?? root["members"] as JsonArray;
            if (membersNode == null)
                throw new ArgumentException("Falta el array JSON obligatorio: $.staticMembers (o $.members)");

            var members = membersNode
                .Select((x, i) =>
                {
                    var member = AsObject(x, "$.staticMembers[" + i + "]");
                    return new PlcDbMemberDefinition(
                        ReadString(member, "$.staticMembers[" + i + "].name", "name"),
                        ReadString(member, "$.staticMembers[" + i + "].datatype", "datatype", "dataType"),
                        ReadNullableBool(member, "externalWritable"),
                        ReadOptionalString(member, "commentZhCn", "comment", "commentZh"),
                        ReadOptionalString(member, "startValue"));
                })
                .ToArray();

            var xml = PlcGlobalDbXmlBuilder.BuildXml(dbName, dbNumber, members);
            return BuildResult("plc-build-global-db-xml", xml, new JsonObject
            {
                ["dbName"] = dbName,
                ["dbNumber"] = dbNumber,
                ["memberCount"] = members.Length
            });
        }

        public static JsonObject BuildStructuredText(string json, bool innerOnly = false)
        {
            var root = ParseObject(json, "$");
            var builder = BuildStructuredTextBuilder(root);
            var xml = innerOnly ? builder.BuildInnerXml() : builder.BuildStructuredTextXml();
            return BuildResult("plc-build-structured-text-xml", xml, new JsonObject
            {
                ["innerOnly"] = innerOnly,
                ["operationCount"] = (root["operations"] as JsonArray)?.Count ?? 0
            });
        }

        public static JsonObject BuildFlgNetCall(string json)
        {
            var root = ParseObject(json, "$");
            var callName = ReadString(root, "$.callName", "callName", "name");
            var parameters = ReadArray(root, "parameters", "$.parameters")
                .Select((x, i) => ReadFlgNetParameter(AsObject(x, "$.parameters[" + i + "]"), i))
                .ToArray();

            var xml = FlgNetCallXmlBuilder.BuildXml(callName, parameters);
            return BuildResult("plc-build-flgnet-call-xml", xml, new JsonObject
            {
                ["callName"] = callName,
                ["parameterCount"] = parameters.Length
            });
        }

        public static JsonObject ComposeFcBlock(string json)
        {
            var root = ParseObject(json, "$");
            var blockName = ReadString(root, "$.blockName", "blockName", "name");
            var blockNumber = ReadInt(root, "$.blockNumber", "blockNumber", "number");
            var inputs = ReadMembers(root, "inputs", "$.inputs");
            var outputs = ReadMembers(root, "outputs", "$.outputs");
            var structuredTextInnerXml = ReadStructuredTextInnerXml(root);
            var blockComment = ReadOptionalString(root, "commentZhCn", "blockCommentZhCn", "comment");
            var blockTitle = ReadOptionalString(root, "titleZhCn", "blockTitleZhCn", "title");
            var netComment = ReadOptionalString(root, "networkCommentZhCn", "networkComment");
            var netTitle = ReadOptionalString(root, "networkTitleZhCn", "networkTitle");

            var xml = PlcFcBlockXmlComposer.ComposeXml(blockName, blockNumber, inputs, outputs, structuredTextInnerXml,
                blockComment, blockTitle, netComment, netTitle);
            return BuildResult("plc-compose-fc-block-xml", xml, new JsonObject
            {
                ["blockName"] = blockName,
                ["blockNumber"] = blockNumber,
                ["inputCount"] = inputs.Length,
                ["outputCount"] = outputs.Length
            });
        }

        public static JsonObject ComposeLadFcBlock(string json)
        {
            var root = ParseObject(json, "$");
            var blockName = ReadString(root, "$.blockName", "blockName", "name");
            var blockNumber = ReadInt(root, "$.blockNumber", "blockNumber", "number");
            var inputs = ReadOptionalMembers(root, "inputs", "$.inputs");
            var outputs = ReadOptionalMembers(root, "outputs", "$.outputs");
            var blockComment = ReadOptionalString(root, "commentZhCn", "blockCommentZhCn", "comment");
            var blockTitle = ReadOptionalString(root, "titleZhCn", "blockTitleZhCn", "title");

            var nets = ReadArray(root, "networks", "$.networks");
            if (nets.Count == 0)
                throw new ArgumentException("Un FC LAD necesita al menos 1 elemento en networks[]");

            var built = new System.Collections.Generic.List<PlcLadFcBlockXmlComposer.LadNetwork>();
            for (var i = 0; i < nets.Count; i++)
            {
                var n = AsObject(nets[i], "$.networks[" + i + "]");
                var netTitle = ReadOptionalString(n, "titleZhCn", "title");
                var netComment = ReadOptionalString(n, "commentZhCn", "comment");
                // Cada network es una llamada a FC: se usa FlgNetCallXmlBuilder
                var callJson = n["callJson"] as JsonObject ?? n["call"] as JsonObject;
                if (callJson == null)
                    throw new ArgumentException("$.networks[" + i + "] no tiene el objeto callJson");
                var callName = ReadString(callJson, "$.networks[" + i + "].callJson.callName", "callName", "name");
                var parametersArray = callJson["parameters"] as JsonArray;
                var parameters = parametersArray == null
                    ? Array.Empty<FlgNetCallParameter>()
                    : parametersArray
                        .Select((x, j) => ReadFlgNetParameter(AsObject(x, "$.networks[" + i + "].callJson.parameters[" + j + "]"), j))
                        .ToArray();
                var flgNet = FlgNetCallXmlBuilder.BuildFlgNet(callName, parameters);
                built.Add(new PlcLadFcBlockXmlComposer.LadNetwork(flgNet, netTitle, netComment));
            }

            var xml = PlcLadFcBlockXmlComposer.ComposeXml(blockName, blockNumber, inputs, outputs, built, blockComment, blockTitle);
            return BuildResult("plc-compose-lad-fc-block-xml", xml, new JsonObject
            {
                ["blockName"] = blockName,
                ["blockNumber"] = blockNumber,
                ["networkCount"] = built.Count,
                ["inputCount"] = inputs.Length,
                ["outputCount"] = outputs.Length
            });
        }

        public static JsonObject ComposeFbBlock(string json)
        {
            var root = ParseObject(json, "$");
            var blockName = ReadString(root, "$.blockName", "blockName", "name");
            var blockNumber = ReadInt(root, "$.blockNumber", "blockNumber", "number");
            var inputs = ReadOptionalMembers(root, "inputs", "$.inputs");
            var outputs = ReadOptionalMembers(root, "outputs", "$.outputs");
            var inouts = ReadOptionalMembers(root, "inouts", "$.inouts", "inOuts", "inOut");
            var statics = ReadOptionalMembers(root, "statics", "$.statics", "staticMembers", "static");
            var temps = ReadOptionalMembers(root, "temps", "$.temps", "tempMembers", "temp");
            var structuredTextInnerXml = ReadStructuredTextInnerXml(root);
            var blockComment = ReadOptionalString(root, "commentZhCn", "blockCommentZhCn", "comment");
            var blockTitle = ReadOptionalString(root, "titleZhCn", "blockTitleZhCn", "title");
            var netComment = ReadOptionalString(root, "networkCommentZhCn", "networkComment");
            var netTitle = ReadOptionalString(root, "networkTitleZhCn", "networkTitle");

            var xml = PlcFbBlockXmlComposer.ComposeXml(blockName, blockNumber, inputs, outputs, inouts, statics, temps, structuredTextInnerXml,
                blockComment, blockTitle, netComment, netTitle);
            return BuildResult("plc-compose-fb-block-xml", xml, new JsonObject
            {
                ["blockName"] = blockName,
                ["blockNumber"] = blockNumber,
                ["inputCount"] = inputs.Length,
                ["outputCount"] = outputs.Length,
                ["inOutCount"] = inouts.Length,
                ["staticCount"] = statics.Length,
                ["tempCount"] = temps.Length
            });
        }

        private static StructuredTextXmlBuilder BuildStructuredTextBuilder(JsonObject root)
        {
            var firstUid = ReadOptionalInt(root, "firstUid") ?? 21;
            var builder = new StructuredTextXmlBuilder(firstUid);
            var operations = ReadArray(root, "operations", "$.operations");
            for (var i = 0; i < operations.Count; i++)
            {
                var op = AsObject(operations[i], "$.operations[" + i + "]");
                var kind = ReadString(op, "$.operations[" + i + "].op", "op", "kind", "type").Trim().ToLowerInvariant();
                var indent = ReadOptionalInt(op, "indent") ?? 0;
                switch (kind)
                {
                    case "if":
                    case "ifheader":
                        builder.IfHeader(ReadString(op, "$.operations[" + i + "].condition", "condition", "conditionVariable", "variable"), indent);
                        break;
                    case "elsif":
                    case "elseif":
                    case "elsifheader":
                        builder.ElsIfHeader(ReadString(op, "$.operations[" + i + "].condition", "condition", "conditionVariable", "variable"), indent);
                        break;
                    case "else":
                        builder.ElseLine(indent);
                        break;
                    case "endif":
                    case "end_if":
                        builder.EndIf(indent);
                        break;
                    case "assign":
                    case "assignment":
                        {
                            var target = ReadString(op, "$.operations[" + i + "].target", "target");
                            var src = ReadOptionalString(op, "source", "fromSymbol");
                            if (!string.IsNullOrWhiteSpace(src))
                                builder.AssignFromSymbol(target, src, indent);
                            else
                                builder.Assignment(target, ReadString(op, "$.operations[" + i + "].literalValue", "literalValue", "value"), indent);
                        }
                        break;
                    case "token":
                        if (indent > 0) builder.Blank(indent);
                        builder.Token(ReadString(op, "$.operations[" + i + "].text", "text"));
                        break;
                    case "blank":
                        builder.Blank(ReadOptionalInt(op, "count") ?? 1);
                        break;
                    case "newline":
                    case "new_line":
                        builder.NewLine();
                        break;
                    case "global":
                        if (indent > 0) builder.Blank(indent);
                        builder.GlobalVariable(ReadString(op, "$.operations[" + i + "].name", "name").Split('.'));
                        break;
                    case "local":
                        if (indent > 0) builder.Blank(indent);
                        builder.LocalVariable(ReadString(op, "$.operations[" + i + "].name", "name"));
                        break;
                    case "symbol":
                        // Reconocimiento automático del ámbito: "x" global / x local
                        if (indent > 0) builder.Blank(indent);
                        builder.Symbol(ReadString(op, "$.operations[" + i + "].name", "name"));
                        break;
                    case "literal":
                        if (indent > 0) builder.Blank(indent);
                        builder.LiteralConstant(ReadString(op, "$.operations[" + i + "].value", "value", "literalValue"));
                        break;
                    case "line":
                        // Línea de expresión libre: array items[]; cada elemento puede ser:
                        //   {sym:"name"}     local / entre comillas es global; lo reconoce automáticamente Symbol()
                        //   {token:"AND"}    token de palabra clave / operador (añade Blank antes y después, salvo ( ) , ; )
                        //   {lit:"FALSE"}    constante literal
                        //   {raw:"("}        token sin procesar (no añade Blank automáticamente)
                        // Al final se añade automáticamente ; + newline (salvo que el último elemento ya sea ; o raw=";")
                        if (indent > 0) builder.Blank(indent);
                        EmitLine(builder, op, i);
                        break;
                    default:
                        throw new ArgumentException("Operación StructuredText no admitida en $.operations[" + i + "].op: " + kind);
                }
            }

            return builder;
        }

        // Línea de expresión libre SCL: análisis de items[] + Blank automático (salvo signos de puntuación pegados)
        private static void EmitLine(StructuredTextXmlBuilder builder, JsonObject lineOp, int opIndex)
        {
            var items = lineOp["items"] as JsonArray
                ?? throw new ArgumentException("Falta $.operations[" + opIndex + "].items");
            string? lastTokenText = null;
            for (var k = 0; k < items.Count; k++)
            {
                var item = items[k] as JsonObject
                    ?? throw new ArgumentException("$.operations[" + opIndex + "].items[" + k + "] debe ser un objeto");
                bool tightBefore = false; // Si el elemento actual debe ir pegado al anterior (p. ej. ) ; , )

                if (item["sym"] is JsonNode symN)
                {
                    if (k > 0 && !tightBefore) builder.Blank();
                    builder.Symbol(symN.ToString());
                    lastTokenText = null;
                }
                else if (item["token"] is JsonNode tokN)
                {
                    var t = tokN.ToString();
                    tightBefore = t == ")" || t == "," || t == ";";
                    if (k > 0 && !tightBefore) builder.Blank();
                    builder.Token(t);
                    lastTokenText = t;
                }
                else if (item["lit"] is JsonNode litN)
                {
                    if (k > 0) builder.Blank();
                    builder.LiteralConstant(litN.ToString());
                    lastTokenText = null;
                }
                else if (item["raw"] is JsonNode rawN)
                {
                    builder.Token(rawN.ToString()); // No añade Blank automáticamente
                    lastTokenText = rawN.ToString();
                }
                else
                {
                    throw new ArgumentException("$.operations[" + opIndex + "].items[" + k + "] necesita uno de sym / token / lit / raw");
                }
            }
            // Si el final no es ; se añade ;
            if (lastTokenText != ";")
                builder.Token(";");
            builder.NewLine();
        }

        private static FlgNetCallParameter ReadFlgNetParameter(JsonObject parameter, int index)
        {
            var name = ReadString(parameter, "$.parameters[" + index + "].name", "parameterName", "name");
            var section = ReadString(parameter, "$.parameters[" + index + "].section", "section");
            var dataType = ReadString(parameter, "$.parameters[" + index + "].dataType", "dataType", "datatype", "type");
            var sourceKind = ReadOptionalString(parameter, "sourceKind", "source", "kind").Trim().ToLowerInvariant();
            if (sourceKind == "constant" || sourceKind == "literal" || sourceKind == "literalconstant")
            {
                return FlgNetCallParameter.Constant(
                    name,
                    section,
                    dataType,
                    ReadString(parameter, "$.parameters[" + index + "].value", "value", "constantValue"));
            }

            var path = parameter["symbolPath"] as JsonArray;
            if (path != null)
            {
                return FlgNetCallParameter.Global(name, section, dataType, path.Select(x => x?.ToString() ?? "").Where(x => !string.IsNullOrWhiteSpace(x)).ToArray());
            }

            var symbol = ReadString(parameter, "$.parameters[" + index + "].symbol", "symbol", "path", "plcTag");
            return FlgNetCallParameter.Global(name, section, dataType, symbol.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries));
        }

        private static PlcBlockMemberDefinition[] ReadMembers(JsonObject root, string arrayName, string path)
        {
            return ReadArray(root, arrayName, path)
                .Select((x, i) =>
                {
                    var member = AsObject(x, path + "[" + i + "]");
                    return new PlcBlockMemberDefinition(
                        ReadString(member, path + "[" + i + "].name", "name"),
                        ReadString(member, path + "[" + i + "].datatype", "datatype", "dataType"),
                        ReadOptionalString(member, "commentZhCn", "comment", "commentZh"));
                })
                .ToArray();
        }

        private static PlcBlockMemberDefinition[] ReadOptionalMembers(JsonObject root, string defaultArrayName, string defaultPath, params string[] aliases)
        {
            var names = new[] { defaultArrayName }.Concat(aliases ?? Array.Empty<string>()).ToArray();
            var foundName = names.FirstOrDefault(name => root[name] is JsonArray);
            if (foundName == null)
                return Array.Empty<PlcBlockMemberDefinition>();

            return ReadMembers(root, foundName, "$." + foundName);
        }

        private static string ReadStructuredTextInnerXml(JsonObject root)
        {
            var direct = ReadOptionalString(root, "structuredTextInnerXml", "structuredTextXml", "sclInnerXml");
            if (!string.IsNullOrWhiteSpace(direct))
                return direct;

            if (root["structuredText"] is JsonObject structuredText)
                return BuildStructuredTextBuilder(structuredText).BuildInnerXml();

            throw new ArgumentException("Falta el contenido StructuredText obligatorio: $.structuredTextInnerXml o $.structuredText.operations");
        }

        private static JsonObject BuildResult(string mode, string xml, JsonObject summary)
        {
            var parseOk = true;
            string error = "";
            try
            {
                XDocument.Parse(xml);
            }
            catch (Exception ex)
            {
                try
                {
                    // El XML interior de StructuredText es un fragmento que Block Composer incrusta, por lo que admite varios nodos hermanos.
                    XDocument.Parse("<Fragment>" + xml + "</Fragment>");
                }
                catch
                {
                    parseOk = false;
                    error = ex.Message;
                }
            }

            return new JsonObject
            {
                ["ok"] = parseOk,
                ["mode"] = mode,
                ["offlineOnly"] = true,
                ["xmlParseOk"] = parseOk,
                ["error"] = string.IsNullOrWhiteSpace(error) ? null : JsonValue.Create(error),
                ["xml"] = xml,
                ["summary"] = summary,
                ["safetyPolicy"] = new JsonObject
                {
                    ["tia"] = "Generación de XML sin conexión: no se conecta a TIA Portal, no se abre el proyecto ni se importan objetos PLC.",
                    ["write"] = "Esta herramienta solo devuelve una cadena XML; no escribe en el proyecto ni en el paquete de entrega."
                }
            };
        }

        private static JsonObject ParseObject(string json, string path)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("Falta el objeto JSON obligatorio: " + path);

            var node = JsonNode.Parse(json);
            return AsObject(node, path);
        }

        private static JsonObject AsObject(JsonNode? node, string path)
        {
            return node as JsonObject ?? throw new ArgumentException("Se esperaba un objeto JSON en " + path);
        }

        private static JsonArray ReadArray(JsonObject root, string name, string path)
        {
            return root[name] as JsonArray ?? throw new ArgumentException("Falta el array JSON obligatorio: " + path);
        }

        private static string ReadString(JsonObject root, string path, params string[] names)
        {
            var value = ReadOptionalString(root, names);
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Falta la cadena JSON obligatoria: " + path);
            return value;
        }

        private static string ReadOptionalString(JsonObject root, params string[] names)
        {
            foreach (var name in names)
            {
                if (root.TryGetPropertyValue(name, out var node) && node != null)
                    return node.ToString();
            }

            return "";
        }

        private static int ReadInt(JsonObject root, string path, params string[] names)
        {
            var value = ReadOptionalInt(root, names);
            if (!value.HasValue)
                throw new ArgumentException("Falta el entero JSON obligatorio: " + path);
            return value.Value;
        }

        private static int? ReadOptionalInt(JsonObject root, params string[] names)
        {
            foreach (var name in names)
            {
                if (!root.TryGetPropertyValue(name, out var node) || node == null)
                    continue;

                if (node is JsonValue value && value.TryGetValue<int>(out var intValue))
                    return intValue;
                if (int.TryParse(node.ToString(), out var parsed))
                    return parsed;
            }

            return null;
        }

        private static bool ReadBool(JsonObject root, string name, bool defaultValue)
        {
            return ReadNullableBool(root, name) ?? defaultValue;
        }

        private static bool? ReadNullableBool(JsonObject root, string name)
        {
            if (!root.TryGetPropertyValue(name, out var node) || node == null)
                return null;
            if (node is JsonValue value && value.TryGetValue<bool>(out var boolValue))
                return boolValue;
            if (bool.TryParse(node.ToString(), out var parsed))
                return parsed;
            throw new ArgumentException("Se esperaba un booleano JSON en la propiedad '" + name + "'.");
        }
    }
}
