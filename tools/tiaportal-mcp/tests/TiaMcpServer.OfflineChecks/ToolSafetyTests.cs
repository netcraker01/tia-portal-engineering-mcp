using System;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.OfflineChecks
{
    /// <summary>
    /// Pruebas de clasificación de riesgos de ToolSafety para las etiquetas de FindTools.
    /// Deben identificarse las operaciones peligrosas sin etiquetar erróneamente las inocuas.
    /// </summary>
    internal static class ToolSafetyTests
    {
        public static void Run()
        {
            // ---- Operaciones peligrosas: modificar una CPU, borrar datos o cerrar el proyecto ----
            T.Check("RIESGO: DownloadToPlc", ToolSafety.Classify("DownloadToPlc").DirectOnly);
            T.Check("RIESGO: GoOnline", ToolSafety.Classify("GoOnline").DirectOnly);
            T.Check("RIESGO: CloseProject (cierra el proyecto del usuario)",
                ToolSafety.Classify("CloseProject").DirectOnly);
            T.Check("RIESGO: Disconnect", ToolSafety.Classify("Disconnect").DirectOnly);
            T.Check("RIESGO: DeleteBlock", ToolSafety.Classify("DeleteBlock").DirectOnly);
            T.Check("RIESGO: DeletePlcBlock", ToolSafety.Classify("DeletePlcBlock").DirectOnly);
            T.Check("RIESGO: DeletePlcType", ToolSafety.Classify("DeletePlcType").DirectOnly);
            T.Check("RIESGO: DeletePlcTagTable", ToolSafety.Classify("DeletePlcTagTable").DirectOnly);
            T.Check("RIESGO: RegenerateBlockFromSource (sobrescribe un bloque)",
                ToolSafety.Classify("RegenerateBlockFromSource").DirectOnly);

            // ---- Herramientas de lectura: no deben clasificarse como peligrosas ----
            foreach (var readOnly in new[] { "GetState", "GetProjectTree", "DescribeBlockLogic",
                                             "GetCrossReferences", "AnalyzeBlockImpact", "CheckDownloadReadiness" })
            {
                var i = ToolSafety.Classify(readOnly);
                T.Check("solo lectura: " + readOnly, i.ReadOnly && !i.Destructive && !i.DirectOnly);
            }

            // ---- Exportar escribe un archivo, pero no modifica los datos del proyecto ----
            foreach (var export in new[] { "ExportPlcWatchTable", "ExportBlockSourceUtf8", "ExportDeviceAml" })
            {
                var i = ToolSafety.Classify(export);
                var label = ToolSafety.RiskLabel(i);
                T.Check("exportación escribe un archivo pero no el proyecto: " + export,
                    !i.ReadOnly && !i.Destructive && label.Contains("writes a file"));
            }

            // ---- Las operaciones que escriben datos deben clasificarse como tales ----
            foreach (var writer in new[] { "SetDriveTelegram", "SetBlockNumber", "MoveBlocksToGroup",
                                           "SaveProject", "AutoClassifyBlocks" })
            {
                T.Check("escribe datos de ingeniería: " + writer, ToolSafety.Classify(writer).Destructive);
            }

            // ---- El puente de reflexión admite métodos arbitrarios y hereda el peor caso ----
            foreach (var bridge in new[] { "InvokeObject", "InvokeService" })
            {
                var i = ToolSafety.Classify(bridge);
                T.Check("el puente hereda el peor caso: " + bridge, i.Destructive && !i.DirectOnly);
            }

            // ---- Herramientas que no necesitan el portal ----
            T.Check("FindTools no requiere el portal", !ToolSafety.Classify("FindTools").TouchesPortal);
            T.Check("GetExport no requiere el portal", !ToolSafety.Classify("GetExport").TouchesPortal);
            T.Check("GetState requiere el portal", ToolSafety.Classify("GetState").TouchesPortal);

            // ---- ConnectIsolated crea una instancia nueva y no es idempotente ----
            T.Check("ConnectIsolated no es idempotente", !ToolSafety.Classify("ConnectIsolated").Idempotent);
            T.Check("ConnectIsolated no es de solo lectura", !ToolSafety.Classify("ConnectIsolated").ReadOnly);

            // ---- Los verbos solo coinciden en los límites de palabra ----
            T.Check("límite de palabra: SettleAxis no es Set*", !ToolSafety.Classify("SettleAxis").Destructive);
            T.Check("límite de palabra: SetBlockNumber SÍ es Set*", ToolSafety.Classify("SetBlockNumber").Destructive);

            // ---- La etiqueta no debe estar vacía y debe indicar las condiciones pertinentes ----
            T.Check("etiqueta: herramienta de solo lectura", ToolSafety.RiskLabel(ToolSafety.Classify("GetState")).Contains("read-only"));
            T.Check("etiqueta: herramienta peligrosa menciona llamada por nombre",
                ToolSafety.RiskLabel(ToolSafety.Classify("DownloadToPlc")).Contains("call by name"));
            T.Check("etiqueta: nunca vacía", ToolSafety.RiskLabel(ToolSafety.Classify("Whatever")).Length > 0);
            T.Check("etiqueta: herramienta desconocida no es de solo lectura", !ToolSafety.Classify("Whatever").ReadOnly);

            // ---- Identificar por separado las herramientas de red ----
            T.Check("OpenWorld: ReadPlcLiveValuesOpcUa", ToolSafety.Classify("ReadPlcLiveValuesOpcUa").OpenWorld);
            T.Check("no OpenWorld: GetState", !ToolSafety.Classify("GetState").OpenWorld);
        }
    }
}
