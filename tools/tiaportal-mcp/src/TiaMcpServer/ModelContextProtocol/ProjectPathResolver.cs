using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace TiaMcpServer.ModelContextProtocol
{
    // Siemens-free helper: resolves a project folder without loading Openness assemblies.
    internal static class ProjectPathResolver
    {
        private static readonly Regex ProjectExtension =
            new Regex(@"^\.ap\d+$|^\.als\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string Resolve(string path)
        {
            if (!Directory.Exists(path))
                return path;

            var candidates = Directory
                .EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly)
                .Where(IsProjectFile)
                .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (candidates.Length == 0)
            {
                throw new ArgumentException(
                    $"No se encontró ningún proyecto .apXX ni sesión .alsXX en la carpeta '{path}'.",
                    nameof(path));
            }

            if (candidates.Length > 1)
            {
                var names = string.Join(", ", candidates.Select(Path.GetFileName));
                throw new ArgumentException(
                    $"La carpeta '{path}' contiene varios proyectos o sesiones ({names}). " +
                    "Indica la ruta exacta del archivo .apXX o .alsXX.",
                    nameof(path));
            }

            return candidates[0];
        }

        private static bool IsProjectFile(string path)
            => ProjectExtension.IsMatch(Path.GetExtension(path));
    }
}
