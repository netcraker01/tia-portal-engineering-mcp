using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Types;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// Eliminación de bloques de programa, tablas de variables PLC y tipos de datos de usuario (UDT).
    /// Estas operaciones irreversibles comparten las mismas salvaguardas:
    /// 1) La ruta debe ser exacta; se rechazan metacaracteres de expresiones regulares
    ///    en el nombre final para evitar eliminar otro objeto válido por coincidencia.
    /// 2) Con dryRun=true solo se identifica el destino y se muestran sus referencias.
    /// 3) Con dryRun=false se vuelve a obtener el objeto tras eliminarlo; si sigue
    ///    presente, se informa de un fallo mediante una excepción.
    /// Al eliminar una tabla desaparecen todos sus símbolos y pueden romperse enlaces
    /// HMI sin que falle la compilación del PLC.
    /// Los métodos públicos se ejecutan en _sta.Run para evitar que los RCW crucen hilos.
    /// </summary>
    public partial class Portal
    {
        #region Eliminación de bloques / tablas de variables / tipos

        /// <summary>
        /// Previsualiza o elimina un bloque de programa PLC (FB, FC, OB, DB global o de instancia).
        /// Con dryRun=true solo identifica el destino, sin realizar cambios.
        /// </summary>
        public JsonObject DeletePlcBlock(string softwarePath, string blockPath, bool dryRun)
        {
            return _sta.Run<JsonObject>(() =>
            {
            // Validar antes de comprobar la conexión permite probar esta protección sin TIA.
            if (string.IsNullOrWhiteSpace(blockPath))
            {
                throw new PortalException(PortalErrorCode.InvalidParams, "DeletePlcBlock: blockPath está vacío");
            }

            var leaf = blockPath.Contains("/") ? blockPath.Substring(blockPath.LastIndexOf("/") + 1) : blockPath;
            if (leaf.IndexOfAny(_regexChars) >= 0)
            {
                throw new PortalException(PortalErrorCode.InvalidParams,
                    "DeletePlcBlock requiere una ruta de bloque exacta; no se permiten expresiones regulares ni comodines");
            }

            if (IsProjectNull())
            {
                throw new PortalException(PortalErrorCode.InvalidState,
                    "DeletePlcBlock: no hay ningún proyecto abierto. Ejecute primero Connect / AttachToOpenProject.");
            }

            var block = GetBlockRcw(softwarePath, blockPath);
            if (block == null)
            {
                // Mostrar las rutas disponibles permite corregir un nombre incorrecto.
                // GetBlocks devuelve DTO, no RCW; Path contiene la ruta visible.
                var known = GetBlocks(softwarePath);
                var names = known?.Select(b => b?.Path ?? b?.Name ?? "")
                                  .Where(x => !string.IsNullOrWhiteSpace(x))
                                  .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                                  .Take(50).ToList() ?? new List<string>();
                throw new PortalException(PortalErrorCode.NotFound,
                    $"DeletePlcBlock: no se encontró el bloque '{blockPath}' en '{softwarePath}'" +
                    (names.Count > 0
                        ? ". Disponibles (primeros 50): " + string.Join(", ", names)
                        : " (este PLC no tiene bloques o no se pudo leer su lista)") +
                    AvailablePlcPathsSuffix(),
                    names);
            }

            string resolvedPath = GetBlockPath(block);
            string blockType = block.GetType().Name;

            // Eliminar un bloque pierde su número fijado. Al reconstruirlo se asigna
            // otro número y pueden romperse enlaces de DB de instancia sin error.
            // Leerlo durante dryRun permite advertir antes de eliminar. Regenerar
            // directamente un bloque existente conserva su número.
            int? pinnedNumber = null;
            try
            {
                if (!block.AutoNumber) pinnedNumber = block.Number;
            }
            catch
            {
                // Algunos bloques no exponen Number/AutoNumber; no bloquear la eliminación.
            }

            var result = new JsonObject
            {
                ["softwarePath"] = softwarePath,
                ["requestedBlockPath"] = blockPath,
                ["resolvedBlockPath"] = resolvedPath,
                ["blockName"] = block.Name,
                ["blockType"] = blockType,
                ["pinnedBlockNumber"] = pinnedNumber,
                ["dryRun"] = dryRun,
                ["deleted"] = false,
                ["verifiedAbsent"] = false
            };

            var warnings = new JsonArray
            {
                "Solo se elimina este bloque; sus DB de instancia y los bloques que lo llaman permanecen. "
                + "Sus referencias quedarán sin resolver: ejecute CompileSoftware después para evaluar el impacto."
            };

            // Si no se pueden consultar las referencias, no afirmar que no existen.
            var refs = GetCrossReferences(softwarePath, resolvedPath, "Block");
            result["crossReferenceAvailable"] = refs != null;
            if (refs != null)
            {
                result["crossReferenceCount"] = refs.Count;
                result["crossReferences"] = ToCrossReferenceArray(refs);
            }
            else
            {
                result["crossReferenceCount"] = null;
                result["crossReferences"] = null;
                warnings.Add("⚠️ No se pudieron obtener las referencias cruzadas del bloque; esto no significa que nadie lo llame. "
                    + "Haga una copia con ExportAsDocuments antes de eliminar y ejecute CompileSoftware después.");
            }
            result["warnings"] = warnings;

            if (dryRun) return result;

            block.Delete();

            // Tras Delete(), resolver de nuevo la ruta desde PlcSoftware.
            bool absent = GetBlockRcw(softwarePath, resolvedPath) == null;
            result["deleted"] = true;
            result["verifiedAbsent"] = absent;
            if (!absent)
            {
                throw new PortalException(PortalErrorCode.OpennessError,
                    $"DeletePlcBlock: Delete() terminó, pero '{resolvedPath}' sigue presente");
            }
            return result;
            });
        }

        /// <summary>
        /// Previsualiza o elimina una tabla de variables PLC. tagTableName acepta el
        /// nombre o la ruta de grupo devuelta por GetPlcTagTables, con barras en ambos
        /// sentidos. Con dryRun=true solo identifica y enumera el contenido.
        /// </summary>
        public JsonObject DeletePlcTagTable(string softwarePath, string tagTableName, bool dryRun)
        {
            return _sta.Run<JsonObject>(() =>
            {
            // Validar antes de comprobar la conexión permite probarlo sin TIA.
            if (string.IsNullOrWhiteSpace(tagTableName))
            {
                throw new PortalException(PortalErrorCode.InvalidParams, "DeletePlcTagTable: tagTableName está vacío");
            }

            // Solo se comprueban metacaracteres en el nombre final, no en los separadores.
            var tableLeaf = tagTableName.Replace('\\', '/').Trim('/');
            tableLeaf = tableLeaf.Contains("/") ? tableLeaf.Substring(tableLeaf.LastIndexOf("/") + 1) : tableLeaf;
            if (tableLeaf.IndexOfAny(_regexChars) >= 0)
            {
                // Aunque la búsqueda actual es literal, mantener la misma protección.
                throw new PortalException(PortalErrorCode.InvalidParams,
                    "DeletePlcTagTable requiere un nombre de tabla o ruta de grupo exactos; "
                    + "no se permiten expresiones regulares ni comodines");
            }

            if (IsProjectNull())
            {
                throw new PortalException(PortalErrorCode.InvalidState,
                    "DeletePlcTagTable: no hay ningún proyecto abierto. Ejecute primero Connect / AttachToOpenProject.");
            }

            var plc = GetPlcSoftware(softwarePath);
            if (plc == null)
            {
                throw new PortalException(PortalErrorCode.NotFound,
                    $"DeletePlcTagTable: no se encontró software PLC en '{softwarePath}'." + AvailablePlcPathsSuffix());
            }

            var group = ResolvePlcTagTableGroup(plc);
            if (group == null)
            {
                throw new PortalException(PortalErrorCode.NotFound,
                    $"DeletePlcTagTable: no se encontró el grupo de tablas de variables en '{softwarePath}' (tipoPlc={plc.GetType().FullName})");
            }

            var wanted = tagTableName.Replace('\\', '/').Trim('/');
            var table = FindTagTableWithPath(group, string.Empty, wanted,
                new HashSet<object>(ReferenceEqualityComparer.Instance), out var resolvedPath);
            if (table == null)
            {
                // Mostrar las tablas disponibles permite corregir un nombre incorrecto.
                var known = GetPlcTagTables(softwarePath) ?? new List<string>();
                throw new PortalException(PortalErrorCode.NotFound,
                    $"DeletePlcTagTable: no existe la tabla '{tagTableName}' en '{softwarePath}'" +
                    (known.Count > 0 ? ". Disponibles: " + string.Join(", ", known) : " (este PLC no tiene tablas de variables)"),
                    known);
            }

            var name = TryGetPropertyValue(table, "Name")?.ToString() ?? wanted;
            bool isDefault = TryGetPropertyValue(table, "IsDefault") is bool b && b;
            if (isDefault)
            {
                // El PLC necesita una tabla predeterminada; no intentar eliminarla.
                throw new PortalException(PortalErrorCode.InvalidParams,
                    $"DeletePlcTagTable: se rechaza '{resolvedPath}' porque es la tabla predeterminada (IsDefault=true). " +
                    "Un PLC siempre necesita una tabla predeterminada. Para vaciarla, elimine sus variables individualmente en TIA.");
            }

            var tags = CollectTagSummary(table, out int tagCount);
            int userConstants = CountOf(TryGetPropertyValue(table, "UserConstants"));
            int systemConstants = CountOf(TryGetPropertyValue(table, "SystemConstants"));

            var warnings = new JsonArray
            {
                "Al eliminar la tabla desaparecen los símbolos de sus " + tagCount + " variables. "
                + "Los enlaces HMI por nombre de símbolo pueden romperse sin que falle la compilación del PLC.",
                "Las variables utilizadas por dirección absoluta (%I/%Q/%M) pueden seguir compilando, "
                + "pero sus comentarios y símbolos se pierden y no se pueden recuperar después."
            };

            var result = new JsonObject
            {
                ["softwarePath"] = softwarePath,
                ["requestedTagTableName"] = tagTableName,
                ["resolvedTagTablePath"] = resolvedPath,
                ["tagTableName"] = name,
                ["isDefaultTable"] = isDefault,
                ["tagCount"] = tagCount,
                ["tags"] = tags,
                ["userConstantCount"] = userConstants,
                ["systemConstantCount"] = systemConstants,
                ["dryRun"] = dryRun,
                ["deleted"] = false,
                ["verifiedAbsent"] = false
            };

            // Si no se pueden consultar las referencias, no afirmar que no existen.
            var refs = TryGetTagTableCrossReferences(table, resolvedPath, out var crossRefReason);
            result["crossReferenceAvailable"] = refs != null;
            result["crossReferenceUnavailableReason"] = crossRefReason;
            if (refs != null)
            {
                result["crossReferences"] = ToCrossReferenceArray(refs);
                result["crossReferenceCount"] = refs.Count;
            }
            else
            {
                result["crossReferences"] = null;
                result["crossReferenceCount"] = null;
                warnings.Add("⚠️ No se pudieron consultar las referencias cruzadas (véase crossReferenceUnavailableReason). "
                    + "Esto no significa que no existan referencias. Haga una copia con ExportPlcTagTable y "
                    + "consulte GetCrossReferences en cada bloque posible o revise las referencias en TIA.");
            }

            result["warnings"] = warnings;

            if (dryRun) return result;

            // Invocar Delete() mediante reflexión; el recorrido compartido usa object.
            var invoked = TryInvokeVoidMethod(table, "Delete");
            if (!invoked)
            {
                throw new PortalException(PortalErrorCode.OpennessError,
                    $"DeletePlcTagTable: '{resolvedPath}' no dispone de un Delete() invocable (tipo={table.GetType().FullName})");
            }

            // Tras Delete(), volver a obtener el identificador desde PlcSoftware.
            var plc2 = GetPlcSoftware(softwarePath);
            var group2 = plc2 == null ? null : ResolvePlcTagTableGroup(plc2);
            bool absent = group2 == null || FindTagTableWithPath(group2, string.Empty, resolvedPath,
                new HashSet<object>(ReferenceEqualityComparer.Instance), out _) == null;

            result["deleted"] = true;
            result["verifiedAbsent"] = absent;
            if (!absent)
            {
                throw new PortalException(PortalErrorCode.OpennessError,
                    $"DeletePlcTagTable: Delete() terminó, pero '{resolvedPath}' sigue presente");
            }
            return result;
            });
        }

        /// <summary>
        /// Previsualiza o elimina un tipo de datos de usuario PLC (UDT).
        /// Con dryRun=true solo identifica el tipo y consulta sus referencias.
        /// </summary>
        public JsonObject DeletePlcType(string softwarePath, string typePath, bool dryRun)
        {
            return _sta.Run<JsonObject>(() =>
            {
            // Validar antes de comprobar la conexión permite probarlo sin TIA.
            if (string.IsNullOrWhiteSpace(typePath))
            {
                throw new PortalException(PortalErrorCode.InvalidParams, "DeletePlcType: typePath está vacío");
            }

            var leaf = typePath.Contains("/") ? typePath.Substring(typePath.LastIndexOf("/") + 1) : typePath;
            if (leaf.IndexOfAny(_regexChars) >= 0)
            {
                // GetType() puede interpretar el nombre como patrón si no hay coincidencia literal.
                throw new PortalException(PortalErrorCode.InvalidParams,
                    "DeletePlcType requiere una ruta de tipo exacta; no se permiten expresiones regulares ni comodines");
            }

            if (IsProjectNull())
            {
                throw new PortalException(PortalErrorCode.InvalidState,
                    "DeletePlcType: no hay ningún proyecto abierto. Ejecute primero Connect / AttachToOpenProject.");
            }

            PlcType? type = GetTypeRcw(softwarePath, typePath);
            if (type == null)
            {
                throw new PortalException(PortalErrorCode.NotFound,
                    $"DeletePlcType: no se encontró el tipo '{typePath}' en '{softwarePath}'." + AvailablePlcPathsSuffix());
            }

            var result = new JsonObject
            {
                ["softwarePath"] = softwarePath,
                ["requestedTypePath"] = typePath,
                ["typeName"] = type.Name,
                ["dryRun"] = dryRun,
                ["deleted"] = false,
                ["verifiedAbsent"] = false
            };

            var warnings = new JsonArray
            {
                "Al eliminar el UDT, todos los DB e interfaces de bloques que lo usan pierden su definición de tipo. "
                + "Vuelva a compilar todo el PLC para evaluar el impacto."
            };

            var refs = GetCrossReferences(softwarePath, typePath, "Type");
            result["crossReferenceAvailable"] = refs != null;
            if (refs != null)
            {
                result["crossReferenceCount"] = refs.Count;
                result["crossReferences"] = ToCrossReferenceArray(refs);
            }
            else
            {
                result["crossReferenceCount"] = null;
                result["crossReferences"] = null;
                warnings.Add("⚠️ No se pudieron obtener las referencias cruzadas del UDT; esto no significa que no se use. "
                    + "Haga una copia con ExportType antes de eliminar y ejecute CompileSoftware después.");
            }
            result["warnings"] = warnings;

            if (dryRun) return result;

            type.Delete();
            bool absent = GetType(softwarePath, typePath) == null;
            result["deleted"] = true;
            result["verifiedAbsent"] = absent;
            if (!absent)
            {
                throw new PortalException(PortalErrorCode.OpennessError,
                    $"DeletePlcType: Delete() terminó, pero '{typePath}' sigue presente");
            }
            return result;
            });
        }

        // ── Funciones auxiliares de este repositorio ─────────────────────────

        /// <summary>Convierte las entradas de referencias cruzadas en un JsonArray.</summary>
        private static JsonArray ToCrossReferenceArray(List<ModelContextProtocol.CrossReferenceEntry> refs)
        {
            var arr = new JsonArray();
            foreach (var r in refs)
            {
                arr.Add(new JsonObject
                {
                    ["sourceName"] = r.SourceName,
                    ["sourcePath"] = r.SourcePath,
                    ["referenceName"] = r.ReferenceName,
                    ["referencePath"] = r.ReferencePath,
                    ["referenceType"] = r.ReferenceType,
                    ["access"] = r.Access
                });
            }
            return arr;
        }

        /// <summary>
        /// Obtiene la raíz para recorrer las tablas; admite TagTables directamente
        /// o a través de TagTableGroup/TagTableFolder.
        /// </summary>
        private static object? ResolvePlcTagTableGroup(object plc)
        {
            if (plc == null) return null;
            return TryGetPropertyValue(plc, "TagTableGroup", "TagTableFolder") ?? plc;
        }

        /// <summary>
        /// Recorre el mismo árbol que Portal.Software.cs y devuelve además la ruta
        /// de grupo, necesaria para distinguir tablas homónimas al eliminarlas.
        /// </summary>
        private static object? FindTagTableWithPath(
            object group, string prefix, string wanted, HashSet<object> visited, out string resolvedPath)
        {
            resolvedPath = wanted;
            if (!visited.Add(group)) return null;

            var tables = TryGetPropertyValue(group, "TagTables");
            if (tables is IEnumerable tEnum and not string)
            {
                foreach (var t in tEnum)
                {
                    if (t == null) continue;
                    var name = TryGetPropertyValue(t, "Name")?.ToString() ?? string.Empty;
                    if (name.Length == 0) continue;
                    var qualified = string.IsNullOrEmpty(prefix) ? name : prefix + "/" + name;
                    if (string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(qualified, wanted, StringComparison.OrdinalIgnoreCase))
                    {
                        resolvedPath = qualified;
                        return t;
                    }
                }
            }

            var groups = TryGetPropertyValue(group, "Groups", "UserGroups", "SubGroups");
            if (groups is IEnumerable gEnum and not string)
            {
                foreach (var sub in gEnum)
                {
                    if (sub == null) continue;
                    var gname = TryGetPropertyValue(sub, "Name")?.ToString() ?? string.Empty;
                    var next = string.IsNullOrEmpty(prefix) ? gname : prefix + "/" + gname;
                    var hit = FindTagTableWithPath(sub, next, wanted, visited, out resolvedPath);
                    if (hit != null) return hit;
                }
            }
            resolvedPath = wanted;
            return null;
        }

        /// <summary>Limita la vista previa para evitar respuestas demasiado grandes.</summary>
        private const int TagPreviewLimit = 200;

        private static JsonArray CollectTagSummary(object table, out int tagCount)
        {
            tagCount = 0;
            var arr = new JsonArray();
            var tags = TryGetPropertyValue(table, "Tags");
            if (tags is not IEnumerable e || tags is string) return arr;

            foreach (var tag in e)
            {
                if (tag == null) continue;
                tagCount++;
                if (arr.Count >= TagPreviewLimit) continue;
                arr.Add(new JsonObject
                {
                    ["name"] = TryGetPropertyValue(tag, "Name")?.ToString(),
                    ["dataType"] = TryGetPropertyValue(tag, "DataTypeName")?.ToString(),
                    ["address"] = TryGetPropertyValue(tag, "LogicalAddress")?.ToString()
                });
            }
            return arr;
        }

        private static int CountOf(object? collection)
        {
            if (collection == null) return 0;
            if (TryGetPropertyValue(collection, "Count") is int n) return n;
            if (collection is IEnumerable e and not string) return e.Cast<object?>().Count(x => x != null);
            return 0;
        }

        /// <summary>
        /// Intenta obtener CrossReferenceService de la tabla. En pruebas reales,
        /// Software, Device y DeviceItem no lo ofrecían, pero Block sí. La tabla
        /// no se ha verificado: si no está disponible, devuelve null y el motivo.
        /// </summary>
        private static List<ModelContextProtocol.CrossReferenceEntry>? TryGetTagTableCrossReferences(
            object table, string resolvedPath, out string? reason)
        {
            var svc = TryGetServiceByTypeSuffix(table, "CrossReferenceService");
            if (svc == null)
            {
                reason = "PlcTagTable no ofrece CrossReferenceService (tampoco lo ofrecen "
                       + "Software/Device/DeviceItem; Block sí). No se pueden consultar las referencias de esta tabla.";
                return null;
            }

            var raw = TryInvokeGetCrossReferences(svc, "AllObjects");
            if (raw == null)
            {
                reason = "Se obtuvo CrossReferenceService, pero no se pudo ejecutar GetCrossReferences(AllObjects).";
                return null;
            }

            reason = null;
            return TryFlattenCrossReferenceResult(raw, resolvedPath);
        }

        private static bool TryInvokeVoidMethod(object target, string methodName)
        {
            var method = target.GetType().GetMethod(methodName, Type.EmptyTypes);
            if (method == null) return false;
            method.Invoke(target, Array.Empty<object>());
            return true;
        }

        #endregion
    }
}
