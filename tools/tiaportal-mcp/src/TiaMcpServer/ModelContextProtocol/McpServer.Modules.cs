using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Linq;
using System.Text.Json.Nodes;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Herramientas para insertar submódulos en una CPU o bastidor existente: placas SB, módulos SM y módulos CM.
    ///
    /// Usan una API Openness distinta de AddDevice / AddDeviceWithFallback y tienen fallos diferentes, por lo que se separan.
    /// Para cambiar la dirección inicial después de insertarlos, use SetDeviceItemIoAddress; estas herramientas no modifican direcciones.
    ///
    /// ResponseMessage solo contiene Message + Meta:
    /// los fallos confirmados generan McpException, con su categoría y attempts en el mensaje para conservar el diagnóstico.
    /// Reason=VerifyFailed indica que no se ha podido confirmar la inserción; véase el comentario correspondiente.
    /// </summary>
    public static partial class McpServer
    {
        #region Inserción de submódulos

        [McpServerTool(Name = "GetDevicePlugLocations"), Description(
            "[L2][Hardware] SOLO LECTURA. Enumera las ranuras de un elemento de dispositivo: las LIBRES "
            + "(según TIA en tiempo de ejecución) y las OCUPADAS (nombre, referencia y si están integradas). "
            + "Ejecútela ANTES de insertar una placa SB, un módulo SM o un módulo CM para obtener de TIA "
            + "el número de ranura, sin adivinarlo: varía según la familia de CPU y este servidor nunca lo fija en código. "
            + "Una placa SB se inserta en la propia CPU; proporcione su ruta "
            + "(por ejemplo, 'PLC_1'). Obtenga las rutas con GetDeviceItemTree.")]
        public static ResponseMessage GetDevicePlugLocations(
            [Description("deviceItemPath: ruta del elemento de dispositivo receptor, por ejemplo, 'PLC_1' para una CPU")] string deviceItemPath)
        {
            try
            {
                var slots = Portal.GetDevicePlugLocations(deviceItemPath);

                if (slots == null)
                {
                    // Tanto la falta de conexión como una ruta inexistente producen null; explica ambas causas al cliente.
                    throw new McpException(
                        $"No se pueden leer las ranuras de '{deviceItemPath}': no hay un proyecto conectado (ejecute Connect y después AttachToOpenProject), "
                        + "o la ruta del elemento no existe (compruebe cada segmento con GetDeviceItemTree).",
                        null, McpErrorCode.InvalidParams);
                }

                var (free, occupied) = slots.Value;

                var freeArr = new JsonArray();
                foreach (var f in free)
                {
                    freeArr.Add(new JsonObject
                    {
                        ["positionNumber"] = f.PositionNumber,
                        ["label"] = f.Label
                    });
                }

                var occArr = new JsonArray();
                foreach (var o in occupied)
                {
                    occArr.Add(new JsonObject
                    {
                        ["positionNumber"] = o.PositionNumber,
                        ["name"] = o.Name,
                        ["isPlugged"] = o.IsPlugged,
                        ["isBuiltIn"] = o.IsBuiltIn,
                        ["typeIdentifier"] = o.TypeIdentifier
                    });
                }

                // Informa de la ocupación real que comunica TIA en tiempo de ejecución, sin inferencias.
                var msg = free.Count == 0
                    ? $"'{deviceItemPath}' no tiene ranuras libres ({occupied.Count} ocupadas)."
                    : $"'{deviceItemPath}' tiene {free.Count} ranuras libres y {occupied.Count} ocupadas.";

                return new ResponseMessage
                {
                    Message = msg,
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["deviceItemPath"] = deviceItemPath,
                        ["freeSlotCount"] = free.Count,
                        ["freeSlots"] = freeArr,
                        ["occupiedSlots"] = occArr,
                        ["note"] = "Proporcione positionNumber directamente a PlugDeviceItem. TIA comunica las ranuras libres en tiempo de ejecución; "
                                 + "el servicio no fija en código tablas de ranuras para ninguna CPU."
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Error inesperado al leer las ranuras de '{deviceItemPath}': {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "PlugDeviceItem"), Description(
            "[L2][Hardware][Destructive] Inserta un SUBMÓDULO en un dispositivo existente: placa SB (por ejemplo, SB 1221 "
            + "6ES7221-3BD30-0XB0), módulo SM o módulo CM. Corresponde a 'InsertDeviceItem' / "
            + "'AddSignalBoard': AddDevice solo crea estaciones completas, no inserta placas en una CPU. "
            + "El valor predeterminado dryRun=true ejecuta una comprobación REAL de viabilidad (CanPlugNew) sin escribir. "
            + "Use positionNumber=-1 para seleccionar una ranura libre comunicada por TIA; nunca se fijan en código. "
            + "Consúltelas con GetDevicePlugLocations. Tras insertar el módulo, se vuelve a leer y "
            + "verificar (IsPlugged, nombre y ranura). NO establece direcciones: para empezar en %I2.0, "
            + "ejecute después SetDeviceItemIoAddress con startAddress=2, luego CompileSoftware y SaveProject. "
            + "Categorías de error: SlotOccupied, SlotNotAvailable, OrderNumberNotFound, "
            + "NotSupportedByDevice, PlugFailed, VerifyFailed.")]
        public static ResponseMessage PlugDeviceItem(
            [Description("deviceItemPath: elemento receptor. Una placa SB se inserta en la propia CPU, por ejemplo, 'PLC_1'")] string deviceItemPath,
            [Description("orderNumber: MLFB del módulo, por ejemplo, '6ES7221-3BD30-0XB0', con o sin espacio. También admite el identificador completo 'OrderNumber:.../V1.1'")] string orderNumber,
            [Description("version: versión del módulo o firmware, por ejemplo, 'V1.1'. Vacío permite a TIA elegir el valor predeterminado")] string version = "",
            [Description("positionNumber: ranura de destino. -1 (predeterminado) selecciona la primera ranura libre que TIA acepte")] int positionNumber = -1,
            [Description("name: nombre del nuevo módulo. Vacío genera uno automáticamente sin duplicar los nombres de elementos hermanos")] string name = "",
            [Description("dryRun: true (predeterminado) solo comprueba la viabilidad mediante CanPlugNew; false realiza la inserción")] bool dryRun = true)
        {
            try
            {
                var r = Portal.PlugSubmodule(deviceItemPath, orderNumber, version, positionNumber, name, dryRun);

                // Reason=VerifyFailed indica que no se pudo localizar el módulo tras insertarlo para confirmar el resultado.
                // No permite afirmar éxito ni fallo. Como no hay un estado Unknown,
                // no genera una excepción: informa de la falta de verificación mediante verified=false.
                var unverified = !r.Ok && string.Equals(r.Reason, "VerifyFailed", StringComparison.Ordinal);

                if (!r.Ok && !unverified)
                {
                    // Las demás categorías son fallos confirmados. Incluye attempts en el mensaje de la excepción;
                    // de lo contrario desaparecería junto con Meta y se perdería el diagnóstico.
                    var attemptText = r.Attempts.Count == 0
                        ? ""
                        : " | attempts: " + string.Join("; ", r.Attempts.Take(20));
                    throw new McpException(
                        $"Error en PlugDeviceItem [{r.Reason}]: {r.Message}{attemptText}",
                        null, McpErrorCode.InvalidParams);
                }

                var attempts = new JsonArray();
                foreach (var a in r.Attempts)
                {
                    attempts.Add(a);
                }

                var meta = new JsonObject
                {
                    ["timestamp"] = DateTime.Now,
                    ["dryRun"] = dryRun,
                    // La categoría es un campo estructurado para el cliente; no debe aparecer solo en el texto del mensaje.
                    ["reason"] = r.Reason,
                    ["verified"] = !unverified,
                    ["deviceItemPath"] = deviceItemPath,
                    ["orderNumber"] = orderNumber,
                    ["version"] = version,
                    ["requestedPositionNumber"] = positionNumber,
                    ["resolvedTypeIdentifier"] = r.TypeIdentifier,
                    ["resolvedPositionNumber"] = r.PositionNumber,
                    ["attempts"] = attempts
                };

                if (r.FreeSlots != null)
                {
                    var freeArr = new JsonArray();
                    foreach (var f in r.FreeSlots)
                    {
                        freeArr.Add(new JsonObject
                        {
                            ["positionNumber"] = f.PositionNumber,
                            ["label"] = f.Label
                        });
                    }

                    meta["freeSlots"] = freeArr;
                }

                if (r.Plugged != null)
                {
                    meta["plugged"] = new JsonObject
                    {
                        ["name"] = r.Plugged.Name,
                        ["positionNumber"] = r.Plugged.PositionNumber,
                        ["isPlugged"] = r.Plugged.IsPlugged,
                        ["typeIdentifier"] = r.Plugged.TypeIdentifier
                    };
                }

                if (r.Addresses != null)
                {
                    var addrArr = new JsonArray();
                    foreach (var a in r.Addresses)
                    {
                        addrArr.Add(new JsonObject
                        {
                            ["ioType"] = a.IoType,
                            ["startAddress"] = a.StartAddress,
                            ["length"] = a.Length
                        });
                    }

                    meta["addresses"] = addrArr;
                }

                if (r.Ok && !dryRun)
                {
                    meta["nextActions"] = new JsonArray
                    {
                        "SetDeviceItemIoAddress: para empezar las entradas en %I2.0, use startAddress=2 (esta herramienta no cambia direcciones)",
                        "CompileSoftware: los cambios de hardware deben superar la compilación",
                        "SaveProject: guarde después de compilar con 0 errores"
                    };
                }

                return new ResponseMessage
                {
                    Message = unverified
                        ? $"⚠ Sin verificar: {r.Message}. Ya se ha llamado a PlugNew y el módulo **podría estar insertado**, "
                          + "pero falló la lectura de comprobación y no se puede confirmar el resultado. Compruébelo con GetDevicePlugLocations o en TIA antes de continuar; "
                          + "no reintente directamente, ya que podría duplicar la inserción."
                        : r.Message,
                    Meta = meta
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Error inesperado al insertar '{orderNumber}' en '{deviceItemPath}': {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }

        #endregion
    }
}
