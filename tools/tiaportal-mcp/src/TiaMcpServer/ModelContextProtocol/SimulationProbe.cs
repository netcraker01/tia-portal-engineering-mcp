using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TiaMcpServer.ModelContextProtocol
{
    // ───────────────────────────────────────────────────────────────────────────
    //  Dictamen de capacidad de simulación: lógica pura, sin dependencias y apta para pruebas
    //  unitarias. La recopilación de evidencias está en McpServer.Simulation.cs.
    //
    //  Por qué existe: en el equipo de un usuario puede ser **verdad a la vez** que "tiene instalada
    //  la simulación de V20" y que "TIA V20 indica al iniciar la simulación que no está instalada",
    //  porque son dos productos distintos:
    //    * S7-PLCSIM clásico: **vinculado a cada versión**. La opción de TIA V20
    //      «En línea → Simulación → Iniciar simulación» requiere S7-PLCSIM V20.
    //    * PLCSIM Advanced: producto independiente (instancia propia + descarga mediante adaptador de red
    //      virtual); **ninguna cantidad de versiones instaladas satisface ese botón**.
    //  Mirar solo si "hay simulación instalada" lleva a una respuesta errónea, por lo que aquí se separan
    //  ambos productos y se alinean uno a uno con la versión principal de TIA.
    //
    //  Dos reglas (aprendidas por experiencia):
    //    1. **Si las evidencias están incompletas, indica unknown**; no tomes "no se encontró" por
    //       "no existe". Este repositorio ya llegó dos veces a la conclusión contraria por un alcance de
    //       búsqueda incompleto (se omitió una clave del registro y un directorio compartido).
    //    2. **No supongas la licencia**. Automation License Manager queda fuera del alcance de la
    //       detección; solo se sabe si realmente funciona probándolo de verdad.
    // ───────────────────────────────────────────────────────────────────────────

    /// <summary>Resultado de la recopilación de evidencias (todo procede de sondeos de solo lectura; lo que no se detecta queda vacío y Analyse lo considera unknown).</summary>
    public sealed class SimulationEvidence
    {
        /// <summary>Nombres de las **claves de producto de primer nivel** bajo Siemens\Automation\_InstalledSW del registro (vistas de 32 y 64 bits combinadas).</summary>
        public IList<string> InstalledProductKeys { get; set; } = new List<string>();
        /// <summary>Nombres de los directorios de instalación del PLCSIM clásico (por ejemplo "PLCSIM_V18").</summary>
        public IList<string> ClassicInstallDirs { get; set; } = new List<string>();
        /// <summary>Directorios de versión de la API de PLCSIM Advanced (por ejemplo "3.0".."7.0").</summary>
        public IList<string> AdvancedApiVersions { get; set; } = new List<string>();
        /// <summary>Indica si existe el gestor de entorno de ejecución de Advanced (Simulation.Runtime.Manager.exe).</summary>
        public bool AdvancedRuntimePresent { get; set; }
        /// <summary>Indica si existe el directorio de aplicación de Advanced.</summary>
        public bool AdvancedAppPresent { get; set; }
        /// <summary>Nombres de los procesos relacionados con la simulación que se están ejecutando actualmente.</summary>
        public IList<string> RunningSimulationProcesses { get; set; } = new List<string>();
        /// <summary>Descripción de los fallos de la propia fase de recopilación (por ejemplo, no poder leer el registro).</summary>
        public IList<string> CollectionErrors { get; set; } = new List<string>();
    }

    /// <summary>Resultado del dictamen. Valores de Verdict: none / classic-only / advanced-ready / present-but-unusable / unknown.</summary>
    public sealed class SimulationReport
    {
        public string Verdict { get; set; } = "unknown";
        public IList<int> TiaMajorVersions { get; set; } = new List<int>();
        public IList<int> ClassicPlcsimVersions { get; set; } = new List<int>();
        /// <summary>Versión principal de TIA → si el botón «Iniciar simulación» de esa versión dispone del PLCSIM clásico de la misma versión.</summary>
        public IDictionary<int, bool> TiaStartSimulationUsable { get; set; } = new Dictionary<int, bool>();
        public bool AdvancedInstalled { get; set; }
        public bool AdvancedUsable { get; set; }
        public IList<string> AdvancedApiVersions { get; set; } = new List<string>();
        public IList<string> Evidence { get; set; } = new List<string>();
        public IList<string> NextActions { get; set; } = new List<string>();
        /// <summary>Elementos que no se pudieron detectar o determinar: se listan de forma explícita para que el lector no los dé por conocidos.</summary>
        public IList<string> Unknowns { get; set; } = new List<string>();
    }

    public static class SimulationProbe
    {
        private static readonly Regex ClassicKey = new Regex(@"^(?:S7_)?PLCSIM_V(\d{2})$", RegexOptions.IgnoreCase);
        private static readonly Regex ClassicDir = new Regex(@"^PLCSIM_V(\d{2})$", RegexOptions.IgnoreCase);
        private static readonly Regex TiaKey = new Regex(@"^TIAP(\d{2})$", RegexOptions.IgnoreCase);

        public static SimulationReport Analyse(SimulationEvidence? e)
        {
            var r = new SimulationReport();
            if (e == null)
            {
                r.Unknowns.Add("No hay datos de evidencias.");
                return r;
            }

            foreach (var err in e.CollectionErrors) r.Unknowns.Add(err);

            // ── PLCSIM clásico: claves de producto del registro ∪ nombres de directorio de instalación ──
            var classic = new SortedSet<int>();
            foreach (var k in e.InstalledProductKeys)
            {
                var m = ClassicKey.Match((k ?? "").Trim());
                if (m.Success) classic.Add(int.Parse(m.Groups[1].Value));
            }
            foreach (var d in e.ClassicInstallDirs)
            {
                var m = ClassicDir.Match((d ?? "").Trim());
                if (m.Success) classic.Add(int.Parse(m.Groups[1].Value));
            }
            r.ClassicPlcsimVersions = classic.ToList();

            // ── Versión principal de TIA ────────────────────────────────────
            var tia = new SortedSet<int>();
            foreach (var k in e.InstalledProductKeys)
            {
                var m = TiaKey.Match((k ?? "").Trim());
                if (m.Success) tia.Add(int.Parse(m.Groups[1].Value));
            }
            r.TiaMajorVersions = tia.ToList();

            // ── PLCSIM Advanced ────────────────────────────────────────────
            bool advKey = e.InstalledProductKeys.Any(k =>
                string.Equals((k ?? "").Trim(), "PLCSIMADV", StringComparison.OrdinalIgnoreCase));
            r.AdvancedInstalled = advKey || e.AdvancedAppPresent || e.AdvancedApiVersions.Count > 0;
            r.AdvancedApiVersions = e.AdvancedApiVersions
                .Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToList();
            // «Utilizable» = hay ensamblado de API **y** gestor del entorno de ejecución. Si falta cualquiera
            // de los dos, no se puede controlar: solo la interfaz o solo la API son una instalación incompleta,
            // que es precisamente el caso en que el usuario ve «instalado pero inutilizable».
            r.AdvancedUsable = r.AdvancedInstalled && r.AdvancedApiVersions.Count > 0 && e.AdvancedRuntimePresent;

            // ── Alinear el botón «Iniciar simulación» con cada versión de TIA ──
            foreach (var v in r.TiaMajorVersions)
                r.TiaStartSimulationUsable[v] = classic.Contains(v);

            // ── Dictamen ───────────────────────────────────────────────────
            bool noEvidence = e.InstalledProductKeys.Count == 0
                              && e.ClassicInstallDirs.Count == 0
                              && e.AdvancedApiVersions.Count == 0
                              && !e.AdvancedAppPresent;
            if (noEvidence)
            {
                r.Verdict = "unknown";
                r.Unknowns.Add("Las tres evidencias (claves de producto / directorio de instalación clásico / API de Advanced) están vacías: "
                             + "puede que no se pueda leer el registro o que hayan cambiado las rutas. "
                             + "Este dictamen no es fiable; resuelve primero el problema de recopilación.");
            }
            else if (!classic.Any() && !r.AdvancedInstalled)
            {
                r.Verdict = "none";
            }
            else if (r.AdvancedUsable)
            {
                r.Verdict = "advanced-ready";
            }
            else if (classic.Any() && !r.AdvancedInstalled)
            {
                r.Verdict = "classic-only";
            }
            else
            {
                r.Verdict = "present-but-unusable";
            }

            // ── Evidencias (en lenguaje humano) ────────────────────────────
            r.Evidence.Add(r.ClassicPlcsimVersions.Count > 0
                ? "S7-PLCSIM clásico: V" + string.Join(" / V", r.ClassicPlcsimVersions)
                : "S7-PLCSIM clásico: no se ha detectado ninguna versión");
            r.Evidence.Add(r.TiaMajorVersions.Count > 0
                ? "TIA Portal: V" + string.Join(" / V", r.TiaMajorVersions)
                : "TIA Portal: no se ha detectado ninguna versión principal");
            r.Evidence.Add(r.AdvancedInstalled
                ? $"PLCSIM Advanced: instalado; versiones de API [{(r.AdvancedApiVersions.Count > 0 ? string.Join(", ", r.AdvancedApiVersions) : "ninguna")}]; "
                  + $"gestor del entorno de ejecución {(e.AdvancedRuntimePresent ? "presente" : "ausente")}"
                : "PLCSIM Advanced: no detectado");
            if (e.RunningSimulationProcesses.Count > 0)
                r.Evidence.Add("Procesos de simulación en ejecución: " + string.Join(", ", e.RunningSimulationProcesses));
            foreach (var kv in r.TiaStartSimulationUsable)
                r.Evidence.Add($"«Iniciar simulación» de TIA V{kv.Key}: {(kv.Value ? "dispone del PLCSIM clásico de la misma versión" : "falta el PLCSIM clásico de la misma versión")}");

            // ── Siguientes pasos (según los hechos; ninguno implica "instalarlo por ti") ──
            var missingClassic = r.TiaStartSimulationUsable.Where(kv => !kv.Value).Select(kv => kv.Key).OrderBy(v => v).ToList();
            if (missingClassic.Count > 0)
            {
                r.NextActions.Add("El botón «En línea → Simulación → Iniciar simulación» de TIA V" + string.Join(" / V", missingClassic)
                    + " usa el **S7-PLCSIM clásico de la misma versión que TIA**; esas versiones no están. "
                    + "Para que ese botón funcione, instala el S7-PLCSIM de la versión correspondiente (es un componente opcional del medio de instalación de TIA).");
            }
            if (r.AdvancedUsable)
            {
                r.NextActions.Add("PLCSIM Advanced está disponible (es otra vía, que no exige coincidir con la versión de TIA): primero crea una instancia en Advanced, "
                    + "luego, en TIA, selecciona PLCSIM Virtual Ethernet Adapter como interfaz del destino de descarga y usa «Descargar al dispositivo»; "
                    + "esa vía **no pasa por** el botón «Iniciar simulación».");
            }
            else if (r.AdvancedInstalled)
            {
                r.NextActions.Add("Se ha detectado PLCSIM Advanced, pero faltan el ensamblado de la API o el gestor del entorno de ejecución → no se puede controlar. "
                    + "Ejecuta **Repair** con su propio instalador, o reinstálalo y comprueba que el componente de la API esté marcado.");
            }
            if (r.Verdict == "none")
                r.NextActions.Add("No se ha detectado ningún software de simulación. Instalarlo o no es decisión tuya; esta herramienta no descarga ni instala nada.");

            r.NextActions.Add("La licencia queda fuera del alcance de la detección: solo se sabe si realmente funciona arrancando una instancia o haciendo una descarga; esta herramienta no supone la licencia.");
            r.NextActions.Add("Esta detección es de solo lectura en todo momento: no descarga, no instala, no modifica el registro y no toca ningún proyecto.");
            return r;
        }

        /// <summary>Organiza el informe en un texto de varias líneas legible para personas (para la respuesta de la herramienta).</summary>
        public static IList<string> Format(SimulationReport r)
        {
            var lines = new List<string>
            {
                $"Dictamen: {r.Verdict}",
                ""
            };
            lines.AddRange(r.Evidence.Select(x => "  " + x));
            if (r.Unknowns.Count > 0)
            {
                lines.Add("");
                lines.Add("Incierto / no detectado (no lo des por conocido):");
                lines.AddRange(r.Unknowns.Select(x => "  ? " + x));
            }
            lines.Add("");
            lines.Add("Siguientes pasos:");
            lines.AddRange(r.NextActions.Select(x => "  - " + x));
            return lines;
        }
    }
}
