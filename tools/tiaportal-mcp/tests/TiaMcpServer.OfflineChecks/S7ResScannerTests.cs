using System.Collections.Generic;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.OfflineChecks
{
    /// <summary>
    /// S7ResScanner identifica los ID de MultiLingualText sin en-US en archivos .s7res.
    /// Una lectura incorrecta puede ocultar ausencias o provocar avisos falsos.
    /// La muestra V20 comprobada el 2026-09-24 es XML; la de V21 es YAML.
    /// Se prueban ambos formatos para evitar que la comprobación previa falle silenciosamente.
    /// </summary>
    internal static class S7ResScannerTests
    {
        /// <summary>Muestra real sin modificar: OP_00_Main.s7res exportado por V20 con `ExportBlocksAsDocuments`.</summary>
        private const string RealV20S7Res =
@"<root>
  <Comment Id=""MLC_34j"">
    <MultiLanguageText Lang=""de-DE""></MultiLanguageText>
    <MultiLanguageText Lang=""en-US"">Call the Manual  Logic</MultiLanguageText>
    <MultiLanguageText Lang=""zh-CN""></MultiLanguageText>
  </Comment>
</root>";

        private static List<string> ScanYaml(params string[] lines)
            => S7ResScanner.GetMissingEnUsIdsFromLines(lines);

        private static List<string> ScanText(string text)
            => S7ResScanner.GetMissingEnUsIdsFromText(text);

        public static void Run()
        {
            RunYamlShape();
            RunXmlShape();
            RunDispatch();
        }

        // ── V21: YAML ────────────────────────────────────────────────────
        private static void RunYamlShape()
        {
            // Sin contenedor no se reconoce el formato; devolver vacío, no considerar todo ausente.
            T.Eq("yaml: sin contenedor -> vacío (formato desconocido)", 0, ScanYaml("Foo:", "  - id: X").Count);

            // Un elemento con ID y en-US no está incompleto.
            T.Eq("yaml: elemento con en-US -> no falta", 0,
                 ScanYaml("MultiLingualTexts:", "  - id: MLC_a", "    zh-CN: 起升", "    en-US: Hoist").Count);

            // Sin en-US debe comunicarse el ID.
            var miss = ScanYaml("MultiLingualTexts:", "  - id: MLC_b", "    zh-CN: 起升");
            T.Eq("yaml: elemento sin en-US -> falta", "MLC_b", miss.Count == 1 ? miss[0] : "<none>");

            // Una clave en-US con valor vacío también se considera ausente.
            var empty = ScanYaml("MultiLingualTexts:", "  - id: MLC_c", "    en-US:   ");
            T.Eq("yaml: en-US vacío -> falta", "MLC_c", empty.Count == 1 ? empty[0] : "<none>");

            // De varios elementos solo se comunica el incompleto.
            var two = ScanYaml("MultiLingualTexts:", "  - id: A", "    en-US: a", "  - id: B", "    zh-CN: b");
            T.Eq("yaml: solo se comunica el elemento incompleto", 1, two.Count);
            T.Eq("yaml: ...y es B", "B", two.Count == 1 ? two[0] : "<none>");

            // Se ignoran comentarios y líneas vacías.
            T.Eq("yaml: comentarios y líneas vacías ignorados", 0,
                 ScanYaml("MultiLingualTexts:", "# a comment", "", "  - id: D", "    en-US: d").Count);

            // Una marca BOM UTF-8 inicial no impide reconocer el contenedor.
            T.Eq("yaml: se admite BOM inicial", 0,
                 ScanYaml("\uFEFFMultiLingualTexts:", "  - id: E", "    en-US: e").Count);

            // Un valor en-US entre comillas sigue siendo válido.
            T.Eq("yaml: se acepta en-US entre comillas", 0,
                 ScanYaml("MultiLingualTexts:", "  - id: F", "    en-US: \"Hello\"").Count);
        }

        // ── V20: XML ─────────────────────────────────────────────────────
        private static void RunXmlShape()
        {
            // Muestra real: en-US tiene contenido y no debe generar aviso.
            T.Eq("xml (muestra real): en-US presente -> no falta", 0, ScanText(RealV20S7Res).Count);

            // Al vaciar en-US se comunica el ID.
            var emptied = RealV20S7Res.Replace(">Call the Manual  Logic<", "><");
            var m1 = ScanText(emptied);
            T.Eq("xml: en-US vaciado -> falta", "MLC_34j", m1.Count == 1 ? m1[0] : "<none>");

            // Eliminar el elemento en-US también se considera ausencia.
            // Normalizar CRLF primero: la descarga en Windows puede convertir LF en CRLF.
            var lf = RealV20S7Res.Replace("\r\n", "\n");
            var removed = lf.Replace(
                "    <MultiLanguageText Lang=\"en-US\">Call the Manual  Logic</MultiLanguageText>\n", "");
            T.Eq("xml: CRLF normalizado para eliminar el elemento", true, removed.Length < lf.Length);
            var m2 = ScanText(removed);
            T.Eq("xml: elemento en-US eliminado -> falta", "MLC_34j", m2.Count == 1 ? m2[0] : "<none>");

            // Reconocer también atributos entre comillas simples.
            T.Eq("xml: se aceptan atributos entre comillas simples", "MLC_q",
                 firstOrNone(ScanText("<root><Comment Id='MLC_q'><MultiLanguageText Lang='en-US'></MultiLanguageText></Comment></root>")));

            // Un elemento en-US autocerrado y vacío se considera ausente.
            T.Eq("xml: en-US autocerrado -> falta", "MLC_s",
                 firstOrNone(ScanText("<root><Comment Id=\"MLC_s\"><MultiLanguageText Lang=\"en-US\" /></Comment></root>")));

            // Con dos ID solo se comunica el incompleto.
            var two = ScanText("<root>"
                             + "<Comment Id=\"MLC_ok\"><MultiLanguageText Lang=\"en-US\">ok</MultiLanguageText></Comment>"
                             + "<Comment Id=\"MLC_bad\"><MultiLanguageText Lang=\"zh-CN\">中文</MultiLanguageText></Comment>"
                             + "</root>");
            T.Eq("xml: solo se comunica el ID incompleto", 1, two.Count);
            T.Eq("xml: ...y es MLC_bad", "MLC_bad", two.Count == 1 ? two[0] : "<none>");

            // Un archivo de recursos vacío sin ID no genera avisos.
            T.Eq("xml: <root /> vacío -> sin avisos", 0, ScanText("\uFEFF<root />").Count);

            // El tipo de salto de línea no debe afectar al resultado.
            T.Eq("xml: la muestra CRLF se comporta igual", 0, ScanText(RealV20S7Res.Replace("\n", "\r\n")).Count);
            T.Eq("xml: la muestra CRLF sigue indicando la ausencia de en-US", "MLC_34j",
                 firstOrNone(ScanText(RealV20S7Res.Replace("\n", "\r\n").Replace(">Call the Manual  Logic<", "><"))));

            // Reconocer también contenedores de ID distintos de Comment.
            T.Eq("xml: elemento con ID distinto de Comment reconocido", "MLC_t",
                 firstOrNone(ScanText("<root><Title Id=\"MLC_t\"><MultiLanguageText Lang=\"zh-CN\">标题</MultiLanguageText></Title></root>")));
        }

        // ── Selección del formato ─────────────────────────────────────────
        private static void RunDispatch()
        {
            // Si empieza por '<' se usa XML; en caso contrario, YAML.
            T.Eq("selección: texto XML reconocido", "MLC_x",
                 firstOrNone(ScanText("<root><Comment Id=\"MLC_x\"><MultiLanguageText Lang=\"zh-CN\">中</MultiLanguageText></Comment></root>")));
            T.Eq("selección: texto YAML reconocido", "MLC_y",
                 firstOrNone(ScanText("MultiLingualTexts:\n  - id: MLC_y\n    zh-CN: 中\n")));
            T.Eq("selección: BOM y espacios antes del XML", 0,
                 ScanText("\uFEFF  \n" + RealV20S7Res).Count);
            T.Eq("selección: null o vacío -> vacío", 0, ScanText("").Count + ScanText(null!).Count);
        }

        private static string firstOrNone(List<string> ids) => ids.Count == 1 ? ids[0] : "<none>";
    }
}
