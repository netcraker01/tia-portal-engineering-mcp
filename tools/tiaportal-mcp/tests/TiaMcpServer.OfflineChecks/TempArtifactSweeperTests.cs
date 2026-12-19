using System;
using System.IO;
using TiaMcpServer;

namespace TiaMcpServer.OfflineChecks
{
    /// <summary>
    /// Pruebas del limpiador de %TEMP%. Solo debe borrar artefactos propios con sufijo
    /// único y caducados; debe conservar directorios recientes y de nombre fijo.
    /// Es preferible dejar archivos que borrar datos del usuario por error.
    /// </summary>
    internal static class TempArtifactSweeperTests
    {
        public static void Run()
        {
            var root = Path.GetTempPath();
            var stamp = DateTime.Now.ToString("HHmmssfff") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
            var staleDir = Path.Combine(root, "TiaMcpServer_Export_stale" + stamp);
            var staleImpact = Path.Combine(root, "tia_impact_stale" + stamp);
            var staleFile = Path.Combine(root, "tia_mcp_import_stale" + stamp + ".xml");
            var freshDir = Path.Combine(root, "TiaMcpServer_Export_fresh" + stamp);
            // El directorio de nombre fijo simula los archivos exportados por bloque y debe conservarse.
            var fixedNameDir = Path.Combine(root, "tia_mcp_scl");
            // Un directorio ajeno con prefijo parecido no debe eliminarse.
            var foreignDir = Path.Combine(root, "tia_somethingelse_" + stamp);

            Directory.CreateDirectory(staleDir);
            Directory.CreateDirectory(staleImpact);
            Directory.CreateDirectory(freshDir);
            Directory.CreateDirectory(fixedNameDir);
            Directory.CreateDirectory(foreignDir);
            File.WriteAllText(staleFile, "<x/>");
            File.WriteAllText(Path.Combine(fixedNameDir, "FB_KeepMe.scl"), "keep");
            File.WriteAllText(Path.Combine(foreignDir, "data.bin"), "keep");

            var old = DateTime.UtcNow.AddHours(-48);
            Directory.SetLastWriteTimeUtc(staleDir, old);
            Directory.SetLastWriteTimeUtc(staleImpact, old);
            Directory.SetLastWriteTimeUtc(fixedNameDir, old);      // Antiguo pero de nombre fijo: conservar.
            Directory.SetLastWriteTimeUtc(foreignDir, old);
            File.SetLastWriteTimeUtc(staleFile, old);

            int removed = TempArtifactSweeper.Sweep(24, null);

            // Puede haber otros artefactos caducados en %TEMP%; no exigir exactamente tres.
            // Los directorios recientes, ajenos y de nombre fijo deben conservarse.
            T.Check("se eliminaron al menos los 3 artefactos propios caducados", removed >= 3, "eliminados=" + removed);
            T.Check("directorio de exportación caducado eliminado", !Directory.Exists(staleDir));
            T.Check("directorio de impacto caducado eliminado", !Directory.Exists(staleImpact));
            T.Check("archivo de importación caducado eliminado", !File.Exists(staleFile));

            T.Check("directorio propio reciente conservado", Directory.Exists(freshDir));
            T.Check("directorio de nombre fijo conservado aunque sea antiguo", Directory.Exists(fixedNameDir));
            T.Check("contenido del directorio de nombre fijo intacto", File.Exists(Path.Combine(fixedNameDir, "FB_KeepMe.scl")));
            T.Check("directorio ajeno con prefijo similar conservado", Directory.Exists(foreignDir));
            T.Check("contenido ajeno intacto", File.Exists(Path.Combine(foreignDir, "data.bin")));

            // Limpiar los elementos creados por la prueba.
            try { Directory.Delete(freshDir, true); } catch { }
            try { Directory.Delete(foreignDir, true); } catch { }
            // Eliminar el directorio de nombre fijo solo si está vacío.
            try { if (Directory.Exists(fixedNameDir) && Directory.GetFileSystemEntries(fixedNameDir).Length == 0) Directory.Delete(fixedNameDir); } catch { }
        }
    }
}
