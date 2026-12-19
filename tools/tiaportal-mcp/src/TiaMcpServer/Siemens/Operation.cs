using Microsoft.Extensions.Logging;
using System;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// Centraliza el código repetitivo de try/catch en los métodos de Portal.cs.
    /// Una sola llamada sustituye unas 8 líneas de manejo de excepciones idéntico por método.
    /// </summary>
    internal static class Operation
    {
        /// <summary>
        /// Ejecuta <paramref name="body"/> y devuelve true si tiene éxito.
        /// Registra PortalException como Warning y todas las demás como Error.
        /// Devuelve false ante cualquier excepción (nunca la vuelve a lanzar).
        /// </summary>
        public static bool Run(ILogger? logger, string operationName, Action body)
        {
            try
            {
                body();
                return true;
            }
            catch (PortalException pex)
            {
                logger?.LogWarning(pex, "{Op} falló: [{Code}] {Msg}", operationName, pex.Code, pex.Message);
                return false;
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "{Op} falló de forma inesperada: {Msg}", operationName, ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Ejecuta <paramref name="body"/> y devuelve su resultado, o null ante cualquier excepción.
        /// </summary>
        public static T? Run<T>(ILogger? logger, string operationName, Func<T> body)
            where T : class
        {
            try
            {
                return body();
            }
            catch (PortalException pex)
            {
                logger?.LogWarning(pex, "{Op} falló: [{Code}] {Msg}", operationName, pex.Code, pex.Message);
                return null;
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "{Op} falló de forma inesperada: {Msg}", operationName, ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Ejecuta <paramref name="body"/> y devuelve su resultado, o <paramref name="fallback"/> ante cualquier excepción.
        /// </summary>
        public static T RunValue<T>(ILogger? logger, string operationName, Func<T> body, T fallback = default!)
            where T : struct
        {
            try
            {
                return body();
            }
            catch (PortalException pex)
            {
                logger?.LogWarning(pex, "{Op} falló: [{Code}] {Msg}", operationName, pex.Code, pex.Message);
                return fallback;
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "{Op} falló de forma inesperada: {Msg}", operationName, ex.Message);
                return fallback;
            }
        }
    }
}
