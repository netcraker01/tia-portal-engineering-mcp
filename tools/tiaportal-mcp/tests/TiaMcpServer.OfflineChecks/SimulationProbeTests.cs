using System;
using System.Collections.Generic;
using System.Linq;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.OfflineChecks
{
    /// <summary>
    /// La evaluación de simulación debe distinguir ausencia de datos de ausencia del producto,
    /// PLCSIM Advanced del clásico y una instalación presente de una utilizable.
    /// Con pruebas incompletas debe indicar unknown y comprobar cada versión de TIA.
    /// </summary>
    internal static class SimulationProbeTests
    {
        private static SimulationEvidence RealMachine() => new SimulationEvidence
        {
            // Datos observados en el equipo el 2026-09-21 mediante una inspección de solo lectura.
            InstalledProductKeys = new List<string>
            {
                "PLCSIM_V18", "S7_PLCSIM_V16", "PLCSIMADV",
                "TIAP12", "TIAP16", "TIAP18", "TIAP20"
            },
            ClassicInstallDirs = new List<string> { "PLCSIM_V18", "PLCSIMADV" },
            AdvancedApiVersions = new List<string> { "3.0", "4.0", "4.1", "5.0", "6.0", "7.0" },
            AdvancedRuntimePresent = true,
            AdvancedAppPresent = true,
        };

        public static void Run()
        {
            // ── Equipo donde TIA V20 indicaba que la simulación no estaba instalada ──
            var r = SimulationProbe.Analyse(RealMachine());
            T.Eq("equipo real: versiones clásicas", "16,18", string.Join(",", r.ClassicPlcsimVersions));
            T.Eq("equipo real: versiones TIA", "12,16,18,20", string.Join(",", r.TiaMajorVersions));
            T.Eq("equipo real: dictamen", "advanced-ready", r.Verdict);
            T.Eq("equipo real: inicio de simulación V16 utilizable", true, r.TiaStartSimulationUsable[16]);
            T.Eq("equipo real: inicio de simulación V18 utilizable", true, r.TiaStartSimulationUsable[18]);
            T.Eq("equipo real: inicio de simulación V20 NO utilizable", false, r.TiaStartSimulationUsable[20]);
            T.Eq("equipo real: inicio de simulación V12 NO utilizable", false, r.TiaStartSimulationUsable[12]);
            T.Check("equipo real: Advanced utilizable (API y entorno de ejecución)",
                    r.AdvancedUsable, "se esperaba que fuera utilizable");
            T.Check("equipo real: las acciones siguientes mencionan V20",
                    r.NextActions.Any(a => a.Contains("V20")), "no se menciona V20");
            // El directorio "PLCSIMADV" no es una versión clásica de PLCSIM.
            T.Check("directorio Advanced no interpretado como versión clásica",
                    !r.ClassicPlcsimVersions.Contains(0) && r.ClassicPlcsimVersions.Count == 2,
                    string.Join(",", r.ClassicPlcsimVersions));

            // ── Solo producto clásico ──
            var onlyClassic = SimulationProbe.Analyse(new SimulationEvidence
            {
                InstalledProductKeys = new List<string> { "S7_PLCSIM_V16", "TIAP16" },
            });
            T.Eq("dictamen con solo producto clásico", "classic-only", onlyClassic.Verdict);
            T.Eq("solo producto clásico: V16 utilizable", true, onlyClassic.TiaStartSimulationUsable[16]);
            T.Check("solo producto clásico: Advanced no instalado", !onlyClassic.AdvancedInstalled);

            // ── TIA sin simulación ──
            var none = SimulationProbe.Analyse(new SimulationEvidence
            {
                InstalledProductKeys = new List<string> { "TIAP20" },
            });
            T.Eq("dictamen con TIA pero sin simulación", "none", none.Verdict);
            T.Eq("TIA sin simulación: V20 no utilizable", false, none.TiaStartSimulationUsable[20]);
            T.Check("sin simulación: la instalación es decisión del usuario",
                    none.NextActions.Any(a => a.Contains("decisión tuya")));

            // ── Advanced incompleto: hay clave e interfaz pero no puede utilizarse ──
            var partialApi = SimulationProbe.Analyse(new SimulationEvidence
            {
                InstalledProductKeys = new List<string> { "PLCSIM_V18", "PLCSIMADV", "TIAP18" },
                AdvancedAppPresent = true,
                AdvancedApiVersions = new List<string>(),      // Sin ensamblado de API.
                AdvancedRuntimePresent = false,
            });
            T.Eq("Advanced sin API -> presente pero inutilizable", "present-but-unusable", partialApi.Verdict);
            T.Check("Advanced sin API no es utilizable", !partialApi.AdvancedUsable);
            T.Check("aconseja reparar o reinstalar sin instalar por el usuario",
                    partialApi.NextActions.Any(a => a.Contains("Repair")) &&
                    partialApi.NextActions.All(a => !a.Contains("instalaré por ti")));

            var partialRuntime = SimulationProbe.Analyse(new SimulationEvidence
            {
                InstalledProductKeys = new List<string> { "PLCSIMADV", "TIAP18" },
                AdvancedApiVersions = new List<string> { "7.0" },
                AdvancedRuntimePresent = false,                // Hay API, pero no entorno de ejecución.
            });
            T.Eq("Advanced sin entorno de ejecución -> presente pero inutilizable", "present-but-unusable", partialRuntime.Verdict);

            // ── Sin datos debe indicar unknown, no none ──
            var blind = SimulationProbe.Analyse(new SimulationEvidence());
            T.Eq("sin datos -> unknown (nunca 'none')", "unknown", blind.Verdict);
            T.Check("el resultado desconocido explica el motivo", blind.Unknowns.Count > 0);

            // ── Los errores de recopilación deben aparecer en Unknowns ──
            var withErr = SimulationProbe.Analyse(new SimulationEvidence
            {
                InstalledProductKeys = new List<string> { "TIAP20" },
                CollectionErrors = new List<string> { "Fallo al leer la vista Registry64 del registro: SecurityException" },
            });
            T.Check("los errores de recopilación aparecen como incógnitas",
                    withErr.Unknowns.Any(u => u.Contains("Registry64")));

            // ── Los nombres de directorio también sirven si no se puede leer el registro ──
            var dirsOnly = SimulationProbe.Analyse(new SimulationEvidence
            {
                ClassicInstallDirs = new List<string> { "PLCSIM_V18" },
                AdvancedAppPresent = true,
                AdvancedApiVersions = new List<string> { "7.0" },
                AdvancedRuntimePresent = true,
            });
            T.Eq("los directorios detectan la versión clásica 18", "18", string.Join(",", dirsOnly.ClassicPlcsimVersions));
            T.Check("los directorios no se consideran ausencia de datos", dirsOnly.Verdict != "unknown");

            // ── No inferir licencias e indicar siempre que la inspección es de solo lectura ──
            T.Check("siempre indica que no se inspeccionó la licencia",
                    r.NextActions.Any(a => a.Contains("licencia")));
            T.Check("siempre indica que la inspección es de solo lectura",
                    r.NextActions.Any(a => a.Contains("solo lectura")));

            // ── Formato de salida ──
            var lines = SimulationProbe.Format(r);
            T.Check("el formato comienza con el dictamen", lines[0].StartsWith("Dictamen: "), lines[0]);
            T.Check("el formato incluye la sección de próximos pasos", lines.Any(l => l.Trim() == "Siguientes pasos:"));
            var blindLines = SimulationProbe.Format(blind);
            T.Check("el formato muestra las incógnitas cuando faltan datos",
                    blindLines.Any(l => l.Contains("Incierto")));
        }
    }
}
