using System.Collections.Generic;
using System.Linq;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// Funciones cuya disponibilidad depende de la versión principal de TIA Portal conectada.
    /// Modela solo las diferencias que hoy bifurcan realmente el código; amplíalo de forma deliberada.
    /// </summary>
    public enum TiaFeature
    {
        /// <summary>Creación de conexiones HMI a nivel de hardware mediante Siemens.Engineering.HW.CommunicationConnections (solo V21+; no existe en V20).</summary>
        HardwareHmiConnection,

        /// <summary>Exportación de documentos SIMATIC SD / S7DCL (ExportAsDocuments), disponible en V20 y posteriores.</summary>
        DocumentExport
    }

    public class CapabilityInfo
    {
        public string Feature { get; set; } = "";
        public bool Supported { get; set; }
        public int MinVersion { get; set; }
        public string Note { get; set; } = "";
    }

    /// <summary>
    /// Fuente única de verdad sobre la disponibilidad de funciones según la versión. Sustituye las
    /// operaciones vacías silenciosas y dispersas por una respuesta explícita y consultable, para que el modelo
    /// sepa de antemano qué puede hacer el portal conectado en lugar de descubrirlo tras una llamada fallida.
    /// </summary>
    internal static class Capability
    {
        // Versión principal mínima de TIA que admite cada función.
        private static readonly IReadOnlyDictionary<TiaFeature, int> MinVersion =
            new Dictionary<TiaFeature, int>
            {
                [TiaFeature.HardwareHmiConnection] = 21,
                [TiaFeature.DocumentExport] = 20
            };

        private static readonly IReadOnlyDictionary<TiaFeature, string> Notes =
            new Dictionary<TiaFeature, string>
            {
                [TiaFeature.HardwareHmiConnection] = "Siemens.Engineering.HW.CommunicationConnections no está expuesto en TIA V19/V20; la creación de conexiones HMI de hardware requiere V21 o posterior.",
                [TiaFeature.DocumentExport] = "ExportAsDocuments (SIMATIC SD / S7DCL) requiere TIA Portal V20 o posterior."
            };

        /// <summary>True si la versión del portal conectado admite la función. Una versión desconocida (0) se trata como compatible para evitar falsos negativos.</summary>
        public static bool IsSupported(TiaFeature feature)
        {
            int major = Engineering.TiaMajorVersion;
            if (major <= 0) return true; // Versión desconocida -> no bloquear; la propia llamada mostrará cualquier error real
            return major >= MinVersion[feature];
        }

        /// <summary>Lanza <see cref="PortalException"/> (NotSupportedOnVersion) si la función no está disponible en la versión conectada.</summary>
        public static void RequireSupported(TiaFeature feature)
        {
            if (!IsSupported(feature))
                throw new PortalException(PortalErrorCode.NotSupportedOnVersion, Describe(feature));
        }

        /// <summary>Explicación legible de por qué una función está o no disponible, incluido el requisito de versión.</summary>
        public static string Describe(TiaFeature feature)
        {
            return Notes.TryGetValue(feature, out var note) ? note : $"{feature} requiere TIA Portal V{MinVersion[feature]} o posterior.";
        }

        /// <summary>Instantánea de la disponibilidad de cada función frente a la versión conectada, para que Bootstrap la anuncie.</summary>
        public static List<CapabilityInfo> Snapshot()
        {
            return MinVersion.Keys
                .Select(f => new CapabilityInfo
                {
                    Feature = f.ToString(),
                    Supported = IsSupported(f),
                    MinVersion = MinVersion[f],
                    Note = Describe(f)
                })
                .ToList();
        }
    }
}
