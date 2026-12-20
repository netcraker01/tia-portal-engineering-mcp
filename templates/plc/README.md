# Biblioteca de plantillas PLC

Este directorio proporciona plantillas PLC genéricas necesarias para generar proyectos de TIA Portal: tablas de variables, UDT, DB globales, FC/FB SCL, recetarios de llamadas LAD y ejemplos de origen SCL externo. Las plantillas no contienen segmentos de programa de proyectos de campo.

## Directorio

| Ruta | Uso |
|---|---|
| `instruction-recipes/basic_plc_instruction_recipes.json` | Recetarios de instrucciones y sintaxis |
| `plcbuild-json/*.json` | Plantillas de parámetros de entrada de `PlcBuildAndImport` (solo tagtable/udt/globaldb) |
| `lad-recipes/lad_call_recipes.json` | Recetarios de redes de llamada LAD para `BuildFlgNetCallXml` |
| `scl-examples/*.scl` | Origen SCL externo: bloques funcionales FC/FB + ejemplos de instrucciones |

## Plantillas PLC Build (DSL: tagtable / udt / globaldb)

| Archivo | Tipo | Contenido |
|---|---|---|
| `tagtable_basic_signals.json` | tagtable | Variables básicas de comandos, estados y valores de proceso |
| `udt_basic_status.json` | udt | Estructura básica de estado, valores numéricos y contadores |
| `db_basic_status.json` | globaldb | DB de estado básica |
| `db_hmi_interface.json` | globaldb | DB de interfaz HMI: comandos, estados, parámetros y valores mostrados |

## Bloques funcionales FC/FB (SCL externo, no pasa por el DSL)

Los FC/FB con aritmética/comparaciones/funciones/CASE exceden la capacidad del DSL monovariable de `PlcBuildAndImport`; se importan de forma unificada con `.scl` nativo mediante `ImportPlcExternalSource` + `GenerateBlocksFromExternalSource`.

| Archivo | Tipo | Contenido |
|---|---|---|
| `scl-examples/FC_BasicScaleLimit.scl` | fc | Escalado lineal y limitación LIMIT |
| `scl-examples/FC_MathCompareDemo.scl` | fc | ABS, comparaciones, errores, salida limitada |
| `scl-examples/FB_BasicLatch.scl` | fb | Enclavamiento booleano y reset |
| `scl-examples/FB_TimerCounterDemo.scl` | fb | Temporización TON, conteo por flanco de subida, reset |
| `scl-examples/FB_StepSequenceDemo.scl` | fb | Máquina de estados de secuencia CASE |
| `scl-examples/FC_InstructionGallery.scl` | fc | Ejemplo de referencia de instrucciones SCL |

> Los antiguos `plcbuild-json/fc_*.json` y `fb_*.json` están obsoletos y marcados `_deprecated`; no uses su sintaxis de expresiones.

## Orden de llamadas

1. `Bootstrap`
2. `Connect`
3. `GetProjectTree`
4. `ValidateAutomationContext`
5. Ejecuta `PlcBuildAndImport(dryRun=true)` plantilla a plantilla
6. Ejecuta `PlcBuildAndImport(dryRun=false)` en orden de dependencias
7. `CompileAndDiagnosePlc`
8. Lee de nuevo bloques, tablas de variables o diagnósticos de compilación
9. `SaveProject`

Orden de importación recomendado: TagTable -> UDT -> GlobalDB -> SCL externo (FC/FB) -> ejemplos LAD/XML.

## Notas

- Todos los `softwarePath`, rutas de grupo y rutas de dispositivo deben proceder de la lectura de vuelta desde TIA.
- El parámetro `json` de `PlcBuildAndImport` es una cadena: antes de llamarlo hay que serializar el campo `json` de la plantilla.
- El origen `.scl` externo debe mantener UTF-8 con BOM antes de importarlo; en caso de duda, es preferible generar el XML con `PlcBuildAndImport`.
- Las redes LAD/FBD complejas deben usar XML validado exportado desde TIA o generar la red de llamada con `BuildFlgNetCallXml`.