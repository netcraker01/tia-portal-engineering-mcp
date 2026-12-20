using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Text.Json.Nodes;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    // Operaciones sobre grupos de bloques, separadas para no ampliar el archivo principal McpServer.
    // Permiten gestionar grupos desde MCP:
    //   - CreatePlcBlockGroup: creación nativa de grupos de usuario, incluidos grupos anidados.
    //   - MoveBlockToGroup: organización de bloques mediante exportación, eliminación e importación,
    //     porque Openness no proporciona una API para cambiar su grupo padre.
    public static partial class McpServer
    {
        [McpServerTool(Name = "CreatePlcBlockGroup"), Description("[L2][PLC-Software] Crea un grupo o carpeta de bloques de programa, que puede estar anidado, creando los grupos padres que falten en la ruta. Es idempotente: devuelve ok si el grupo ya existe. groupPath utiliza separadores '/' relativos a la raíz 'Program blocks', por ejemplo, '01_Control manual/Interfaz manual-automático/Automático'. Requiere: Connect + OpenProject. Utilízala para preparar las carpetas de capas Control manual/Interfaz manual-automático/Automático y luego MoveBlockToGroup para organizar los bloques en ellas.")]
        public static ResponseMessage CreatePlcBlockGroup(
            [Description("softwarePath: ruta del software PLC, por ejemplo, 'PLC_1'")] string softwarePath,
            [Description("groupPath: ruta del grupo bajo Program blocks, separada por '/', por ejemplo, '01_Control manual/Interfaz manual-automático/Automático'")] string groupPath)
        {
            try
            {
                var group = Portal.EnsurePlcBlockGroup(softwarePath, groupPath, out var created);
                if (group == null)
                {
                    throw new McpException($"No se pudo crear el grupo de bloques '{groupPath}': no se encontró PlcSoftware en '{softwarePath}'", McpErrorCode.InvalidParams);
                }
                return new ResponseMessage
                {
                    Message = created.Count > 0
                        ? $"Grupo de bloques PLC '{groupPath}' preparado (creados: {string.Join(", ", created)})"
                        : $"El grupo de bloques PLC '{groupPath}' ya existía",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["createdCount"] = created.Count
                    }
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, $"Error al crear el grupo de bloques PLC '{groupPath}' [{pex.Code}]: {pex.Message}");
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Error inesperado al crear el grupo de bloques PLC '{groupPath}': {ex.Message}");
            }
        }

        [McpServerTool(Name = "MoveBlockToGroup"), Description("[L2][PLC-Software] Mueve/organiza un bloque existente en un grupo de bloques de programa (encontrado en cualquier parte por nombre exacto). Openness no puede reparentar un bloque, así que esto exporta el bloque, lo borra y lo reimporta en el grupo destino (SIMATIC SD .s7dcl preferido, XML SimaticML como alternativa para STL/lenguaje mixto). El número de bloque y las referencias se preservan. autoCreateGroup crea la ruta del grupo destino si falta. Requiere: Connect + OpenProject + bloque consistente (compila primero). Tras mover, llama a CompileAndDiagnosePlc para confirmar 0 errores. Nota: evita mover OBs con bindings de eventos mediante esta ida y vuelta.")]
        public static ResponseMessage MoveBlockToGroup(
            [Description("softwarePath: ruta del software PLC, por ejemplo, 'PLC_1'")] string softwarePath,
            [Description("blockName: nombre exacto del bloque que se moverá; se busca en todos los grupos")] string blockName,
            [Description("targetGroupPath: grupo de destino bajo Program blocks, separado por '/', por ejemplo, '02_Interfaz manual-automático'")] string targetGroupPath,
            [Description("autoCreateGroup: crea la ruta de destino si no existe. PREDETERMINADO FALSE: la llamada falla e indica la ruta ausente")] bool autoCreateGroup  = false)
        {
            try
            {
                var summary = Portal.MoveBlockToGroup(softwarePath, blockName, targetGroupPath, autoCreateGroup);
                return new ResponseMessage
                {
                    Message = summary,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, $"Error al mover el bloque '{blockName}' a '{targetGroupPath}' [{pex.Code}]: {pex.Message}");
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Error inesperado al mover el bloque '{blockName}' a '{targetGroupPath}': {ex.Message}");
            }
        }

        [McpServerTool(Name = "DeleteBlock"), Description("[L2][PLC-Software] Elimina un bloque PLC por su nombre exacto (buscado en todos los grupos de bloques de programa). Es idempotente para bloques ausentes: si no se encuentra el bloque, informa de que no se ha encontrado con success=true en lugar de producir un error. Requiere: Connect + OpenProject. Después de eliminarlo, llama a CompileAndDiagnosePlc para confirmar que el proyecto sigue compilando. La eliminación es destructiva y no se puede deshacer salvo que se vuelva a importar el código fuente exportado del bloque, así que elimina solo bloques que te pertenezcan o hayas creado.")]
        public static ResponseMessage DeleteBlock(
            [Description("softwarePath: ruta del software PLC, por ejemplo, 'PLC_1'")] string softwarePath,
            [Description("blockName: nombre exacto del bloque que se eliminará; se busca en todos los grupos")] string blockName)
        {
            try
            {
                var deleted = Portal.DeleteBlock(softwarePath, blockName);
                return new ResponseMessage
                {
                    Message = deleted
                        ? $"Bloque '{blockName}' eliminado de '{softwarePath}'"
                        : $"No se encontró el bloque '{blockName}' en '{softwarePath}' (no hay nada que eliminar)",
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true, ["deleted"] = deleted }
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, $"Error al eliminar el bloque '{blockName}' [{pex.Code}]: {pex.Message}");
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Error inesperado al eliminar el bloque '{blockName}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "SetBlockNumber"), Description("[L2][PLC-Software] Establece el atributo 'Number' (número) de un bloque PLC por nombre exacto. El número debe permanecer único dentro del software PLC (precomprobado; un duplicado se rechaza con un error claro). Devuelve el número anterior. Requiere: Connect + OpenProject. Después de cambiar, llama a CompileAndDiagnosePlc. ADVERTENCIA: cambiar el número de un bloque puede romper referencias cruzadas si otro código llama al bloque por (tipo, número anterior) —— verifica las referencias después.")]
        public static ResponseMessage SetBlockNumber(
            [Description("softwarePath: ruta del software PLC, por ejemplo, 'PLC_1'")] string softwarePath,
            [Description("blockName: nombre exacto del bloque cuyo número se cambiará")] string blockName,
            [Description("number: nuevo número de bloque (int, debe ser único en el PLC)")] int number)
        {
            try
            {
                var previous = Portal.SetBlockNumber(softwarePath, blockName, number);
                return new ResponseMessage
                {
                    Message = $"Número del bloque '{blockName}' cambiado de {previous} a {number}",
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true, ["previousNumber"] = previous, ["newNumber"] = number }
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, $"Error al establecer el número del bloque '{blockName}' [{pex.Code}]: {pex.Message}");
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Error inesperado al establecer el número del bloque '{blockName}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "MoveBlocksToGroup"), Description("[L2][PLC-Software] Organiza en masa bloques PLC en un grupo de bloques de programa. Mueve CADA bloque que coincida con el filtro opcional nameRegex / blockType (blockType p. ej. 'FB','FC','DB','OB') a targetGroupPath. Openness no puede reparentar un bloque, así que cada uno se exporta, se borra y se reimporta en el grupo destino (SIMATIC SD .s7dcl preferido, XML SimaticML como alternativa). Los fallos por elemento se informan, no son fatales. autoCreateGroup crea la ruta destino si falta. Requiere: Connect + OpenProject + bloques consistentes. Tras mover, llama a CompileAndDiagnosePlc para confirmar 0 errores.")]
        public static ResponseMessage MoveBlocksToGroup(
            [Description("softwarePath: ruta del software PLC, por ejemplo, 'PLC_1'")] string softwarePath,
            [Description("targetGroupPath: grupo de destino bajo Program blocks, separado por '/', por ejemplo, '02_Interfaz manual-automático'")] string targetGroupPath,
            [Description("nameRegex: expresión regular opcional sin distinción de mayúsculas para filtrar nombres; vacío selecciona todos")] string nameRegex = "",
            [Description("blockType: subcadena opcional del nombre de clase, sin distinción de mayúsculas, por ejemplo, 'FB'; vacío selecciona todos")] string blockType = "",
            [Description("autoCreateGroup: crea la ruta de destino si no existe. PREDETERMINADO FALSE: la llamada falla e indica la ruta ausente")] bool autoCreateGroup  = false)
        {
            try
            {
                var summary = Portal.MoveBlocksToGroup(softwarePath, targetGroupPath, nameRegex, blockType, autoCreateGroup);
                return new ResponseMessage
                {
                    Message = summary,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, $"Error al mover bloques a '{targetGroupPath}' [{pex.Code}]: {pex.Message}");
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Error inesperado al mover bloques a '{targetGroupPath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "AutoClassifyBlocks"), Description("[L2][PLC-Software] Organiza automáticamente TODOS los bloques PLC en carpetas por subtipo (FB/FC/DB/OB/Other). Cada bloque se dirige a la carpeta correspondiente a su subtipo. Si el proyecto ya tiene carpetas de subtipo con nombres personalizados, indica folderMappingJson, por ejemplo, {\"FB\":\"Bloque de función\",\"FC\":\"Función\",\"DB\":\"Bloque de datos\",\"OB\":\"Bloque organizacional\"}, para asignar subtipo a carpeta. Las carpetas que falten se crean cuando autoCreate=true. Utiliza el mismo ciclo de exportación, eliminación e importación; los errores por elemento se notifican y no son fatales. Requiere: Connect + OpenProject. Después ejecuta CompileAndDiagnosePlc.")]
        public static ResponseMessage AutoClassifyBlocks(
            [Description("softwarePath: ruta del software PLC, por ejemplo, 'PLC_1'")] string softwarePath,
            [Description("folderMappingJson: objeto JSON opcional que asocia subtipo y nombre de carpeta, por ejemplo, \"{\\\"FB\\\":\\\"Bloque de función\\\",\\\"FC\\\":\\\"Función\\\"}\". Vacío usa la abreviatura del subtipo")] string folderMappingJson = "",
            [Description("autoCreate: crea las carpetas de subtipo que falten. PREDETERMINADO FALSE: no crea nada sin indicarlo")] bool autoCreate  = false)
        {
            try
            {
                var summary = Portal.AutoClassifyBlocks(softwarePath, folderMappingJson, autoCreate);
                return new ResponseMessage
                {
                    Message = summary,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, $"Error al clasificar automáticamente los bloques [{pex.Code}]: {pex.Message}");
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Error inesperado al clasificar automáticamente los bloques: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }
    }
}
