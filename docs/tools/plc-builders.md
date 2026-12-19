# Herramientas MCP de generación PLC

Identificador del documento: `plc-builders`

Este documento define el contrato estable de las herramientas de generación de XML PLC que ofrece el servidor MCP de TIA.
Todas las herramientas de esta página están diseñadas para las estructuras XML de TIA Portal V21 y mantienen las medidas de seguridad existentes:

- Las herramientas que solo generan funcionan sin conexión y devuelven únicamente cadenas XML.
- `PlcBuildAndImport` usa `dryRun=true` por defecto; genera XML, escribe un archivo temporal, lo clasifica y devuelve un plan de importación.
- Las escrituras reales en TIA solo se realizan con `dryRun=false`, después de obtener `softwarePath` y las rutas de grupo de `GetProjectTree` / `ValidateAutomationContext`.
- La importación no demuestra que la compilación sea correcta. Con `dryRun=false`, mantén `compileAfter=true` salvo que exista una razón concreta para no hacerlo.
- No supongas direcciones ni miembros de DB para la integración HMI/PLC. Usa símbolos exportados o una correspondencia explícita.

## Selección de herramientas

Utiliza las herramientas de generación cuando necesites XML para revisión, informes o importación posterior:

| Herramienta | Alcance | Escribe en el proyecto |
|---|---|---|
| `BuildPlcUdtXml` | UDT / `SW.Types.PlcStruct` | No |
| `BuildPlcTagTableXml` | Tabla de variables PLC / `SW.Tags.PlcTagTable` | No |
| `BuildPlcGlobalDbXml` | DB global / `SW.Blocks.GlobalDB` | No |
| `BuildStructuredTextXml` | SCL `StructuredText/v4` fragmento | No |
| `BuildFlgNetCallXml` | LAD `FlgNet/v5` red de llamada a FC | No |
| `ComposePlcFcBlockXml` | SCL FC XML de bloque | No |
| `ComposePlcFbBlockXml` | SCL FB XML de bloque, sin DB de instancia | No |

Usa `PlcBuildAndImport` para generar y preparar la ruta de importación en una sola llamada:

| Modo | Comportamiento |
|---|---|
| `dryRun=true` | Genera XML, escribe un archivo XML temporal, lo clasifica y devuelve los objetos encontrados. No se conecta a TIA ni escribe en el proyecto. |
| `dryRun=false` | Genera XML, escribe un archivo XML temporal, importa según el tipo clasificado y, opcionalmente, compila. Requiere un proyecto conectado y rutas verificadas. |

## BuildPlcUdtXml

Entrada:

```json
{
  "members": [
    {
      "name": "FaultActive",
      "datatype": "Bool",
      "externalWritable": true,
      "commentZhCn": "Fallo activo"
    },
    {
      "name": "FaultCode",
      "datatype": "Int",
      "commentZhCn": "Código de fallo"
    }
  ]
}
```

Campos obligatorios:

| Ruta | Significado |
|---|---|
| `$.members[]` | Al menos un miembro UDT |
| `$.members[].name` | Nombre del miembro |
| `$.members[].datatype` | Tipo de datos de TIA, por ejemplo `Bool`, `Int`, `Real`, `"MyUDT"` |

Campos opcionales:

| Ruta | Significado |
|---|---|
| `$.members[].externalWritable` | Genera el atributo booleano `ExternalWritable` |
| `$.members[].commentZhCn` / `comment` | Texto del comentario en chino |

## BuildPlcTagTableXml

Entrada:

```json
{
  "tableName": "StartStop",
  "tags": [
    { "name": "StartPB", "dataTypeName": "Bool", "logicalAddress": "%I0.0" },
    { "name": "RunOut", "dataTypeName": "Bool", "logicalAddress": "%Q0.0" }
  ]
}
```

Alias:

- `tableName` puede ser `name`.
- `dataTypeName` puede ser `datatype` o `dataType`.
- `logicalAddress` puede ser `address`.

Validación:

- Cada variable debe tener nombre, tipo de datos y dirección lógica absoluta de TIA.
- La dirección lógica debe comenzar por `%`.

## BuildPlcGlobalDbXml

Entrada:

```json
{
  "dbName": "DB_HMI_Template_Data",
  "dbNumber": 101,
  "staticMembers": [
    {
      "name": "MotorRun",
      "datatype": "Bool",
      "externalWritable": true,
      "commentZhCn": "Motor en marcha",
      "startValue": "false"
    },
    {
      "name": "SpeedSet",
      "datatype": "Int",
      "commentZhCn": "Consigna de velocidad",
      "startValue": "0"
    }
  ]
}
```

Alias:

- `dbName` puede ser `name`.
- `dbNumber` puede ser `number`.
- `staticMembers` puede ser `members`.

## BuildStructuredTextXml

Entrada:

```json
{
  "operations": [
    { "op": "if", "condition": "Start" },
    { "op": "assignment", "target": "Run", "value": "TRUE", "indent": 2 },
    { "op": "else" },
    { "op": "assignment", "target": "Run", "value": "FALSE", "indent": 2 },
    { "op": "endif" }
  ]
}
```

Operaciones admitidas:

| `op` | Campos obligatorios | Notas |
|---|---|---|
| `if` / `ifheader` | `condition` | Genera `IF <condition> THEN` |
| `else` | ninguno | Genera `ELSE` |
| `endif` / `end_if` | ninguno | Genera `END_IF;` |
| `assignment` / `assign` | `target`, `literalValue` o `value` | Genera `<target> := <value>;` |
| `token` | `text` | Opción de bajo nivel para insertar un token |
| `blank` | `count` opcional | Espaciado de bajo nivel |
| `newline` | ninguno | Salto de línea de bajo nivel |

Establece `innerOnly=true` al insertar el resultado en `ComposePlcFcBlockXml`.

## BuildFlgNetCallXml

Entrada:

```json
{
  "callName": "Limit_Protect",
  "parameters": [
    {
      "name": "Current_Location",
      "section": "Input",
      "dataType": "Real",
      "symbol": "DB_Axis.Actual.Position"
    },
    {
      "name": "Enable",
      "section": "Input",
      "dataType": "Bool",
      "sourceKind": "constant",
      "value": "1"
    },
    {
      "name": "Fault",
      "section": "Output",
      "dataType": "Bool",
      "symbolPath": ["DB_Axis", "Fault"]
    }
  ]
}
```

Reglas:

- `callName` puede ser `name`.
- Las variables globales usan `symbolPath[]` o `symbol` / `path` / `plcTag` separados por puntos.
- Las constantes usan `sourceKind=constant` y `value`.
- `section` suele ser `Input` o `Output`.

## ComposePlcFcBlockXml

Entrada:

```json
{
  "blockName": "FC_StartStop",
  "blockNumber": 1,
  "inputs": [
    { "name": "Start", "datatype": "Bool" },
    { "name": "Stop", "datatype": "Bool" }
  ],
  "outputs": [
    { "name": "Run", "datatype": "Bool" }
  ],
  "structuredText": {
    "operations": [
      { "op": "if", "condition": "Stop" },
      { "op": "assignment", "target": "Run", "value": "FALSE", "indent": 2 },
      { "op": "else" },
      { "op": "assignment", "target": "Run", "value": "TRUE", "indent": 2 },
      { "op": "endif" }
    ]
  }
}
```

Alias:

- `blockName` puede ser `name`.
- `blockNumber` puede ser `number`.

Puedes proporcionar cualquiera de estas opciones:

- `structuredTextInnerXml`, o
- `structuredText.operations[]`.

## ComposePlcFbBlockXml

Entrada:

```json
{
  "blockName": "FB_Motor",
  "blockNumber": 20,
  "inputs": [
    { "name": "Start", "datatype": "Bool" },
    { "name": "Stop", "datatype": "Bool" }
  ],
  "outputs": [
    { "name": "Run", "datatype": "Bool" }
  ],
  "statics": [
    { "name": "Latch", "datatype": "Bool" }
  ],
  "structuredText": {
    "operations": [
      { "op": "if", "condition": "Stop" },
      { "op": "assignment", "target": "Latch", "value": "FALSE", "indent": 2 },
      { "op": "else" },
      { "op": "assignment", "target": "Latch", "value": "TRUE", "indent": 2 },
      { "op": "endif" },
      { "op": "assignment", "target": "Run", "value": "Latch" }
    ]
  }
}
```

Matrices de interfaz admitidas:

| Ruta | Sección de TIA |
|---|---|
| `inputs[]` | Input |
| `outputs[]` | Output |
| `inouts[]` / `inOuts[]` | InOut |
| `statics[]` / `staticMembers[]` | Static |
| `temps[]` / `tempMembers[]` | Temp |

Esta herramienta no crea un DB de instancia. Importa primero el FB, compílalo en TIA y después crea o regenera los DB de instancia mediante un flujo verificado por separado.

## PlcBuildAndImport

Simulación mínima:

```json
{
  "softwarePath": "",
  "kind": "fc",
  "json": "{ \"blockName\":\"FC_DryRun\", \"blockNumber\":12, \"inputs\":[{\"name\":\"Start\",\"datatype\":\"Bool\"}], \"outputs\":[{\"name\":\"Run\",\"datatype\":\"Bool\"}], \"structuredText\":{\"operations\":[{\"op\":\"if\",\"condition\":\"Start\"},{\"op\":\"assignment\",\"target\":\"Run\",\"value\":\"TRUE\",\"indent\":2},{\"op\":\"endif\"}]}}",
  "dryRun": true
}
```

Lista de comprobación para una importación real:

1. Ejecuta `Connect`.
2. Ejecuta `GetProjectTree`.
3. Ejecuta `ValidateAutomationContext`.
4. Obtén del árbol `softwarePath` y la ruta del grupo de destino.
5. Ejecuta primero `PlcBuildAndImport(..., dryRun=true)` e inspecciona `WrittenFiles` / `Discovered*`.
6. Ejecuta `PlcBuildAndImport(..., dryRun=false, compileAfter=true)`.
7. Comprueba `Failed` y `Compile.ErrorCount`.
8. Guarda solo después de compilar y verificar mediante lectura correctamente.

Valores `kind` admitidos:

| Tipo | XML clasificado | Ruta de importación |
|---|---|---|
| `udt` | `SW.Types.PlcStruct` | `ImportType` |
| `tagtable` | `SW.Tags.PlcTagTable` | `ImportPlcTagTable` |
| `globaldb` | `SW.Blocks.GlobalDB` | `ImportBlock` |
| `fc` | `SW.Blocks.FC` | `ImportBlock` |
| `fb` | `SW.Blocks.FB` | `ImportBlock` |

Este generador de un solo paso aún no admite:

- `ob`
- `instanceDb`
- edición parcial de redes

Usa las herramientas de importación existentes para los artefactos que ya tengas como exportaciones verificadas de TIA.
