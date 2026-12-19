using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpServer.Siemens
{
    // Resolución manual de Siemens.Engineering.dll
    public class Engineering
    {
        public static int TiaMajorVersion { get; set; }

        // Sustitución explícita opcional (CLI --tia-portal-location), p. ej. D:\app\TIA20\Portal V20.
        // Tiene prioridad sobre la variable de entorno TiaPortalLocation y la búsqueda en el registro.
        public static string? TiaPortalLocationOverride { get; set; }

        // Si es true, inicia TIA Portal con la interfaz gráfica completa (arranque en frío más lento, permite la inspección visual).
        // El valor predeterminado false = sin interfaz (WithoutUserInterface), que arranca mucho más rápido. Se activa con --with-ui.
        // Está aquí (y no en Portal) porque Program.Main debe asignarlo sin obligar al CLR a cargar el tipo
        // Portal: los tipos de campo Siemens.Engineering de Portal se necesitarían antes de conectar Resolver.
        public static bool LaunchWithUserInterface { get; set; } = false;

        public static Assembly? Resolver(object sender, ResolveEventArgs args)
        {
            var assemblyName = new AssemblyName(args.Name);
            if (!assemblyName.Name.StartsWith("Siemens.Engineering"))
            {
                return null;
            }

            var tiaInstallPath = GetTiaPortalInstallPath();
            if (string.IsNullOrEmpty(tiaInstallPath))
            {
                throw new InvalidOperationException($"No se encontró la ruta de instalación de TIA Portal para la versión {TiaMajorVersion} en el registro.");
            }

            var tiaMajorVersionString = TiaMajorVersion.ToString();
            var targetVersionDir = $"V{tiaMajorVersionString}";
            var searchDirectories = new[]
            {
                Path.Combine(tiaInstallPath, "PublicAPI", targetVersionDir),
                Path.Combine(tiaInstallPath, "Bin", "PublicAPI")
            };

            // Filtrado por versión: omite cualquier directorio hermano V<NN> que NO sea la versión de destino.
            // Antes era una lista blanca fija (V13..V20) que omitía en silencio V21+ y cualquier
            // versión futura, de modo que una instalación más reciente podía resolverse a la DLL de una versión anterior.
            foreach (var dir in searchDirectories)
            {
                var assemblyPath = FindAssemblyRecursive(dir, assemblyName.Name + ".dll", targetVersionDir);
                if (assemblyPath != null)
                {
                    return Assembly.LoadFrom(assemblyPath);
                }
            }

            throw new FileNotFoundException($"No se encontró la DLL '{assemblyName.Name}' para la versión {TiaMajorVersion} de TIA Portal en los directorios de instalación.");
        }

        /// <summary>
        /// Detecta la versión principal más alta de TIA Portal instalada sin necesidad de un parámetro de CLI.
        /// Orden de detección:
        ///   1. Variable de entorno TiaPortalLocation: extrae la versión de la ruta (p. ej. "Portal V21" → 21)
        ///   2. Registro: HKLM\SOFTWARE\Siemens\Automation\_InstalledSW\TIAP*\TIA_Opns
        ///   3. Sistema de archivos: C:\Program Files\Siemens\Automation\Portal V*
        /// Devuelve la versión más alta encontrada, o null si no se detecta nada.
        /// </summary>
        public static int? DetectTiaMajorVersion()
        {
            var candidates = new List<int>();

            // 0. Sustitución explícita (CLI --tia-portal-location)
            if (!string.IsNullOrWhiteSpace(TiaPortalLocationOverride))
            {
                var m = System.Text.RegularExpressions.Regex.Match(TiaPortalLocationOverride, @"[Vv](\d{2})", System.Text.RegularExpressions.RegexOptions.RightToLeft);
                if (m.Success && int.TryParse(m.Groups[1].Value, out int ovVer))
                    candidates.Add(ovVer);
            }

            // 1. Variable de entorno TiaPortalLocation
            var env = Environment.GetEnvironmentVariable("TiaPortalLocation");
            if (!string.IsNullOrWhiteSpace(env))
            {
                var match = System.Text.RegularExpressions.Regex.Match(env, @"[Vv](\d{2})", System.Text.RegularExpressions.RegexOptions.RightToLeft);
                if (match.Success && int.TryParse(match.Groups[1].Value, out int envVer))
                    candidates.Add(envVer);
            }

            // 2. Exploración del registro
            try
            {
                using var regBase = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var installedSw = regBase.OpenSubKey(@"SOFTWARE\Siemens\Automation\_InstalledSW");
                if (installedSw != null)
                {
                    foreach (var subName in installedSw.GetSubKeyNames())
                    {
                        // Los nombres de clave siguen el patrón TIAP21, TIAP20, etc.
                        var numMatch = System.Text.RegularExpressions.Regex.Match(subName, @"TIAP(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if (!numMatch.Success || !int.TryParse(numMatch.Groups[1].Value, out int regVer)) continue;

                        using var opnsKey = installedSw.OpenSubKey(subName + @"\TIA_Opns");
                        if (opnsKey?.GetValue("Path") is string path && Directory.Exists(path))
                            candidates.Add(regVer);
                    }
                }
            }
            catch { }

                // (mensaje «ya se ha agregado un elemento con la misma clave», en cualquiera de sus variantes localizadas), lo que anula
            try
            {
                var siemensRoot = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "Siemens", "Automation");
                if (Directory.Exists(siemensRoot))
                {
                    foreach (var dir in Directory.GetDirectories(siemensRoot, "Portal V*"))
                    {
                        var dirMatch = System.Text.RegularExpressions.Regex.Match(dir, @"Portal V(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if (dirMatch.Success && int.TryParse(dirMatch.Groups[1].Value, out int fsVer))
                            candidates.Add(fsVer);
                    }
                }
            }
            catch { }

            return candidates.Count > 0 ? candidates.Max() : (int?)null;
        }

        private static string? GetTiaPortalInstallPath()
        {
            // 1. Sustitución explícita de CLI (--tia-portal-location). Máxima prioridad: necesaria cuando TIA
            //    está instalado en una ubicación no predeterminada (p. ej. D:\app\TIA20\Portal V20) y la
            //    ruta del registro o de la variable de entorno es incorrecta o no existe.
            if (!string.IsNullOrWhiteSpace(TiaPortalLocationOverride) && Directory.Exists(TiaPortalLocationOverride))
            {
                return TiaPortalLocationOverride;
            }

            // 2. Variable de entorno (env de Cursor MCP o del usuario): no depende de la versión y, en
            //    equipos con varias versiones, suele apuntar a UNA sola instalación (p. ej. V21), lo que
            //    antes secuestraba la resolución de ensamblados de V20 ("Could not find DLL ... for version 20").
            //    Solo se confía en ella cuando su ruta nombra la versión necesaria (o no nombra ninguna).
            var env = Environment.GetEnvironmentVariable("TiaPortalLocation");
            bool envUsable = !string.IsNullOrWhiteSpace(env) && Directory.Exists(env);
            if (envUsable && PathMatchesVersion(env!, TiaMajorVersion))
            {
                return env;
            }

            // 3. Entrada del registro específica de la versión: autoritativa en equipos con varias versiones.
            var subKeyName = $@"SOFTWARE\Siemens\Automation\_InstalledSW\TIAP{TiaMajorVersion}\TIA_Opns";

            using (var regBaseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var tiaOpnsKey = regBaseKey.OpenSubKey(subKeyName))
            {
                var regPath = tiaOpnsKey?.GetValue("Path")?.ToString();
                if (!string.IsNullOrWhiteSpace(regPath) && Directory.Exists(regPath))
                {
                    return regPath;
                }
            }

            // 4. Último recurso: la variable de entorno aunque su versión parezca distinta; es mejor que nada.
            return envUsable ? env : null;
        }

        /// <summary>True si la ruta no nombra ninguna versión o nombra exactamente V{version}.</summary>
        private static bool PathMatchesVersion(string path, int version)
        {
            var m = System.Text.RegularExpressions.Regex.Match(path, @"[Vv](\d{2})",
                System.Text.RegularExpressions.RegexOptions.RightToLeft);
            if (!m.Success) return true;
            return int.TryParse(m.Groups[1].Value, out int pv) && pv == version;
        }

        private static string? FindAssemblyRecursive(string directory, string fileName, string targetVersionDir)
        {
            if (!Directory.Exists(directory))
            {
                return null;
            }

            var filePath = Path.Combine(directory, fileName);
            if (File.Exists(filePath))
            {
                return filePath;
            }

            foreach (var subDir in Directory.GetDirectories(directory))
            {
                var subDirName = new DirectoryInfo(subDir).Name;
                // Omite cualquier otro directorio de versión principal de TIA (V<NN>) que no sea la versión de destino,
                // para que una instalación más reciente (p. ej. V21) nunca se resuelva a la DLL de una versión anterior. Esto
                // tiene en cuenta la versión (sin lista blanca fija) y, por tanto, cubre también versiones futuras.
                if (!string.Equals(subDirName, targetVersionDir, StringComparison.OrdinalIgnoreCase)
                    && System.Text.RegularExpressions.Regex.IsMatch(subDirName, @"^V\d{2}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                {
                    continue;
                }

                var result = FindAssemblyRecursive(subDir, fileName, targetVersionDir);
                if (result != null)
                {
                    return result;
                }
            }

            return null;
        }
    }
}
