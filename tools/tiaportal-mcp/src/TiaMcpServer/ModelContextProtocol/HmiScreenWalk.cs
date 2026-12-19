using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Recorre las pantallas de un software HMI, incluidos todos los grupos y carpetas anidados
    /// (Unified: ScreenGroups → Groups; Classic: ScreenFolder → Folders).
    ///
    /// Antes del PR #41, cada herramienta de pantallas leía solo la composición raíz <c>Screens</c>,
    /// por lo que una pantalla incluida en un grupo aparecía como «no encontrada» sin indicar la causa.
    ///
    /// Sin dependencias a propósito: utiliza solo reflexión para que las pruebas sin conexión puedan
    /// proporcionarle grafos de objetos simulados. Dentro de los archivos de Portal vinculados a
    /// Siemens.Engineering no se podría probar sin tener instalado TIA.
    /// </summary>
    internal static class HmiScreenWalk
    {
        private static readonly string[] ChildFolderProperties = { "ScreenGroups", "Folders", "Groups" };

        /// <summary>Nombres de todas las pantallas, en profundidad. Si falla el recorrido, devuelve lo obtenido hasta ese momento.</summary>
        public static List<string> ListNames(object? hmiRoot)
        {
            var result = new List<string>();
            try
            {
                foreach (var screen in EnumerateScreens(hmiRoot))
                {
                    var name = GetName(screen);
                    if (!string.IsNullOrWhiteSpace(name)) result.Add(name!);
                }
            }
            catch
            {
                // Se devuelve lo que se haya podido obtener.
            }
            return result;
        }

        /// <summary>Primera pantalla cuyo nombre coincide, sin distinguir mayúsculas, o null. Nunca lanza excepciones.</summary>
        public static object? FindByName(object? hmiRoot, string wantedName)
        {
            try
            {
                foreach (var screen in EnumerateScreens(hmiRoot))
                {
                    if (string.Equals(GetName(screen), wantedName, StringComparison.OrdinalIgnoreCase))
                        return screen;
                }
            }
            catch
            {
                // Un fallo del recorrido equivale a «no encontrada», como en TryFindByNameInCollection.
            }
            return null;
        }

        private static IEnumerable<object> EnumerateScreens(object? root)
        {
            if (root == null) yield break;

            var visited = new HashSet<object>(ReferenceComparer.Instance);
            var pending = new Stack<object>();
            pending.Push(root);

            while (pending.Count > 0)
            {
                var container = pending.Pop();
                if (!visited.Add(container)) continue;

                if (GetProperty(container, "Screens") is IEnumerable screens && !(screens is string))
                {
                    foreach (var item in screens)
                    {
                        if (item != null) yield return item;
                    }
                }

                // Se apilan en orden inverso para visitar los elementos hijos en orden de declaración.
                var children = new List<object>();

                // En Classic HmiTarget, root.ScreenFolder es una sola carpeta, no una colección.
                var singleFolder = GetProperty(container, "ScreenFolder");
                if (singleFolder != null) children.Add(singleFolder);

                foreach (var propName in ChildFolderProperties)
                {
                    if (GetProperty(container, propName) is IEnumerable groups && !(groups is string))
                    {
                        foreach (var group in groups)
                        {
                            if (group != null) children.Add(group);
                        }
                    }
                }

                for (var i = children.Count - 1; i >= 0; i--) pending.Push(children[i]);
            }
        }

        private static object? GetProperty(object obj, string name)
        {
            try
            {
                return obj.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(obj);
            }
            catch
            {
                return null;
            }
        }

        private static string? GetName(object item) => GetProperty(item, "Name")?.ToString();

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();
            public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
