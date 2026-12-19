using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpServer.ModelContextProtocol
{
    // ───────────────────────────────────────────────────────────────────────────
    //  Capa de envoltura para el almacenamiento de respuestas grandes. La lógica de decisión
    //  y de segmentación está en ExportStore.cs, sin dependencias (así puede probarse de forma unitaria).
    //
    //  Por qué se envuelve en el registro en lugar de añadir límites de longitud a cada herramienta:
    //  si se añaden una a una, olvidar una significa que decenas de miles de caracteres fluyen al
    //  contexto, y además las herramientas nuevas inevitablemente lo olvidarán. Envolverlo en
    //  el registro es **estructural**: si una herramienta no entra en la tabla de herramientas,
    //  nunca llega al modelo, y si entra, debe pasar por esta capa.
    //
    //  Principio conservador: si la forma del resultado no es «exactamente un bloque de texto»,
    //  **se deja pasar tal cual** sin hacer nada. Es mejor perder una oportunidad de compresión que
    //  romper una respuesta que de otro modo sería útil.
    //
    //  StructuredContent también debe sustituirse. Si solo se reemplaza el bloque de texto, el host
    //  con salida estructurada seguirá recibiendo el texto completo original, sin ahorro de contexto,
    //  aunque la respuesta muestre truncated=true y parezca que se ha ahorrado algo.
    //
    //  ⚠ Diferencia con upstream: **esta línea no tiene las dos herramientas meta CallTool / FindTools**
    //  (figuran en la lista de tareas pendientes como elemento de clase B «herramientas meta», aún sin
    //  hacer). Por eso aquí **no existe** la lógica upstream de «lo que se reenvía a través de CallTool
    //  también se deja pasar». Cuando se añadan las herramientas meta, debe reincorporarse; de lo
    //  contrario, cuando CallTool reenvíe a una herramienta de paginación, esa página se volverá a
    //  almacenar, convirtiéndose en un «identificador de identificador» que retrocede cada vez más.
    // ───────────────────────────────────────────────────────────────────────────
    public static partial class McpServer
    {
        /// <summary>Por encima de este número de caracteres se almacena la respuesta y solo se devuelve su cabecera. 0 o un valor negativo significa sin límite.</summary>
        public const int DefaultMaxResponseChars = 20000;

        // Las herramientas de paginación no pueden ser procesadas por esta capa: su salida ya está
        // acotada según el offset, y envolverla otra vez solo produciría un identificador anidado
        // que nunca llegaría al final.
        private static readonly HashSet<string> ExportToolNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "GetExport", "ListExports", "SaveExport", "DeleteExport", "ClearExports"
            };

        /// <summary>Indica si es una herramienta de paginación en sí misma.</summary>
        internal static bool IsExportTool(string? name) =>
            name != null && ExportToolNames.Contains(name);

        /// <summary>Resuelve el umbral de esta sesión. TIA_MCP_MAX_RESPONSE_CHARS sustituye al valor predeterminado;
        /// si no es un número se usa el valor predeterminado: una variable de entorno mal escrita
        /// no debe desactivar el límite de longitud en silencio.</summary>
        public static int ResolvedMaxResponseChars()
        {
            var raw = Environment.GetEnvironmentVariable("TIA_MCP_MAX_RESPONSE_CHARS");
            if (!string.IsNullOrWhiteSpace(raw) && int.TryParse(raw.Trim(), out var v)) return v;
            return DefaultMaxResponseChars;
        }

        /// <summary>Envuelve cada herramienta con la capa de almacenamiento de respuestas grandes. Firma fija: Program.cs la invoca con esta forma.</summary>
        public static IList<McpServerTool> WrapWithResponseGuard(IList<McpServerTool> tools)
        {
            if (tools == null) return new List<McpServerTool>();
            var outList = new List<McpServerTool>(tools.Count);
            foreach (var t in tools)
            {
                if (t == null) continue;
                var name = t.ProtocolTool?.Name;
                outList.Add(name != null && ExportToolNames.Contains(name)
                    ? t
                    : new ResponseGuardTool(t));
            }
            return outList;
        }

        // ── Herramientas de paginación expuestas al modelo ──────────────────────────

        [McpServerTool(Name = "GetExport"), Description(
            "[L1][Exports] Lee una página de una respuesta grande que se ha almacenado bajo un identificador de exportación. "
            + "Cuando la respuesta de una herramienta supera el límite de tamaño, el motor guarda el texto completo y devuelve "
            + "solo su cabecera junto con un 'exportId'; llama a esta herramienta con ese identificador para leer el resto. "
            + "Avanza pasando el 'nextOffset' de la página anterior hasta que 'eof' sea true. "
            + "Cada página es un FRAGMENTO LITERAL DE CARACTERES del texto original: puede cortar una línea o un valor JSON "
            + "por la mitad. Concatena primero todas las páginas y DESPUÉS analiza el resultado; nunca analices una página por separado. "
            + "Los identificadores duran 24 horas y solo dentro de la sesión actual del motor.")]
        public static ResponseMessage GetExport(
            [Description("exportId: el identificador de una respuesta truncada, p. ej. 'ex_20260902103000_0001'")] string exportId,
            [Description("offset: índice de carácter desde el que empezar; usa el nextOffset de la página anterior. 0 = principio")] int offset = 0,
            [Description("length: cuántos caracteres devolver. 0 u omitido = el límite de respuesta de esta sesión.")] int length = 0)
        {
            // Por defecto sigue el umbral de esta sesión; no se fija en 20000. Quien reduce
            // TIA_MCP_MAX_RESPONSE_CHARS quiere recibir menos cada vez, y fijar el valor
            // equivaldría a saltarse por completo esa configuración.
            if (length <= 0)
            {
                int lim = ResolvedMaxResponseChars();
                length = lim > 0 ? lim : ExportStore.MaxSliceChars;
            }
            var slice = ExportStore.Slice(exportId, offset, length);
            if (slice.Error != null)
            {
                // El identificador no existe, ha caducado o se ha desalojado: no se puede obtener
                // esta página y se sabe el motivo. Si no se puede obtener, se lanza una excepción
                // para que el host marque IsError; no se devuelve un Message vacío que haga creer
                // al modelo que «esta exportación está vacía».
                throw new McpException(
                    slice.Message ?? $"No se pudo obtener el identificador {exportId} ({slice.Error}).",
                    null, McpErrorCode.InvalidParams);
            }

            return new ResponseMessage
            {
                Message = slice.Text,
                Meta = new JsonObject
                {
                    ["ok"] = true,
                    ["exportId"] = slice.Id,
                    ["offset"] = slice.Offset,
                    ["returned"] = slice.Returned,
                    ["totalLength"] = slice.TotalLength,
                    ["nextOffset"] = slice.NextOffset.HasValue ? JsonValue.Create(slice.NextOffset.Value) : null,
                    ["eof"] = slice.Eof
                }
            };
        }

        [McpServerTool(Name = "ListExports"), Description(
            "[L1][Exports] Lista los identificadores de exportación que mantiene actualmente esta sesión del motor: id, la herramienta "
            + "que generó cada uno, su destino, antigüedad y tamaño total. Úsala cuando hayas perdido un "
            + "exportId, o para comprobar qué sigue disponible antes de paginar.")]
        public static ResponseMessage ListExports(
            [Description("tool: filtro opcional; coincide con una parte del nombre de la herramienta que lo generó")] string? tool = null,
            [Description("limit: número máximo de identificadores que se devuelven")] int limit = 20)
        {
            var items = ExportStore.List(tool, limit);
            var arr = new JsonArray();
            foreach (var e in items)
            {
                arr.Add(new JsonObject
                {
                    ["exportId"] = e.Id,
                    ["tool"] = e.Tool,
                    ["target"] = e.Target,
                    ["createdUtc"] = e.CreatedUtc.ToString("yyyy-MM-dd HH:mm:ss") + "Z",
                    ["totalLength"] = e.Length
                });
            }
            var (count, chars) = ExportStore.Stats();
            // El listado en sí no depende de recursos externos: si se llega aquí, ya está completo.
            // Una tabla vacía también es una respuesta definitiva y no debe notificarse como error.
            return new ResponseMessage
            {
                Message = items.Count == 0
                    ? "Actualmente no hay respuestas almacenadas."
                    : $"Hay {count} almacenadas, con {chars} caracteres en total; aquí se listan {items.Count}.",
                Meta = new JsonObject { ["ok"] = true, ["count"] = count, ["items"] = arr }
            };
        }

        [McpServerTool(Name = "SaveExport"), Description(
            "[L1][Exports] Escribe una respuesta almacenada en un archivo en un solo paso, en lugar de paginarla a través "
            + "de la conversación. Prefiérela siempre que el usuario quiera el contenido completo (un volcado completo "
            + "de referencias cruzadas, una lista completa de bloques, una exportación completa de bloques): cuesta una llamada y nada de contexto. "
            + "Por defecto se escribe el CONTENIDO de la herramienta (p. ej. el propio CSV), no la envoltura JSON que lo rodea, "
            + "de modo que guardar una tabla truncada en 'IO.csv' da realmente un CSV que se puede abrir en Excel. "
            + "Pasa raw=true para escribir en su lugar el texto de la respuesta sin modificar. "
            + "Se escribe en UTF-8 con BOM para que los caracteres no ASCII (por ejemplo, chinos) se abran correctamente en el Bloc de notas y en Excel.")]
        public static ResponseMessage SaveExport(
            [Description("exportId: el identificador de una respuesta truncada")] string exportId,
            [Description("outputPath: ruta completa del archivo que se escribirá, p. ej. 'C:\\\\Temp\\\\TablaIO.csv'")] string outputPath,
            [Description("raw: true = escribe el texto de la respuesta tal cual (incluida la envoltura JSON). Por defecto false = escribe solo el contenido.")] bool raw = false,
            [Description("overwrite: POR DEFECTO false; si el archivo ya existe, la llamada se RECHAZA en lugar de sustituirlo. Pasa true solo después de que el usuario haya aceptado sobrescribir ese archivo concreto.")] bool overwrite = false)
        {
            var entry = ExportStore.Get(exportId);
            if (entry == null)
            {
                // No existe ese identificador y no se ha escrito ni una palabra en el archivo. Se usa Slice
                // para obtener la explicación exacta de «caducado / desalojado / id mal escrito».
                var probe = ExportStore.Slice(exportId, 0, 1);
                throw new McpException(
                    probe.Message ?? $"No existe el identificador {exportId}.",
                    null, McpErrorCode.InvalidParams);
            }
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                throw new McpException("outputPath no puede estar vacío.", null, McpErrorCode.InvalidParams);
            }

            string full;
            try
            {
                full = Path.GetFullPath(outputPath.Trim());
            }
            catch (Exception ex)
            {
                throw new McpException($"outputPath no es una ruta válida: {ex.Message}", ex, McpErrorCode.InvalidParams);
            }

            // Límite de rutas: esta herramienta sirve para «volcar al directorio de trabajo una respuesta
            // grande almacenada», no para escribir en disco de forma general. Sin límite, podría crear
            // archivos en directorios del sistema, de programas o de instalación de TIA; una sola llamada
            // podría ensuciar el entorno.
            EnsureWritableExportPath(full);

            // No se sobrescribe un archivo existente. Esta herramienta no toca el proyecto TIA, así que
            // parece «de solo lectura» y de bajo riesgo; si pudiera sobrescribir en silencio cualquier
            // ruta, sería una puerta trasera de escritura en disco: con una ruta que apunte a un archivo
            // existente del directorio del proyecto, una sola llamada lo machacaría. Se rechaza por
            // defecto y para sobrescribir hay que indicarlo expresamente.
            if (File.Exists(full) && !overwrite)
            {
                // Es una negativa deliberada por diseño, pero para quien llama el archivo no se ha
                // escrito, así que debe notificarse como error: informar de éxito le haría creer
                // que la copia ya está guardada.
                throw new McpException(
                    $"{full} ya existe y no se ha sobrescrito. Usa otro nombre de archivo o, con el consentimiento del usuario, pasa overwrite=true.",
                    null, McpErrorCode.InvalidParams);
            }

            // Se inicializa antes: la rama raw no pasa por UnwrapPayload y el parámetro out no se asignaría.
            bool unwrapped = false;
            string content;
            try
            {
                var dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir!);

                content = raw
                    ? entry.Content
                    : ResponseGuardTool.UnwrapPayload(entry.Content, out unwrapped);
                File.WriteAllText(full, content, new UTF8Encoding(true));
            }
            catch (Exception ex) when (ex is not McpException)
            {
                // La escritura en disco lanzó una excepción: el contenido no se ha escrito por completo.
                // Ojo: puede haber quedado un archivo a medias en disco; no lo des por bueno.
                throw new McpException("Error al escribir el archivo: " + ex.Message, ex, McpErrorCode.InternalError);
            }

            // Cuando WriteAllText retorna, el archivo ya está en disco; la longitud es la del contenido escrito.
            return new ResponseMessage
            {
                Message = $"Escrito en {full} ({content.Length} caracteres, procedentes de {entry.Tool})."
                        + (unwrapped ? " Se ha escrito el contenido de la propia herramienta (sin la envoltura JSON); para obtener el texto original, añade raw=true." : ""),
                Meta = new JsonObject
                {
                    ["ok"] = true,
                    ["exportId"] = entry.Id,
                    ["path"] = full,
                    ["writtenLength"] = content.Length,
                    ["totalLength"] = entry.Length,
                    ["unwrapped"] = unwrapped
                }
            };
        }

        [McpServerTool(Name = "DeleteExport"), Description(
            "[L1][Exports] Descarta un identificador de exportación cuando hayas terminado con él. Es opcional: los identificadores caducan "
            + "por sí solos a las 24 horas y los más antiguos se desalojan automáticamente cuando el almacén se llena.")]
        public static ResponseMessage DeleteExport(
            [Description("exportId: el identificador que se descartará")] string exportId)
        {
            if (!ExportStore.Delete(exportId))
            {
                // Cuando no se encuentra, no se distingue entre «no existía o ya había caducado» y
                // «el id estaba mal escrito»: en este último caso el identificador real de quien llama
                // sigue vivo, y notificar éxito sería engañarle.
                throw new McpException(
                    $"No existe el identificador {exportId} (puede que haya caducado o ya se haya eliminado, o que el id esté mal escrito). Usa ListExports para ver cuáles quedan.",
                    null, McpErrorCode.InvalidParams);
            }
            return new ResponseMessage
            {
                Message = $"Se ha eliminado {exportId}.",
                Meta = new JsonObject { ["ok"] = true, ["exportId"] = exportId ?? "" }
            };
        }

        [McpServerTool(Name = "ClearExports"), Description(
            "[L1][Exports] Descarta respuestas almacenadas de forma masiva. NOTA: los identificadores ya caducan por sí solos a las 24 h, "
            + "así que el valor predeterminado olderThanHours=24 casi siempre no elimina nada: pasa olderThanHours=0 para "
            + "liberar el almacén ahora mismo.")]
        public static ResponseMessage ClearExports(
            [Description("olderThanHours: descarta los identificadores con al menos esta antigüedad; 0 descarta todos")] int olderThanHours = 24)
        {
            int n = ExportStore.Clear(olderThanHours);
            var (count, chars) = ExportStore.Stats();
            // El valor predeterminado de 24 h equivale siempre a una operación vacía (los identificadores
            // ya caducan automáticamente a las 24 h). Si no se avisa, la llamada simple más natural
            // responderá siempre «se han eliminado 0» y quien llama pensará que la herramienta está rota.
            string hint = (n == 0 && olderThanHours >= ExportStore.DefaultTtlHours)
                ? $" (los identificadores ya caducan automáticamente al cumplir {ExportStore.DefaultTtlHours} horas, por lo que este valor predeterminado casi siempre no elimina nada; "
                  + "para vaciar el almacén de inmediato, pasa olderThanHours=0.)" : "";
            // Cuántas se han eliminado y cuántas quedan son cifras contadas en una operación puramente
            // en memoria, por lo que el resultado es determinista.
            return new ResponseMessage
            {
                Message = $"Se han eliminado {n}; quedan {count}, con {chars} caracteres en total." + hint,
                Meta = new JsonObject { ["ok"] = true, ["deleted"] = n, ["remaining"] = count }
            };
        }

        /// <summary>Límite de escritura de SaveExport: solo permite escribir en directorios de trabajo normales.</summary>
        private static void EnsureWritableExportPath(string full)
        {
            var target = full.TrimEnd('\\', '/');

            if (Directory.Exists(target))
                throw new McpException($"{target} es un directorio; outputPath debe ser la ruta de un archivo.", null, McpErrorCode.InvalidParams);

            var root = Path.GetPathRoot(target);
            if (!string.IsNullOrEmpty(root) &&
                string.Equals(target.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                throw new McpException($"Se rechaza escribir en la raíz de la unidad {target}; indica la ruta de un archivo concreto.", null, McpErrorCode.InvalidParams);

            var denied = new List<string>();
            void AddRoot(string? p)
            {
                if (string.IsNullOrWhiteSpace(p)) return;
                try { denied.Add(Path.GetFullPath(p).TrimEnd('\\', '/') + "\\"); } catch { }
            }
            AddRoot(Environment.GetEnvironmentVariable("WINDIR"));
            AddRoot(Environment.GetEnvironmentVariable("ProgramFiles"));
            AddRoot(Environment.GetEnvironmentVariable("ProgramFiles(x86)"));
            AddRoot(Environment.GetEnvironmentVariable("ProgramData"));
            try { AddRoot(Environment.SystemDirectory); } catch { }

            foreach (var d in denied)
                if (target.StartsWith(d, StringComparison.OrdinalIgnoreCase))
                    throw new McpException($"Se rechaza escribir en {target}: es un directorio del sistema o de programas. Cambia a un directorio de trabajo normal (por ejemplo C:/Temp o una carpeta fuera del proyecto).", null, McpErrorCode.InvalidParams);

            if (target.IndexOf("\\Siemens\\Automation\\Portal V", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new McpException($"Se rechaza escribir en {target}: es el directorio de instalación de TIA Portal. Cambia a un directorio normal fuera del proyecto.", null, McpErrorCode.InvalidParams);
        }

    }

    internal sealed class ResponseGuardTool : McpServerTool
    {
        private readonly McpServerTool _inner;

        public ResponseGuardTool(McpServerTool inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        public override Tool ProtocolTool => _inner.ProtocolTool;

        public override async ValueTask<CallToolResult> InvokeAsync(
            RequestContext<CallToolRequestParams> request,
            CancellationToken cancellationToken = default)
        {
            var result = await _inner.InvokeAsync(request, cancellationToken).ConfigureAwait(false);
            try
            {
                string name = ProtocolTool?.Name ?? "(unknown)";
                string target = DescribeTarget(request?.Params?.Arguments);
                return Shrink(result, name, target);
            }
            catch
            {
                // Un fallo al reducir nunca debe descartar un resultado que era válido.
                return result;
            }
        }

        /// <summary>Descripción breve en una línea del destino de la llamada, solo para poder reconocer en ListExports
        /// «qué llamada dejó esto». Se mantiene aquí mismo: solo se usa en este punto, y colgarla de McpServer
        /// podría provocar colisiones de nombres con otros archivos de integración.</summary>
        internal static string DescribeTarget(IReadOnlyDictionary<string, JsonElement>? args)
        {
            if (args == null || args.Count == 0) return "";
            string[] keys = {
                "blockPath", "blockName", "typeName", "path", "softwarePath",
                "softwareName", "deviceName", "tagTableName", "watchTableName", "screenName",
            };
            var parts = new List<string>();
            foreach (var k in keys)
            {
                if (!args.TryGetValue(k, out var v)) continue;
                string? s = v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString();
                if (!string.IsNullOrWhiteSpace(s)) parts.Add(k + "=" + s);
                if (parts.Count >= 3) break;
            }
            return string.Join(" ", parts);
        }

        /// <summary>Lo que se almacena es el **texto completo** de la respuesta de la herramienta, y cada
        /// herramienta de este motor devuelve <c>ResponseMessage{Message, Meta}</c>, por lo que el texto
        /// es casi siempre una envoltura JSON.
        /// Al volcarlo a disco se quita la envoltura y se escribe el message de su interior: el sentido de
        /// volcarlo a disco es que lo use una persona. Si no se quitara, «guardar la tabla truncada como
        /// IO.csv» produciría <c>{"message":"..."}</c>, que Excel abriría como un galimatías, y el modelo
        /// hace justo eso siguiendo la descripción de la herramienta.
        ///
        /// Solo se quita cuando **realmente tiene esa forma** (objeto JSON de nivel superior + message de tipo cadena);
        /// en cualquier otro caso se escribe tal cual: equivocarse y estropear el contenido es mucho peor
        /// que dejar una capa de envoltura de más.</summary>
        internal static string UnwrapPayload(string content, out bool unwrapped)
        {
            unwrapped = false;
            if (string.IsNullOrEmpty(content)) return content;
            var t = content.TrimStart();
            if (t.Length == 0 || t[0] != '{') return content;
            try
            {
                var node = JsonNode.Parse(content);
                if (node is not JsonObject obj) return content;
                if (!obj.TryGetPropertyValue("message", out var msg)) return content;
                if (msg is not JsonValue v || !v.TryGetValue<string>(out var s)) return content;
                unwrapped = true;
                return s ?? "";
            }
            catch
            {
                return content;   // Si no se puede analizar, se asume que no es una envoltura.
            }
        }

        /// <summary>Si supera el umbral, se almacena y solo se devuelve la cabecera; en los demás casos se devuelve el mismo objeto sin cambios.</summary>
        internal static CallToolResult Shrink(CallToolResult? result, string toolName, string target)
        {
            if (result == null) return result!;

            // Los resultados de error no se tocan: ya son cortos y son lo que el modelo más necesita
            // ver completo para autocorregirse.
            if (result.IsError ?? false) return result;

            int limit = McpServer.ResolvedMaxResponseChars();
            if (limit <= 0) return result;

            // Solo se procesa la forma «exactamente un bloque de texto». Los resultados con varios bloques,
            // imágenes o enlaces a recursos se dejan pasar: modificar una forma que no se entiende tiene
            // más probabilidad de estropearla que valor tiene el contexto ahorrado.
            var blocks = result.Content;
            if (blocks == null || blocks.Count != 1) return result;
            if (!(blocks[0] is TextContentBlock text)) return result;

            string full = text.Text ?? "";
            // Centinela inverso: si no supera el umbral, se devuelve aquí **la misma referencia de objeto**,
            // de modo que las respuestas por debajo del umbral no cambian ni un carácter (incluidos
            // StructuredContent, Meta y el tipo de bloque).
            if (full.Length <= limit) return result;

            // Atómico: almacenar y obtener la cabecera se hace bajo el mismo bloqueo. Si se hiciera en dos
            // pasos, el desalojo provocado por el Put de otro hilo entre ambos podría eliminar lo que
            // acabamos de guardar; Slice devolvería Error != null y Text="", y el modelo recibiría una
            // respuesta «correcta pero vacía»: el texto original no estaría ni en el contexto ni en el identificador.
            var (id, head) = ExportStore.PutAndSlice(toolName, target, full, limit);
            // fail-open: si ni siquiera se puede obtener la cabecera, se deja pasar la respuesta completa tal cual.
            // Gastar más contexto es aceptable; perder contenido no.
            if (head.Error != null) return result;

            var meta = new JsonObject
            {
                ["truncated"] = true,
                ["exportId"] = id,
                ["offset"] = 0,
                ["returned"] = head.Returned,
                ["totalLength"] = head.TotalLength,
                ["nextOffset"] = head.NextOffset.HasValue ? JsonValue.Create(head.NextOffset.Value) : null,
                ["eof"] = head.Eof,
                ["hint"] = $"Estos son los primeros {head.Returned} caracteres de la respuesta de {toolName}, de {head.TotalLength} en total. "
                         + $"**Si necesitas leer el texto completo tú mismo**: avanza con GetExport(exportId=\"{id}\", offset={head.NextOffset}), "
                         + "hasta que eof=true; cada página es un **fragmento de caracteres** y puede cortarse por la mitad de una línea o de un JSON; "
                         + "para analizarlo hay que concatenar primero todas las páginas y analizar después; no analices una sola página. "
                         + $"**Si el usuario quiere un archivo**: SaveExport(exportId=\"{id}\", outputPath=...) lo guarda en disco de una vez "
                         + "(solo devuelve la ruta, no el contenido, así que no la uses si necesitas ver el contenido tú mismo)."
            };

            var stub = new JsonObject
            {
                ["message"] = head.Text,
                ["meta"] = meta.DeepClone()
            };

            return new CallToolResult
            {
                IsError = false,
                // El contenido estructurado también debe sustituirse; de lo contrario el host seguiría enviando todo el texto original al modelo.
                StructuredContent = stub,
                Content = new List<ContentBlock>
                {
                    new TextContentBlock { Text = stub.ToJsonString() }
                }
            };
        }


    }
}