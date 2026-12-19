using System;
using System.Text;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.OfflineChecks
{
    /// <summary>
    /// Pruebas del almacenamiento y paginación de respuestas grandes.
    /// Detectan páginas incorrectas, bucles de nextOffset y errores de identificación.
    /// </summary>
    internal static class ExportStoreTests
    {
        private static string Repeat(string unit, int times)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < times; i++) sb.Append(unit);
            return sb.ToString();
        }

        /// <summary>Recupera todas las páginas y reconstruye el contenido original.</summary>
        private static string PageThrough(string id, int pageSize)
        {
            var sb = new StringBuilder();
            int offset = 0;
            for (int guard = 0; guard < 10000; guard++)
            {
                var s = ExportStore.Slice(id, offset, pageSize);
                if (s.Error != null) return "<ERROR:" + s.Error + ">";
                sb.Append(s.Text);
                if (s.Eof) return sb.ToString();
                if (!s.NextOffset.HasValue) return "<NO-NEXT-OFFSET>";
                if (s.NextOffset.Value <= offset) return "<NO-PROGRESS>";   // Protección frente a bucles.
                offset = s.NextOffset.Value;
            }
            return "<TOO-MANY-PAGES>";
        }

        public static void Run()
        {
            var realNow = ExportStore.NowUtc;

            // ── Almacenamiento y primera página ──
            ExportStore.ResetForTests();
            string content = Repeat("0123456789", 10);          // 100 caracteres.
            var (id, head) = ExportStore.PutAndSlice("GetBlocks", "PLC_1", content, 30);

            T.Check("PutAndSlice devuelve un identificador", !string.IsNullOrEmpty(id));
            T.Check("primera página sin error (almacenamiento y corte atómicos)", head.Error == null);
            T.Eq("longitud solicitada respetada", 30, head.Returned);
            T.Eq("longitud total", 100, head.TotalLength);
            T.Eq("la primera página es el prefijo", content.Substring(0, 30), head.Text);
            T.Check("la primera página no es el final", !head.Eof);
            T.Eq("nextOffset de la primera página", 30, head.NextOffset ?? -1);

            // ── Reconstruir el contenido original mediante páginas ──
            T.Eq("la paginación reconstruye el original (página=7)", content, PageThrough(id, 7));
            T.Eq("la paginación reconstruye el original (página=1000)", content, PageThrough(id, 1000));
            T.Eq("la paginación reconstruye el original (página=1)", content, PageThrough(id, 1));

            // ── Ajustar valores fuera de límites sin lanzar excepciones ──
            var neg = ExportStore.Slice(id, -5, 10);
            T.Eq("desplazamiento negativo ajustado a 0", 0, neg.Offset);
            var past = ExportStore.Slice(id, 9999, 10);
            T.Eq("desplazamiento posterior al final ajustado al total", 100, past.Offset);
            T.Eq("después del final no se devuelve contenido", 0, past.Returned);
            T.Check("después del final se indica fin de archivo", past.Eof);
            var huge = ExportStore.Slice(id, 0, 10_000_000);
            T.Check("longitud limitada a MaxSliceChars",
                    huge.Returned <= ExportStore.MaxSliceChars, $"se obtuvo {huge.Returned}");
            var zeroLen = ExportStore.Slice(id, 0, 0);
            T.Check("longitud 0 recurre a una página válida", zeroLen.Returned > 0);

            // ── Pares sustitutos: no separar un carácter y garantizar el avance ──
            ExportStore.ResetForTests();
            string emoji = "\U0001F600";                        // Par sustituto de dos char.
            string tricky = "ab" + emoji + "cd";                // a b [hi lo] c d
            string? tid = ExportStore.Put("LadTextRenderer", "", tricky);
            var cut = ExportStore.Slice(tid, 3, 1);             // Corte en medio del par sustituto.
            T.Check("la página no contiene un sustituto aislado",
                    cut.Text.Length != 1 || !char.IsSurrogate(cut.Text[0]),
                    $"longitud obtenida={cut.Text.Length}");
            T.Check("la página siempre avanza, sin bucles infinitos",
                    cut.NextOffset.HasValue && cut.NextOffset.Value > cut.Offset,
                    $"offset={cut.Offset} next={cut.NextOffset}");
            T.Eq("el contenido con pares se reconstruye literalmente", tricky, PageThrough(tid!, 1));

            // ── Distinguir los errores unknown, evicted y expired ──
            var unknown = ExportStore.Slice("ex_20200101000000_9999", 0, 10);
            T.Eq("ID nunca emitido -> 'expired' (formato y antigüedad)", "expired", unknown.Error);
            var bogus = ExportStore.Slice("not-an-id", 0, 10);
            T.Eq("ID mal formado -> 'unknown'", "unknown", bogus.Error);

            ExportStore.ResetForTests();
            string? did = ExportStore.Put("GetBlocks", "", "hello world");
            ExportStore.Delete(did);
            var evicted = ExportStore.Slice(did, 0, 5);
            T.Eq("ID eliminado -> 'evicted' (no unknown)", "evicted", evicted.Error);

            ExportStore.ResetForTests();
            string? cid = ExportStore.Put("GetBlocks", "", "hello world");
            int cleared = ExportStore.Clear(0);
            T.Eq("Clear(0) elimina el identificador", 1, cleared);
            T.Eq("ID borrado -> 'evicted'", "evicted", ExportStore.Slice(cid, 0, 5).Error);

            ExportStore.ResetForTests();
            string? xid = ExportStore.Put("GetBlocks", "", "hello world");
            ExportStore.NowUtc = () => DateTime.UtcNow.AddHours(ExportStore.DefaultTtlHours + 1);
            T.Eq("TTL superado -> 'expired'", "expired", ExportStore.Slice(xid, 0, 5).Error);
            ExportStore.NowUtc = realNow;                       // Restaurar para las pruebas siguientes.

            // ── Limitar la capacidad del almacén ──
            ExportStore.ResetForTests();
            string last = "";
            for (int i = 0; i < 40; i++) last = ExportStore.Put("GetBlocks", "t" + i, Repeat("x", 10));
            var (count, chars) = ExportStore.Stats();
            T.Eq("el almacén tiene capacidad limitada", 32, count);
            T.Check("el identificador más reciente sobrevive a la expulsión", !string.IsNullOrEmpty(last) && chars > 0);
            T.Check("el identificador recién insertado sigue siendo legible",
                    ExportStore.Slice(last, 0, 3).Error == null);

            // ── Filtrado de List ──
            ExportStore.ResetForTests();
            ExportStore.Put("GetBlocks", "PLC_1", "a");
            ExportStore.Put("ExportBlocksAsDocuments", "PLC_2", "b");
            var onlyBlocks = ExportStore.List("getblocks", 10);
            T.Eq("List filtra por herramienta sin distinguir mayúsculas", 1, onlyBlocks.Count);
            T.Eq("List devuelve primero el elemento más reciente", "ExportBlocksAsDocuments",
                 ExportStore.List(null, 1)[0].Tool);

            ExportStore.ResetForTests();
        }
    }
}
