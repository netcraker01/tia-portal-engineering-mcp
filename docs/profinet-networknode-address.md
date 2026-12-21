---
summary: Cambiar direcciones IP PROFINET mediante los atributos dinámicos de NetworkNode en Openness
kind: doc
when: Consultar al editar la IP o máscara de un PLC/HMI desde el MCP
env: tia
---

# Direcciones IP PROFINET y `NetworkNode`

## Conclusión

TIA Portal Openness expone la escritura de la IP PROFINET en V19. La dirección no
es un atributo del `DeviceItem`: es un atributo dinámico del `NetworkNode`
obtenido desde el servicio `NetworkInterface`.

El problema anterior estaba en el MCP: `GetDeviceItemNetworkInfo` y
`SetDeviceItemAttribute` solo inspeccionaban/escribían el `DeviceItem`, por lo que
buscar `Address` allí nunca podía cambiar la IP del nodo.

## API de Openness verificada

Para un nodo Ethernet, Openness documenta estos atributos dinámicos:

- `Address` — dirección IPv4, grabable según el tipo de nodo.
- `SubnetMask` — máscara de subred.
- `RouterAddress`, `UseRouter`, `DhcpClientId` e `IpProtocolSelection`.

Se accede a ellos mediante `IEngineeringObject.GetAttribute` y
`IEngineeringObject.SetAttribute`, en el hilo STA de Openness. La documentación
oficial no exige una herramienta distinta para V19; la API disponible en V19 es
la razón por la que la corrección debe estar en el MCP.

## Herramienta MCP

Use `SetProfinetNodeNetworkConfiguration` con la ruta exacta de estación de
`GetProjectTree`:

1. `dryRun=true` (predeterminado) para validar y mostrar `before/after`.
2. `dryRun=false` para escribir `Address` y `SubnetMask`.
3. Ejecutar `CompileSoftware` y `SaveProject`.
4. Verificar con `GetDeviceIpAddress` y, para un PLC, `GoOnline`.

La herramienta selecciona el primer nodo industrial Ethernet del dispositivo,
relee los valores después de escribir y hace una restauración de mejor esfuerzo
si falla la escritura de uno de los atributos.

## Límite importante

La herramienta cambia la configuración offline del proyecto. No programa por sí
sola la dirección en el equipo físico; para que el PLC/HMI adopte la nueva
configuración hay que descargar la configuración al dispositivo siguiendo el
flujo normal de TIA.
