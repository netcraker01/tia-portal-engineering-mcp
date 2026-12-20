using System;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.OfflineChecks
{
    /// <summary>
    /// LadTextRenderer convierte SimaticML exportado en texto legible. Un error puede mostrar
    /// lógica inexistente o redes vacías sin lanzar excepciones; se prueban ambas rutas.
    /// </summary>
    internal static class LadTextRendererTests
    {
        public static void Run()
        {
            // ---- Un error de análisis debe indicarse explícitamente ----
            T.Contains("XML no válido -> error de análisis explícito",
                       LadTextRenderer.Render("this is not xml"),
                       "Could not parse block XML");

            // ---- La ausencia de segmentos debe indicarse, no devolver una cadena vacía ----
            T.Contains("sin CompileUnit -> se indica",
                       LadTextRenderer.Render("<Document><Foo/></Document>"),
                       "No LAD/SCL networks found");

            // ---- Un segmento SCL ----
            var scl = RenderUnits("SCL");
            T.Contains("cabecera del segmento numerada", scl, "── Segmento 1");
            T.Contains("etiqueta de lenguaje visible", scl, "[SCL]");
            T.Contains("cuerpo SCL vacío indicado", scl, "(sin código o solo declaraciones)");
            T.NotContains("un segmento existente NO se indica como ausencia de redes", scl, "No LAD/SCL networks found");

            // ---- Cada segmento debe numerarse por separado ----
            T.Contains("segundo segmento numerado como 2", RenderUnits("SCL", "SCL"), "── Segmento 2");

            // ---- Los lenguajes desconocidos deben indicarse explícitamente ----
            T.Contains("lenguaje no compatible indicado",
                       RenderUnits("GRAPH"),
                       "(sin FlgNet / lenguaje no compatible)");

            // ---- Un documento analizado correctamente no debe llevar el prefijo de error ----
            T.NotContains("documento válido sin prefijo de error de análisis", scl, "Could not parse block XML");
        }

        private static string RenderUnits(params string[] languages)
        {
            var sb = new System.Text.StringBuilder("<Document>");
            int id = 1;
            foreach (var lang in languages)
            {
                sb.Append($"<SW.Blocks.CompileUnit ID=\"{id}\"><AttributeList>");
                sb.Append($"<ProgrammingLanguage>{lang}</ProgrammingLanguage>");
                sb.Append("</AttributeList></SW.Blocks.CompileUnit>");
                id++;
            }
            sb.Append("</Document>");
            return LadTextRenderer.Render(sb.ToString());
        }
    }
}
