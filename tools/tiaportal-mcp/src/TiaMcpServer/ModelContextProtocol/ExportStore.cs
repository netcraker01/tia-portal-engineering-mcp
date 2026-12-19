using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TiaMcpServer.ModelContextProtocol
{
    // ───────────────────────────────────────────────────────────────────────────
    //  Almacenamiento de respuestas grandes: lógica de detección y paginación sin dependencias y comprobable mediante pruebas.
    //  La integración está en McpServer.Exports.cs.
    //
    //  Antes, el anfitrión truncaba las respuestas demasiado grandes y se perdía el resto.
    //  El modelo debía repetir la llamada con parámetros más restrictivos; repetir GetBlocks o
    //  ExportBlocksAsDocuments puede tardar decenas de segundos y no es evidente cuánto restringirlos.
    //
    //  En lugar de truncar, se almacena la respuesta completa y se devuelve una primera página
    //  con exportId. El modelo puede continuar con GetExport(exportId, offset) o guardar todo
    //  con SaveExport. El umbral limita el contexto sin perder contenido.
    //
    //  Solo se guarda en memoria porque el motor vive durante la sesión y los identificadores
    //  no deben sobrevivirla. Guardarlos en disco exigiría gestionar limpieza, concurrencia y caducidad entre sesiones.
    //
    //  Id incluye la fecha de creación para distinguir un identificador caducado de uno inexistente:
    //  en el primer caso hay que repetir la herramienta; en el segundo, corregir el identificador.
    // ───────────────────────────────────────────────────────────────────────────

    /// <summary>Una respuesta completa almacenada.</summary>
    public sealed class ExportEntry
    {
        public string Id { get; set; } = "";
        /// <summary>Nombre de la herramienta que la generó.</summary>
        public string Tool { get; set; } = "";
        /// <summary>Descripción breve del destino de la llamada, como ruta de bloque o nombre de dispositivo, para ListExports.</summary>
        public string Target { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        /// <summary>Última lectura. El desalojo se ordena por este valor (LRU), no por CreatedUtc:
        /// una respuesta que se está leyendo por páginas puede ser la más antigua y debe conservarse mientras se use.</summary>
        public DateTime LastTouchUtc { get; set; }
        public string Content { get; set; } = "";
        public int Length => Content.Length;
    }

    /// <summary>Resultado de una lectura paginada. Si Error no es null, los demás campos no son significativos.</summary>
    public sealed class ExportSlice
    {
        public string Id { get; set; } = "";
        public string Text { get; set; } = "";
        public int Offset { get; set; }
        public int Returned { get; set; }
        public int TotalLength { get; set; }
        /// <summary>Desplazamiento de la página siguiente; null al llegar al final.</summary>
        public int? NextOffset { get; set; }
        public bool Eof { get; set; }
        /// <summary>"expired" (superó el TTL), "evicted" (desalojado sin caducar),
        /// "unknown" (identificador no emitido por este motor) o null (correcto).
        /// Para expired y evicted hay que repetir la herramienta; para unknown, comprobar el identificador.</summary>
        public string? Error { get; set; }
        public string? Message { get; set; }
    }

    public static class ExportStore
    {
        public const int DefaultTtlHours = 24;

        /// <summary>Máximo de caracteres por llamada a GetExport.</summary>
        public const int MaxSliceChars = 20000;

        // Límites de memoria: sin ellos una sesión larga podría agotar el proceso.
        // Al superarlos se desaloja la entrada menos recientemente utilizada.
        private const int MaxEntries = 32;
        private const int MaxTotalChars = 8_000_000;

        private static readonly object _lock = new object();
        private static readonly Dictionary<string, ExportEntry> _entries =
            new Dictionary<string, ExportEntry>(StringComparer.Ordinal);
        private static int _counter;

        // Marcas de desalojo: registran identificadores eliminados para que Slice indique "evicted"
        // en vez de "unknown"; cada caso requiere una acción diferente.
        private const int MaxTombstones = 512;
        private static readonly HashSet<string> _tombstones = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Queue<string> _tombstoneOrder = new Queue<string>();

        /// <summary>Reloj inyectable para simular caducidad en pruebas; en producción usa UtcNow.</summary>
        internal static Func<DateTime> NowUtc = () => DateTime.UtcNow;

        // ── Escritura ───────────────────────────────────────────────────────

        /// <summary>Almacena contenido y devuelve su identificador; trata content null como cadena vacía.</summary>
        public static string Put(string tool, string target, string? content)
        {
            lock (_lock) { return PutLocked(tool, target, content); }
        }

        private static string PutLocked(string tool, string target, string? content)
        {
            var now = NowUtc();
            PurgeExpiredLocked(now);
            var id = "ex_" + now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
                   + "_" + (++_counter).ToString("D4", CultureInfo.InvariantCulture);
            _entries[id] = new ExportEntry
            {
                Id = id,
                Tool = tool ?? "",
                Target = target ?? "",
                CreatedUtc = now,
                LastTouchUtc = now,
                Content = content ?? ""
            };
            // Se desaloja después de insertar y se conserva la entrada nueva para no devolver
            // un identificador que ya no pueda consultarse.
            EvictLocked(id);
            return id;
        }

        /// <summary>Almacena el contenido y obtiene la primera página bajo el mismo bloqueo.
        ///
        /// Si Put y Slice tomaran el bloqueo por separado, otro hilo podría desalojar la entrada
        /// entre ambas operaciones. Slice devolvería Error!=null y Text=""; si el llamador no lo
        /// comprobara, el modelo recibiría una respuesta vacía y el contenido se perdería sin aviso.
        /// La operación atómica elimina esa ventana.</summary>
        public static (string id, ExportSlice head) PutAndSlice(
            string tool, string target, string? content, int headLength)
        {
            lock (_lock)
            {
                var id = PutLocked(tool, target, content);
                return (id, SliceLocked(id, 0, headLength, NowUtc()));
            }
        }

        // ── Lectura ─────────────────────────────────────────────────────────

        /// <summary>Obtiene una página y ajusta offset/length fuera de rango sin lanzar excepciones.</summary>
        public static ExportSlice Slice(string? id, int offset, int length)
        {
            lock (_lock) { return SliceLocked(id, offset, length, NowUtc()); }
        }

        private static ExportSlice SliceLocked(string? id, int offset, int length, DateTime now)
        {
            PurgeExpiredLocked(now);
            _entries.TryGetValue(id ?? "", out ExportEntry? entry);

            if (entry == null)
            {
                // Cada estado requiere una indicación distinta:
                //   evicted: contenido desalojado → repetir la herramienta.
                //   expired: TTL superado → repetir la herramienta.
                //   unknown: identificador no emitido → comprobarlo.
                string err = _tombstones.Contains(id ?? "") ? "evicted"
                           : LooksLikeIssuedId(id, now) ? "expired" : "unknown";
                return new ExportSlice
                {
                    Id = id ?? "",
                    Error = err,
                    Message = err == "evicted"
                        ? $"El identificador {id} se ha desalojado: el almacén estaba lleno y se descarta primero lo que lleva más tiempo sin leerse. El contenido no había caducado, pero se ha descartado; "
                          + "vuelve a ejecutar la herramienta que lo generó. Para obtenerlo completo, usa SaveExport en lugar de paginar."
                        : err == "expired"
                        ? $"El identificador {id} ha caducado (el contenido se conserva {DefaultTtlHours} horas). Se ha descartado; "
                          + "para obtenerlo completo, vuelve a ejecutar la herramienta que lo generó."
                        : $"No existe el identificador {id}. Usa ListExports para consultar los disponibles "
                          + "o vuelve a ejecutar la herramienta que lo generó para obtener uno nuevo."
                };
            }

            entry.LastTouchUtc = now;      // LRU: la lectura actualiza el último uso.
            int total = entry.Content.Length;
            if (offset < 0) offset = 0;
            if (offset > total) offset = total;
            if (length <= 0) length = MaxSliceChars;
            if (length > MaxSliceChars) length = MaxSliceChars;

            // Pares sustitutos: si offset cae en la unidad baja, retrocede; si el final cae
            // después de la unidad alta, retrocede también para no serializar medio par en UTF-8.
            if (offset > 0 && offset < total
                && char.IsLowSurrogate(entry.Content[offset])
                && char.IsHighSurrogate(entry.Content[offset - 1]))
            {
                offset--;
            }
            int end = offset + length;
            if (end > total) end = total;
            if (end > offset && end < total
                && char.IsHighSurrogate(entry.Content[end - 1])
                && char.IsLowSurrogate(entry.Content[end]))
            {
                end--;
            }

            // Evitar la falta de avance: con length=1, ajustar el final puede devolverlo a offset.
            // Eso produciría Returned=0 y NextOffset==Offset, causando un bucle infinito.
            // En ese caso se devuelve el par completo, aunque incluya un char adicional.
            if (end == offset && offset < total)
            {
                end = Math.Min(total, offset + 2);   // Un par sustituto contiene dos char.
            }

            int returned = end - offset;
            bool eof = end >= total;
            return new ExportSlice
            {
                Id = entry.Id,
                Text = entry.Content.Substring(offset, returned),
                Offset = offset,
                Returned = returned,
                TotalLength = total,
                NextOffset = eof ? (int?)null : end,
                Eof = eof
            };
        }

        /// <summary>Obtiene el contenido completo para SaveExport; devuelve null si no existe o ha caducado.</summary>
        public static ExportEntry? Get(string? id)
        {
            var now = NowUtc();
            lock (_lock)
            {
                PurgeExpiredLocked(now);
                _entries.TryGetValue(id ?? "", out var e);
                if (e != null) e.LastTouchUtc = now;   // LRU: la lectura de SaveExport cuenta como uso.
                return e;
            }
        }

        /// <summary>Identificadores disponibles, empezando por los más recientes.</summary>
        public static IList<ExportEntry> List(string? toolFilter, int limit)
        {
            var now = NowUtc();
            if (limit <= 0) limit = 20;
            lock (_lock)
            {
                PurgeExpiredLocked(now);
                IEnumerable<ExportEntry> q = _entries.Values;
                if (!string.IsNullOrWhiteSpace(toolFilter))
                    q = q.Where(e => e.Tool.IndexOf(toolFilter!.Trim(),
                                     StringComparison.OrdinalIgnoreCase) >= 0);
                return q.OrderByDescending(e => e.CreatedUtc).ThenByDescending(e => e.Id)
                        .Take(limit).ToList();
            }
        }

        // ── Limpieza ────────────────────────────────────────────────────────

        /// <summary>Elimina una entrada e indica si existía.</summary>
        public static bool Delete(string? id)
        {
            lock (_lock)
            {
                if (!_entries.Remove(id ?? "")) return false;
                TombstoneLocked(id ?? "");
                return true;
            }
        }

        /// <summary>Elimina entradas anteriores a olderThanHours; con cero o un valor negativo elimina todas. Devuelve el número eliminado.</summary>
        public static int Clear(int olderThanHours)
        {
            var now = NowUtc();
            lock (_lock)
            {
                var doomed = olderThanHours <= 0
                    ? _entries.Keys.ToList()
                    : _entries.Where(kv => (now - kv.Value.CreatedUtc).TotalHours >= olderThanHours)
                              .Select(kv => kv.Key).ToList();
                foreach (var k in doomed) { _entries.Remove(k); TombstoneLocked(k); }
                return doomed.Count;
            }
        }

        /// <summary>Número de identificadores y caracteres para herramientas administrativas.</summary>
        public static (int count, long chars) Stats()
        {
            lock (_lock)
            {
                PurgeExpiredLocked(NowUtc());
                return (_entries.Count, _entries.Values.Sum(e => (long)e.Length));
            }
        }

        /// <summary>Solo para pruebas: vacía el almacén y restablece el contador.</summary>
        internal static void ResetForTests()
        {
            lock (_lock) { _entries.Clear(); _tombstones.Clear(); _tombstoneOrder.Clear(); _counter = 0; }
        }

        // ── Internos ────────────────────────────────────────────────────────

        private static void PurgeExpiredLocked(DateTime now)
        {
            var doomed = _entries.Where(kv => (now - kv.Value.CreatedUtc).TotalHours >= DefaultTtlHours)
                                 .Select(kv => kv.Key).ToList();
            foreach (var k in doomed) _entries.Remove(k);   // Sin marca: LooksLikeIssuedId detecta expired por la fecha.
        }

        /// <summary>Registra una marca para que Slice indique "evicted" en vez de "unknown".
        /// Se eliminan por orden de llegada al alcanzar el límite; solo mejoran el diagnóstico.</summary>
        private static void TombstoneLocked(string id)
        {
            if (string.IsNullOrEmpty(id) || !_tombstones.Add(id)) return;
            _tombstoneOrder.Enqueue(id);
            while (_tombstoneOrder.Count > MaxTombstones)
                _tombstones.Remove(_tombstoneOrder.Dequeue());
        }

        private static void EvictLocked(string keepId)
        {
            while (_entries.Count > MaxEntries
                   || (_entries.Count > 1 && _entries.Values.Sum(e => (long)e.Length) > MaxTotalChars))
            {
                // Ordenar por última lectura, no por creación, para no desalojar una respuesta
                // antigua que aún se esté leyendo por páginas.
                var oldest = _entries.Values.Where(e => e.Id != keepId)
                                     .OrderBy(e => e.LastTouchUtc).ThenBy(e => e.Id)
                                     .FirstOrDefault();
                if (oldest == null) break;
                _entries.Remove(oldest.Id);
                TombstoneLocked(oldest.Id);
            }
        }

        /// <summary>Comprueba si id tiene el formato emitido por el motor y ya debería haber caducado.
        /// Permite distinguir la caducidad de un identificador incorrecto.</summary>
        private static bool LooksLikeIssuedId(string? id, DateTime now)
        {
            if (string.IsNullOrEmpty(id) || !id!.StartsWith("ex_", StringComparison.Ordinal)) return false;
            var parts = id.Split('_');
            if (parts.Length != 3) return false;
            if (!DateTime.TryParseExact(parts[1], "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
                                        DateTimeStyles.None, out var created)) return false;
            return (now - created).TotalHours >= DefaultTtlHours;
        }
    }
}
