using System;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.OfflineChecks
{
    /// <summary>
    /// SemanticLexicon debe contener por defecto solo términos neutrales entre sectores.
    /// Los términos específicos se incorporan mediante variables de entorno.
    /// </summary>
    internal static class SemanticLexiconTests
    {
        public static void Run()
        {
            SemanticLexicon.ResetCache();

            // ---- Los términos neutrales predeterminados deben coincidir ----
            T.Check("movimiento: Axis", SemanticLexicon.MatchesMotion("Axis1"));
            T.Check("movimiento: Speed", SemanticLexicon.MatchesMotion("DB1.Motor_Speed"));
            T.Check("movimiento: posición en chino", SemanticLexicon.MatchesMotion("轴1位置"));
            T.Check("pid: PID", SemanticLexicon.MatchesPid("PID_Controller"));
            T.Check("pid: realimentación en chino", SemanticLexicon.MatchesPid("速度反馈"));

            // ---- Los términos específicos de un sector no deben estar en la lista predeterminada ----
            T.Check("NO incluir término sectorial: carro grande", !SemanticLexicon.MatchesMotion("大车"));
            T.Check("NO incluir término sectorial: carro pequeño", !SemanticLexicon.MatchesMotion("小车"));
            T.Check("NO incluir término sectorial: desplazamiento", !SemanticLexicon.MatchesMotion("行走机构"));
            T.Check("NO incluir término sectorial: Crane", !SemanticLexicon.MatchesMotion("CraneX"));
            T.Check("NO incluir término sectorial: Gantry", !SemanticLexicon.MatchesMotion("Gantry"));

            // ---- Los términos cortos requieren límites de palabra ----
            T.Check("límite de término corto: Position NO es pid", !SemanticLexicon.MatchesPid("Position"));
            T.Check("límite de término corto: Ti SÍ es pid", SemanticLexicon.MatchesPid("Ti"));
            T.Check("límite de término corto: Kp_x SÍ es pid", SemanticLexicon.MatchesPid("Kp_x"));

            // ---- Los términos sectoriales se añaden mediante variables de entorno ----
            try
            {
                Environment.SetEnvironmentVariable(SemanticLexicon.MotionExtraEnv, "大车,小车,行走,Crane");
                SemanticLexicon.ResetCache();
                T.Check("término adicional de movimiento incorporado: carro grande", SemanticLexicon.MatchesMotion("大车"));
                T.Check("término adicional de movimiento incorporado: Crane", SemanticLexicon.MatchesMotion("Crane"));
                T.Check("el término adicional no afecta a PID", !SemanticLexicon.MatchesPid("Crane"));
            }
            finally
            {
                Environment.SetEnvironmentVariable(SemanticLexicon.MotionExtraEnv, null);
                SemanticLexicon.ResetCache();
            }

            // ---- Casos límite: null y cadena vacía ----
            T.Check("null -> sin coincidencia", !SemanticLexicon.MatchesMotion(null) && !SemanticLexicon.MatchesPid(null));
            T.Check("cadena vacía -> sin coincidencia", !SemanticLexicon.MatchesMotion("") && !SemanticLexicon.MatchesPid(""));
        }
    }
}
