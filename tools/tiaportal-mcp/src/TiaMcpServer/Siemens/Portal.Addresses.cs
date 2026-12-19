using Microsoft.Extensions.Logging;
using Siemens.Engineering.HW;
using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// Partial: lectura y escritura de las direcciones iniciales de E/S del hardware.
    ///
    /// Por qué va en un archivo aparte: es una operación de escritura de la **configuración de hardware**,
    /// con un modelo de riesgo completamente distinto del de las operaciones a nivel de bloque:
    /// una dirección incorrecta no produce ningún error de compilación; solo hace que el programa lea datos de otro módulo.
    ///
    /// La forma de la API se obtuvo **mediante reflexión medida en el proyecto original (upstream)** (2026-09-03, V21); no es una deducción:
    ///   DeviceItem.Addresses     → AddressComposition, la colección en sí es de solo lectura
    ///   Address.StartAddress     → Int32, **escribible**
    ///   Address.Length           → Int32, **escribible**
    ///   Address.IoType           → AddressIoType, **solo lectura** (None/Input/Output/Substitute/Diagnosis)
    /// La colección es de solo lectura pero sus elementos son escribibles, así que cambiar una dirección
    /// consiste en modificar el objeto Address, no en insertar uno nuevo en la colección.
    ///
    /// Punto de adaptación de este repositorio: el proyecto original usa GetDeviceItemByPath; este repositorio usa GetDeviceItem (misma responsabilidad).
    /// </summary>
    public partial class Portal
    {
        #region io addresses

        /// <summary>Instantánea de una dirección de E/S. StartAddress / Length son siempre **valores originales del motor**, sin ninguna conversión.</summary>
        public sealed class IoAddressInfo
        {
            public string IoType { get; set; } = "";
            public int StartAddress { get; set; }
            public int Length { get; set; }

            public override string ToString() => $"{IoType} start={StartAddress} length={Length}";
        }

        /// <summary>
        /// Lee todas las direcciones de E/S de un elemento de dispositivo.
        /// Devolver null significa «no hay proyecto conectado / no se encontró el elemento de dispositivo»; es distinto de
        /// «este elemento de dispositivo simplemente no tiene direcciones» (lista vacía).
        ///
        /// ⚠ Debe ejecutarse por completo dentro de _sta.Run: item.Addresses devuelve un RCW de Openness
        /// y leer sus propiedades desde otro hilo produce "Cross-thread operation is not valid in Openness within STA".
        /// Este método lo convierte dentro del hilo STA en un POCO normal (IoAddressInfo) antes de devolverlo, de modo que el RCW no se filtra.
        /// (La versión original no lo envolvía y en este repositorio falla seguro; solo se descubrió con la verificación en un equipo real.)
        /// </summary>
        public IReadOnlyList<IoAddressInfo>? GetDeviceItemAddresses(string deviceItemPath)
        {
            return _sta.Run<IReadOnlyList<IoAddressInfo>?>(() =>
            {
                _logger?.LogInformation($"Obteniendo las direcciones de E/S del elemento de dispositivo: {deviceItemPath}");

                if (IsProjectNull())
                {
                    return null;
                }

                var item = GetDeviceItem(deviceItemPath);
                if (item == null)
                {
                    return null;
                }

                return ReadAddresses(item);
            });
        }

        /// <summary>
        /// Cuando un elemento de dispositivo no tiene direcciones de E/S propias, comprueba si las tienen sus **subelementos**.
        ///
        /// Por qué hace falta: en la E/S distribuida (serie ET200) y en muchas estaciones de bastidor, las direcciones cuelgan de
        /// los subelementos y no del propio objeto de módulo. Responder solo «este elemento de dispositivo no tiene ninguna dirección de E/S»
        /// haría pensar que la herramienta no puede leerlas y llevaría a revisar una configuración que no tiene ningún problema.
        /// Devuelve una lista "nombre del subelemento → resumen de direcciones" y baja solo un nivel (más profundo se convierte en el árbol completo, con más ruido que información).
        /// </summary>
        public List<string> DescribeChildItemsWithAddresses(string deviceItemPath)
        {
            return _sta.Run(() =>
            {
                var hints = new List<string>();
                if (IsProjectNull()) return hints;
                var item = GetDeviceItem(deviceItemPath);
                if (item == null) return hints;

                foreach (DeviceItem child in item.DeviceItems)
                {
                    if (child == null) continue;
                    List<IoAddressInfo> childAddresses;
                    try { childAddresses = ReadAddresses(child); }
                    catch { continue; }
                    if (childAddresses.Count == 0) continue;
                    hints.Add(child.Name + " → " + string.Join(", ",
                        childAddresses.Select(a => a.IoType + " " + a.StartAddress + "(len " + a.Length + ")")));
                }
                return hints;
            });
        }

        private static List<IoAddressInfo> ReadAddresses(DeviceItem item)
        {
            var list = new List<IoAddressInfo>();
            var addresses = item.Addresses;
            if (addresses == null)
            {
                return list;
            }

            foreach (Address a in addresses)
            {
                if (a == null)
                {
                    continue;
                }

                list.Add(new IoAddressInfo
                {
                    IoType = a.IoType.ToString(),
                    StartAddress = a.StartAddress,
                    Length = a.Length
                });
            }

            return list;
        }

        /// <summary>
        /// Cambia la dirección inicial de E/S de un elemento de dispositivo y la **verifica releyéndola**.
        /// </summary>
        /// <param name="deviceItemPath">Ruta del elemento de dispositivo, por ejemplo "PLC_1/DI 8x24VDC_1"</param>
        /// <param name="ioType">Input / Output / Diagnosis / Substitute, sin distinguir mayúsculas de minúsculas</param>
        /// <param name="startAddress">Nueva dirección inicial (valor original del motor, desplazamiento en bytes; %I2.0 corresponde a 2)</param>
        /// <returns>
        /// (ok, message, before, after). Con ok=false, message explica **concretamente** qué paso no se cumplió;
        /// nunca devuelve «correcto pero en realidad no se cambió»: tras escribir siempre se vuelve a leer y se compara.
        /// </returns>
        public (bool ok, string message, IoAddressInfo? before, IoAddressInfo? after) SetDeviceItemStartAddress(
            string deviceItemPath, string ioType, int startAddress)
        {
            // También debe ejecutarse por completo en el hilo STA: Address es un RCW y escribir su StartAddress desde otro hilo falla seguro.
            return _sta.Run<(bool ok, string message, IoAddressInfo? before, IoAddressInfo? after)>(() =>
            {
            _logger?.LogInformation(
                $"Estableciendo la dirección inicial de E/S: elemento={deviceItemPath}, ioType={ioType}, inicio={startAddress}");

            if (IsProjectNull())
            {
                return (false, "No hay conexión con ningún proyecto de TIA Portal. Llama primero a Connect / OpenProject "
                             + "(o a AttachToOpenProject para tomar el control de un proyecto ya abierto).", null, null);
            }

            if (startAddress < 0)
            {
                return (false, $"La dirección inicial no puede ser negativa (se recibió {startAddress}).", null, null);
            }

            if (!TryParseIoType(ioType, out var wanted))
            {
                return (false, $"ioType '{ioType}' no reconocido. Valores admitidos: Input, Output, Diagnosis, Substitute.",
                        null, null);
            }

            var item = GetDeviceItem(deviceItemPath);
            if (item == null)
            {
                return (false, $"No se encontró el elemento de dispositivo '{deviceItemPath}'. Usa GetDeviceItemTree para confirmar cada segmento de la ruta.",
                        null, null);
            }

            var addresses = item.Addresses;
            if (addresses == null || !addresses.Any())
            {
                // «No hay direcciones» y «la dirección no se puede cambiar» son dos problemas distintos; se explican por separado.
                return (false, $"El elemento de dispositivo '{deviceItemPath}' no tiene ninguna dirección de E/S. "
                             + "Es habitual cuando se trata de un objeto que por naturaleza no ocupa E/S, como un bastidor, una fuente o una interfaz; "
                             + "comprueba que la ruta apunte al **propio módulo de señales**.", null, null);
            }

            Address? target = null;
            foreach (Address a in addresses)
            {
                if (a != null && a.IoType == wanted)
                {
                    target = a;
                    break;
                }
            }

            if (target == null)
            {
                var have = string.Join(" / ", ReadAddresses(item).Select(x => x.IoType).Distinct());
                return (false, $"El elemento de dispositivo '{deviceItemPath}' no tiene direcciones de tipo {wanted}; las que tiene realmente son: {have}.",
                        null, null);
            }

            var before = new IoAddressInfo
            {
                IoType = target.IoType.ToString(),
                StartAddress = target.StartAddress,
                Length = target.Length
            };

            if (before.StartAddress == startAddress)
            {
                // Idempotente: el valor ya era ese; se indica con sinceridad que no se modificó, sin informar de un falso «modificado».
                return (true, $"La dirección inicial ya era {startAddress}; no se ha modificado nada.", before, before);
            }

            try
            {
                target.StartAddress = startAddress;
            }
            catch (Exception ex)
            {
                // Aquí llegan los solapamientos de direcciones, los módulos que no permiten cambiar la dirección, etc. La causa debe devolverse al llamador.
                return (false, $"Error al escribir la dirección inicial: {ex.Message}"
                             + " (causas habituales: solapamiento con el área de direcciones de otro módulo, o el módulo no permite modificar su dirección).",
                        before, null);
            }

            // Tras escribir hay que volver a obtener el valor y compararlo. Que la asignación no dé error ≠ que haya surtido efecto.
            var afterList = ReadAddresses(item);
            var after = afterList.FirstOrDefault(x => x.IoType == before.IoType);

            if (after == null)
            {
                return (false, "Tras escribir, al releer ya no se encuentra la dirección del mismo tipo; el estado es anómalo, confírmalo en la interfaz de TIA.", before, null);
            }

            if (after.StartAddress != startAddress)
            {
                return (false, $"La escritura no ha surtido efecto: se esperaba {startAddress} y la relectura sigue siendo {after.StartAddress}. "
                             + "Es posible que la dirección inicial de este módulo esté bloqueada por la configuración.", before, after);
            }

            return (true, $"La dirección inicial ha cambiado de {before.StartAddress} a {after.StartAddress}"
                        + " (valor original del motor, desplazamiento en bytes). Recuerda ejecutar CompileSoftware y SaveProject después del cambio.",
                    before, after);
            });
        }

        private static bool TryParseIoType(string text, out AddressIoType value)
        {
            value = AddressIoType.None;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            foreach (AddressIoType candidate in Enum.GetValues(typeof(AddressIoType)))
            {
                if (candidate == AddressIoType.None)
                {
                    continue;
                }

                if (string.Equals(candidate.ToString(), text.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    value = candidate;
                    return true;
                }
            }

            return false;
        }

        #endregion
    }
}
