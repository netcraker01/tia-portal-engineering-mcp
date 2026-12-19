using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpServer.Cli
{
    /// <summary>
    /// Registro MCP con un clic: escribe la entrada del servidor `tia-portal` en el archivo de configuración
    /// de un host de IA (Claude Desktop / Claude Code / Cursor / VS Code), apuntando al exe
    /// que corresponde a la versión de TIA del equipo; sin REPLACE_ME y sin editar JSON a mano.
    /// Se combina con la configuración existente (conserva otros servidores y claves ajenas) y primero
    /// hace una copia de seguridad del archivo anterior. Va incluido en el motor para que el paquete no necesite otra herramienta.
    /// </summary>
    public static class McpConfigInstaller
    {
        public const string ServerKey = "tia-portal";

        // Mantiene legibles los segmentos de ruta en chino en lugar de escapes \uXXXX.
        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>Familia de esquema del archivo de configuración.</summary>
        public enum HostStyle
        {
            /// <summary>Clave raíz "mcpServers", entrada {command,args} (Claude Desktop / Claude Code / Cursor).</summary>
            McpServers,
            /// <summary>Clave raíz "servers", entrada {type:"stdio",command,args} (VS Code mcp.json).</summary>
            VsCode,
        }

        public class Host
        {
            public string Name;
            public string ConfigPath;
            public HostStyle Style;
            public Host(string name, string path, HostStyle style)
            {
                Name = name; ConfigPath = path; Style = style;
            }
        }

        public static List<Host> KnownHosts()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return new List<Host>
            {
                new Host("Claude Desktop", Path.Combine(appData, "Claude", "claude_desktop_config.json"), HostStyle.McpServers),
                new Host("Claude Code",    Path.Combine(userProfile, ".claude.json"),                     HostStyle.McpServers),
                new Host("Cursor",         Path.Combine(userProfile, ".cursor", "mcp.json"),              HostStyle.McpServers),
                new Host("VS Code",        Path.Combine(appData, "Code", "User", "mcp.json"),             HostStyle.VsCode),
            };
        }

        /// <summary>Ruta completa del exe del motor en ejecución.</summary>
        public static string OwnExePath()
        {
            try { return System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName; }
            catch { return System.Reflection.Assembly.GetExecutingAssembly().Location; }
        }

        /// <summary>
        /// El exe al que debe apuntar la configuración para <paramref name="tiaMajorVersion"/>: este exe
        /// si coincide; en caso contrario, el hermano compilado para esa versión (si no existe, se usa este
        /// exe, que de todos modos se redirige solo al arrancar; así solo se evita el salto adicional).
        /// </summary>
        public static string ExeForVersion(int tiaMajorVersion)
        {
            if (tiaMajorVersion == Siemens.EngineRouter.CompiledTiaMajorVersion) return OwnExePath();
            return Siemens.EngineRouter.FindSiblingExe(tiaMajorVersion) ?? OwnExePath();
        }

        public static JsonObject BuildServerEntry(string exePath, int tiaMajorVersion, HostStyle style, bool lite = false)
        {
            var entry = new JsonObject();
            if (style == HostStyle.VsCode) entry["type"] = "stdio";
            entry["command"] = exePath;
            entry["args"] = new JsonArray("--tia-major-version", tiaMajorVersion.ToString());
            // perfil lite: el servidor expone solo las ~40 herramientas esenciales [L0]/[L1], que es la
            // opción adecuada para modelos más débiles y hosts con límite de herramientas (VS Code limita a 128).
            if (lite) entry["env"] = new JsonObject { ["TIA_MCP_PROFILE"] = "lite" };
            return entry;
        }

        /// <summary>Fragmento de un solo servidor con formato legible para hosts que no se escriben automáticamente.</summary>
        public static string Snippet(string exePath, int tiaMajorVersion, HostStyle style = HostStyle.McpServers, bool lite = false)
        {
            string rootKey = style == HostStyle.VsCode ? "servers" : "mcpServers";
            var root = new JsonObject
            {
                [rootKey] = new JsonObject { [ServerKey] = BuildServerEntry(exePath, tiaMajorVersion, style, lite) }
            };
            return root.ToJsonString(JsonOpts);
        }

        /// <summary>
        /// Inserta o actualiza el servidor tia-portal en la configuración de un host. Devuelve una línea de estado legible.
        /// Lanza excepción ante fallos graves de E/S o de análisis para que quien llama pueda informarlo.
        /// </summary>
        public static string Apply(string configPath, string exePath, int tiaMajorVersion, HostStyle style = HostStyle.McpServers, bool lite = false)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(configPath));

            JsonObject root;
            if (File.Exists(configPath))
            {
                var text = File.ReadAllText(configPath);
                root = string.IsNullOrWhiteSpace(text)
                    ? new JsonObject()
                    : JsonNode.Parse(text) as JsonObject ?? throw new InvalidDataException("la configuración existente no es un objeto JSON");
                File.Copy(configPath, configPath + ".bak", overwrite: true);
            }
            else
            {
                root = new JsonObject();
            }

            string rootKey = style == HostStyle.VsCode ? "servers" : "mcpServers";
            if (root[rootKey] is not JsonObject servers)
            {
                servers = new JsonObject();
                root[rootKey] = servers;
            }

            bool existed = servers.ContainsKey(ServerKey);
            servers[ServerKey] = BuildServerEntry(exePath, tiaMajorVersion, style, lite);

            File.WriteAllText(configPath, root.ToJsonString(JsonOpts));
            return (existed ? "updated" : "wrote") + " " + ServerKey + " -> " + configPath;
        }
    }
}
