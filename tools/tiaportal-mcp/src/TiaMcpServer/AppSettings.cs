using System;
using System.IO;
using System.Text.Json.Nodes;

namespace TiaMcpServer
{
    /// <summary>
    /// Q6: configuración externa en appsettings.json.
    /// Prioridad descendente: CLI > variables de entorno (resueltas por cada lector) > appsettings.json > valores predeterminados.
    /// Esta clase solo carga appsettings.json y conserva los valores predeterminados; Program.Main aplica las opciones de la CLI.
    /// No referencia tipos de Siemens/Openness y puede cargarse con seguridad al principio del arranque.
    /// Si falta el archivo, está dañado o un campo tiene un tipo incorrecto, usa los valores predeterminados sin impedir el arranque.
    /// </summary>
    public static class AppSettings
    {
        // ---- Valores predeterminados cuando no se configura appsettings.json ----
        public const int DefaultCompileTimeoutSeconds = 600;
        public const int DefaultCacheMaxEntries = 64;
        public const int DefaultConnectionIdleTimeoutMinutes = 30;

        public static string? TiaPortalLocation { get; private set; }
        public static int? TiaMajorVersion { get; private set; }
        public static int? Logging { get; private set; }
        public static string? Transport { get; private set; }
        public static string? HttpPrefix { get; private set; }
        public static string? HttpApiKey { get; private set; }
        public static int CompileTimeoutSeconds { get; private set; } = DefaultCompileTimeoutSeconds;
        public static int CacheMaxEntries { get; private set; } = DefaultCacheMaxEntries;
        public static int ConnectionIdleTimeoutMinutes { get; private set; } = DefaultConnectionIdleTimeoutMinutes;
        public static int? StepTimeoutSeconds { get; private set; }

        /// <summary>Ubicación predeterminada de la configuración: directorio del ejecutable.</summary>
        public static string ConfigPath => Path.Combine(AppContext.BaseDirectory, "appsettings.json");

        public static void Load(string? path = null)
        {
            var configPath = path ?? ConfigPath;
            if (!File.Exists(configPath)) return;

            try
            {
                // AllowComments/AllowTrailingCommas: admite comentarios y comas finales para facilitar el mantenimiento.
                var doc = System.Text.Json.JsonDocument.Parse(
                    File.ReadAllText(configPath),
                    new System.Text.Json.JsonDocumentOptions
                    {
                        CommentHandling = System.Text.Json.JsonCommentHandling.Skip,
                        AllowTrailingCommas = true
                    });
                using (doc)
                {
                    var root = doc.RootElement;
                    if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return;

                    if (root.TryGetProperty("tia", out var tia) && tia.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        if (TryGetString(tia, "portalLocation", out var loc)) TiaPortalLocation = loc;
                        if (TryGetInt(tia, "majorVersion", out var mv) && mv > 0) TiaMajorVersion = mv;
                        if (TryGetInt(tia, "compileTimeoutSeconds", out var cts) && cts > 0) CompileTimeoutSeconds = cts;
                        if (TryGetInt(tia, "cacheMaxEntries", out var cme) && cme > 0) CacheMaxEntries = cme;
                        if (TryGetInt(tia, "connectionIdleTimeoutMinutes", out var citm) && citm > 0) ConnectionIdleTimeoutMinutes = citm;
                        if (TryGetInt(tia, "stepTimeoutSeconds", out var sts) && sts > 0) StepTimeoutSeconds = sts;
                    }

                    if (root.TryGetProperty("mcp", out var mcp) && mcp.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        if (TryGetString(mcp, "transport", out var tr)) Transport = tr.ToLowerInvariant();
                        if (TryGetString(mcp, "httpPrefix", out var hp)) HttpPrefix = hp;
                        if (TryGetString(mcp, "httpApiKey", out var ak)) HttpApiKey = ak;
                    }

                    if (TryGetInt(root, "logging", out var log)) Logging = log;
                }
            }
            catch (Exception ex)
            {
                // Una configuración dañada no impide el arranque: registra el diagnóstico y continúa con los valores predeterminados.
                try
                {
                    File.AppendAllText(Path.Combine(Path.GetTempPath(), "TiaMcpServer.log"),
                        $"[AppSettings] No se pudo cargar '{configPath}': {ex.Message}\n");
                }
                catch { /* Se ignora el fallo del registro. */ }
            }
        }

        private static bool TryGetString(System.Text.Json.JsonElement obj, string name, out string value)
        {
            value = string.Empty;
            if (obj.ValueKind != System.Text.Json.JsonValueKind.Object) return false;
            if (!obj.TryGetProperty(name, out var el) || el.ValueKind != System.Text.Json.JsonValueKind.String) return false;
            value = el.GetString()?.Trim() ?? string.Empty;
            return value.Length > 0;
        }

        private static bool TryGetInt(System.Text.Json.JsonElement obj, string name, out int value)
        {
            value = 0;
            if (obj.ValueKind != System.Text.Json.JsonValueKind.Object) return false;
            if (!obj.TryGetProperty(name, out var el)) return false;
            if (el.ValueKind == System.Text.Json.JsonValueKind.Number && el.TryGetInt32(out value)) return true;
            if (el.ValueKind == System.Text.Json.JsonValueKind.String && int.TryParse(el.GetString(), out value)) return true;
            return false;
        }
    }
}
