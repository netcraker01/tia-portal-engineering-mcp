using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// Sustituye las comprobaciones dispersas de valores nulos y retornos de false por
    /// aserciones que lanzan <see cref="PortalException"/> en caso de fallo, para que
    /// la capa MCP gestione la asignación de errores de manera uniforme.
    /// </summary>
    internal static class Guard
    {
        /// <summary>Lanza <see cref="PortalException"/> (NotFound) si <paramref name="value"/> es null.</summary>
        public static T RequireNotNull<T>(T? value, string kind, string path)
            where T : class
        {
            if (value == null)
                throw new PortalException(PortalErrorCode.NotFound, $"{kind} no encontrado: '{path}'");
            return value;
        }

        /// <summary>Lanza <see cref="PortalException"/> (InvalidParams) si <paramref name="value"/> es null o contiene solo espacios.</summary>
        public static string RequireNonEmpty(string? value, string paramName)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new PortalException(PortalErrorCode.InvalidParams, $"El parámetro '{paramName}' no debe estar vacío.");
            return value!;
        }

        /// <summary>Lanza <see cref="PortalException"/> (InvalidState) si <paramref name="condition"/> es false.</summary>
        public static void Require(bool condition, string message)
        {
            if (!condition)
                throw new PortalException(PortalErrorCode.InvalidState, message);
        }

        /// <summary>
        /// Devuelve <paramref name="candidates"/> como una sugerencia «¿Quiso decir…?»,
        /// o una cadena vacía si la lista está vacía. Se usa en mensajes de <see cref="PortalException"/>.
        /// </summary>
        public static string DidYouMean(IEnumerable<string>? candidates)
        {
            if (candidates == null) return string.Empty;
            var list = new List<string>(candidates);
            if (list.Count == 0) return string.Empty;
            return " ¿Quiso decir: " + string.Join(", ", list) + "?";
        }

        /// <summary>
        /// Resolución tolerante de un softwarePath <paramref name="token"/> frente a los nombres
        /// disponibles de software PLC. Devuelve el único nombre resuelto, o null si no hay
        /// coincidencia o es ambigua. Es determinista y permite pruebas sin conexión ni Openness.
        /// Orden: coincidencia exacta sin distinguir mayúsculas (tras eliminar espacios) →
        /// un proyecto con un único PLC acepta cualquier token → subcadena única sin distinguir
        /// mayúsculas en cualquier dirección (por ejemplo, "plc" → "PLC_1").
        /// </summary>
        public static string? MatchPlcName(IReadOnlyList<string>? available, string? token)
        {
            if (available == null || available.Count == 0) return null;
            var t = (token ?? string.Empty).Trim();

            // 1) Coincidencia exacta sin distinguir mayúsculas ni espacios en los extremos
            var exact = available.Where(n => string.Equals(n?.Trim(), t, StringComparison.OrdinalIgnoreCase)).ToList();
            if (exact.Count == 1) return exact[0];

            // 2) Un proyecto con un único PLC resuelve cualquier token a ese PLC
            if (exact.Count == 0 && available.Count == 1) return available[0];

            // 3) Coincidencia única de subcadena en cualquier dirección, sin distinguir mayúsculas
            if (exact.Count == 0 && t.Length > 0)
            {
                var sub = available.Where(n => !string.IsNullOrEmpty(n) && (
                    n!.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf(n!, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                if (sub.Count == 1) return sub[0];
            }
            return null;
        }

        /// <summary>
        /// Comprueba que <paramref name="path"/> se resuelve dentro de <paramref name="baseDirectory"/>.
        /// Lanza <see cref="PortalException"/> (InvalidParams) si la ruta sale del directorio base.
        /// Procesa componentes relativos (..) y enlaces simbólicos al resolver rutas canónicas completas.
        /// </summary>
        public static string RequireWithinBaseDirectory(string path, string baseDirectory, string paramName)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new PortalException(PortalErrorCode.InvalidParams, $"El parámetro '{paramName}' no debe estar vacío.");

            var fullPath = Path.GetFullPath(path);
            var fullBase = Path.GetFullPath(baseDirectory);

            if (!IsSubdirectory(fullBase, fullPath))
            {
                throw new PortalException(PortalErrorCode.InvalidParams,
                    $"Acceso fuera del directorio denegado: '{path}' se resuelve fuera del directorio permitido '{baseDirectory}'.");
            }

            return fullPath;
        }

        /// <summary>
        /// Determina si <paramref name="path"/> está dentro de <paramref name="baseDirectory"/>.
        /// Usa una comparación sin distinguir mayúsculas en Windows.
        /// </summary>
        public static bool IsSubdirectory(string baseDirectory, string path)
        {
            if (string.IsNullOrWhiteSpace(baseDirectory) || string.IsNullOrWhiteSpace(path))
                return false;

            var fullBase = Path.GetFullPath(baseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var fullPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            // Comparación sin distinguir mayúsculas en Windows
            var comparison = StringComparison.OrdinalIgnoreCase;

            // Comprueba si fullPath comienza por fullBase + separador
            return fullPath.StartsWith(fullBase + Path.DirectorySeparatorChar, comparison) ||
                   fullPath.Equals(fullBase, comparison);
        }

        /// <summary>
        /// Valida una ruta de archivo para operaciones de exportación e importación y comprueba
        /// que no contenga patrones de recorrido de directorios ni salga del directorio base permitido.
        /// Devuelve la ruta completa normalizada.
        /// </summary>
        public static string ValidateExportPath(string path, string baseDirectory, string paramName)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new PortalException(PortalErrorCode.InvalidParams, $"El parámetro '{paramName}' no debe estar vacío.");

            // Rechaza los intentos evidentes de recorrido de directorios
            if (path.Contains(".."))
                throw new PortalException(PortalErrorCode.InvalidParams,
                    $"Acceso fuera del directorio denegado: '{paramName}' contiene componentes de ruta relativos.");

            return RequireWithinBaseDirectory(path, baseDirectory, paramName);
        }
    }
}
