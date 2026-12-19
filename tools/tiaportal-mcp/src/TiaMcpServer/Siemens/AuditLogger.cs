using System;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using Microsoft.Extensions.Logging;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// Registro de auditoría ligero para las operaciones de TIA que modifican datos.
    /// Registra quién, cuándo y qué para la trazabilidad (carencia de auditoría señalada en la revisión del 2026-08-21).
    /// Escribe en el McpServer.Logger compartido (si está configurado) Y en un archivo diario rotativo junto al ejecutable.
    /// Diseñado para NO lanzar NUNCA excepciones hacia la operación que lo invoca.
    /// </summary>
    public static class AuditLogger
    {
        private static readonly object _fileLock = new object();

        public static void Record(string action, string detail)
        {
            try
            {
                var who = Environment.UserName;
                try
                {
                    var id = WindowsIdentity.GetCurrent()?.Name;
                    if (!string.IsNullOrEmpty(id)) who = id;
                }
                catch
                {
                    // WindowsIdentity puede no estar disponible en algunos contextos de host; se recurre a Environment.UserName.
                }

                var ts = DateTime.Now;
                var line = $"{ts:yyyy-MM-dd HH:mm:ss}\t{who}\t{action}\t{detail}";

                // 1) Registrador estructurado del host (lo recoge la canalización de registro de WorkBuddy)
                McpServer.Logger?.LogInformation("[AUDIT] {Action} por {Who}: {Detail}", action, who, detail);

                // 2) Archivo rotativo junto al ejecutable: <exeDir>/audit/audit-YYYY-MM-DD.log
                try
                {
                    var baseDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".";
                    var logDir = Path.Combine(baseDir, "audit");
                    Directory.CreateDirectory(logDir);
                    var file = Path.Combine(logDir, $"audit-{ts:yyyy-MM-dd}.log");
                    lock (_fileLock)
                    {
                        File.AppendAllText(file, line + Environment.NewLine);
                    }
                }
                catch
                {
                    // El archivo de destino es solo de mejor esfuerzo
                }
            }
            catch
            {
                // La auditoría nunca debe romper la operación que rastrea
            }
        }
    }
}
