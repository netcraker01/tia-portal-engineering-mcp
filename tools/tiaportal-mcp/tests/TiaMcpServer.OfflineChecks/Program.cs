using System;
using System.Collections.Generic;

namespace TiaMcpServer.OfflineChecks
{
    /// <summary>
    /// Conjunto mínimo de aserciones sin dependencia de xunit, para ejecutarse en entornos sin instalaciones adicionales.
    /// Cada comprobación debe poder fallar: HarnessSelfTest verifica que se detecten los fallos.
    /// De lo contrario, un resultado completamente satisfactorio no sería fiable.
    /// </summary>
    internal static class T
    {
        public static int Passed;
        public static int Failed;
        private static bool _probing;
        private static int _probeFails;

        public static void Check(string name, bool ok, string? detail = null)
        {
            if (ok) { Passed++; return; }
            if (_probing) { _probeFails++; return; }
            Failed++;
            Console.WriteLine("  [FAIL] " + name + (string.IsNullOrEmpty(detail) ? "" : "  — " + detail));
        }

        public static void Eq<T>(string name, T expected, T actual)
            => Check(name, EqualityComparer<T>.Default.Equals(expected, actual),
                     $"se esperaba <{expected}>, se obtuvo <{actual}>");

        public static void Contains(string name, string haystack, string needle)
            => Check(name, haystack != null && haystack.Contains(needle, StringComparison.Ordinal),
                     $"falta <{needle}> en: {Trim(haystack)}");

        public static void NotContains(string name, string haystack, string needle)
            => Check(name, haystack != null && !haystack.Contains(needle, StringComparison.Ordinal),
                     $"se encontró inesperadamente <{needle}> en: {Trim(haystack)}");

        public static void Throws<TEx>(string name, Action act) where TEx : Exception
        {
            try { act(); Check(name, false, $"se esperaba {typeof(TEx).Name}, no se lanzó ninguna excepción"); }
            catch (TEx) { Check(name, true); }
            catch (Exception ex) { Check(name, false, $"se esperaba {typeof(TEx).Name}, se obtuvo {ex.GetType().Name}"); }
        }

        /// <summary>Autocomprobación: una comprobación falsa debe registrarse como fallida.</summary>
        public static bool HarnessSelfTest()
        {
            _probing = true;
            _probeFails = 0;
            Check("__harness_self_test__", false);
            _probing = false;
            return _probeFails == 1;
        }

        private static string Trim(string? s)
        {
            if (s == null) return "<null>";
            s = s.Replace("\r", "").Replace("\n", "\\n");
            return s.Length <= 120 ? s : s.Substring(0, 120) + "…";
        }
    }

    internal static class Program
    {
        private static int Main()
        {
            Console.WriteLine("TiaMcpServer.OfflineChecks — autocomprobación sin conexión ni dependencias (no requiere TIA Portal)\n");

            if (!T.HarnessSelfTest())
            {
                Console.WriteLine("[FATAL] Las aserciones no detectan los fallos; el resultado no es fiable.");
                return 2;
            }

            Console.WriteLine("EngineRouter:");
            EngineRouterTests.Run();

            Console.WriteLine("\nLadTextRenderer:");
            LadTextRendererTests.Run();

            Console.WriteLine("\nExportStore:");
            ExportStoreTests.Run();

            Console.WriteLine("\nSimulationProbe:");
            SimulationProbeTests.Run();

            Console.WriteLine("\nArgDiagnostics:");
            ArgDiagnosticsTests.Run();

            Console.WriteLine("\nSimaticMlText:");
            SimaticMlTextTests.Run();

            Console.WriteLine("\nHmiScreenWalk:");
            HmiScreenWalkTests.Run();

            Console.WriteLine("\nS7ResScanner:");
            S7ResScannerTests.Run();

            Console.WriteLine("\nPortalFailureClassifier:");
            PortalFailureClassifierTests.Run();

            Console.WriteLine("\nSemanticLexicon:");
            SemanticLexiconTests.Run();

            Console.WriteLine("\nToolSafety:");
            ToolSafetyTests.Run();

            Console.WriteLine("\nTempArtifactSweeper:");
            TempArtifactSweeperTests.Run();

            Console.WriteLine("\nProjectPathResolver:");
            ProjectPathResolverTests.Run();

            Console.WriteLine($"\n{T.Passed} superadas, {T.Failed} fallidas");
            return T.Failed == 0 ? 0 : 1;
        }
    }
}
