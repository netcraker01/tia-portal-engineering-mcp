# Manual de generación de proyectos completos

Este manual describe el proceso completo para generar un proyecto PLC + WinCC Unified desde un proyecto vacío. Todos los archivos están incluidos en el paquete.

## 0. Comprobación del paquete (recomendada antes de empezar)

Ejecuta lo siguiente desde la raíz del paquete, sin necesidad de iniciar TIA:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Validate-Bundle.ps1
```

Conéctate a MCP después de superar la comprobación; `-Strict` es opcional.

## Archivos de entrada

| Archivo | Finalidad |
|---|---|
| `tools/tiaportal-mcp/skill/SKILL.md` | Reglas de invocación de herramientas |
| `templates/project-blueprints/full_plc_hmi_project.json` | Plano del proyecto |
| `templates/plc/README.md` | Índice de plantillas PLC |
| `templates/hmi/README.md` | Índice de plantillas HMI |
| `docs/basic-plc-template-library.md` | Instrucciones PLC |
| `docs/hmi-unified-screen-generation-spec-and-template.md` | Especificación de pantallas HMI |
| `docs/hmi-plc-tag-binding-and-addressing.md` | Símbolos y direcciones absolutas HMI↔PLC y diagnóstico de indicadores en rojo |
| `docs/mcp-ide-and-tool-visibility.md` | Independencia de MCP respecto al IDE y fuente autorizada de la lista de herramientas |
| `docs/optional-reference-materials.md` | Uso de las muestras `reference` del repositorio |
| `docs/plc-network-patterns-expanded.md` | Patrones ampliados de redes e instrucciones PLC |

## 1. Comprobación del entorno

```text
Bootstrap
Connect
GetState
```

Comprueba lo siguiente:

- Es posible conectar con TIA Portal.
- El usuario tiene permisos de Openness.
- PublicAPI coincide con la versión de TIA.
- La sesión actual no tiene errores pendientes.

## 2. Creación del proyecto y del hardware

```text
CreateProject
AddDeviceWithFallback
AddHardwareCatalogDeviceWithProbe
ConnectDeviceNodesToProfinetSubnet
GetProjectTree
ValidateAutomationContext
```

Requisitos:

- Las instancias CPU y HMI se han creado correctamente.
- Hay pruebas de lectura de la conexión PROFINET.
- Las rutas del software PLC y HMI y el nombre del PLC proceden de `GetProjectTree`.

## 3. Generación del PLC

Orden de importación:

```text
tagtable
udt
globaldb
fc
fb
ladRecipe
externalSclExample
compile
```

Origen de las plantillas:

```text
templates/plc/plcbuild-json/*.json
templates/plc/lad-recipes/lad_call_recipes.json
templates/plc/scl-examples/FC_InstructionGallery.scl
```

Requisitos de ejecución:

1. Ejecuta primero `PlcBuildAndImport(dryRun=true)` para cada plantilla `plcbuild-json`.
2. Si la ejecución de prueba tiene éxito, ejecuta `dryRun=false`.
3. Tras la importación real, ejecuta `CompileAndDiagnosePlc`.
4. Cuando no haya errores de compilación, continúa con la generación de HMI.

## 4. Generación de HMI

Pantallas:

```text
Overview
Dashboard
ControlStrip
Parameters
Trend
TagDiagnostics
Events
```

Orden de ejecución:

```text
GetHmiProgramInfo
EnsureUnifiedHmiConnection
EnsureUnifiedHmiTagTable
EnsureUnifiedHmiTag
EnsureUnifiedHmiScreen
ApplyUnifiedHmiScreenDesignJson
BindUnifiedHmiTagDynamization
EnsureUnifiedHmiButtonAction
```

Requisitos:

- La conexión HMI debe utilizar el nodo real de software PLC leído mediante `GetProjectTree`; no escribas a mano el nombre mostrado en el catálogo. La herramienta deduce el controlador S7-1200/1500/300/400 a partir de `TypeIdentifier` del dispositivo PLC y escribe Partner, Station y Node.
- Para cada HMI Tag, pasa tanto `plcTag` como `address` según `tags[]` del plano: `plcTag` sirve para la descripción simbólica y el diagnóstico de lectura; `address` se vincula a la dirección absoluta de acceso estándar de `DB_HMI_Interface` (por ejemplo, `%DB200.DBX0.0`).
- Primero se debe importar y compilar `DB_HMI_Interface`, manteniendo `MemoryLayout=Standard` y `dbNumber=200`; de lo contrario, las variables HMI no podrán conectarse de forma estable a los datos internos del PLC.
- Las dimensiones de las pantallas coinciden con la plantilla.
- Las acciones de los botones usan `Down` / `Up`.
- La vinculación de dinamizaciones se realiza después de crear los controles.

## 5. Validación

Se deben cumplir estos requisitos:

- `GetProjectTree` permite volver a leer PLC y HMI.
- La compilación PLC no presenta errores.
- Las pantallas HMI se han creado correctamente.
- El `CommunicationDriver` leído de la conexión HMI coincide con la familia real del PLC y al menos uno de `Partner/Station/Node` contiene un valor identificable de la interfaz PLC/PN real.
- La lectura del HMI Tag devuelve `Connection=HMI_Connection_1` y `Address` o `LogicalAddress` coincide con la dirección `%DB200...` del plano.
- `ApplyUnifiedHmiScreenDesignJson` no presenta fallos sin explicación.
- Las acciones de los botones superan SyntaxCheck.
- La vinculación de dinamizaciones devuelve éxito o puede leerse de nuevo.
- `SaveProject` se ejecuta correctamente.

## 6. Tratamiento de fallos

| Síntoma | Solución |
|---|---|
| No se encuentra la ruta del software | Vuelve a ejecutar `GetProjectTree`; no adivines la ruta |
| Falla la importación PLC | Revisa la salida de dryRun, el XML generado y el tipo de importación |
| No se encuentra un control HMI | Aplica primero la plantilla de pantalla y después vincula las acciones y dinamizaciones |
| HMI Tag aparece en rojo | Comprueba la conexión, los símbolos PLC, los miembros del DB y el estado de compilación |
| Error de compilación | Exporta los diagnósticos y corrige la plantilla PLC o el orden de importación |
