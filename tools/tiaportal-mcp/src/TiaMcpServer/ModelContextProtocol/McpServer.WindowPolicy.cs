using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpServer.ModelContextProtocol
{
    // ───────────────────────────────────────────────────────────────────────────
    // Requisito del usuario del 2026-10-28: las modificaciones del programa deben
    // realizarse con una ventana visible. La envoltura central evita omitir alguna
    // de las numerosas herramientas de escritura.
    // Se rechazan herramientas de WriteTools en instancias sin ventana creadas por
    // el motor (ConnectMode=isolated/new-instance y withUserInterface=false).
    // No se bloquean archivos locales ni operaciones en línea; al adjuntarse a la
    // instancia del usuario se permite continuar porque ya es visible.
    // ───────────────────────────────────────────────────────────────────────────
    public static partial class McpServer
    {
        /// <summary>Herramientas que modifican el contenido del proyecto.
        /// Excluye deliberadamente exportaciones, archivos locales, archivado y guardado
        /// como otro proyecto, operaciones en línea, descarga, cambio de valores en línea,
        /// grupos de Windows, espacios de control de versiones y CreateProject.</summary>
        public static readonly HashSet<string> WriteTools = new HashSet<string>(StringComparer.Ordinal)
        {
            // Bloques, tipos, tablas de variables, objetos tecnológicos y fuentes externas.
            "ImportBlock", "ImportBlocksFromDirectory", "ImportBlockInterface", "ImportBlocksFromDocuments",
            "ImportFromDocuments", "ImportPlcProgramFromDirectory", "ImportPlcExternalSource",
            "ImportType",
            "ImportPlcTagTable", "ImportPlcTagTablesFromDirectory",
            "ImportTechnologyObject", "ImportTechnologyObjectsFromDirectory",
            "ImportMasterCopyFromGlobalLibrary",
            "DeleteBlock", "DeletePlcBlock", "DeletePlcType", "DeletePlcTagTable", "DeletePlcExternalSource",
            "SetBlockNumber", "MoveBlockToGroup", "MoveBlocksToGroup", "CreatePlcBlockGroup",
            "RegenerateBlockFromSource", "RepairAndReimportBlock", "GenerateBlocksFromExternalSource",
            "PlcBuildAndImport",
            "SeedProjectFromReference",

            // Configuración de hardware, redes y accionamientos.
            "AddDevice", "AddDeviceWithFallback", "AddDriveComponent", "AddGsdDeviceWithProbe",
            "AddHardwareCatalogDeviceWithProbe", "PlugDeviceItem",
            "SetDeviceItemAttribute", "SetDeviceItemIoAddress", "SetCpuCommonSettings",
            "SetDriveParameter", "SetDriveTelegram", "SetPutGetAccess", "SetOpcUaInterfaceEnabled",
            "ImportOpcUaInterface", "AttachDeviceNodeToSubnet", "ConnectDeviceNodesToProfinetSubnet",
            "EnsureSubnet",

            // HMI y alarmas.
            "EnsureClassicHmiConnection", "EnsureStartStopUnifiedHmi",
            "EnsureUnifiedHmiConnection", "EnsureUnifiedHmiScreen", "EnsureUnifiedHmiScreenItem",
            "EnsureUnifiedHmiTag", "EnsureUnifiedHmiTagTable",
            "EnsureUnifiedHmiButtonAction", "EnsureUnifiedHmiButtonEventHandler", "EnsureUnifiedHmiDynamization",
            "ApplyUnifiedHmiLayout", "ApplyUnifiedHmiScreenDesignJson", "ApplyUnifiedHmiTheme",
            "SetUnifiedHmiButtonEventScriptCode",
            "ImportHmiConnection", "ImportHmiScreen", "ImportHmiScreensFromDirectory",
            "ImportHmiTagTable", "ImportHmiTagTablesFromDirectory",
            "ImportAlarmClasses", "ImportAlarmTextLists"
        };

        /// <summary>Indica si el motor creó la instancia actual sin ventana.</summary>
        public static bool IsHeadlessInstance()
        {
            try { return Portal.IsHeadlessInstance; }
            catch { return false; }   // Sin estado, dejar que la herramienta informe del error.
        }

        /// <summary>Envuelve las herramientas para rechazar escrituras en instancias sin ventana.</summary>
        public static IList<McpServerTool> WrapWithWindowPolicy(IList<McpServerTool> tools)
        {
            if (tools == null) return new List<McpServerTool>();
            var outList = new List<McpServerTool>(tools.Count);
            foreach (var t in tools)
            {
                if (t == null) continue;
                outList.Add(new WindowPolicyTool(t));
            }
            return outList;
        }
    }

    internal sealed class WindowPolicyTool : McpServerTool
    {
        private readonly McpServerTool _inner;

        public WindowPolicyTool(McpServerTool inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        public override Tool ProtocolTool => _inner.ProtocolTool;

        public override ValueTask<CallToolResult> InvokeAsync(
            RequestContext<CallToolRequestParams> request,
            CancellationToken cancellationToken = default)
        {
            var name = ProtocolTool?.Name ?? string.Empty;

            if (McpServer.WriteTools.Contains(name) && McpServer.IsHeadlessInstance())
            {
                // Devolver el error con texto: el SDK puede omitir el detalle de una excepción.
                return new ValueTask<CallToolResult>(TextError(
                    $"'{name}' modifica el contenido del programa, pero la instancia actual de TIA está en modo sin ventana; esta herramienta no modificará el programa sin una ventana visible."
                    + "\nPrimero ejecute Disconnect y vuelva a conectar con ConnectIsolated(withUserInterface=true) para abrir una ventana visible de TIA; después repita la operación."
                    + "\nLas operaciones de solo lectura (lectura de estructura y bloques, exportación y diagnóstico) no están sujetas a esta restricción."));
            }

            return _inner.InvokeAsync(request, cancellationToken);
        }

        /// <summary>Devuelve un error que explica el rechazo y cómo corregirlo.</summary>
        private static CallToolResult TextError(string message) =>
            new CallToolResult
            {
                IsError = true,
                Content = new List<ContentBlock> { new TextContentBlock { Text = message } }
            };
    }
}
