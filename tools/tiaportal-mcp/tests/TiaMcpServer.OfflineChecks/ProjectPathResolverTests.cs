using System;
using System.IO;

namespace TiaMcpServer.OfflineChecks
{
    internal static class ProjectPathResolverTests
    {
        public static void Run()
        {
            var root = Path.Combine(Path.GetTempPath(), "tia-mcp-project-path-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var project = Path.Combine(root, "Linea1.ap19");
                File.WriteAllText(project, "fixture");

                T.Eq("carpeta con un proyecto", project, ProjectPathResolver.Resolve(root));
                T.Eq("archivo de proyecto sin cambios", project, ProjectPathResolver.Resolve(project));

                File.WriteAllText(Path.Combine(root, "OtraLinea.ap19"), "fixture");
                T.Throws<ArgumentException>(
                    "carpeta con varios proyectos",
                    () => ProjectPathResolver.Resolve(root));

                var empty = Path.Combine(Path.GetTempPath(), "tia-mcp-empty-project-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(empty);
                try
                {
                    T.Throws<ArgumentException>(
                        "carpeta sin proyecto",
                        () => ProjectPathResolver.Resolve(empty));
                }
                finally
                {
                    Directory.Delete(empty, true);
                }
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }
    }
}
