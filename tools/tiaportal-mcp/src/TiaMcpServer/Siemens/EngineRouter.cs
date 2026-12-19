using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// Autoenrutamiento según la versión (sin dependencias de Siemens: es seguro compilarlo con JIT antes de que se
    /// resuelva cualquier ensamblado de Openness). El paquete incluye un exe por versión principal de TIA porque el IL está
    /// vinculado a las identidades de ensamblado de esa versión, de modo que ejecutar el exe de V21 en un equipo V20 falla
    /// al cargar el primer tipo de Siemens. En lugar de fallar, Main pide a esta clase que vuelva a ejecutar
    /// el exe hermano que coincide con la versión efectiva de TIA, heredando stdio para que los llamadores MCP/CLI
    /// no lo noten (incidencia de GitHub #8).
    /// </summary>
    public static class EngineRouter
    {
        /// <summary>Versión principal de TIA a la que está vinculado el IL de este binario.</summary>
        public const int CompiledTiaMajorVersion =
#if TIA_V18
            18;
#elif TIA_V19
            19;
#elif TIA_V20
            20;
#else
            21;
#endif

        private const string RedirectGuardVar = "TIAMCP_NO_REDIRECT";

        /// <summary>
        /// Localiza el exe hermano compilado para <paramref name="version"/> junto a este.
        /// Entiende ambas estructuras del paquete: árbol de código fuente (bin\ / bin-v20\ Release\net48) y
        /// entorno de ejecución del complemento (runtime\v20\ / runtime\v21\). Devuelve null si no lo encuentra.
        /// </summary>
        public static string? FindSiblingExe(int version)
        {
            try
            {
                string own = Process.GetCurrentProcess().MainModule.FileName;
                string exeName = Path.GetFileName(own);
                string dir = Path.GetDirectoryName(own) ?? "";
                var candidates = new List<string>();

                var m = Regex.Match(dir, @"^(.*)[\\/]bin(-v\d+)?[\\/]Release[\\/]net48$", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    string binDir;
                    if (version == 18) binDir = "bin-v18";
                    else if (version == 19) binDir = "bin-v19";
                    else if (version == 20) binDir = "bin-v20";
                    else binDir = "bin";
                    candidates.Add(Path.Combine(m.Groups[1].Value, binDir, "Release", "net48", exeName));
                }

                var parent = new DirectoryInfo(dir);
                if (parent.Parent != null && Regex.IsMatch(parent.Name, @"^v\d+$", RegexOptions.IgnoreCase))
                {
                    candidates.Add(Path.Combine(parent.Parent.FullName, "v" + version, exeName));
                }

                foreach (var c in candidates)
                {
                    if (File.Exists(c) &&
                        !string.Equals(Path.GetFullPath(c), Path.GetFullPath(own), StringComparison.OrdinalIgnoreCase))
                    {
                        return c;
                    }
                }
            }
            catch
            {
                // Solo de mejor esfuerzo; el llamador recurre a una advertencia
            }
            return null;
        }

        /// <summary>
        /// Vuelve a ejecutar el exe hermano para <paramref name="version"/> con los mismos argumentos.
        /// Los identificadores de stdio se heredan, de modo que el stdio de MCP y la salida de CLI pasan sin cambios.
        /// Devuelve false si no existe un exe hermano o si está activada la protección de redirección (protección contra bucles).
        /// </summary>
        public static bool TryRedirect(int version, string[] args, Action<string> log, out int exitCode)
        {
            exitCode = 0;
            if (Environment.GetEnvironmentVariable(RedirectGuardVar) == "1")
            {
                log("EngineRouter: protección de redirección activada; se permanece en este exe.");
                return false;
            }

            string? sibling = FindSiblingExe(version);
            if (sibling == null) return false;

            log($"EngineRouter: se solicitó TIA V{version}, pero este exe está compilado para V{CompiledTiaMajorVersion}; se redirige a {sibling}");
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = sibling,
                    Arguments = QuoteArgs(args),
                    UseShellExecute = false,
                };
                // ProcessStartInfo.EnvironmentVariables es una Hashtable que NO distingue mayúsculas en
                // .NET Framework. Las variables de entorno de Windows no distinguen mayúsculas, por lo que shells como
                // Git Bash / MSYS / algunos ejecutores de CI pueden exportar, p. ej., HTTP_PROXY y
                // http_proxy; la copia rellenada automáticamente contiene entonces dos claves que colisionan
                // sin distinguir mayúsculas y la asignación siguiente lanza ArgumentException
                // (mensaje «ya se ha agregado un elemento con la misma clave», en cualquiera de sus variantes localizadas), lo que anula
                // una redirección que, por lo demás, funcionaría. Asigna mediante el indexador solo después de
                // eliminar cualquier variante de mayúsculas de la clave existente, y mantenlo como mejor esfuerzo:
                // una redirección fallida debe degradarse a un registro, nunca a un fallo fatal.
                psi.EnvironmentVariables.Remove(RedirectGuardVar);
                psi.EnvironmentVariables[RedirectGuardVar] = "1";
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit();
                    exitCode = p.ExitCode;
                }
                return true;
            }
            catch (Exception ex)
            {
                log($"EngineRouter: la redirección a {sibling} falló ({ex.GetType().Name}: {ex.Message}); se permanece en este exe.");
                return false;
            }
        }

        /// <summary>Reentrecomillado de argumentos correcto para Windows (espacios, comillas, barras invertidas finales).</summary>
        public static string QuoteArgs(string[] args)
        {
            var sb = new StringBuilder();
            foreach (var a in args)
            {
                if (sb.Length > 0) sb.Append(' ');
                if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
                {
                    sb.Append(a);
                    continue;
                }
                sb.Append('"');
                int backslashes = 0;
                foreach (char c in a)
                {
                    if (c == '\\') { backslashes++; continue; }
                    if (c == '"')
                    {
                        sb.Append('\\', backslashes * 2 + 1).Append('"');
                        backslashes = 0;
                        continue;
                    }
                    sb.Append('\\', backslashes).Append(c);
                    backslashes = 0;
                }
                sb.Append('\\', backslashes * 2).Append('"');
            }
            return sb.ToString();
        }
    }
}
