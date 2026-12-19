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
    /// Partial: herramientas de lectura y escritura de las direcciones iniciales de E/S del hardware.
    ///
    /// Es una operación de escritura sobre la **configuración de hardware**. Una dirección errónea no
    /// produce error de compilación; simplemente hace que el programa lea datos de otro módulo,
    /// por lo que la herramienta de escritura usa dryRun=true por defecto.
    ///
    /// El ResponseMessage de esta línea solo tiene Message + Meta y **no tiene el contrato de tres
    /// estados Outcome**: los fallos siempre lanzan McpException (con la misma forma que en McpServer.Blocks.cs)
    /// y solo el éxito devuelve normalmente un ResponseMessage.
    /// La única excepción es «se escribió pero no se puede volver a leer»: no es ni éxito ni fallo;
    /// véase el comentario sobre verified=false más abajo.
    /// </summary>
    public static partial class McpServer
    {
        #region io addresses

        [McpServerTool(Name = "GetDeviceItemIoAddresses"), Description(
            "[L2][Hardware] SOLO LECTURA. Lista las direcciones de E/S de un elemento de dispositivo (módulo de señales, placa de señales, "
            + "E/S integradas de la CPU). Devuelve cada dirección como ioType + startAddress + length en VALORES CRUDOS DEL MOTOR "
            + "(startAddress es el desplazamiento en bytes: %I2.0 es startAddress 2). Úsala para confirmar una dirección antes "
            + "y después de cambiarla. La ruta del elemento de dispositivo tiene el aspecto 'PLC_1/DI 8x24VDC_1'; se obtiene con GetDeviceItemTree.")]
        public static ResponseMessage GetDeviceItemIoAddresses(
            [Description("deviceItemPath: ruta en la estructura del proyecto hasta el elemento de dispositivo")] string deviceItemPath)
        {
            try
            {
                var addresses = Portal.GetDeviceItemAddresses(deviceItemPath);

                if (addresses == null)
                {
                    // «No conectado» y «el elemento de dispositivo no existe» devuelven ambos null, pero para
                    // quien llama son dos situaciones distintas; plantear las dos posibilidades por separado es más útil.
                    throw new McpException(
                        $"No se pueden leer las direcciones de '{deviceItemPath}': o no hay un proyecto conectado (primero Connect / AttachToOpenProject), "
                        + "o la ruta de este elemento de dispositivo no existe (confirma cada segmento con GetDeviceItemTree).",
                        null, McpErrorCode.InvalidParams);
                }

                var arr = new JsonArray();
                foreach (var a in addresses)
                {
                    arr.Add(new JsonObject
                    {
                        ["ioType"] = a.IoType,
                        ["startAddress"] = a.StartAddress,
                        ["length"] = a.Length
                    });
                }

                // El caso addresses==null (sin conexión / la ruta no existe) ya se ha descartado arriba con una excepción;
                // si se llega aquí, se tiene una lista real, y una lista vacía significa que «este elemento de
                // dispositivo realmente no ocupa E/S».
                // Con una lista vacía, no basta con decir «no hay». En la periferia descentralizada (serie ET200) y en
                // estaciones con bastidor, las direcciones suelen colgar de **subelementos** y no del propio
                // objeto módulo; responder solo «no hay ninguna dirección de E/S» haría pensar que la herramienta
                // no puede leerlas, y se acabaría revisando una configuración que no tiene ningún problema.
                var childHints = addresses.Count == 0
                    ? Portal.DescribeChildItemsWithAddresses(deviceItemPath)
                    : new System.Collections.Generic.List<string>();

                var msg = addresses.Count > 0
                    ? $"El elemento de dispositivo '{deviceItemPath}' tiene {addresses.Count} direcciones de E/S."
                    : childHints.Count > 0
                        ? $"El elemento de dispositivo '{deviceItemPath}' **no** tiene direcciones de E/S en su propio nivel, pero sus subelementos sí: "
                          + $"las direcciones cuelgan de los subelementos (frecuente en periferia descentralizada). Usa estas rutas: {string.Join("; ", childHints)}"
                        : $"El elemento de dispositivo '{deviceItemPath}' no tiene ninguna dirección de E/S, y sus subelementos directos tampoco. "
                          + "Es habitual cuando se trata de un bastidor, una fuente de alimentación o una interfaz, objetos que por naturaleza no ocupan E/S; "
                          + "si estás seguro de que debería tenerlas (por ejemplo, un módulo de periferia descentralizada), revisa la jerarquía con GetDeviceItemTree: "
                          + "las direcciones pueden estar en un nivel más profundo.";

                return new ResponseMessage
                {
                    Message = msg,
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["deviceItemPath"] = deviceItemPath,
                        ["addressCount"] = addresses.Count,
                        ["addresses"] = arr,
                        ["childItemsWithAddresses"] = new JsonArray(
                            childHints.Select(h => (JsonNode)JsonValue.Create(h)!).ToArray()),
                        ["note"] = "startAddress/length son valores originales del motor, sin ninguna conversión. startAddress es un desplazamiento en bytes."
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Unexpected error reading IO addresses of '{deviceItemPath}': {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "SetDeviceItemIoAddress"), Description(
            "[L2][Hardware][Destructive] Previsualiza o cambia la DIRECCIÓN INICIAL de E/S de un elemento de dispositivo "
            + "(p. ej., mover un módulo DI para que empiece en %I2.0 pasando startAddress=2). Por defecto dryRun=true. "
            + "startAddress es el desplazamiento en bytes CRUDO DEL MOTOR, no '2.0'. Escribe la configuración de hardware, así que un valor "
            + "erróneo NO provoca un fallo de compilación: el programa leerá en silencio un módulo distinto. Vuelve a leer con "
            + "GetDeviceItemIoAddresses, y después CompileSoftware y SaveProject. TIA rechaza los rangos de direcciones solapados "
            + "y notifica el motivo.")]
        public static ResponseMessage SetDeviceItemIoAddress(
            [Description("deviceItemPath: ruta en la estructura del proyecto hasta el elemento de dispositivo, p. ej. 'PLC_1/DI 8x24VDC_1'")] string deviceItemPath,
            [Description("ioType: Input, Output, Diagnosis o Substitute")] string ioType,
            [Description("startAddress: nueva dirección inicial como desplazamiento en bytes crudo del motor (%I2.0 -> 2)")] int startAddress,
            [Description("dryRun: true (por defecto) solo previsualiza el cambio; false lo escribe realmente")] bool dryRun = true)
        {
            try
            {
                // La validez del propio parámetro se comprueba antes de bifurcar. Si se dejara en la rama
                // dryRun=false, la simulación diría «se puede cambiar» ante cualquier número negativo y
                // fallaría solo al escribir de verdad, de modo que la simulación sería engañosa.
                if (startAddress < 0)
                {
                    throw new McpException(
                        $"startAddress no puede ser negativo (se recibió {startAddress}). Es el desplazamiento en bytes crudo del motor: "
                        + "%I2.0 corresponde a startAddress=2; no lo escribas como \"2.0\".",
                        null, McpErrorCode.InvalidParams);
                }

                if (dryRun)
                {
                    // La previsualización también debe localizar el elemento de verdad; de lo contrario,
                    // «la previsualización pasa pero la escritura real falla» no tendría ningún sentido.
                    var current = Portal.GetDeviceItemAddresses(deviceItemPath);
                    if (current == null)
                    {
                        throw new McpException(
                            $"No se pueden leer las direcciones de '{deviceItemPath}': o no hay un proyecto conectado (primero Connect / AttachToOpenProject), "
                            + "o la ruta de este elemento de dispositivo no existe (confirma cada segmento con GetDeviceItemTree).",
                            null, McpErrorCode.InvalidParams);
                    }

                    var match = current.FirstOrDefault(
                        x => string.Equals(x.IoType, ioType, StringComparison.OrdinalIgnoreCase));

                    if (match == null)
                    {
                        // En esta línea no existe el nivel Outcome=Failure, así que la conclusión «la simulación
                        // dice que no se puede cambiar» solo puede expresarse lanzando una excepción:
                        // devolver un ResponseMessage normal lo leería quien llama como «comprobación previa superada».
                        var have = current.Count == 0
                            ? "(ninguna)"
                            : string.Join(" / ", current.Select(x => x.IoType).Distinct());
                        throw new McpException(
                            $"[dryRun] No se puede cambiar: '{deviceItemPath}' no tiene direcciones de tipo {ioType}; las que tiene son {have}.",
                            null, McpErrorCode.InvalidParams);
                    }

                    var preview = match.StartAddress == startAddress
                        ? $"[dryRun] No hace falta modificar: la dirección inicial de {ioType} ya es {startAddress}."
                        : $"[dryRun] Se cambiará la dirección inicial de {ioType} de '{deviceItemPath}' de "
                          + $"{match.StartAddress} a {startAddress} (length={match.Length} no cambia). "
                          + "Cuando todo sea correcto, usa dryRun=false para escribirla realmente. "
                          + "Atención: si la dirección se solapa con otros módulos, TIA solo lo determina al escribir de verdad.";

                    return new ResponseMessage
                    {
                        Message = preview,
                        Meta = new JsonObject
                        {
                            ["timestamp"] = DateTime.Now,
                            // Si dryRun llega hasta aquí, se ha verificado en esta simulación todo lo que
                            // correspondía (TIA solo determina si las direcciones se solapan al escribir de verdad,
                            // algo que el Message ya indica). Los casos en que no se puede cambiar ya se han
                            // descartado arriba con una excepción.
                            ["dryRun"] = true,
                            ["feasible"] = true,
                            ["deviceItemPath"] = deviceItemPath,
                            ["ioType"] = ioType,
                            ["requestedStartAddress"] = startAddress,
                            ["currentStartAddress"] = match.StartAddress,
                            ["currentLength"] = match.Length
                        }
                    };
                }

                var (ok, message, before, after) =
                    Portal.SetDeviceItemStartAddress(deviceItemPath, ioType, startAddress);

                if (!ok)
                {
                    // Dirección fuera de rango / solapada / módulo bloqueado / la ruta no existe: Portal ya ha
                    // escrito en message **qué paso concreto no se cumple**; se relanza tal cual y nunca se
                    // devuelve un ResponseMessage que parezca un éxito.
                    throw new McpException(
                        $"SetDeviceItemIoAddress failed for '{deviceItemPath}' ({ioType} -> {startAddress}): {message}",
                        null, McpErrorCode.InvalidParams);
                }

                var meta = new JsonObject
                {
                    ["timestamp"] = DateTime.Now,
                    ["dryRun"] = false,
                    ["deviceItemPath"] = deviceItemPath,
                    ["ioType"] = ioType,
                    ["requestedStartAddress"] = startAddress,
                    ["beforeStartAddress"] = before?.StartAddress,
                    ["afterStartAddress"] = after?.StartAddress,
                    ["length"] = after?.Length ?? before?.Length,
                    // after es lo que se vuelve a leer tras escribir, y es la prueba de que «la dirección
                    // realmente cambió». Si ok=true pero no se puede volver a leer after, no se puede responder
                    // si se cambió o no: no es ni éxito ni fallo. Esta línea no tiene el nivel Unknown, así que
                    // se dice con honestidad mediante verified=false + «no verificado» en el Message.
                    ["verified"] = after != null
                };

                if (after != null)
                {
                    meta["nextActions"] = new JsonArray
                    {
                        "CompileSoftware: un cambio de hardware solo cuenta si se ha compilado",
                        "SaveProject: guarda después de compilar con 0 errores",
                        "GetDeviceItemIoAddresses: una lectura independiente para la confirmación final"
                    };
                }

                return new ResponseMessage
                {
                    Message = after != null
                        ? message
                        : $"⚠ No verificado: {message} — la llamada de escritura no devolvió error, pero no se puede volver a leer la dirección modificada, "
                          + "así que **no se puede confirmar** que la dirección haya cambiado de verdad. Compruébalo con GetDeviceItemIoAddresses o en la interfaz de TIA; "
                          + "hasta entonces, no lo des por terminado.",
                    Meta = meta
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Unexpected error setting IO address of '{deviceItemPath}': {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }

        #endregion
    }
}
