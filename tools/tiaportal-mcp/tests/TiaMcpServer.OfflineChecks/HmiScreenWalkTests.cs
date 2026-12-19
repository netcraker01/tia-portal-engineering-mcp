using System.Collections.Generic;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.OfflineChecks
{
    /// <summary>
    /// HmiScreenWalk recorre recursivamente el árbol de pantallas HMI, incluidos los grupos anidados.
    /// Antes solo se leía Screens en la raíz y no se encontraban las pantallas de los grupos.
    /// La regresión corregida en PR #41 se prueba con objetos simulados, sin instalar TIA.
    /// </summary>
    internal static class HmiScreenWalkTests
    {
        private sealed class Screen { public string? Name { get; set; } }

        private sealed class Group
        {
            public List<Screen> Screens { get; } = new List<Screen>();
            public List<Group> ScreenGroups { get; } = new List<Group>();
            public List<Group> Folders { get; } = new List<Group>();
        }

        // En Classic HmiTarget, root.ScreenFolder es una carpeta individual, no una colección.
        private sealed class ClassicRoot
        {
            public Group ScreenFolder { get; set; } = new Group();
        }

        public static void Run()
        {
            // ---- Estructura Unified: root.Screens y ScreenGroups anidados ----
            var nested = new Group();
            nested.Screens.Add(new Screen { Name = "Nested1" });
            var root = new Group();
            root.Screens.Add(new Screen { Name = "Main" });
            root.ScreenGroups.Add(nested);

            var names = string.Join(",", HmiScreenWalk.ListNames(root));
            T.Contains("pantalla raíz incluida", names, "Main");
            T.Contains("pantalla anidada (ScreenGroups) incluida", names, "Nested1");

            // Buscar una pantalla anidada sin distinguir mayúsculas de minúsculas.
            T.Check("encuentra la pantalla anidada sin distinguir mayúsculas",
                    HmiScreenWalk.FindByName(root, "nested1") != null);

            // ---- Estructura Classic: root.ScreenFolder individual y sus Folders ----
            var sub = new Group();
            sub.Screens.Add(new Screen { Name = "Deep" });
            var classic = new ClassicRoot();
            classic.ScreenFolder.Screens.Add(new Screen { Name = "ClassicRoot" });
            classic.ScreenFolder.Folders.Add(sub);

            var cnames = string.Join(",", HmiScreenWalk.ListNames(classic));
            T.Contains("pantalla raíz Classic incluida", cnames, "ClassicRoot");
            T.Contains("pantalla anidada Classic (Folders) incluida", cnames, "Deep");

            // ---- Una raíz nula o un nombre inexistente no deben producir excepciones ni resultados falsos ----
            T.Eq("raíz nula -> 0 nombres", 0, HmiScreenWalk.ListNames(null).Count);
            T.Check("raíz nula -> FindByName devuelve null", HmiScreenWalk.FindByName(null, "x") == null);
            T.Check("nombre inexistente -> null", HmiScreenWalk.FindByName(root, "does-not-exist") == null);
        }
    }
}
