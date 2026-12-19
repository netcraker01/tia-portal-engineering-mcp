using Microsoft.Extensions.Logging;
using Siemens.Engineering.HW;
using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// Partial: **inserta submódulos** en un dispositivo ya existente (CPU / bastidor):
    /// Signal Board SB, módulo de señales SM y módulo de comunicación CM.
    ///
    /// Por qué está en un archivo aparte: añadir un equipo completo usa Devices.CreateWithItem,
    /// mientras que insertar un submódulo usa un mecanismo totalmente distinto
    /// (HardwareObject.PlugNew) y sus fallos también son distintos. Al añadir un equipo el fallo es
    /// «el número de pedido no existe»; al insertar un submódulo aparecen además «ranura ocupada» y
    /// «esta CPU no admite esta placa», que deben notificarse por separado.
    ///
    /// La forma de la API se obtuvo **por reflexión** en el repositorio original (V21, Siemens.Engineering.Base.dll)
    /// y se comprobó que este repositorio V20 la ofrece igualmente:
    ///   DeviceItem : HardwareObject                      → el submódulo se inserta directamente en el DeviceItem (CPU)
    ///   HardwareObject.PlugNew(string typeIdentifier, string name, int positionNumber) → DeviceItem
    ///   HardwareObject.CanPlugNew(string, string, int)   → bool, **permite comprobar antes de insertar** (dryRun se apoya en ello)
    ///   HardwareObject.GetPlugLocations()                → IList&lt;PlugLocation&gt;, cuyos elementos solo tienen
    ///                                                      Label(string) + PositionNumber(int), ambos de solo lectura
    ///   DeviceItem.PositionNumber / IsPlugged / IsBuiltIn → solo lectura, sirven para verificar releyendo
    /// Atención: DeviceItemComposition **no tiene** ningún método Create/PlugNew, por lo que los módulos
    /// solo pueden insertarse a través del HardwareObject anfitrión.
    ///
    /// **El número de ranura no se fija en el código**: en las Signal Board de S7-1200 lo comunica
    /// GetPlugLocations() en tiempo de ejecución; el motor no adivina ni codifica tablas de ranuras de ninguna CPU.
    ///
    /// ⚠ Adaptación de este repositorio: todos los métodos públicos se ejecutan íntegros dentro de _sta.Run
    /// (los RCW no escapan). La versión original no lo hacía y aquí se produciría directamente el error
    /// "Cross-thread operation is not valid in Openness within STA" (comprobado en la familia de direcciones).
    /// </summary>
    public partial class Portal
    {
        #region plug submodule

        /// <summary>Una ranura disponible (libre). Label es la descripción de la ranura que da TIA y PositionNumber es el número que necesita PlugNew.</summary>
        public sealed class PlugLocationInfo
        {
            public int PositionNumber { get; set; }
            public string Label { get; set; } = "";
        }

        /// <summary>Una ranura que ya tiene algo insertado. Sirve para distinguir «ranura ocupada» de «ranura inexistente».</summary>
        public sealed class PluggedItemInfo
        {
            public string Name { get; set; } = "";
            public int PositionNumber { get; set; }
            public bool IsPlugged { get; set; }
            public bool IsBuiltIn { get; set; }
            public string TypeIdentifier { get; set; } = "";
        }

        /// <summary>Resultado de insertar un submódulo. En caso de fallo, Reason indica una **categoría de fallo determinable**, no un simple «error al insertar».</summary>
        public sealed class PlugResult
        {
            /// <summary>Éxito global (con dryRun significa «la comprobación previa es correcta y se puede insertar»).</summary>
            public bool Ok { get; set; }

            /// <summary>
            /// Categoría del fallo, con los valores: NotConnected / DeviceItemNotFound / InvalidParams /
            /// SlotOccupied / SlotNotAvailable / OrderNumberNotFound / NotSupportedByDevice /
            /// PlugFailed / VerifyFailed. Es null si la operación tiene éxito.
            /// </summary>
            public string? Reason { get; set; }

            public string Message { get; set; } = "";

            /// <summary>TypeIdentifier finalmente aceptado (la variante que funcionó al probar); puede ser null si hay fallo.</summary>
            public string? TypeIdentifier { get; set; }

            /// <summary>Número de ranura en la que quedó el módulo. Si positionNumber es -1, aquí figura la elegida automáticamente.</summary>
            public int? PositionNumber { get; set; }

            /// <summary>Información del módulo **releída** tras la inserción. Es null con dryRun o ante un fallo.</summary>
            public PluggedItemInfo? Plugged { get; set; }

            /// <summary>Direcciones de E/S releídas tras la inserción (se notifica lo leído, sin convertir).</summary>
            public IReadOnlyList<IoAddressInfo>? Addresses { get; set; }

            /// <summary>Ranuras libres del anfitrión durante la comprobación previa, para que quien llama pueda cambiar los parámetros y reintentar.</summary>
            public IReadOnlyList<PlugLocationInfo>? FreeSlots { get; set; }

            /// <summary>Ranuras ya ocupadas.</summary>
            public IReadOnlyList<PluggedItemInfo>? OccupiedSlots { get; set; }

            /// <summary>Variantes de TypeIdentifier probadas realmente y su resultado; es la clave para diagnosticar un fallo.</summary>
            public List<string> Attempts { get; } = new List<string>();
        }

        /// <summary>
        /// Lee el estado de las ranuras de un anfitrión (CPU / bastidor): cuáles están libres y cuáles ocupadas.
        /// Devolver null significa «no hay proyecto conectado / no se encontró el elemento de dispositivo»,
        /// que es distinto de «este dispositivo no tiene ninguna ranura libre» (lista vacía).
        /// </summary>
        public (IReadOnlyList<PlugLocationInfo> free, IReadOnlyList<PluggedItemInfo> occupied)? GetDevicePlugLocations(
            string deviceItemPath)
        {
            return _sta.Run<(IReadOnlyList<PlugLocationInfo> free, IReadOnlyList<PluggedItemInfo> occupied)?>(() =>
            {
                _logger?.LogInformation($"Obteniendo las ubicaciones de inserción de: {deviceItemPath}");

                if (IsProjectNull())
                {
                    return null;
                }

                var item = GetDeviceItem(deviceItemPath);
                if (item == null)
                {
                    return null;
                }

                return (ReadFreeSlots(item), ReadOccupiedSlots(item));
            });
        }

        private List<PlugLocationInfo> ReadFreeSlots(DeviceItem host)
        {
            var list = new List<PlugLocationInfo>();
            try
            {
                var locations = host.GetPlugLocations();
                if (locations == null)
                {
                    return list;
                }

                foreach (var loc in locations)
                {
                    if (loc == null)
                    {
                        continue;
                    }

                    list.Add(new PlugLocationInfo
                    {
                        PositionNumber = loc.PositionNumber,
                        Label = loc.Label ?? ""
                    });
                }
            }
            catch (Exception ex)
            {
                // Algunos objetos anfitriones (interfaces, canales, etc.) no admiten inserción y aquí lanzan excepción. La respuesta es la lista vacía; no debe fallar toda la operación.
                _logger?.LogWarning(ex, "GetPlugLocations falló; se considera que no hay ranuras libres");
            }

            return list.OrderBy(x => x.PositionNumber).ToList();
        }

        private static List<PluggedItemInfo> ReadOccupiedSlots(DeviceItem host)
        {
            var list = new List<PluggedItemInfo>();
            var children = host.DeviceItems;
            if (children == null)
            {
                return list;
            }

            foreach (DeviceItem child in children)
            {
                if (child == null)
                {
                    continue;
                }

                list.Add(DescribeItem(child));
            }

            return list.OrderBy(x => x.PositionNumber).ToList();
        }

        private static PluggedItemInfo DescribeItem(DeviceItem item)
        {
            var info = new PluggedItemInfo { Name = item.Name ?? "" };

            // Algunos objetos lanzan excepción al leer estas propiedades (proxies no insertados o tipos especiales); se protege cada una por separado para que una sola propiedad no arruine toda la descripción.
            try { info.PositionNumber = item.PositionNumber; } catch { info.PositionNumber = -1; }
            try { info.IsPlugged = item.IsPlugged; } catch { info.IsPlugged = false; }
            try { info.IsBuiltIn = item.IsBuiltIn; } catch { info.IsBuiltIn = false; }
            try { info.TypeIdentifier = item.TypeIdentifier ?? ""; } catch { info.TypeIdentifier = ""; }

            return info;
        }

        /// <summary>
        /// Inserta un submódulo (Signal Board / módulo de señales / módulo de comunicación) en un elemento de dispositivo anfitrión.
        /// </summary>
        /// <param name="deviceItemPath">Ruta del elemento de dispositivo anfitrión. La Signal Board se inserta en el **cuerpo de la CPU**, por lo que debe indicarse la ruta de la CPU.</param>
        /// <param name="orderNumber">Número de pedido, por ejemplo 6ES7221-3BD30-0XB0, con o sin espacios. También puede pasarse directamente el TypeIdentifier completo.</param>
        /// <param name="version">Versión de firmware/módulo, por ejemplo V1.1. Si se deja vacía, TIA elige la suya.</param>
        /// <param name="positionNumber">Número de ranura. Con -1 el motor elige automáticamente, entre las ranuras libres, una en la que se pueda insertar.</param>
        /// <param name="name">Nombre del nuevo módulo. Si se deja vacío, se genera automáticamente evitando nombres de hermanos ya existentes.</param>
        /// <param name="dryRun">Con true solo se comprueba con CanPlugNew y nunca se escribe en el proyecto.</param>
        public PlugResult PlugSubmodule(
            string deviceItemPath, string orderNumber, string version, int positionNumber, string? name, bool dryRun)
        {
            return _sta.Run(() =>
            {
            _logger?.LogInformation(
                $"Plug submodule: host={deviceItemPath}, order={orderNumber}, version={version}, "
                + $"pos={positionNumber}, dryRun={dryRun}");

            var result = new PlugResult();

            if (string.IsNullOrWhiteSpace(orderNumber))
            {
                result.Reason = "InvalidParams";
                result.Message = "orderNumber está vacío. Indique el número de pedido de la Signal Board/módulo, por ejemplo 6ES7221-3BD30-0XB0.";
                return result;
            }

            if (IsProjectNull())
            {
                result.Reason = "NotConnected";
                result.Message = "No hay conexión con ningún proyecto de TIA Portal. Llame primero a Connect "
                               + "y después use AttachToOpenProject para tomar el proyecto ya abierto (o OpenProject para abrir un proyecto local).";
                return result;
            }

            var host = GetDeviceItem(deviceItemPath);
            if (host == null)
            {
                result.Reason = "DeviceItemNotFound";
                result.Message = $"No se encontró el elemento de dispositivo '{deviceItemPath}'. La Signal Board debe insertarse en el **cuerpo de la CPU**; "
                               + "la ruta tiene la forma 'PLC_1' o 'PLC_1/PLC_1'. Use GetDeviceItemTree para confirmar cada tramo.";
                return result;
            }

            var free = ReadFreeSlots(host);
            var occupied = ReadOccupiedSlots(host);
            result.FreeSlots = free;
            result.OccupiedSlots = occupied;

            // ---- La ranura se evalúa primero para que «ranura ocupada» no se confunda después, vía CanPlugNew, con «placa no admitida» ----
            List<int> slotCandidates;
            if (positionNumber >= 0)
            {
                var taken = occupied.FirstOrDefault(x => x.PositionNumber == positionNumber);
                if (taken != null)
                {
                    result.Reason = "SlotOccupied";
                    result.Message = $"La ranura {positionNumber} ya está ocupada por '{taken.Name}'"
                                   + (taken.IsBuiltIn ? " (ese módulo está integrado en la CPU y no se puede retirar)" : "")
                                   + $". Ranuras libres: {FormatSlots(free)}.";
                    return result;
                }

                if (free.Count > 0 && free.All(x => x.PositionNumber != positionNumber))
                {
                    result.Reason = "SlotNotAvailable";
                    result.Message = $"La ranura {positionNumber} no es una ranura de inserción válida de '{deviceItemPath}'. "
                                   + $"Las ranuras libres que notifica actualmente este dispositivo son: {FormatSlots(free)}. "
                                   + "El número de ranura lo comunica TIA en tiempo de ejecución y el motor no codifica ningún valor; "
                                   + "consulte primero GetDevicePlugLocations y después inserte.";
                    return result;
                }

                slotCandidates = new List<int> { positionNumber };
            }
            else
            {
                if (free.Count == 0)
                {
                    result.Reason = "SlotNotAvailable";
                    result.Message = $"'{deviceItemPath}' no tiene ninguna ranura libre disponible (TIA notifica 0 ranuras libres). "
                                   + "Confirme que la ruta apunta al cuerpo de la CPU y no a un bastidor/interfaz, o libere antes una ranura.";
                    return result;
                }

                slotCandidates = free.Select(x => x.PositionNumber).ToList();
            }

            var typeIdentifiers = BuildPlugTypeIdentifiers(orderNumber, version);
            if (typeIdentifiers.Count == 0)
            {
                result.Reason = "InvalidParams";
                result.Message = $"No se puede construir ningún TypeIdentifier válido a partir de orderNumber='{orderNumber}' version='{version}'.";
                return result;
            }

            var itemName = ResolveNewItemName(host, name, slotCandidates[0]);

            // ---- Comprobación previa con CanPlugNew: es la base de dryRun y también del veredicto «no admitido» ----
            string? acceptedType = null;
            int acceptedSlot = -1;

            foreach (var slot in slotCandidates)
            {
                foreach (var typeId in typeIdentifiers)
                {
                    bool can;
                    try
                    {
                        can = host.CanPlugNew(typeId, itemName, slot);
                    }
                    catch (Exception ex)
                    {
                        // Tras una excepción el proxy puede quedar inutilizable; hay que volver a obtener el manejador del anfitrión antes de seguir probando, o todo lo posterior serían falsos errores de objeto liberado (disposed).
                        result.Attempts.Add($"ranura={slot} {typeId} -> excepción en la comprobación previa: {ex.Message}");
                        var again = GetDeviceItem(deviceItemPath);
                        if (again == null)
                        {
                            result.Reason = "PlugFailed";
                            result.Message = $"Durante la comprobación previa el objeto proxy dejó de ser válido y no se pudo volver a localizar '{deviceItemPath}': {ex.Message}";
                            return result;
                        }

                        host = again;
                        continue;
                    }

                    result.Attempts.Add($"ranura={slot} {typeId} -> CanPlugNew={can}");
                    if (can)
                    {
                        acceptedType = typeId;
                        acceptedSlot = slot;
                        break;
                    }
                }

                if (acceptedType != null)
                {
                    break;
                }
            }

            if (acceptedType == null)
            {
                // «El número de pedido no existe» y «esta CPU no admite esta placa» son dos problemas distintos, que se separan mediante el catálogo de hardware.
                var (known, catalogNote) = ProbeCatalogForOrderNumber(orderNumber);
                if (known == false)
                {
                    result.Reason = "OrderNumberNotFound";
                    result.Message = $"El número de pedido '{orderNumber}' no se encuentra en el catálogo de hardware de TIA{catalogNote}. "
                                   + "Busque con SearchHardwareCatalog para confirmar el número de pedido y la versión; "
                                   + "los módulos cuyo GSD/HSP no está instalado también producen este resultado.";
                }
                else if (known == null)
                {
                    // Si el catálogo no se puede consultar, no hay que simular una conclusión: solo se puede decir «este dispositivo no la admite», no «el número de pedido no existe».
                    result.Reason = "NotSupportedByDevice";
                    result.Message = $"Las ranuras {FormatSlots(free)} de '{deviceItemPath}' no aceptan '{orderNumber}'"
                                   + $"{catalogNote}, por lo que no se puede distinguir si el número de pedido es erróneo o si la CPU no admite esta placa. "
                                   + "Las variantes probadas figuran en attempts.";
                }
                else
                {
                    result.Reason = "NotSupportedByDevice";
                    result.Message = $"'{orderNumber}' sí figura en el catálogo de hardware{catalogNote}, "
                                   + $"pero las ranuras {FormatSlots(free)} de '{deviceItemPath}' no la aceptan. "
                                   + "Causas habituales: la placa no es compatible con ese modelo/versión de firmware de la CPU, o version es incorrecta "
                                   + "(las variantes de versión probadas figuran en attempts).";
                }

                result.TypeIdentifier = null;
                return result;
            }

            result.TypeIdentifier = acceptedType;
            result.PositionNumber = acceptedSlot;

            if (dryRun)
            {
                result.Ok = true;
                result.Message = $"[dryRun] Comprobación previa superada: se puede insertar '{acceptedType}' con el nombre '{itemName}' en "
                               + $"la ranura {acceptedSlot} de '{deviceItemPath}'. Use dryRun=false para escribir realmente. "
                               + "Si tras insertar quiere cambiar la dirección inicial (por ejemplo, que las entradas empiecen en %I2.0), "
                               + "use el ya existente SetDeviceItemIoAddress; no pase la dirección aquí.";
                return result;
            }

            DeviceItem? created;
            try
            {
                created = host.PlugNew(acceptedType, itemName, acceptedSlot);
            }
            catch (Exception ex)
            {
                result.Reason = "PlugFailed";
                result.Message = $"CanPlugNew indicó que se podía, pero PlugNew falló al ejecutarse: {ex.Message} "
                               + "(el proyecto puede estar en uso o ser de solo lectura, o la ranura pudo ser ocupada por otra operación justo al escribir).";
                return result;
            }

            if (created == null)
            {
                result.Reason = "PlugFailed";
                result.Message = "PlugNew no lanzó ninguna excepción pero devolvió null; el módulo no se ha creado.";
                return result;
            }

            // ---- Verificación por relectura: que la llamada no dé error ≠ que el módulo esté realmente en esa ranura ----
            var verifyHost = GetDeviceItem(deviceItemPath);
            if (verifyHost == null)
            {
                result.Reason = "VerifyFailed";
                result.Message = $"No se pudo volver a localizar '{deviceItemPath}' tras la inserción, por lo que no se puede confirmar el resultado; compruébelo en la interfaz de TIA.";
                return result;
            }

            var occupiedAfter = ReadOccupiedSlots(verifyHost);
            var after = occupiedAfter.FirstOrDefault(x => x.PositionNumber == acceptedSlot);

            // Respaldo: **volver a localizar por ruta**. Comprobado en un equipo real (S7-1200 + SB 1221, 2026-09-22):
            // si se lee justo después de PlugNew, las dos vías dan resultados distintos:
            //   · recorrer host.DeviceItems (colección compuesta): **no ve** el módulo recién insertado (no se ha refrescado)
            //   · buscar por la ruta 'anfitrión/nombre del módulo': **sí lo encuentra** (GetDeviceItemIoAddresses usa esta vía)
            // Si solo se confiara en la colección compuesta, una inserción correcta se juzgaría VerifyFailed:
            // es conservador pero impreciso, y llevaría a quien llama a insertar de nuevo.
            // Por eso aquí se contrasta con la vía que se ha demostrado fiable.
            if (after == null && !string.IsNullOrWhiteSpace(itemName))
            {
                var byPath = GetDeviceItem(deviceItemPath.TrimEnd('/') + "/" + itemName);
                if (byPath != null)
                {
                    after = DescribeItem(byPath);
                    if (after.PositionNumber > 0) acceptedSlot = after.PositionNumber;
                }
            }

            if (after == null)
            {
                result.Reason = "VerifyFailed";
                result.Message = $"Fallo en la verificación por relectura: no se leyó ningún módulo en la ranura {acceptedSlot}. "
                               + "PlugNew devolvió un objeto pero no quedó ubicado en la configuración; compruébelo en la interfaz de TIA.";
                return result;
            }

            if (!after.IsPlugged)
            {
                result.Plugged = after;
                result.Reason = "VerifyFailed";
                result.Message = $"Fallo en la verificación por relectura: '{after.Name}' en la ranura {acceptedSlot} tiene IsPlugged=false.";
                return result;
            }

            result.Plugged = after;

            // Las direcciones también se releen: se muestran directamente los valores actuales para ahorrar un viaje de ida y vuelta.
            var verifyItem = verifyHost.DeviceItems?.FirstOrDefault(d =>
            {
                try { return d.PositionNumber == acceptedSlot; } catch { return false; }
            });
            // Mismo problema de «la colección compuesta no se ha refrescado»: si no se encuentra ahí, se obtiene por ruta (arriba se comprobó que la ruta es fiable).
            if (verifyItem == null && !string.IsNullOrWhiteSpace(itemName))
            {
                verifyItem = GetDeviceItem(deviceItemPath.TrimEnd('/') + "/" + itemName);
            }
            if (verifyItem != null)
            {
                result.Addresses = ReadAddresses(verifyItem);
            }

            result.Ok = true;
            var addrText = result.Addresses == null || result.Addresses.Count == 0
                ? "este módulo no tiene actualmente direcciones de E/S"
                : "direcciones actuales " + string.Join(" / ", result.Addresses.Select(a => a.ToString()));

            result.Message = $"Se insertó '{acceptedType}' en la ranura {acceptedSlot} de '{deviceItemPath}', "
                           + $"con el nombre de módulo '{after.Name}'; la relectura confirma IsPlugged=true; {addrText}. "
                           + "Para cambiar la dirección inicial a otro valor (por ejemplo, entradas desde %I2.0 → startAddress=2), "
                           + "use SetDeviceItemIoAddress; esta herramienta no gestiona direcciones. Después ejecute CompileSoftware + SaveProject.";
            return result;
            });
        }

        private static string FormatSlots(IReadOnlyList<PlugLocationInfo> free)
        {
            return free.Count == 0
                ? "(ninguna)"
                : string.Join(", ", free.Select(x => string.IsNullOrWhiteSpace(x.Label)
                    ? x.PositionNumber.ToString()
                    : $"{x.PositionNumber}({x.Label})"));
        }

        /// <summary>
        /// Construye las variantes de TypeIdentifier. De las grafías del número de pedido con espacios
        /// (6ES7221... / 6ES7 221...) TIA solo reconoce una, y los usuarios escriben ambas, así que se reutiliza
        /// la lógica de normalización de la adición de equipos completos y se prueban una a una.
        /// </summary>
        private static List<string> BuildPlugTypeIdentifiers(string orderNumber, string version)
        {
            var raw = (orderNumber ?? "").Trim();

            // Si el usuario ya ha dado el TypeIdentifier completo, no se construye nada más y se usa tal cual.
            if (raw.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase))
            {
                return new List<string> { raw };
            }

            var orders = new List<string>
            {
                raw,
                NormalizeOrderNumber(raw),
                TryFormatMlfbWithSpaces(raw),
                TryFormatMlfbWithSpaces(NormalizeOrderNumber(raw))
            }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            var v = (version ?? "").Trim();
            var vNoV = v.StartsWith("V", StringComparison.OrdinalIgnoreCase) ? v.Substring(1) : v;

            var versions = new List<string>();
            if (!string.IsNullOrWhiteSpace(v))
            {
                versions.Add(v);
                versions.Add("V" + vNoV);
                versions.Add(vNoV);
                if (v.Contains('.'))
                {
                    versions.Add("V" + vNoV + ".0");
                }
            }

            versions = versions.Where(x => !string.IsNullOrWhiteSpace(x))
                               .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            var result = new List<string>();
            foreach (var o in orders)
            {
                foreach (var ver in versions)
                {
                    result.Add($"OrderNumber:{o}/{ver}");
                }

                // La forma sin versión va al final: deja que TIA elija la versión predeterminada y es el último recurso cuando la versión está mal escrita.
                result.Add($"OrderNumber:{o}");
            }

            return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Nombre del nuevo módulo: si el usuario no lo da, se genera automáticamente evitando nombres de hermanos ya existentes (un nombre duplicado hace fallar PlugNew directamente).</summary>
        private static string ResolveNewItemName(DeviceItem host, string? requested, int slot)
        {
            var siblings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (DeviceItem child in host.DeviceItems)
                {
                    if (child?.Name != null)
                    {
                        siblings.Add(child.Name);
                    }
                }
            }
            catch
            {
                // Si no se pueden leer los hermanos, no se evitan duplicados y se deja que TIA notifique el nombre repetido.
            }

            var baseName = string.IsNullOrWhiteSpace(requested) ? $"Module_{slot}" : requested!.Trim();
            if (!siblings.Contains(baseName))
            {
                return baseName;
            }

            for (int i = 2; i < 100; i++)
            {
                var candidate = $"{baseName}_{i}";
                if (!siblings.Contains(candidate))
                {
                    return candidate;
                }
            }

            return baseName;
        }

        /// <summary>
        /// Pregunta al catálogo de hardware si reconoce este número de pedido.
        /// Devolver (null, nota) significa que **no se pudo consultar** (no hay conexión con Portal / catálogo no disponible);
        /// esto debe distinguirse de «se consultó y no existe», o se notificaría «el catálogo no se puede usar»
        /// como «el número de pedido no existe».
        /// </summary>
        private (bool? known, string note) ProbeCatalogForOrderNumber(string orderNumber)
        {
            try
            {
                var hits = SearchHardwareCatalog(NormalizeOrderNumber(orderNumber), 5);
                if (hits == null || hits.Count == 0)
                {
                    return (false, "");
                }

                var first = hits.FirstOrDefault();
                var desc = first?.Description ?? first?.TypeName ?? "";
                var ver = string.IsNullOrWhiteSpace(first?.Version) ? "" : $", versión del catálogo {first!.Version}";
                return (true, string.IsNullOrWhiteSpace(desc) ? ver : $" ({desc}{ver})");
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "La consulta al catálogo de hardware falló al clasificar el fallo de inserción");
                return (null, " (el catálogo de hardware no se puede consultar ahora, por lo que no se puede confirmar si el número de pedido existe)");
            }
        }

        #endregion
    }
}
