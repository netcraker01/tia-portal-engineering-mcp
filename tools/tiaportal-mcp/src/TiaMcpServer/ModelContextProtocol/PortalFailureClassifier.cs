using System;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Distingue entre un fallo de la llamada y la pérdida del proceso TIA Portal.
    /// Si el proceso desaparece, los identificadores de Openness dejan de ser válidos
    /// y se pierden los cambios sin guardar; no basta con repetir la operación.
    /// Este archivo independiente permite probar la clasificación sin instalar TIA
    /// ni cargar Siemens.Engineering en la suite de autocomprobación sin conexión.
    /// </summary>
    internal static class PortalFailureClassifier
    {
        /// <summary>
        /// Clasifica por nombre de tipo, incluida la cadena InnerException, sin
        /// referenciar tipos concretos: los ensamblados de Openness dependen de la
        /// versión de TIA y RemotingException solo existe en net48, no en net8.0.
        /// </summary>
        internal static bool IsPortalProcessLost(Exception? ex)
        {
            for (var e = ex; e != null; e = e.InnerException)
            {
                var name = e.GetType().FullName ?? string.Empty;

                // NonRecoverableException de Openness indica un fallo fatal del proceso.
                if (Has(name, "NonRecoverable"))
                {
                    return true;
                }

                // En llamadas por reflexión, el tipo real puede aparecer solo en el mensaje.
                if (Has(e.Message, "NonRecoverableException"))
                {
                    return true;
                }

                // Tras perder el proceso, los objetos Openness producen errores RPC o remotos.
                if (Has(name, "System.Runtime.InteropServices.COMException") ||
                    Has(name, "RemotingException"))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool Has(string? haystack, string needle)
        {
            return (haystack ?? string.Empty).IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
