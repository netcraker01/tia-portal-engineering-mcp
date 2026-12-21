# Herramientas de hardware y red

Identificador del documento: `hardware-network`

Estas herramientas dividen la configuración de la red de hardware en operaciones básicas combinables y verificables. El principio esencial es que las rutas deben proceder de una lectura de TIA y que, tras escribir, debe devolverse evidencia de lectura; no se deben deducir CPU, HMI, interfaces ni atributos a partir de sus nombres.

## Flujo de trabajo seguro

1. `Connect`
2. `GetState`
3. `GetProjectTree`
4. `GetDeviceItemTree(deviceItemPath)`
5. `GetDeviceItemNetworkInfo(deviceItemPath)`
6. `GetDeviceIpAddress(devicePath)` para leer la IP real del `NetworkNode`
7. `SetProfinetNodeNetworkConfiguration(..., dryRun=true)`
8. `SetProfinetNodeNetworkConfiguration(..., dryRun=false)` si la previsualización es correcta
9. `PlanHardwareNetworkConfiguration(planJson)` para las operaciones de subred/CPU restantes
10. `GetDeviceIpAddress(devicePath)` como lectura posterior
11. Compila y guarda solo cuando la lectura de comprobación y los diagnósticos sean aceptables.

## PlanHardwareNetworkConfiguration

`PlanHardwareNetworkConfiguration(planJson)` funciona únicamente sin conexión. No se conecta a TIA Portal ni modifica ningún proyecto.

Tipos de operación admitidos:

- `EnsureSubnet`
- `AttachDeviceNodeToSubnet`
- `SetCpuCommonSettings`

Ejemplo:

```json
{
  "operations": [
    {
      "type": "EnsureSubnet",
      "anchorDeviceItemPath": "PLC_1/PLC_1.CPU_1",
      "subnetType": "PROFINET",
      "subnetName": "PN_IE_1",
      "ip": "192.168.0.1",
      "mask": "255.255.255.0"
    },
    {
      "type": "AttachDeviceNodeToSubnet",
      "deviceItemPath": "HMI_1/HMI_1.IE_CP_1",
      "interfaceIndex": 0,
      "subnetName": "PN_IE_1"
    },
    {
      "type": "SetCpuCommonSettings",
      "cpuPath": "PLC_1/PLC_1.CPU_1",
      "settings": {
        "exactAttributes": {
          "Name": "PLC_1"
        }
      }
    }
  ]
}
```

El planificador rechaza rutas supuestas como `PLC`, `CPU` o `HMI`, rutas con comodines, tipos de subred no admitidos, valores IPv4 o de máscara no válidos y configuraciones de CPU que utilicen alias en lugar de los nombres exactos de atributos de TIA.

## EnsureSubnet

`EnsureSubnet(anchorDeviceItemPath, subnetType, subnetName)` crea o reutiliza una subred Industrial Ethernet / PROFINET tomando como referencia la ruta real de un elemento de dispositivo.

Reglas:

- `anchorDeviceItemPath` debe proceder de `GetProjectTree` / `GetDeviceItemTree`.
- `subnetType` se limita a `PROFINET`, `PN`, `PN/IE`, `IndustrialEthernet` o `Industrial Ethernet`.
- La herramienta devuelve líneas `readback` con la ruta del nodo, el elemento, el tipo de nodo y `connectedSubnet`.

## AttachDeviceNodeToSubnet

`AttachDeviceNodeToSubnet(deviceItemPath, interfaceIndex, subnetName, anchorDeviceItemPath?)` conecta a una subred un nodo Industrial Ethernet / PROFINET detectado.

Reglas:

- Obtén `deviceItemPath` de la lectura del proyecto.
- Usa el `interfaceIndex` de la lista de nodos candidatos en los metadatos devueltos.
- Indica `anchorDeviceItemPath` solo cuando pueda ser necesario asegurar primero la existencia de la subred.
- La herramienta devuelve `readback`; solo indica éxito cuando la subred solicitada y el nodo de destino son visibles después de la operación.

## SetCpuCommonSettings

`SetCpuCommonSettings(cpuPath, settingsJson)` escribe atributos exactos del elemento de dispositivo de la CPU.

`settingsJson` debe usar esta estructura:

```json
{
  "exactAttributes": {
    "ExactAttributeNameFromGetDeviceItemNetworkInfo": "value"
  }
}
```

No indiques alias como `ip`, `gateway` o `profinetName` salvo que sean los nombres exactos de atributos de TIA devueltos por `GetDeviceItemInfo` o `GetDeviceItemNetworkInfo`. La herramienta rechaza atributos inexistentes o no modificables y devuelve listas de los aplicados y rechazados, junto con evidencia de lectura.

## SetProfinetNodeNetworkConfiguration

`SetProfinetNodeNetworkConfiguration(devicePath, ipAddress, subnetMask, routerAddress, dryRun)`
es la herramienta específica para cambiar la IP de un PLC o HMI. Openness expone
`Address` y `SubnetMask` como atributos dinámicos del `NetworkNode`, no como
atributos del `DeviceItem`.

La llamada predeterminada `dryRun=true` valida la IPv4, localiza el primer nodo
Industrial Ethernet del dispositivo y devuelve `before/after` sin escribir. Para
aplicar el cambio se debe pasar `dryRun=false`; el MCP relee los atributos y
devuelve el resultado. Después hay que ejecutar `CompileSoftware` y
`SaveProject`. Esta escritura modifica el proyecto offline; para cambiar el
equipo físico hace falta la descarga normal de TIA.

## Notas de seguridad

- Estas herramientas editan el proyecto sin conexión; no se conectan en línea ni realizan operaciones Force.
- La supervisión en línea sigue siendo de solo lectura y está separada de las modificaciones de la red de hardware.
- No guardes el proyecto hasta que la lectura devuelta y los diagnósticos de compilación posteriores sean aceptables.
