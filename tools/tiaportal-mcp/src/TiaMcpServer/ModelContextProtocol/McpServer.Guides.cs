using ModelContextProtocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    // Hojas de referencia de creación bajo demanda (véase McpGuides). Finalidad: los modelos que usan este servidor
    // desde hosts que nunca cargan SKILL.md (VS Code / Cursor / agentes de terceros) escribían a mano
    // XML FlgNet frágil, confundían las reglas de BOM y repetían intentos ante errores de sintaxis;
    // esta herramienta les entrega las reglas verificadas justo antes de escribir código.
    public static partial class McpServer
    {
        [McpServerTool(Name = "GetAuthoringGuide"), Description("[L0][Portal] Hoja de referencia verificada de sintaxis y flujo de trabajo para crear contenido de TIA mediante este servidor. LLÁMELA ANTES de escribir cualquier contenido SCL/LAD/DB/HMI: evita los errores habituales de codificación, sintaxis y elección de herramientas. Temas: workflow, scl, lad, db, online, hmi, errors. Solo lectura; no toca TIA Portal.")]
        public static ResponseMessage GetAuthoringGuide(
            [Description("topic: uno de workflow | scl | lad | db | online | hmi | errors")] string topic)
        {
            var text = McpGuides.Topic(topic);
            if (text == null)
            {
                return new ResponseMessage
                {
                    Message = $"Tema desconocido '{topic}'. Temas disponibles: {McpGuides.TopicList}.",
                    Meta = new JsonObject { ["success"] = false, ["topics"] = McpGuides.TopicList },
                };
            }
            return new ResponseMessage
            {
                Message = text,
                Meta = new JsonObject { ["success"] = true, ["topic"] = topic.Trim().ToLowerInvariant() },
            };
        }
    }
}
