using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    // Doctor: diagnóstico del entorno en una sola llamada para personas sin experiencia o equipos nuevos.
    // Portado del repositorio anterior a la división, donde se distribuía junto con el perfil lite;
    // SKILL.md lo documenta, por lo que la herramienta debe existir en todas las compilaciones publicadas.
    public static partial class McpServer
    {
        [McpServerTool(Name = "Doctor"), Description("[L0][Diagnostics] Diagnóstico del entorno en una sola llamada para personas no expertas. Comprueba la instalación de TIA, la pertenencia al grupo Openness y el estado de conexión y proyecto, y devuelve un diagnóstico en lenguaje sencillo con la solución exacta para cada problema. Cuando fix=true (valor predeterminado), GARANTIZA la pertenencia al grupo Openness (añade al usuario actual; puede aparecer un diálogo de UAC de Windows). Es de solo lectura salvo por esa corrección. Llámala primero si falla la configuración o no estás seguro de que el entorno esté preparado.")]
        public static async Task<ResponseDoctor> Doctor(
            [Description("fix: si es true (predeterminado), asegura la pertenencia al grupo Openness (agrega al usuario y puede mostrar UAC). false = diagnóstico de solo lectura, sin aviso.")] bool fix = true)
        {
            try
            {
                var checks = new List<DoctorCheck>();

                // 1) Instalación de TIA
                int? inUse = Engineering.TiaMajorVersion == 0 ? (int?)null : Engineering.TiaMajorVersion;
                int? detected = Engineering.DetectTiaMajorVersion();
                bool tiaOk = inUse != null || detected != null;
                checks.Add(new DoctorCheck
                {
                    Name = "Instalación de TIA Portal",
                    Ok = tiaOk,
                    Detail = tiaOk ? $"detectado V{(inUse ?? detected)}" : "no se detectó TIA Portal",
                    Fix = tiaOk ? null : "Instale TIA Portal V18+ con la opción Openness y después defina la variable de entorno de usuario TiaPortalLocation con la ruta de instalación (p. ej., C:\\Program Files\\Siemens\\Automation\\Portal V21)."
                });

                // 2) Pertenencia al grupo Openness (+ corrección automática opcional)
                bool groupOk;
                if (fix)
                {
                    try { groupOk = await Siemens.Openness.IsUserInGroup(); }
                    catch { groupOk = false; }
                }
                else
                {
                    try { groupOk = Siemens.Openness.IsUserInGroupNoFix(); }
                    catch { groupOk = false; }
                }
                checks.Add(new DoctorCheck
                {
                    Name = "Grupo de usuarios Openness",
                    Ok = groupOk,
                    Detail = groupOk ? "el usuario actual está en el grupo 'Siemens TIA Openness'" : "el usuario actual NO está en el grupo 'Siemens TIA Openness'",
                    Fix = groupOk ? null : "Ejecute Doctor con fix=true (muestra UAC para agregarlo) o agregue manualmente su usuario de Windows al grupo local 'Siemens TIA Openness' y cierre e inicie sesión. Se requieren derechos de administrador."
                });

                // 3) Estado de conexión y proyecto
                bool connected = false; string? projectName = null;
                try { var st = Portal.GetState(); connected = st?.IsConnected ?? false; projectName = st?.Project; }
                catch { }
                bool hasProject = !string.IsNullOrWhiteSpace(projectName) && projectName != "-";
                checks.Add(new DoctorCheck
                {
                    Name = "Conexión / proyecto de TIA",
                    Ok = connected,
                    Detail = connected ? (hasProject ? $"conectado, proyecto '{projectName}' abierto" : "conectado, sin proyecto asociado") : "no conectado",
                    Fix = connected ? (hasProject ? null : "Llame a AttachToOpenProject (si hay un proyecto abierto en la interfaz de TIA) o a OpenProject/CreateProject.") : "Llame a Connect (la primera llamada puede mostrar en TIA un cuadro de autorización de Openness: haga clic en Sí)."
                });

                string next;
                if (!tiaOk) next = "(instalar TIA Portal)";
                else if (!groupOk) next = "EnsureOpennessUserGroup";
                else if (!connected) next = "Connect";
                else if (!hasProject) next = "AttachToOpenProject";
                else next = "GetProjectTree";

                bool ready = tiaOk && groupOk;
                var failed = checks.Where(c => !c.Ok).Select(c => c.Name).ToList();
                string summary = ready && connected && hasProject
                    ? "Entorno correcto: proyecto abierto y listo para trabajar."
                    : ready
                        ? "Entorno correcto: a continuación conecte o abra un proyecto."
                        : $"No está listo. Corrección: {string.Join("; ", failed)}.";

                return new ResponseDoctor
                {
                    Ready = ready,
                    Checks = checks,
                    RecommendedNextTool = next,
                    Summary = summary,
                    Message = summary,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Doctor unexpected error: {ex.Message}", ex, McpErrorCode.InternalError);
            }
        }
    }
}
