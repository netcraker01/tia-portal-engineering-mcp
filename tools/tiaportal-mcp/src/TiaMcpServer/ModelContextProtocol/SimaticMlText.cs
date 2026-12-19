using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Reconstruye como texto un operando o el cuerpo SCL/STL de una exportación SimaticML.
    ///
    /// Se separa en un archivo sin dependencias externas por dos motivos:
    /// 1) LadTextRenderer duplicaba la lectura de operandos LAD y cuerpos SCL, y con ella los mismos defectos.
    /// 2) Una reconstrucción incorrecta puede pasar inadvertida y no provoca errores de compilación.
    ///    Debe poder comprobarse con pruebas sin conexión, sin depender del SDK MCP ni de Openness.
    ///
    /// Defecto anterior: el texto de Access concatenaba todos los descendientes mediante <c>Descendants("Component")</c>.
    /// Solo sirve para accesos simbólicos simples; en llamadas a funciones inventaba símbolos inexistentes:
    /// <c>ABS(#A - #B)</c> y <c>MAX(IN1:=#A,IN2:=#B)</c> se convertían en <c>#A.B</c>;
    /// <c>SQRT(#R1)</c> se convertía en <c>#R1</c>, perdiendo la función. Una llamada con constantes,
    /// como <c>TON(IN:=#x, PT:=T#2S)</c>, podía reducirse a <c>T#2S</c> por Descendants("ConstantValue").
    /// Una revisión basada en esa lectura mostraría lógica inexistente.
    /// Solución: identificar la forma solo por hijos directos y reconstruir las llamadas siguiendo sus tokens.
    /// </summary>
    internal static class SimaticMlText
    {
        /// <summary>
        /// Lee un &lt;Access&gt;: devuelve el literal de una constante (literal=true) o el símbolo #local / "Global".
        /// Reconstruye llamadas y otras formas compuestas siguiendo los tokens (ABS(#x), #inst(IN:=#a, PT:=T#2S)).
        /// </summary>
        public static (string text, bool literal) ReadAccess(XElement acc)
        {
            var scope = acc.Attribute("Scope")?.Value ?? "";

            // Las exportaciones usan <Constant><ConstantValue> o ConstantValue directamente bajo Access.
            // Admite ambas formas, pero solo busca hijos directos: Descendants confundiría las constantes de argumentos con este Access.
            var cvNode = acc.Element("Constant")?.Element("ConstantValue") ?? acc.Element("ConstantValue");
            if (cvNode != null)
            {
                var cv = cvNode.Value?.Trim();
                return (string.IsNullOrEmpty(cv) ? "?" : cv!, true);
            }
            if (Has(scope, "Constant"))
            {
                // Las constantes con nombre (CONSTANT del bloque o constantes globales) pueden carecer de valor: <Constant Name="RUN_FWD"/>.
                // Conserva ese nombre con sintaxis SCL local o global; antes todas se representaban como "?".
                // Eso hacía indistinguibles las redes MOVE de las palabras de control de avance y retroceso.
                var constName = acc.Element("Constant")?.Attribute("Name")?.Value;
                if (!string.IsNullOrEmpty(constName))
                    return (RootName(constName!, Has(scope, "Global")), true);
                // Sin valor ni nombre, indica que se desconoce en lugar de inventarlo.
                return ("?", true);
            }

            // Símbolo simple: los componentes son hijos directos de <Symbol>; los índices son Access del propio componente.
            var symbol = acc.Element("Symbol");
            if (symbol != null)
            {
                var name = RenderSymbol(symbol, Has(scope, "Global"));
                return (string.IsNullOrEmpty(name) ? "?" : name, false);
            }

            // Llamadas y otras formas compuestas: reconstruye los tokens (nombre de Instruction, paréntesis y argumentos).
            var sb = new StringBuilder();
            AppendTokens(acc, sb);
            var text = sb.ToString().Trim();
            return (text.Length == 0 ? "?" : text, false);
        }

        /// <summary>Reconstruye el cuerpo SCL/STL de un CompileUnit a partir de sus tokens, incluidos sangrado y saltos de línea.</summary>
        public static string RenderStructuredText(XElement unit)
        {
            var st = unit.Descendants("StructuredText").FirstOrDefault();
            if (st == null) return "";
            var sb = new StringBuilder();
            AppendTokens(st, sb);
            return sb.ToString();
        }

        /// <summary>
        /// Las comillas delimitan cada componente, no toda la ruta (incidencia #42): <c>"HMI".Axis.Speed</c>,
        /// no <c>"HMI.Axis.Speed"</c>, que en SCL designa otro símbolo global, normalmente inexistente.
        /// La raíz global siempre lleva comillas; la local usa # y añade comillas si el nombre las requiere.
        /// Los componentes siguientes solo llevan comillas si no son identificadores simples: M/A sin comillas sería una división.
        /// En V21, las exportaciones solo marcan HasQuotes=true en la raíz global, no en M/A ni my var.
        /// Por ello también se examina el nombre; si HasQuotes=true, se respeta esa indicación.
        /// </summary>
        private static string RenderSymbol(XElement symbol, bool global)
        {
            var sb = new StringBuilder();
            foreach (var comp in symbol.Elements("Component"))
            {
                var name = comp.Attribute("Name")?.Value;
                if (string.IsNullOrEmpty(name)) continue;
                bool hasQuotes = comp.Elements("BooleanAttribute").Any(b =>
                    b.Attribute("Name")?.Value == "HasQuotes" && string.Equals(b.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase));
                if (sb.Length == 0) sb.Append(RootName(name!, global, hasQuotes));
                else sb.Append('.').Append(hasQuotes ? Quote(name!) : MemberName(name!));
                // arr[#i] / arr[1,2]: el índice es un Access del componente, no el siguiente segmento del símbolo.
                var idx = comp.Elements("Access").Select(a => ReadAccess(a).text).ToList();
                if (idx.Count > 0) sb.Append('[').Append(string.Join(", ", idx)).Append(']');
            }
            return sb.ToString();
        }

        // Usa el mismo criterio que SymbolPath: letra o guion bajo inicial, seguido de letras, dígitos o guiones bajos.
        private static bool IsIdentifier(string value) => Regex.IsMatch(value, @"^[\p{L}_][\p{L}\p{N}_]*$");
        private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
        private static string MemberName(string value) => IsIdentifier(value) ? value : Quote(value);
        private static string RootName(string value, bool global, bool hasQuotes = false)
            => global ? Quote(value) : "#" + (hasQuotes ? Quote(value) : MemberName(value));

        private static void AppendTokens(XElement parent, StringBuilder sb)
        {
            foreach (var node in parent.Elements())
            {
                switch (node.Name.LocalName)
                {
                    case "Text": sb.Append(node.Value); break;
                    case "Token": sb.Append(node.Attribute("Text")?.Value ?? ""); break;
                    case "Blank": sb.Append(new string(' ', ParseNum(node, 1))); break;
                    case "NewLine": sb.Append('\n', ParseNum(node, 1)); break;
                    case "Access": sb.Append(ReadAccess(node).text); break;
                    // El nombre de la instrucción es un atributo; en llamadas de instancia lo proporciona el Access anterior.
                    // Los paréntesis y argumentos están en los hijos: omitir el nombre dejaría solo los argumentos.
                    case "Instruction": sb.Append(node.Attribute("Name")?.Value ?? ""); AppendTokens(node, sb); break;
                    // Las llamadas FC/FB se exportan como <CallInfo Name BlockType><Instance Scope><Component/></Instance>( … ).
                    // Si hay instancia, escribe "DB"( … ) / #inst( … ); si no, escribe el nombre del bloque: "FC"( … ).
                    // Antes no se reconocían y toda la llamada se reducía a "?".
                    case "CallInfo":
                        var inst = node.Element("Instance");
                        var instName = inst?.Element("Component")?.Attribute("Name")?.Value;
                        if (!string.IsNullOrEmpty(instName))
                            sb.Append(RootName(instName!, !Has(inst!.Attribute("Scope")?.Value ?? "", "Local")));
                        else if (!string.IsNullOrEmpty(node.Attribute("Name")?.Value))
                            sb.Append(Quote(node.Attribute("Name")!.Value));
                        AppendTokens(node, sb);
                        break;
                    case "Parameter": sb.Append(node.Attribute("Name")?.Value ?? ""); AppendTokens(node, sb); break;
                    case "NamelessParameter": AppendTokens(node, sb); break;
                    case "Comment":
                    case "LineComment":
                        var ct = node.Descendants("Text").FirstOrDefault()?.Value;
                        if (!string.IsNullOrEmpty(ct)) sb.Append("//" + ct);
                        break;
                }
            }
        }

        private static bool Has(string scope, string word)
            => scope.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

        private static int ParseNum(XElement e, int def)
            => int.TryParse(e.Attribute("Num")?.Value, out var n) ? n : def;
    }
}
