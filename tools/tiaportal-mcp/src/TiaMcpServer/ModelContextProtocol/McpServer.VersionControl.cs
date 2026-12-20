#if !TIA_V18 && !TIA_V19
using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Text.Json.Nodes;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Partial: familia de herramientas de la interfaz de control de versiones (VCI) — convierte el proyecto TIA en un árbol de texto que Git puede comparar (diff) y versionar.
    ///
    /// 🔴 **Exclusivo de V20+**: el Openness de V18 carece de la API completa de VCI (`MappedObject`/`GetSupportedFileFormats`/
    /// `ExportObject`, etc.), por lo que todo el archivo está bajo la guarda `#if !TIA_V18`, misma convención que las 23 herramientas Unified del repositorio.
    ///
    /// Adaptación de este repositorio: aguas arriba el acceso Openness se escribe directamente en los métodos de herramienta; aquí todo el acceso Openness debe ejecutarse dentro del subproceso PortalSta
    /// y no debe filtrarse ningún RCW, por lo que aquí solo se preparan los parámetros y se ensambla la respuesta; las acciones reales están todas en el `_sta.Run` de `Portal.*`.
    /// </summary>
    public static partial class McpServer
    {
        [McpServerTool(Name = "GetVersionControlWorkspaces"), Description("[L1][VersionControl] Enumera los espacios de trabajo de control de versiones (VCI) de este proyecto: nombre, carpeta en disco, idioma y número de objetos asignados. Un espacio de trabajo es la copia en texto plano del proyecto que Git puede comparar e incluir en un commit. Solo lectura. Requiere un proyecto abierto (V20+).")]
        public static ResponseStringList GetVersionControlWorkspaces()
        {
            try
            {
                var r = Portal.ListVciWorkspaces();
                return new ResponseStringList
                {
                    Message = r.Message,
                    Items = r.Lines,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true },
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, "GetVersionControlWorkspaces failed: " + pex.Message);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, "GetVersionControlWorkspaces failed: " + ex.Message + McpHints.Recovery(ex));
            }
        }

        [McpServerTool(Name = "CreateVersionControlWorkspace"), Description("[L2][VersionControl] Crea un espacio de trabajo VCI que apunta a una carpeta del disco, normalmente el árbol de trabajo de un repositorio Git, para que cada exportación sincronizada quede donde Git pueda incluirla en un commit. Crear el espacio de trabajo NO asigna ningún objeto: llama después a ConnectProjectToWorkspace para asignar automáticamente todo el proyecto (o un dispositivo). Requiere un proyecto abierto (V20+).")]
        public static ResponseMessage CreateVersionControlWorkspace(
            [Description("workspaceName: name shown in the TIA project tree, e.g. 'git'.")] string workspaceName,
            [Description("folderPath: existing folder the text files are written to, e.g. 'D:\\repos\\my-project'. Use your Git working tree.")] string folderPath)
        {
            try
            {
                var msg = Portal.CreateVciWorkspace(workspaceName, folderPath);
                return new ResponseMessage
                {
                    Message = msg,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true },
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, "CreateVersionControlWorkspace failed: " + pex.Message);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, "CreateVersionControlWorkspace failed: " + ex.Message + McpHints.Recovery(ex));
            }
        }

        [McpServerTool(Name = "GetVersionControlStatus"), Description("[L1][VersionControl] Estado por objeto de un espacio de trabajo VCI: indica qué objetos asignados difieren entre el proyecto de TIA y los archivos de texto del disco. Sirve de entrada para un registro de cambios: indica exactamente qué ha cambiado antes de hacer un commit. Solo lectura; no cambia nada. Valores de estado: Equal (sincronizado), Unequal (proyecto y archivo diferentes), WorkspaceFileMissing (nunca exportado), Unknown.")]
        public static ResponseStringList GetVersionControlStatus(
            [Description("workspaceName: which workspace. Empty = the first one in the project.")] string workspaceName = "",
            [Description("changedOnly: default true — list only objects that are NOT in sync. false lists every mapped object.")] bool changedOnly = true)
        {
            try
            {
                var r = Portal.GetVciStatus(workspaceName, changedOnly);
                return new ResponseStringList
                {
                    Message = r.Message,
                    Items = r.Lines,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true },
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, "GetVersionControlStatus failed: " + pex.Message);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, "GetVersionControlStatus failed: " + ex.Message + McpHints.Recovery(ex));
            }
        }

        [McpServerTool(Name = "SyncVersionControlWorkspace"), Description("[L1][VersionControl] Sincroniza un espacio de trabajo VCI. direction='ProjectToWorkspace' escribe los objetos del proyecto TIA como archivos de texto (hazlo antes de `git commit`); 'WorkspaceToProject' relee los archivos de texto HACIA el proyecto (hazlo tras `git pull` / para restaurar una versión revisada). VALE PREDETERMINADO dryRun=true: la llamada predeterminada solo informa de lo QUE se sincronizaría. WorkspaceToProject SOBRESCRIBE los bloques del proyecto abierto — compila y guarda después.")]
        public static ResponseStringList SyncVersionControlWorkspace(
            [Description("direction: 'ProjectToWorkspace' (export, for committing) or 'WorkspaceToProject' (import, for restoring).")] string direction = "ProjectToWorkspace",
            [Description("workspaceName: which workspace. Empty = the first one in the project.")] string workspaceName = "",
            [Description("dryRun: DEFAULT true — only reports what would change. Pass false to actually synchronize.")] bool dryRun = true,
            [Description("changedOnly: default true — synchronize only objects whose status is not Equal. false also attempts objects whose status could not be determined.")] bool changedOnly = true)
        {
            try
            {
                var r = Portal.SyncVciWorkspace(direction, workspaceName, dryRun, changedOnly);
                return new ResponseStringList
                {
                    Message = r.Message,
                    Items = r.Lines,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = r.Ok },
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, "SyncVersionControlWorkspace failed: " + pex.Message);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, "SyncVersionControlWorkspace failed: " + ex.Message + McpHints.Recovery(ex));
            }
        }

        [McpServerTool(Name = "ConnectProjectToWorkspace"), Description("[L2][VersionControl] Coloca automáticamente un proyecto COMPLETO bajo control de versiones, sin clics en la interfaz de TIA. Recorre el árbol del proyecto, consulta si VCI puede asignar cada objeto (Workspace.GetSupportedFileFormats) y asigna cada objeto compatible con Workspace.ConnectObject. PRIMERO EL NIVEL MÁS GENERAL: cuando un dispositivo o un objeto de software PLC puede asignarse como una sola unidad, se asigna completo y no se visitan sus elementos secundarios, de modo que se obtiene el mínimo de asignaciones que cubre todo. Los objetos que VCI no admite (normalmente la configuración de hardware) se notifican; nunca se omiten silenciosamente. EL VALOR PREDETERMINADO ES dryRun=true: la llamada predeterminada solo informa de lo que asignaría. Tras una ejecución real llama a SyncVersionControlWorkspace(ProjectToWorkspace, dryRun=false) y después ejecuta git commit.")]
        public static ResponseStringList ConnectProjectToWorkspace(
            [Description("workspaceName: which workspace to map into. Empty = the first one in the project.")] string workspaceName = "",
            [Description("dryRun: DEFAULT true - reports what would be mapped and changes nothing. Pass false to actually map.")] bool dryRun = true,
            [Description("deviceFilter: map only this device (exact name, e.g. 'PLC_1'). Empty = the whole project.")] string deviceFilter = "",
            [Description("maxObjects: safety cap on how many tree nodes are visited. Default 3000.")] int maxObjects = 3000,
            [Description("walkTrace: log one line per visited node. Diagnostic only.")] bool walkTrace = false)
        {
            try
            {
                var r = Portal.ConnectProjectToVciWorkspace(workspaceName, dryRun, deviceFilter, maxObjects, walkTrace);
                return new ResponseStringList
                {
                    Message = r.Message,
                    Items = r.Lines,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = r.Ok },
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, "ConnectProjectToWorkspace failed: " + pex.Message);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, "ConnectProjectToWorkspace failed: " + ex.Message + McpHints.Recovery(ex));
            }
        }
    }
}
#endif
