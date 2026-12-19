using ModelContextProtocol.Server;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;

namespace TiaMcpServer.ModelContextProtocol
{
    // TIA_MCP_PROFILE=lite expone solo herramientas [L0]/[L1] (unas 40 esenciales)
    // en lugar de unas 200, para no saturar a modelos pequeños o no expertos y para
    // permitir que los clientes con límite de herramientas (VS Code: 128) las habiliten todas.
    // Se activa mediante la variable de entorno; el perfil completo sigue por defecto.
    // Todas las herramientas son estáticas y no necesitan un objeto de inyección.
    public static partial class McpServer
    {
        public static IList<McpServerTool> GetLiteTools()
        {
            return GetToolsByLayer(desc =>
                desc.StartsWith("[L0]", StringComparison.Ordinal) ||
                desc.StartsWith("[L1]", StringComparison.Ordinal));
        }

        /// <summary>Devuelve todas las herramientas sin filtrarlas.
        /// WrapWithResponseGuard necesita objetos de herramienta ya construidos para
        /// envolverlos, pero WithToolsFromAssembly los construye dentro del SDK; por eso
        /// el perfil completo también utiliza una lista explícita.
        /// La lista debe cubrir lo mismo que WithToolsFromAssembly: los métodos
        /// [McpServerTool] de McpServer. El manifiesto comprueba el número de herramientas.</summary>
        public static IList<McpServerTool> GetAllTools()
        {
            return GetToolsByLayer(_ => true);
        }

        private static IList<McpServerTool> GetToolsByLayer(Func<string, bool> accept)
        {
            var tools = new List<McpServerTool>();
            foreach (var method in typeof(McpServer).GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (method.GetCustomAttribute<McpServerToolAttribute>() == null) continue;
                var desc = method.GetCustomAttribute<DescriptionAttribute>()?.Description ?? string.Empty;
                if (accept(desc))
                {
                    tools.Add(McpServerTool.Create(method));
                }
            }
            return tools;
        }

        public static bool IsLiteProfile()
        {
            return string.Equals(
                Environment.GetEnvironmentVariable("TIA_MCP_PROFILE")?.Trim(),
                "lite", StringComparison.OrdinalIgnoreCase);
        }
    }
}
