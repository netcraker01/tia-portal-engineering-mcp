using System.Xml.Linq;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.OfflineChecks
{
    /// <summary>
    /// SimaticMlText convierte Access y el cuerpo SCL de SimaticML en texto.
    /// Una lectura incorrecta puede mostrar lógica inexistente sin producir errores:
    /// la implementación anterior convertía ABS(#A - #B) en #A.B.
    /// </summary>
    internal static class SimaticMlTextTests
    {
        private static (string text, bool literal) Read(string xml)
            => SimaticMlText.ReadAccess(XElement.Parse(xml));

        public static void Run()
        {
            // Constante: leer el literal y marcar literal.
            var c = Read("<Access Scope=\"LiteralConstant\"><Constant><ConstantValue>42</ConstantValue></Constant></Access>");
            T.Eq("valor de constante leído", "42", c.text);
            T.Check("constante marcada como literal", c.literal);

            // Constante con nombre y sin valor: antes se leía como "?".
            var nc = Read("<Access Scope=\"TypedConstant\"><Constant Name=\"RUN_FWD\"/></Access>");
            T.Eq("constante con nombre leída por su nombre", "#RUN_FWD", nc.text);
            T.Check("constante con nombre marcada como literal", nc.literal);

            // Símbolo local.
            var s = Read("<Access><Symbol><Component Name=\"A\"/></Symbol></Access>");
            T.Eq("símbolo local -> #A", "#A", s.text);
            T.Check("símbolo no literal", !s.literal);

            // Símbolo global: raíz entre comillas y componentes posteriores sin comillas.
            var g = Read("<Access Scope=\"GlobalVariable\"><Symbol><Component Name=\"DB1\"/><Component Name=\"Speed\"/></Symbol></Access>");
            T.Eq("raíz del símbolo global entre comillas", "\"DB1\".Speed", g.text);

            // Los componentes con '/' deben ir entre comillas para evitar interpretarlos como división.
            var slash = Read("<Access Scope=\"GlobalVariable\"><Symbol><Component Name=\"M/A\"/></Symbol></Access>");
            T.Eq("miembro que no es identificador entre comillas", "\"M/A\"", slash.text);

            // Índice de matriz: [#i].
            var arr = Read("<Access><Symbol><Component Name=\"arr\"><Access><Symbol><Component Name=\"i\"/></Symbol></Access></Component></Symbol></Access>");
            T.Eq("índice de matriz reconstruido", "#arr[#i]", arr.text);

            // Llamada de función: antes Descendants("Component") concatenaba argumentos como #A.B.
            var call = Read("<Access><Instruction Name=\"ABS\"/><Token Text=\"(\"/><Access><Symbol><Component Name=\"A\"/></Symbol></Access><Token Text=\")\"/></Access>");
            T.Eq("llamada de función reconstruida sin concatenar", "ABS(#A)", call.text);
            T.NotContains("llamada de función no concatenada como #A.B", call.text, "#A.B");

            // Reconstrucción del cuerpo SCL.
            var unit = XElement.Parse(
                "<CompileUnit><StructuredText><Text>x := </Text>" +
                "<Access><Symbol><Component Name=\"A\"/></Symbol></Access><NewLine/></StructuredText></CompileUnit>");
            T.Contains("texto estructurado reconstruido", SimaticMlText.RenderStructuredText(unit), "x := #A");

            // Sin StructuredText se devuelve una cadena vacía, no "?".
            T.Eq("sin StructuredText -> cadena vacía", "", SimaticMlText.RenderStructuredText(XElement.Parse("<CompileUnit/>")));
        }
    }
}
