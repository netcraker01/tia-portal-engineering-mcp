# Tabla de selección del controlador de conexión HMI

Este documento describe cómo elegir el **controlador de comunicación (CommunicationDriver)** al crear conexiones HMI mediante `EnsureUnifiedHmiConnection` o en TIA. Un controlador incorrecto puede hacer que toda la columna de variables HMI aparezca en rojo, que no haya valores en ejecución o que la conexión indique «sin conexión».

## Reglas de selección

| Familia de CPU PLC | Prefijo habitual de referencia | CommunicationDriver (contiene la cadena) |
|--------------|------------------|----------------------------------|
| S7-1500 | `6ES7 5xx-…` | `SIMATIC S7 1500` |
| S7-1200 | `6ES7 21x-…` | `SIMATIC S7 1200` |
| S7-300 | `6ES7 31x-…` | `SIMATIC S7 300/400` |
| S7-400 | `6ES7 41x-…` | `SIMATIC S7 300/400` |
| SIMATIC ET 200SP CPU | `6ES7 51x-…` | `SIMATIC S7 1500` |
| SoftPLC / S7-PLCSIM Adv. | Destino de simulación | `SIMATIC S7 1500` o `SIMATIC S7 1200`, según el tipo de CPU simulada |

El MCP deduce la familia a partir de la referencia del dispositivo PLC en `TypeIdentifier`. **Atención**: las referencias del catálogo TIA suelen contener espacios, por ejemplo `6ES7 211-1BE40-0XB0`. Si una implementación antigua solo busca `6ES721…` sin espacios, puede clasificarla erróneamente como UNKNOWN y dejar el controlador predeterminado **S7-300/400**. En el código fuente, `Portal.cs` → `InferUnifiedPlcFamilyFromSoftwarePath` elimina los espacios antes de comparar; **vuelve a compilar `TiaMcpServer.exe` y sustituye el ejecutable homónimo del paquete** (o usa directamente la nueva salida Release generada bajo `tools/tiaportal-mcp`).

Si sigue seleccionándose por defecto `SIMATIC S7 300/400`, cambia **manualmente en TIA** al controlador correspondiente y vuelve a leerlo con `DescribeObject` para verificarlo.

## Diagnóstico rápido (S7-1200 muestra 300/400)

| Causa | Explicación | Acción |
|------|------|------|
| Referencia con espacios | `TypeIdentifier` contiene `6ES7 211…` en lugar de `6ES7211…` y la lógica antigua no lo reconoce | Actualiza el ejecutable MCP (véase arriba) |
| Sin conexión a la subred PN | Solo afecta a la conexión en línea; no siempre cambia el controlador mostrado, pero las variables aparecerán en rojo | `ConnectDeviceNodesToProfinetSubnet` o conexión manual a la subred |
| Diferencia regional en nombres de enumeración | En algunos idiomas de instalación puede fallar la escritura de la cadena | Selecciona el controlador manualmente en TIA una vez |

## Parámetros importantes

| Campo | Regla de selección |
|------|----------|
| `Partner` | Nombre del dispositivo PLC, igual al nodo `Devices` en `GetProjectTree`, por ejemplo `PLC_Main` |
| `Station` | En proyectos con varias CPU, selecciona la estación que contiene la CPU |
| `Node` | Nombre de la interfaz PROFINET, por ejemplo `PROFINET 接口_1` |
| `InitialAddress` | IP del puerto PN del PLC, por ejemplo `192.168.0.1` (lectura en línea) |
| `CommunicationDriver` | Véase la tabla anterior |

## Lista de comprobación

1. La lectura de `DescribeObject(HmiConnection)` muestra que el nombre de `CommunicationDriver` contiene la cadena correcta.
2. Los puertos PN de HMI y PLC están en la **misma subred** (`ConnectDeviceNodesToProfinetSubnet`).
3. El PLC se ha compilado correctamente; los DB referenciados por las variables HMI existen y están compilados.
4. El DB de interfaz HMI usa acceso **no optimizado (Standard)** para facilitar el direccionamiento absoluto.

## Errores de selección frecuentes

| Síntoma | Causa | Solución |
|------|------|------|
| Toda la columna está en rojo | El controlador es `SIMATIC S7 300/400`, pero el PLC es un 1200/1500 | Cambia CommunicationDriver al controlador correspondiente en TIA, guarda y vuelve a leer |
| Solo algunos Tag están en rojo | Dirección fuera de rango o número de DB o desplazamiento de bytes incorrecto | Comprueba de nuevo el ancho y la alineación con `DBn.DBW/DBD` |
| Conexión en gris | Faltan valores en Partner/Station/Node | Vuelve a crearla con `EnsureUnifiedHmiConnection` o completa los campos en TIA |
