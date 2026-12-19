using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    public class ResponseBlockLogic : ResponseMessage
    {
        public string? BlockPath { get; set; }
        public string? Language { get; set; }
        public string? Readable { get; set; }
    }

    public static partial class McpServer
    {
        [McpServerTool(Name = "DescribeBlockLogic"), Description("[L1][PLC-Software] Lee la LÓGICA de un bloque como TEXTO LEGIBLE: la forma rápida y precisa de analizar LADDER (LAD) sin interpretar a mano el XML FlgNet. Para cada red LAD reconstruye el flujo de energía como una expresión de tipo booleano (serie = ' · ', paralelo = ' + '), muestra las bobinas ( )/(S)/(R) y los cuadros MOVE/comparación/temporizador con sus operandos y, lo más importante, MARCA con '⟨siempre abierto·desactiva esta línea⟩' / '⟨siempre cerrado⟩' / '⟨contacto constante⟩' cualquier contacto cuyo operando sea una CONSTANTE LITERAL (un contacto normalmente abierto conectado a FALSE desactiva en silencio toda su red; casi imposible de detectar a simple vista). Las redes SCL/STL se muestran en línea como código. Úselo para entender o revisar la lógica LAD antes de editar. Requiere: Connect + OpenProject + bloque coherente (compile primero si IsConsistent=false; la exportación no funciona en modo en línea: ejecute GoOffline antes). blockPath debe ser la ruta completa 'Grupo/Subgrupo/Nombre' obtenida con GetSoftwareTree.")]
        public static ResponseBlockLogic DescribeBlockLogic(
            [Description("softwarePath: ruta del software PLC, p. ej. '5T车' o 'PLC_1' (de GetProjectTree)")] string softwarePath,
            [Description("blockPath: ruta completa 'Grupo/Subgrupo/Nombre' obtenida con GetSoftwareTree")] string blockPath)
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "TiaMcpLogic_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempDir);

                var block = Portal.ExportBlock(softwarePath, blockPath, tempDir);
                if (block == null)
                {
                    throw new McpException($"No se pudo exportar '{blockPath}' de '{softwarePath}' para su análisis. Si IsConsistent=false, compile primero; si está en línea, ejecute GoOffline antes; verifique la ruta con GetSoftwareTree.", McpErrorCode.InternalError);
                }

                var xmlFile = new DirectoryInfo(tempDir).GetFiles("*.xml")
                    .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                if (xmlFile == null)
                {
                    throw new McpException($"La exportación de '{blockPath}' no produjo XML que analizar.", McpErrorCode.InternalError);
                }

                var xml = File.ReadAllText(xmlFile.FullName);
                var readable = LadTextRenderer.Render(xml);
                var lang = block.ProgrammingLanguage ?? "Unknown";

                return new ResponseBlockLogic
                {
                    BlockPath = blockPath,
                    Language = lang,
                    Readable = readable,
                    Message = $"Lógica de '{block.Name}' [{lang}] decodificada. Los contactos en serie se unen con ' · ' y las ramas en paralelo con ' + '; '⟨siempre abierto·desactiva esta línea⟩' / '⟨siempre cerrado⟩' / '⟨contacto constante⟩' marca un contacto conectado a una constante literal (red desactivada o forzada).",
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true, ["language"] = lang }
                };
            }
            catch (McpException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw McpError.WithRecovery(ex, $"DescribeBlockLogic falló para '{blockPath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }
    }
}
