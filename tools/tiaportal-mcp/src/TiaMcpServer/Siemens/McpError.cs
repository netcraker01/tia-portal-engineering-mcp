using System;
using System.Linq;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// Traductor unificado de excepciones del motor y del entorno al contrato de errores MCP.
    /// Este punto central sustituye los aproximadamente 150 bloques dispersos
    /// <c>catch (Exception ex) when (ex is not McpException) { throw new McpException(msg, ex, McpErrorCode.InternalError); }</c>
    /// de código repetitivo.
    ///
    /// Funciones que no ofrecía el código anterior:
    ///  1. Asigna el <see cref="PortalErrorCode"/> específico de <see cref="PortalException"/> a un
    ///     <see cref="McpErrorCode"/> (NotFound/InvalidParams/InvalidState/NotSupportedOnVersion → InvalidParams;
    ///     el resto → InternalError), en lugar de convertir siempre el error a InternalError.
    ///  2. Incluye la indicación estructurada de recuperación (<see cref="TiaMcpServer.ModelContextProtocol.McpHints.Recovery"/>)
    ///     para indicar al cliente qué hacer, además de mostrar el error original.
    ///  3. Añade los candidatos de <see cref="PortalException.Candidates"/> como sugerencias.
    ///  4. Registra cada error en el nivel adecuado (Warning para excepciones esperadas y Error para fallos inesperados).
    /// Una <see cref="McpException"/> ya estructurada se conserva sin cambios.
    /// </summary>
    internal static class McpError
    {
        /// <summary>
        /// Envuelve un mensaje de error ya formateado con el <see cref="McpErrorCode"/> adecuado
        /// y una indicación estructurada de recuperación.
        /// Uso dentro de un bloque catch: <c>throw McpError.WithRecovery(ex, $"mensaje original {ex.Message}");</c>
        /// </summary>
        public static McpException WithRecovery(Exception ex, string rawMessage, ILogger? logger = null)
        {
            if (ex is McpException mex) return mex; // Ya estructurada: conservar sin cambios.

            var portalEx = ex as PortalException;
            McpErrorCode code = portalEx != null ? Map(portalEx.Code) : McpErrorCode.InternalError;

            string candidates = string.Empty;
            if (portalEx?.Candidates != null && portalEx.Candidates.Any())
                candidates = "  ¿Quiso decir: " + string.Join(", ", portalEx.Candidates) + "?";

            // Evitar duplicar una indicación de recuperación que ya pueda incluir el mensaje original.
            string recovery = rawMessage.Contains("▶ RECOVERY")
                ? string.Empty
                : TiaMcpServer.ModelContextProtocol.McpHints.Recovery(ex);

            if (portalEx != null)
                logger?.LogWarning(ex, "[{PortalCode}->{McpCode}] {Op}: {Msg}", portalEx.Code, code, rawMessage, ex.Message);
            else
                logger?.LogError(ex, "[{McpCode}] {Op}: {Msg}", code, rawMessage, ex.Message);

            return new McpException($"[{code}] {rawMessage}{candidates}{recovery}", ex, code);
        }

        /// <summary>
        /// Asigna cada <see cref="PortalErrorCode"/> a los códigos de error disponibles en el SDK MCP.
        /// El SDK expone pocos códigos relevantes para el cliente; la clasificación del motor se
        /// adapta a ellos y se conserva el nombre original de <see cref="PortalErrorCode"/> en el mensaje.
        /// </summary>
        public static McpErrorCode Map(PortalErrorCode code) => code switch
        {
            PortalErrorCode.NotFound => McpErrorCode.InvalidParams,          // El cliente proporcionó un nombre o ruta incorrectos.
            PortalErrorCode.InvalidParams => McpErrorCode.InvalidParams,
            PortalErrorCode.InvalidState => McpErrorCode.InvalidParams,     // Por ejemplo, bloque incoherente o proyecto cerrado.
            PortalErrorCode.NotSupportedOnVersion => McpErrorCode.InvalidParams,
            PortalErrorCode.ExportFailed => McpErrorCode.InternalError,
            PortalErrorCode.ImportFailed => McpErrorCode.InternalError,
            PortalErrorCode.OpennessError => McpErrorCode.InternalError,
            _ => McpErrorCode.InternalError
        };
    }
}
