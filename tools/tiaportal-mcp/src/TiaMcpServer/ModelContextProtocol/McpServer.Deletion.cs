using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json.Nodes;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Partial: familia de borrado — bloques de programa (incluidos DB globales / DB de instancia / FB / FC / OB),
    /// tablas de variables PLC y tipos de datos de usuario.
    /// Las tres herramientas siguen la misma especificación: dryRun es true por defecto, la ruta debe ser exacta,
    /// la previsualización debe explicar con claridad el coste y, tras el borrado real, hay que volver a leer
    /// para confirmar que el objeto ya no existe.
    ///
    /// Sobre el criterio de «éxito» (el punto donde esta familia puede resultar más engañosa):
    /// el ResponseMessage de esta línea solo tiene Message/Meta, sin Outcome de tres estados, así que «borrado con éxito» y
    /// «se borró, pero no se obtuvo el criterio clave» solo se distinguen mediante Message + Warnings. Reglas fijas:
    ///   · Si Portal lanza una excepción → aquí se convierte en McpException; **nunca** se absorbe en un Message vacío que informe de éxito;
    ///   · Si la relectura posterior al borrado no confirma que el objeto ha desaparecido → Ok=false + el mensaje indica expresamente «no verificado»; no cuenta como éxito;
    ///   · Si en la previsualización dryRun no se obtienen las referencias cruzadas → Ok sigue siendo true (la previsualización en sí se ha realizado),
    ///     pero el mensaje y Warnings deben indicar que «no encontrarlas ≠ que nadie lo use», para que no se interprete como «confirmado, se puede borrar».
    /// </summary>
    public static partial class McpServer
    {
        #region delete blocks / tag tables / types

        [McpServerTool(Name = "DeletePlcBlock"), Description(
            "[L2][PLC-Software][Destructive] Previsualiza o elimina exactamente un bloque PLC por su ruta exacta, incluidos "
            + "los bloques dentro de grupos anidados. ESTA ES TAMBIÉN LA HERRAMIENTA PARA ELIMINAR UN BLOQUE DE DATOS: DB global, DB de instancia, "
            + "DB ARRAY, FB, FC y OB son todos bloques PLC, por lo que no existe una herramienta aparte DeleteGlobalDb / DeleteDb / "
            + "DeleteFunctionBlock: usa esta. Por defecto dryRun=true, que no cambia nada e informa "
            + "del destino resuelto junto con sus referencias cruzadas. Nunca elimina automáticamente DB de instancia ni llamadores. "
            + "Antes de dryRun=false, revisa las referencias cruzadas previsualizadas (o ejecuta GetCrossReferences) "
            + "y haz una copia de seguridad del bloque con ExportBlock / ExportBlocks; compila con CompileSoftware tras el borrado y "
            + "antes de SaveProject. Se rechazan las expresiones regulares y los comodines. Para eliminar una tabla de variables usa DeletePlcTagTable; "
            + "para un UDT, DeletePlcType.")]
        public static ResponseJsonReport DeletePlcBlock(
            [Description("softwarePath: ruta en la estructura del proyecto hasta el software PLC, p. ej. 'PLC_1'")] string softwarePath,
            [Description("blockPath: ruta exacta del bloque, p. ej. 'DB_Test' o 'GroupA/FB_Motor'. Se rechazan las expresiones regulares y los comodines.")] string blockPath,
            [Description("dryRun: true (por defecto) solo resuelve e informa del destino; false ejecuta Delete() y verifica que el bloque ya no existe")] bool dryRun = true)
        {
            try
            {
                var data = Portal.DeletePlcBlock(softwarePath, blockPath, dryRun);
                bool crossRefOk = data["crossReferenceAvailable"]?.GetValue<bool>() ?? false;
                int? pinned = data["pinnedBlockNumber"]?.GetValue<int>();

                // 🔴 El número de bloque explícito se pierde **en el momento del borrado**; avisar después llega tarde:
                // se fija un FB en 103 (AutoNumber=false) → se borra → se reconstruye desde la misma fuente externa →
                // el bloque nuevo recibe un número asignado automáticamente, el 103 no vuelve, y las asociaciones de los
                // DB de instancia que dependían de él se rompen, todo sin ningún error.
                // «No borrar y regenerar directamente sobre el bloque existente» es seguro, porque la numeración se conserva tal cual; por eso lo que hay
                // que decir aquí no es «no borres», sino «lo borrado no se recupera; si quieres conservar el número, no borres».
                string? pinnedWarning = pinned == null ? null
                    : $"Este bloque tiene fijado el número de bloque explícito {pinned} (AutoNumber=false). "
                      + (dryRun ? "En cuanto se borre de verdad, este número se pierde — " : "Este número se ha perdido junto con el bloque — ")
                      + "al reconstruirlo desde una fuente externa, el bloque nuevo recibirá un número asignado automáticamente, las asociaciones de los DB de instancia que dependían del número original se romperán y no habrá ningún error. "
                      + "Si solo quieres actualizar el contenido del bloque, no lo borres: ejecuta GenerateBlocksFromExternalSource directamente sobre el bloque existente y la numeración se conservará. "
                      + $"Si de verdad hay que borrar y reconstruir, tras la reconstrucción restablece el número con InvokeObject: SetAttribute(\"AutoNumber\", false) y después SetAttribute(\"Number\", {pinned}).";

                return BuildDeletionReport(
                    data, dryRun, crossRefOk,
                    objectLabel: $"el bloque de programa '{data["resolvedBlockPath"]}'",
                    dryRunTail: "Cuando todo sea correcto, usa dryRun=false para borrarlo realmente.",
                    extraWarning: pinnedWarning,
                    nextActions: dryRun
                        ? new JsonArray
                        {
                            "ExportBlock / ExportBlocks: antes de borrar, exporta este bloque como copia de seguridad",
                            "GetCrossReferences: comprueba uno por uno quién más lo llama",
                            "Tras confirmarlo, DeletePlcBlock(dryRun=false)"
                        }
                        : new JsonArray
                        {
                            "CompileSoftware: comprueba si los llamadores han quedado con referencias colgantes",
                            "SaveProject: guarda cuando todo sea correcto"
                        });
            }
            catch (PortalException pex)
            {
                throw new McpException(
                    $"Failed deleting PLC block '{blockPath}' [{pex.Code}]: {pex.Message}",
                    pex, McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Unexpected error deleting PLC block '{blockPath}': {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "DeletePlcTagTable"), Description(
            "[L2][PLC-Software][Destructive] Previsualiza o elimina UNA tabla de variables PLC (tabla de variables / lista de variables) "
            + "por su nombre, incluidas las tablas anidadas en grupos de usuario. Por defecto dryRun=true, que solo informa de lo que "
            + "contiene la tabla y no elimina nada. PELIGRO: eliminar una tabla de variables elimina los SÍMBOLOS de todas "
            + "las variables que contiene. Los paneles HMI enlazan las variables PLC por nombre simbólico, así que el PLC puede seguir compilando "
            + "sin errores mientras el HMI pierde sus enlaces en silencio: revisa siempre antes la lista de variables y las referencias cruzadas previsualizadas. "
            + "Se rechaza la tabla de variables predeterminada (IsDefault). Se intenta obtener las referencias cruzadas, pero puede que no estén disponibles "
            + "a nivel de tabla de variables; la respuesta indica explícitamente si se obtuvieron. Se rechazan las expresiones regulares y los "
            + "comodines. Haz antes una copia de seguridad con ExportPlcTagTable.")]
        public static ResponseJsonReport DeletePlcTagTable(
            [Description("softwarePath: ruta en la estructura del proyecto hasta el software PLC, p. ej. 'PLC_1'")] string softwarePath,
            [Description("tagTableName: nombre simple de la tabla, o la ruta calificada con el grupo devuelta por GetPlcTagTables (p. ej. 'Drives/VFD tags'). Se rechazan las expresiones regulares y los comodines.")] string tagTableName,
            [Description("dryRun: true (por defecto) solo resuelve la tabla y lista su contenido; false ejecuta Delete() y verifica que la tabla ya no existe")] bool dryRun = true)
        {
            try
            {
                var data = Portal.DeletePlcTagTable(softwarePath, tagTableName, dryRun);
                int tagCount = data["tagCount"]?.GetValue<int>() ?? 0;
                bool crossRefOk = data["crossReferenceAvailable"]?.GetValue<bool>() ?? false;

                var report = BuildDeletionReport(
                    data, dryRun, crossRefOk,
                    objectLabel: $"la tabla de variables '{data["resolvedTagTablePath"]}' ({tagCount} variables)",
                    dryRunTail: "Cuando todo sea correcto, usa dryRun=false para borrarla realmente.",
                    extraWarning: null,
                    nextActions: dryRun
                        ? new JsonArray
                        {
                            "ExportPlcTagTable: antes de borrar, exporta esta tabla como copia de seguridad",
                            "GetCrossReferences de cada bloque relacionado: las referencias cruzadas a nivel de tabla pueden no estar disponibles, a nivel de bloque sí",
                            "Tras confirmarlo, DeletePlcTagTable(dryRun=false)"
                        }
                        : new JsonArray
                        {
                            "CompileSoftware: comprueba si ha quedado algún enlace roto en el lado PLC",
                            "⚠️ La compilación no detecta los enlaces de símbolos del lado HMI; comprueba por separado las variables de las pantallas",
                            "SaveProject: guarda cuando todo sea correcto"
                        });

                report.Meta!["tagCount"] = tagCount;
                return report;
            }
            catch (PortalException pex)
            {
                throw new McpException(
                    $"Failed deleting PLC tag table '{tagTableName}' [{pex.Code}]: {pex.Message}",
                    pex, McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Unexpected error deleting PLC tag table '{tagTableName}': {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "DeletePlcType"), Description(
            "[L2][PLC-Software][Destructive] Previsualiza o elimina UN tipo de datos de usuario PLC (UDT / PlcType) por su ruta "
            + "exacta. Por defecto dryRun=true. Eliminar un UDT rompe todos los DB y las interfaces de bloque declarados con él, "
            + "por lo que la previsualización informa de sus referencias cruzadas (GetCrossReferences funciona a nivel de tipo) antes de que "
            + "te comprometas: revísalas primero. Se rechazan las expresiones regulares y los comodines. Exporta antes el tipo con ExportType "
            + "y ejecuta CompileSoftware después.")]
        public static ResponseJsonReport DeletePlcType(
            [Description("softwarePath: ruta en la estructura del proyecto hasta el software PLC, p. ej. 'PLC_1'")] string softwarePath,
            [Description("typePath: ruta exacta del UDT, p. ej. 'UDT_Motor' o 'GroupA/UDT_Motor'. Se rechazan las expresiones regulares y los comodines.")] string typePath,
            [Description("dryRun: true (por defecto) solo resuelve el tipo e informa de sus referencias cruzadas; false ejecuta Delete() y verifica que el tipo ya no existe")] bool dryRun = true)
        {
            try
            {
                var data = Portal.DeletePlcType(softwarePath, typePath, dryRun);
                bool crossRefOk = data["crossReferenceAvailable"]?.GetValue<bool>() ?? false;

                return BuildDeletionReport(
                    data, dryRun, crossRefOk,
                    objectLabel: $"el UDT '{typePath}'",
                    dryRunTail: "Cuando todo sea correcto, usa dryRun=false para borrarlo realmente.",
                    extraWarning: null,
                    nextActions: dryRun
                        ? new JsonArray
                        {
                            "ExportType: antes de borrar, exporta este UDT como copia de seguridad",
                            "GetCrossReferences: comprueba qué otros DB / bloques lo usan como tipo de datos",
                            "Tras confirmarlo, DeletePlcType(dryRun=false)"
                        }
                        : new JsonArray
                        {
                            "CompileSoftware: los DB / bloques que se queden sin la definición del tipo se detectarán aquí",
                            "SaveProject: guarda cuando todo sea correcto"
                        });
            }
            catch (PortalException pex)
            {
                throw new McpException(
                    $"Failed deleting PLC type '{typePath}' [{pex.Code}]: {pex.Message}",
                    pex, McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Unexpected error deleting PLC type '{typePath}': {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }

        /// <summary>
        /// Informe final compartido por las tres herramientas de borrado. Se ha extraído porque el criterio de «qué cuenta como éxito» debe ser
        /// exactamente el mismo en los tres sitios: si se escribiera por separado, tarde o temprano en alguno faltaría la redacción sobre
        /// «relectura no confirmada» o «referencias cruzadas no encontradas», y eso es justamente el punto crítico de esta familia.
        /// </summary>
        private static ResponseJsonReport BuildDeletionReport(
            JsonObject data, bool dryRun, bool crossRefOk,
            string objectLabel, string dryRunTail, string? extraWarning, JsonArray nextActions)
        {
            bool deleted = data["deleted"]?.GetValue<bool>() ?? false;
            bool verifiedAbsent = data["verifiedAbsent"]?.GetValue<bool>() ?? false;

            var warnings = new List<string>();
            if (data["warnings"] is JsonArray raw)
            {
                warnings.AddRange(raw.Select(w => w?.GetValue<string>()).Where(w => w != null)!);
            }
            if (extraWarning != null) warnings.Add(extraWarning);

            string message;
            bool ok;
            if (dryRun)
            {
                // Ruta de previsualización: el proyecto no se ha tocado en absoluto. Las referencias cruzadas son todo el valor
                // de la previsualización, y si no se obtienen hay que decirlo con claridad; de lo contrario «éxito» se leería como
                // «confirmado, se puede borrar», el error de nivel más costoso en las herramientas de borrado.
                ok = true;
                message = $"[dryRun] No se ha realizado ningún cambio. Destino: {objectLabel}, "
                        + (crossRefOk
                            ? $"{data["crossReferenceCount"]} referencias cruzadas (véase data.crossReferences). "
                            : "⚠️ no se han podido obtener las referencias cruzadas — esto no equivale a que nadie lo referencie; compruébalo antes por tu cuenta. ")
                        + dryRunTail;
            }
            else if (deleted && verifiedAbsent)
            {
                ok = true;
                message = $"Se ha eliminado {objectLabel} y se ha vuelto a leer para confirmar que realmente ya no existe.";
            }
            else
            {
                // Si se llega aquí, Delete() se ha llamado pero la relectura no ha podido confirmar que el objeto haya desaparecido. Nunca se notifica como éxito.
                ok = false;
                message = $"⚠️ No verificado: no se puede confirmar el resultado del borrado ({objectLabel}; deleted={deleted}, verifiedAbsent={verifiedAbsent}). "
                        + "Confirma manualmente en TIA si el objeto sigue existiendo y no continúes como si «ya estuviera eliminado».";
                warnings.Add("La confirmación mediante relectura posterior al borrado no se ha superado; este resultado no es fiable.");
            }

            return new ResponseJsonReport
            {
                Ok = ok,
                Message = message,
                Data = data,
                Warnings = warnings.Count > 0 ? warnings.ToArray() : null,
                Meta = new JsonObject
                {
                    ["timestamp"] = DateTime.Now,
                    ["success"] = ok,
                    ["dryRun"] = dryRun,
                    ["deleted"] = deleted,
                    ["verifiedAbsent"] = verifiedAbsent,
                    ["crossReferenceAvailable"] = crossRefOk,
                    ["nextActions"] = nextActions
                }
            };
        }

        #endregion
    }
}
