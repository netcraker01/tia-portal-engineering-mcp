# Especificación de generación de pantallas WinCC Unified

Esta especificación sirve para generar pantallas, variables, acciones de botón y enlaces de dinamización de WinCC Unified. Los archivos de plantilla están en `templates/hmi/`; todos son `designJson` legibles, modificables y aplicables directamente.

**La correspondencia entre variables HMI y PLC (direccionamiento simbólico / absoluto, diagnóstico de errores en rojo)** se describe en **`docs/hmi-plc-tag-binding-and-addressing.md`** (independiente del IDE; válido para todos los clientes MCP).

## Orden de generación

```text
GetProjectTree
GetHmiProgramInfo
EnsureUnifiedHmiConnection
EnsureUnifiedHmiTagTable
EnsureUnifiedHmiTag
EnsureUnifiedHmiScreen
ApplyUnifiedHmiScreenDesignJson
BindUnifiedHmiTagDynamization
EnsureUnifiedHmiButtonAction
SaveProject
```

## Contrato de `designJson`

- Claves de primer nivel: `screen`, `items`.
- Colores: `0xAARRGGBB`.
- Campos comunes de los controles: `type`, `name`, `left`, `top`, `width`, `height`.
- Controles habituales: `Rectangle`, `Text`, `Button`, `IOField`.
- El nombre de cada control debe ser único dentro de la misma pantalla.
- El width/height de `EnsureUnifiedHmiScreen` debe coincidir con el tamaño de la plantilla.

## Archivos de plantilla

| Archivo | Tamaño | Descripción |
|---|---:|---|
| `unified_overview_1280x800.json` | 1280 x 800 | Vista general, navegación, comandos, estado, área de proceso y resumen de eventos |
| `unified_basic_dashboard_1024x768.json` | 1024 x 768 | Dashboard |
| `unified_control_strip_1024x768.json` | 1024 x 768 | Barra de control |
| `unified_parameter_page_1024x768.json` | 1024 x 768 | Página de parámetros |
| `unified_trend_page_1024x768.json` | 1024 x 768 | Página de tendencias |
| `unified_basic_tag_diagnostics_1024x768.json` | 1024 x 768 | Diagnóstico de variables |
| `unified_basic_event_log_1024x768.json` | 1024 x 768 | Lista de eventos |

## Acciones de botón

Acciones de alto nivel ya verificadas:

| Acción | Evento | Descripción |
|---|---|---|
| `set-bit` | `Down` | Poner el bit a 1 al pulsar |
| `reset-bit` | `Up` | Poner el bit a 0 al soltar |
| `toggle-bit` | `Down` o `Up` | Invertir el bit |

Comandos recomendados:

| Botón | HMI Tag |
|---|---|
| `Btn_Enable` / `Btn_Start` | `HMI_CmdEnable` |
| `Btn_Disable` / `Btn_Stop` | `HMI_CmdDisable` |
| `Btn_Reset` | `HMI_CmdReset` |
| `Btn_Apply` | `HMI_CmdApply` |

## Dinamización

| Control | Propiedad | HMI Tag |
|---|---|---|
| `Lamp_Active` / `Lamp_Run` | `BackColor` | `HMI_StatusActive` |
| `Lamp_Error` / `Lamp_Fault` | `BackColor` | `HMI_StatusError` |
| `IO_Setpoint` | `ProcessValue` | `HMI_ValueSetpoint` |
| `IO_Actual` | `ProcessValue` | `HMI_ValueActual` |
| `IO_Output` | `ProcessValue` | `HMI_ValueOutput` |
| `IO_OutputMin` | `ProcessValue` | `HMI_OutputMin` |
| `IO_OutputMax` | `ProcessValue` | `HMI_OutputMax` |
| `IO_CounterPreset` | `ProcessValue` | `HMI_CounterPreset` |

## Normas visuales

- La barra superior usa fondo oscuro y título en blanco.
- El fondo de la página principal es gris claro y las tarjetas tienen fondo blanco.
- Los bordes de las tarjetas son gris claro; evita bloques de color de alta saturación en grandes superficies.
- La altura de los botones no debe ser inferior a 42 px; para los botones clave se recomiendan 48 px o más.
- Los indicadores de estado usan fondos verde claro, rojo claro y amarillo claro, con texto oscuro.

## Criterios de aceptación

- `ApplyUnifiedHmiScreenDesignJson` no produce fallos sin explicación.
- Los controles existen al volver a leerlos.
- La tabla de HMI Tag existe y las variables pueden leerse de nuevo.
- Las acciones de botón superan SyntaxCheck.
- El enlace de dinamización puede leerse de nuevo o devuelve un estado de éxito explícito.
