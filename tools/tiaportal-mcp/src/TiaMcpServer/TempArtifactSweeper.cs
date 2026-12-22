using System;
using System.IO;
using System.Linq;

namespace TiaMcpServer
{
    /// <summary>
    /// Limpia los archivos temporales antiguos que este servidor deja en %TEMP%.
    ///
    /// Las exportaciones de bloques, el SCL generado, las interfaces leídas y las copias previas a la importación
    /// guardan datos del proyecto en directorios temporales, incluidos código e interfaces de bloques con protección know-how.
    /// Sus sufijos únicos evitan reutilizarlos entre sesiones, pero no se borran solos; pueden acumular copias de muchos proyectos.
    ///
    /// Solo limpia directorios y archivos propios con sufijo único (OwnPrefixes). No toca directorios de nombre fijo
    /// como tia_mcp_scl, que almacena SCL por nombre de bloque, ni archivos ajenos: es preferible dejar restos a borrar datos por error.
    /// </summary>
    internal static class TempArtifactSweeper
    {
        private static readonly string[] OwnDirPrefixes =
        {
            "tia_impact_",              // Exportación temporal de AnalyzeBlockImpact
            "tia_iface_",               // Lectura de interfaces
            "TiaMcpServer_Export_",     // Directorio temporal de ExportBlock / ExportBlocks
            "TiaMcpServer_ExportPackage_", // Directorio de contenido para el ZIP masivo
            "tia_mcp_backup_",          // Copia del bloque antes de sobrescribirlo, si existe
        };

        private static readonly string[] OwnFilePrefixes =
        {
            "tia_mcp_import_",           // XML temporal para la importación
            "TiaMcpServer_ExportPackage_", // ZIP del paquete de exportación masiva
        };

        /// <summary>Elimina archivos temporales propios con más de olderThanHours horas y devuelve el número de elementos eliminados.
        /// No propaga excepciones: esta limpieza opcional nunca debe impedir el arranque del servidor.</summary>
        public static int Sweep(int olderThanHours, Action<string>? log)
        {
            int removed = 0;
            try
            {
                var root = Path.GetTempPath();
                var cutoff = DateTime.Now.AddHours(-Math.Max(1, olderThanHours));

                foreach (var dir in Directory.GetDirectories(root))
                {
                    var name = Path.GetFileName(dir);
                    if (!OwnDirPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))) continue;
                    if (Directory.GetLastWriteTimeUtc(dir) > cutoff) continue;
                    try { Directory.Delete(dir, true); removed++; }
                    catch (Exception ex) { log?.Invoke("Limpieza temporal: no se pudo eliminar " + name + ": " + ex.Message); }
                }

                foreach (var file in Directory.GetFiles(root))
                {
                    var name = Path.GetFileName(file);
                    if (!OwnFilePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))) continue;
                    if (File.GetLastWriteTimeUtc(file) > cutoff) continue;
                    try { File.Delete(file); removed++; }
                    catch (Exception ex) { log?.Invoke("Limpieza temporal: no se pudo eliminar " + name + ": " + ex.Message); }
                }
            }
            catch (Exception ex)
            {
                log?.Invoke("Se omitió la limpieza temporal: " + ex.Message);
            }
            return removed;
        }
    }
}
