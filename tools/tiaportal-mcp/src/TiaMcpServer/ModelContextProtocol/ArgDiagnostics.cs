using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Convierte los errores de argumentos en un diagnóstico que indica cómo corregirlos.
    ///
    /// Motivo: al invocar una herramienta registrada con nombres de argumento incorrectos, el único diagnóstico era
    /// un error genérico de invocación, sin indicar el argumento ausente ni el nombre correcto.
    /// El SDK falla durante el enlace de argumentos, antes de ejecutar el método; la validación interna llega demasiado tarde.
    /// Sin ese contexto, el cliente de IA solo puede adivinar nombres por ensayo y error.
    ///
    /// También informa de los argumentos que se descartarían sin aviso: creer que una opción se ha aplicado
    /// cuando se ha ignorado resulta más peligroso que rechazar la llamada.
    ///
    /// No utiliza tipos MCP ni operaciones de E/S, para permitir pruebas unitarias sin iniciar el servidor.
    /// </summary>
    public static class ArgDiagnostics
    {
        /// <summary>
        /// Devuelve "" si no hay incidencias; en caso contrario explica el problema y muestra la firma correcta.
        /// </summary>
        /// <param name="known">Nombres de todos los argumentos aceptados. Una colección vacía indica que no se pudo leer el esquema;
        /// en ese caso no se bloquea la llamada, pues no puede validarse.</param>
        /// <param name="required">Nombres de los argumentos obligatorios.</param>
        /// <param name="supplied">Nombres de los argumentos enviados por el cliente.</param>
        /// <param name="typeOf">Correspondencia opcional entre nombres y tipos JSON, solo para representar la firma.</param>
        public static string Check(
            string toolName,
            IReadOnlyList<string>? known,
            IReadOnlyList<string>? required,
            IReadOnlyList<string>? supplied,
            IReadOnlyDictionary<string, string>? typeOf = null)
        {
            if (known == null || known.Count == 0) return "";

            var req = required ?? Array.Empty<string>();
            var got = supplied ?? Array.Empty<string>();

            var unknown = got
                .Where(g => !string.IsNullOrEmpty(g))
                .Where(g => !known.Any(k => string.Equals(k, g, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            var missing = req
                .Where(r => !got.Any(g => string.Equals(g, r, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (unknown.Count == 0 && missing.Count == 0) return "";

            var sb = new StringBuilder();
            sb.Append(toolName).Append(": ");

            if (missing.Count > 0)
            {
                sb.Append("faltan argumentos obligatorios: ").Append(string.Join(", ", missing)).Append('.');
                if (unknown.Count > 0) sb.Append(' ');
            }

            if (unknown.Count > 0)
            {
                sb.Append("argumentos desconocidos que se habrían IGNORADO SIN AVISO: ")
                  .Append(string.Join(", ", unknown)).Append('.');
                var hints = unknown
                    .Select(u => new { u, near = NearestName(u, known) })
                    .Where(x => x.near != null)
                    .Select(x => x.u + " -> " + x.near)
                    .ToList();
                if (hints.Count > 0)
                    sb.Append(" ¿Quería decir: ").Append(string.Join(", ", hints)).Append('?');
            }

            sb.Append(" Firma esperada: ").Append(RenderSignature(toolName, known, req, typeOf));
            // La indicación de que no se ha ejecutado nada garantiza la ausencia de efectos secundarios: se valida antes del método.
            // El cliente puede reintentar sin temor a haber escrito en disco o modificado el proyecto.
            sb.Append(" (no se ha ejecutado nada).");
            return sb.ToString();
        }

        /// <summary>'Tool(a: string, b?: integer)': incluye la corrección en el error para evitar consultar la documentación.</summary>
        public static string RenderSignature(
            string toolName,
            IReadOnlyList<string> known,
            IReadOnlyList<string> required,
            IReadOnlyDictionary<string, string>? typeOf = null)
        {
            var parts = new List<string>(known.Count);
            foreach (var k in known)
            {
                bool isReq = required.Any(r => string.Equals(r, k, StringComparison.OrdinalIgnoreCase));
                string type = "";
                if (typeOf != null && typeOf.TryGetValue(k, out var t) && !string.IsNullOrEmpty(t)) type = t;
                parts.Add(k + (isReq ? "" : "?") + (type.Length > 0 ? ": " + type : ""));
            }
            return toolName + "(" + string.Join(", ", parts) + ")";
        }

        /// <summary>Busca el nombre conocido más próximo al mal escrito, o devuelve null si no hay uno suficientemente cercano.
        /// El criterio es conservador: una sugerencia incorrecta puede resultar peor que no sugerir nada.</summary>
        public static string? NearestName(string candidate, IReadOnlyList<string> known)
        {
            if (string.IsNullOrEmpty(candidate) || known == null || known.Count == 0) return null;

            string best = "";
            int bestScore = int.MaxValue;
            foreach (var k in known)
            {
                int d = Distance(candidate.ToLowerInvariant(), (k ?? "").ToLowerInvariant());
                if (d < bestScore) { bestScore = d; best = k ?? ""; }
            }
            if (best.Length == 0) return null;

            // Permite aproximadamente una edición por cada tres caracteres, con un mínimo de dos.
            int limit = Math.Max(2, candidate.Length / 3);
            return bestScore <= limit ? best : null;
        }

        /// <summary>Distancia de edición de Levenshtein.</summary>
        public static int Distance(string a, string b)
        {
            a ??= "";
            b ??= "";
            if (a.Length == 0) return b.Length;
            if (b.Length == 0) return a.Length;

            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;

            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                }
                Array.Copy(cur, prev, cur.Length);
            }
            return prev[b.Length];
        }
    }
}
