using System;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.OfflineChecks
{
    /// <summary>
    /// PortalFailureClassifier distingue un fallo de llamada de la pérdida del proceso TIA.
    /// Confundirlos puede provocar reintentos imposibles en lugar de reconectar y guardar de nuevo.
    /// </summary>
    internal static class PortalFailureClassifierTests
    {
        // Excepciones simuladas con palabras clave en el tipo: los tipos reales varían según TIA
        // y RemotingException tampoco está disponible en net8.
        private sealed class NonRecoverableException : Exception
        {
            public NonRecoverableException(string m) : base(m) { }
        }

        private sealed class RemotingException : Exception
        {
            public RemotingException(string m) : base(m) { }
        }

        public static void Run()
        {
            T.Check("null -> proceso no perdido", !PortalFailureClassifier.IsPortalProcessLost(null));

            T.Check("NonRecoverable en nombre de tipo -> proceso perdido",
                    PortalFailureClassifier.IsPortalProcessLost(new NonRecoverableException("boom")));

            T.Check("NonRecoverable solo en mensaje -> proceso perdido",
                    PortalFailureClassifier.IsPortalProcessLost(
                        new Exception("Siemens.Engineering.NonRecoverableException: the process is gone")));

            T.Check("COMException -> proceso perdido",
                    PortalFailureClassifier.IsPortalProcessLost(
                        new System.Runtime.InteropServices.COMException("RPC server unavailable")));

            T.Check("tipo RemotingException -> proceso perdido",
                    PortalFailureClassifier.IsPortalProcessLost(new RemotingException("channel dead")));

            T.Check("NonRecoverable interior -> proceso perdido",
                    PortalFailureClassifier.IsPortalProcessLost(
                        new Exception("wrapper", new NonRecoverableException("x"))));

            T.Check("coincidencia del mensaje sin distinguir mayúsculas",
                    PortalFailureClassifier.IsPortalProcessLost(new Exception("saw nonrecoverableEXCEPTION here")));

            // Un fallo ordinario no debe confundirse con la pérdida del proceso.
            T.Check("fallo ordinario -> proceso NO perdido",
                    !PortalFailureClassifier.IsPortalProcessLost(new InvalidOperationException("just a bad argument")));
        }
    }
}
