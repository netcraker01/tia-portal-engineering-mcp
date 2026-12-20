# Instrucciones y plantillas PLC

Esta guía acompaña a `templates/plc/` para generar estructuras genéricas de programas PLC. Las plantillas cubren SCL, redes de llamada LAD, tablas de variables, UDT, DB globales, FC, FB y DB de interfaz HMI.

## Contenido

| Categoría | Contenido |
|---|---|
| Lógica booleana | `AND`, `OR`, `NOT`, asignación, retención y reinicio |
| Ramificación | `IF / ELSIF / ELSE`, `CASE` |
| Temporización | Estructura de llamada a `TON` y bit de temporización completada |
| Conteo | Detección de flanco ascendente, acumulación, reinicio y llegada al valor predefinido |
| Aritmética | Suma, resta, multiplicación, división, error y valor absoluto |
| Comparación | `=`, `<>`, `>`, `>=`, `<`, `<=` |
| Limitación | `LIMIT` y comprobación de rango |
| Conversión de tipos | `INT_TO_DINT`, `DINT_TO_REAL`, `REAL_TO_DINT`, `BOOL_TO_DINT` |
| Bucles | `FOR` |
| Estructuras de datos | Tabla Tag, UDT, Global DB y DB de interfaz HMI |
| LAD | Recetas de redes de llamada `BuildFlgNetCallXml` y ejemplos XML verificados |

## Orden de importación recomendado

```text
tagtable_basic_signals.json          (PlcBuildAndImport, tagtable)
udt_basic_status.json                (PlcBuildAndImport, udt)
db_basic_status.json                 (PlcBuildAndImport, globaldb)
db_hmi_interface.json                (PlcBuildAndImport, globaldb)
lad-recipes/lad_call_recipes.json    (BuildFlgNetCallXml)
scl-examples/FC_InstructionGallery.scl   (importación SCL externa)
scl-examples/FC_BasicScaleLimit.scl      (importación SCL externa)
scl-examples/FC_MathCompareDemo.scl      (importación SCL externa)
scl-examples/FB_BasicLatch.scl           (importación SCL externa)
scl-examples/FB_TimerCounterDemo.scl     (importación SCL externa)
scl-examples/FB_StepSequenceDemo.scl     (importación SCL externa)
```

> **Utiliza SCL externo para todos los FC/FB, no el DSL.** El DSL de `PlcBuildAndImport(kind=fc|fb)` solo acepta
> un nombre de variable en `condition`/`source`; no puede analizar expresiones como `Setpoint - Actual`, `Disable OR FaultLatch`,
> `ABS(...)` o `CASE` (la compilación devuelve `Tag not defined`). Por tanto, importa los FC/FB con aritmética,
> comparaciones, funciones o CASE como fuentes nativas `scl-examples/*.scl`, mediante `ImportPlcExternalSource` +
> `GenerateBlocksFromExternalSource`. Los antiguos `plcbuild-json/fc_*.json` y `fb_*.json` están obsoletos
> (se conservan marcados como `_deprecated`; no vuelvas a usar sus expresiones).

Cada archivo `plcbuild-json/*.json` (solo tagtable/udt/globaldb) contiene:

```json
{
  "kind": "globaldb",
  "tool": "PlcBuildAndImport",
  "json": {}
}
```

Al llamar a `PlcBuildAndImport`, serializa el campo `json` como cadena y pásalo a la herramienta. Los archivos `.scl` de FC/FB se importan directamente como fuentes externas, sin serialización.

## Validación

- Ejecuta primero todas las plantillas con `dryRun=true`.
- Tras la importación real, ejecuta `CompileAndDiagnosePlc`.
- Guarda cuando no haya errores de compilación.
- Las variables HMI deben vincularse a un tag PLC o a miembros de `DB_HMI_Interface`.
- Usa las redes de llamada LAD para organizar las llamadas, sin escribir a mano árboles de redes complejos.

## Lecturas adicionales

- **`docs/plc-network-patterns-expanded.md`**: división en varias redes, reglas de ubicación de temporizadores y flancos, y reparto de funciones entre SCL y LAD para llevar segmentos de programa del nivel de demostración al de ingeniería.
