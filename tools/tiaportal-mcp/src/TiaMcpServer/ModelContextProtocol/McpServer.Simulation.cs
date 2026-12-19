using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using ModelContextProtocol.Server;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    // ───────────────────────────────────────────────────────────────────────────
    //  Capa de **recogida de pruebas + conexión** de la sonda de capacidades de simulación. La lógica de evaluación está en SimulationProbe.cs, sin dependencias (que sí puede probarse unitariamente).
    //
    //  La recogida de pruebas solo hace tres cosas: leer el registro, mirar archivos y mirar procesos. **No escribe nada ni inicia nada.**
    //
    //  ⚠ En el registro hay que **leer las dos vistas**, 32 y 64 bits: las claves de estos productos de Siemens están en WOW6432Node (vista de 32 bits),
    //  y este motor es un proceso x64; si solo se lee la vista predeterminada no se ve ningún producto y se llega a la
    //  **conclusión errónea opuesta** de que "no hay nada instalado". Este repositorio ya ha tropezado dos veces por "buscar solo en un nivel/en un sitio", así que aquí se fijan las dos vistas.
    // ───────────────────────────────────────────────────────────────────────────
    public static partial class McpServer
    {
        [McpServerTool(Name = "ProbeSimulationCapability"), Description(
            "[L1][Diagnostics] Sonda de SOLO LECTURA de la pila de simulación de este equipo. Separa los dos "
            + "productos que todo el mundo confunde: S7-PLCSIM clásico (ligado a la versión de TIA; es lo que necesita el botón "
            + "'Online > Simulation > Start simulation') y S7-PLCSIM Advanced (instancias "
            + "independientes más descarga mediante adaptador virtual; ese botón nunca lo usa, sea cual sea la versión "
            + "instalada). Informa de las versiones de PLCSIM clásico instaladas, de si 'Start "
            + "simulation' puede funcionar para cada versión de TIA, de si Advanced está instalado Y es controlable (ensamblados de API + "
            + "gestor de runtime presentes), de qué hacer a continuación y de una lista explícita de 'unknown' cuando las pruebas están "
            + "incompletas. NUNCA descarga, instala, repara ni supone licencias: instalar cualquier cosa "
            + "es decisión del usuario.")]
        public static ResponseStringList ProbeSimulationCapability()
        {
            var evidence = CollectSimulationEvidence();
            var report = SimulationProbe.Analyse(evidence);
            Logger?.LogInformation("ProbeSimulationCapability: verdict={Verdict} classic=[{Classic}] advanced={Advanced}",
                report.Verdict, string.Join(",", report.ClassicPlcsimVersions), report.AdvancedInstalled);
            return new ResponseStringList
            {
                Message = $"Evaluación: {report.Verdict} (detección de solo lectura: no se ha instalado ni modificado nada)",
                Items = SimulationProbe.Format(report),
                Meta = new JsonObject
                {
                    ["ok"] = true,
                    ["verdict"] = report.Verdict,
                    ["readOnly"] = true,
                    ["classicPlcsimVersions"] = new JsonArray(report.ClassicPlcsimVersions
                        .Select(v => (JsonNode)JsonValue.Create(v)).ToArray()),
                    ["tiaMajorVersions"] = new JsonArray(report.TiaMajorVersions
                        .Select(v => (JsonNode)JsonValue.Create(v)).ToArray()),
                    ["advancedInstalled"] = report.AdvancedInstalled,
                    ["advancedUsable"] = report.AdvancedUsable
                }
            };
        }

        /// <summary>Recogida de pruebas de solo lectura. Cualquier fallo se anota en CollectionErrors y nunca se lanza: aunque la sonda falle, debe explicar "por qué ha fallado".</summary>
        internal static SimulationEvidence CollectSimulationEvidence()
        {
            var e = new SimulationEvidence();

            // ── 1) Claves de producto del registro (se leen las dos vistas) ─────────────
            foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (var k = baseKey.OpenSubKey(@"SOFTWARE\Siemens\Automation\_InstalledSW"))
                    {
                        if (k == null)
                        {
                            e.CollectionErrors.Add($"La vista {view} del registro no contiene _InstalledSW (puede que esa vista realmente no la tenga).");
                            continue;
                        }
                        foreach (var name in k.GetSubKeyNames())
                            if (!e.InstalledProductKeys.Contains(name)) e.InstalledProductKeys.Add(name);
                    }
                }
                catch (Exception ex)
                {
                    e.CollectionErrors.Add($"Error al leer la vista {view} del registro: {ex.GetType().Name} {ex.Message}");
                }
            }

            var pf64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var searchRoots = new[] { pf64, pf86 }.Where(p => !string.IsNullOrEmpty(p)).Distinct().ToList();

            // ── 2) Directorios de instalación de PLCSIM clásico ─────────────────────
            foreach (var pf in searchRoots)
            {
                try
                {
                    var dir = Path.Combine(pf, "Siemens", "Automation");
                    if (!Directory.Exists(dir)) continue;
                    foreach (var d in Directory.GetDirectories(dir))
                    {
                        var n = Path.GetFileName(d);
                        if (n.StartsWith("PLCSIM", StringComparison.OrdinalIgnoreCase)
                            && !e.ClassicInstallDirs.Contains(n)) e.ClassicInstallDirs.Add(n);
                    }
                }
                catch (Exception ex)
                {
                    e.CollectionErrors.Add($"Error al enumerar {pf}\\Siemens\\Automation: {ex.GetType().Name} {ex.Message}");
                }
            }

            // ── 3) PLCSIM Advanced: directorio de la aplicación / ensamblados de API / gestor de runtime ────
            foreach (var pf in searchRoots)
            {
                try
                {
                    if (Directory.Exists(Path.Combine(pf, "Siemens", "Automation", "PLCSIMADV")))
                        e.AdvancedAppPresent = true;

                    var advRoot = Path.Combine(pf, "Common Files", "Siemens", "PLCSIMADV");
                    if (!Directory.Exists(advRoot)) continue;

                    if (File.Exists(Path.Combine(advRoot, "Siemens.Simatic.Simulation.Runtime.Manager.exe")))
                        e.AdvancedRuntimePresent = true;

                    var apiRoot = Path.Combine(advRoot, "API");
                    if (Directory.Exists(apiRoot))
                    {
                        foreach (var v in Directory.GetDirectories(apiRoot))
                        {
                            var n = Path.GetFileName(v);
                            if (!e.AdvancedApiVersions.Contains(n)) e.AdvancedApiVersions.Add(n);
                        }
                    }
                }
                catch (Exception ex)
                {
                    e.CollectionErrors.Add($"Error al enumerar {pf}\\Common Files\\Siemens: {ex.GetType().Name} {ex.Message}");
                }
            }

            // ── 4) Procesos de simulación en ejecución ("instalado" ≠ "en ejecución") ──────────
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        var n = p.ProcessName ?? "";
                        if (n.IndexOf("plcsim", StringComparison.OrdinalIgnoreCase) >= 0
                            || n.IndexOf("simulation", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (!e.RunningSimulationProcesses.Contains(n)) e.RunningSimulationProcesses.Add(n);
                        }
                    }
                    finally { p.Dispose(); }
                }
            }
            catch (Exception ex)
            {
                e.CollectionErrors.Add($"Error al enumerar procesos: {ex.GetType().Name} {ex.Message}");
            }

            return e;
        }
    }
}
