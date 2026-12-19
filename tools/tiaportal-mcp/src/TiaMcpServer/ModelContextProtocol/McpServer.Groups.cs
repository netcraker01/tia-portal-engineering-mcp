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
        [McpServerTool(Name = "CreatePlcBlockGroup"), Description("[L2][PLC-Software] Crea un grupo o carpeta de bloques de programa, incluidos los grupos padre que falten. Es idempotente: devuelve ok si ya existe. groupPath usa '/' como separador relativo a la raíz 'Program blocks', por ejemplo, '01_手动控制/手动意图'. Requiere Connect + OpenProject. Permite crear carpetas por capas para control manual, interfaz manual/automática y control automático; después use MoveBlockToGroup para organizar los bloques.")]
        public static ResponseMessage CreatePlcBlockGroup(
            [Description("softwarePath: ruta del software PLC, por ejemplo, 'PLC_1'")] string softwarePath,
            [Description("groupPath: ruta del grupo bajo Program blocks, separada por '/', por ejemplo, '01_手动控制/手动意图'")] string groupPath)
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

        [McpServerTool(Name = "MoveBlockToGroup"), Description("[L2][PLC-Software] Mueve un bloque existente a un grupo de bloques de programa; lo busca por nombre exacto en todos los grupos. Openness no permite cambiar el padre: exporta el bloque, lo elimina y lo vuelve a importar en el destino (preferentemente SIMATIC SD .s7dcl, o SimaticML XML para STL o lenguajes mixtos). Conserva el número y las referencias. autoCreateGroup crea la ruta de destino si falta. Requiere Connect + OpenProject y un bloque coherente (compile antes). Después ejecute CompileAndDiagnosePlc para confirmar 0 errores. Evite este procedimiento para OB con eventos asociados.")]
        public static ResponseMessage MoveBlockToGroup(
            [Description("softwarePath: ruta del software PLC, por ejemplo, 'PLC_1'")] string softwarePath,
            [Description("blockName: nombre exacto del bloque que se moverá; se busca en todos los grupos")] string blockName,
            [Description("targetGroupPath: grupo de destino bajo Program blocks, separado por '/', por ejemplo, '02_手自动接口'")] string targetGroupPath,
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

        [McpServerTool(Name = "DeleteBlock"), Description("[L2][PLC-Software] Elimina un bloque PLC por nombre exacto, buscándolo en todos los grupos. Es idempotente si el bloque no existe: informa de su ausencia con success=true, sin generar un error. Requiere Connect + OpenProject. Después ejecute CompileAndDiagnosePlc para comprobar que el proyecto sigue compilando. La eliminación es destructiva y solo se puede revertir importando el código exportado del bloque; elimine únicamente bloques propios o creados por usted.")]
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

        [McpServerTool(Name = "SetBlockNumber"), Description("[L2][PLC-Software] Establece el atributo 'Number' de un bloque PLC por nombre exacto. El número debe ser único en el software PLC: se comprueba previamente y se rechazan duplicados. Devuelve el número anterior. Requiere Connect + OpenProject. Después ejecute CompileAndDiagnosePlc. ADVERTENCIA: cambiar el número puede romper referencias que invoquen el bloque por tipo y número anterior; compruébelas después.")]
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

        [McpServerTool(Name = "MoveBlocksToGroup"), Description("[L2][PLC-Software] Organiza bloques PLC en lote. Mueve a targetGroupPath TODOS los bloques que coincidan con los filtros opcionales nameRegex / blockType (por ejemplo, 'FB','FC','DB','OB'). Openness no permite cambiar el padre: cada bloque se exporta, elimina e importa en el destino (preferentemente SIMATIC SD .s7dcl, con SimaticML XML como alternativa). Los fallos individuales se notifican sin abortar el lote. autoCreateGroup crea la ruta si falta. Requiere Connect + OpenProject y bloques coherentes. Después ejecute CompileAndDiagnosePlc para confirmar 0 errores.")]
        public static ResponseMessage MoveBlocksToGroup(
            [Description("softwarePath: ruta del software PLC, por ejemplo, 'PLC_1'")] string softwarePath,
            [Description("targetGroupPath: grupo de destino bajo Program blocks, separado por '/', por ejemplo, '02_手自动接口'")] string targetGroupPath,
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

        [McpServerTool(Name = "AutoClassifyBlocks"), Description("[L2][PLC-Software] Organiza automáticamente TODOS los bloques PLC en carpetas por subtipo (FB/FC/DB/OB/Other). Si el proyecto ya usa nombres de carpeta personalizados, proporcione folderMappingJson, por ejemplo, {\"FB\":\"功能块\",\"FC\":\"函数\",\"DB\":\"数据块\",\"OB\":\"组织块\"}, para asociar subtipo y carpeta. Crea las carpetas ausentes si autoCreate=true. Usa exportación, eliminación e importación; los fallos individuales se notifican sin abortar. Requiere Connect + OpenProject. Después ejecute CompileAndDiagnosePlc.")]
        public static ResponseMessage AutoClassifyBlocks(
            [Description("softwarePath: ruta del software PLC, por ejemplo, 'PLC_1'")] string softwarePath,
            [Description("folderMappingJson: objeto JSON opcional que asocia subtipo y nombre de carpeta, por ejemplo, \"{\\\"FB\\\":\\\"功能块\\\",\\\"FC\\\":\\\"函数\\\"}\". Vacío usa la abreviatura del subtipo")] string folderMappingJson = "",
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
