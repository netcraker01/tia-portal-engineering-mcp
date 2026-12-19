using System;
using System.IO;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.OfflineChecks
{
    /// <summary>
    /// La composición de argumentos de EngineRouter en Windows debe respetar las reglas
    /// de espacios, comillas y barras inversas finales para evitar errores difíciles de detectar.
    /// </summary>
    internal static class EngineRouterTests
    {
        public static void Run()
        {
            // ---- Argumentos que no necesitan comillas ----
            T.Eq("argumento simple sin cambios", "abc", EngineRouter.QuoteArgs(new[] { "abc" }));
            T.Eq("barra inversa simple sin cambios", "a\\b", EngineRouter.QuoteArgs(new[] { "a\\b" }));
            T.Eq("matriz vacía -> cadena vacía", "", EngineRouter.QuoteArgs(Array.Empty<string>()));

            // ---- Argumentos que necesitan comillas ----
            T.Eq("argumento con espacio entre comillas", "\"a b\"", EngineRouter.QuoteArgs(new[] { "a b" }));
            T.Eq("argumento con tabulación entre comillas", "\"a\tb\"", EngineRouter.QuoteArgs(new[] { "a\tb" }));
            T.Eq("argumento vacío -> comillas vacías", "\"\"", EngineRouter.QuoteArgs(new[] { "" }));

            // ---- Escapar comillas y duplicar barras inversas antes de comillas ----
            T.Eq("comilla interna escapada", "\"a\\\"b\"", EngineRouter.QuoteArgs(new[] { "a\"b" }));
            // La barra inversa final solo se duplica si el argumento va entre comillas.
            T.Eq("barra inversa final duplicada en argumento entre comillas", "\"a b\\\\\"", EngineRouter.QuoteArgs(new[] { "a b\\" }));
            T.Eq("barra inversa final sin comillas permanece intacta", "a\\", EngineRouter.QuoteArgs(new[] { "a\\" }));

            // ---- Unir argumentos con espacios y entrecomillar según sea necesario ----
            T.Eq("varios argumentos unidos", "a \"b c\"", EngineRouter.QuoteArgs(new[] { "a", "b c" }));

            // ---- Verificar que QuoteArgs no sea una operación vacía ----
            T.Check("QuoteArgs no es una operación vacía",
                    EngineRouter.QuoteArgs(new[] { "a b" }) != "a b");

            // ---- La versión compilada debe pertenecer al conjunto conocido ----
            var v = EngineRouter.CompiledTiaMajorVersion;
            T.Check("CompiledTiaMajorVersion en {18,20,21}", v == 18 || v == 20 || v == 21, $"se obtuvo {v}");

            // ---- No lanzar excepciones si no se encuentra el ejecutable hermano ----
            T.Check("FindSiblingExe admite resultados nulos",
                    NoThrow(() => EngineRouter.FindSiblingExe(18)));

            // ---- Regresión: variables de entorno que solo difieren en mayúsculas ----
            // En .NET Framework 4.x EnvironmentVariables usa StringDictionary sin distinguir
            // mayúsculas. Algunas herramientas exportan HTTP_PROXY y http_proxy a la vez;
            // asignar RedirectGuardVar puede lanzar ArgumentException al copiar el entorno.
            // En net8.0 el diccionario distingue mayúsculas y no reproduce el fallo.
            // Por eso se comprueba el código: TryRedirect captura excepciones y devuelve false,
            // y elimina la clave antes de asignarla. También se comprueba que no lance.
            VerifyRedirectGuardIsPresentInSource();
            T.Check("TryRedirect nunca lanza excepciones (contrato independiente del TFM)",
                    NoThrow(() => EngineRouter.TryRedirect(18, new[] { "--version" }, _ => { }, out _)));
        }

        /// <summary>
        /// Comprueba en EngineRouter.cs la protección ante errores de redirección.
        /// La prueba usa el código fuente porque net8.0 no reproduce el fallo de .NET Framework.
        /// </summary>
        private static void VerifyRedirectGuardIsPresentInSource()
        {
            string? path = FindSourceFile("Siemens/EngineRouter.cs");
            if (path == null)
            {
                T.Check("EngineRouter.cs encontrado para comprobar el código", false,
                        "no se encontró el código fuente en el repositorio");
                return;
            }
            string src = File.ReadAllText(path);

            T.Check("la redirección está protegida por try/catch",
                    src.Contains("catch (Exception ex)", StringComparison.Ordinal)
                    && src.Contains("staying in this exe.", StringComparison.Ordinal));
            T.Check("clave de protección eliminada antes de asignar para evitar colisiones",
                    src.Contains("EnvironmentVariables.Remove(RedirectGuardVar)", StringComparison.Ordinal));
        }

        /// <summary>Busca el archivo fuente ascendiendo desde el ensamblado de pruebas.</summary>
        private static string? FindSourceFile(string relativeUnderSrc)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 12 && dir != null; i++, dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName,
                    "tools", "tiaportal-mcp", "src", "TiaMcpServer", relativeUnderSrc);
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        private static bool NoThrow(Func<object?> f)
        {
            try { f(); return true; }
            catch { return false; }
        }
    }
}
