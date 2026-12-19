using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Vocabulario configurable para la puntuación semántica.
    ///
    /// Antes se integraban directamente en la puntuación del informe, con términos propios de sectores como las grúas.
    /// Eso imponía un contexto sectorial a una herramienta general. Ahora:
    ///   · Los valores predeterminados solo incluyen términos neutros: eje, movimiento, velocidad, posición, servo, PID, consigna y realimentación.
    ///   · Los términos sectoriales no se añaden al código, sino mediante las variables de entorno:
    ///       `TIA_MCP_SEMANTIC_MOTION_EXTRA` y `TIA_MCP_SEMANTIC_PID_EXTRA` (separados por comas o punto y coma).
    ///     Así se pueden añadir términos de grúas o de la industria farmacéutica sin modificar la herramienta.
    ///
    /// Solo depende de System.*, lo que permite probar entradas reales con la suite sin conexión.
    /// </summary>
    internal static class SemanticLexicon
    {
        internal static readonly string[] MotionDefaults =
        {
            "Axis", "Motion", "Servo", "Speed", "Position", "Velocity", "Encoder", "Drive", "Gear", "Cam", "Homing", "Jog",
            "轴", "运动", "速度", "位置", "伺服", "驱动", "编码器", "齿轮", "凸轮", "回零", "点动"
        };

        internal static readonly string[] PidDefaults =
        {
            "PID", "PV", "SP", "Kp", "Ki", "Kd", "Ti", "Td", "OUT", "Setpoint", "Feedback", "Error",
            "输出", "给定", "反馈", "设定值", "测量值", "偏差"
        };

        internal const string MotionExtraEnv = "TIA_MCP_SEMANTIC_MOTION_EXTRA";
        internal const string PidExtraEnv = "TIA_MCP_SEMANTIC_PID_EXTRA";

        private static Regex? _motion;
        private static Regex? _pid;

        internal static bool MatchesMotion(string? text) => !string.IsNullOrEmpty(text) && Motion.IsMatch(text!);
        internal static bool MatchesPid(string? text) => !string.IsNullOrEmpty(text) && Pid.IsMatch(text!);

        private static Regex Motion => _motion ??= Build(MotionDefaults, MotionExtraEnv);
        private static Regex Pid => _pid ??= Build(PidDefaults, PidExtraEnv);

        /// <summary>Vacía la caché para que las pruebas la reconstruyan tras modificar variables de entorno.</summary>
        internal static void ResetCache()
        {
            _motion = null;
            _pid = null;
        }

        internal static Regex Build(IEnumerable<string> defaults, string extraEnvVar)
        {
            var terms = new List<string>(defaults);
            var extra = Environment.GetEnvironmentVariable(extraEnvVar);
            if (!string.IsNullOrWhiteSpace(extra))
            {
                terms.AddRange(extra.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                                    .Select(t => t.Trim())
                                    .Where(t => t.Length > 0));
            }

            var parts = terms.Distinct(StringComparer.OrdinalIgnoreCase).Select(TermPattern);
            return new Regex(string.Join("|", parts), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        /// <summary>
        /// Los términos ASCII cortos (hasta 3 caracteres alfanuméricos) exigen límites de palabra; los largos se buscan como subcadenas.
        /// Sin esos límites, "Ti" coincide con "Position" y aumenta indebidamente la puntuación de símbolos irrelevantes.
        /// </summary>
        private static string TermPattern(string term)
        {
            bool ascii = term.All(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'));
            var escaped = Regex.Escape(term);
            if (ascii && term.Length <= 3)
                return "(?<![A-Za-z0-9])" + escaped + "(?![A-Za-z0-9])";
            return escaped;
        }
    }
}
