# Biblioteca de plantillas de pantallas WinCC Unified

Este directorio proporciona plantillas `designJson` de WinCC Unified listas para pasarse directamente a `ApplyUnifiedHmiScreenDesignJson`. Las plantillas siguen una estructura de interfaz industrial genérica: barra superior, navegación, tarjetas, pilotos de estado, entrada de parámetros, marcador de posición de tendencias, lista de eventos y tabla de diagnóstico.

## Aspecto visual y material de referencia

- Los JSON de este directorio son de diseño plano **amigables con scripts**; para acercarse al aspecto del **HMI Template Suite** de Siemens, abre en TIA las muestras bajo `reference` del repositorio (ver `docs/optional-reference-materials.md`) y copia los colores, espaciados y capas de vuelta al `designJson`.
- `unified_overview_1280x800.json` ya incluye embellecimiento ligero: **color de acento de la barra superior, franja de color del panel lateral, capa de sombra de las tarjetas**; las demás páginas pueden seguir la misma técnica apilando «Rectangle de sombra en la capa inferior + tarjeta blanca en la superior».

## Plantillas disponibles

| Archivo | Tamaño recomendado | Contenido |
|---|---:|---|
| `unified_overview_1280x800.json` | 1280 x 800 | Página de resumen: navegación, comandos, estado, zona de proceso, resumen de eventos |
| `unified_basic_dashboard_1024x768.json` | 1024 x 768 | Dashboard: estado, valores numéricos, Enable/Disable/Reset |
| `unified_control_strip_1024x768.json` | 1024 x 768 | Barra de control: comandos, pilotos de estado, valores de consigna |
| `unified_parameter_page_1024x768.json` | 1024 x 768 | Página de parámetros: consigna, límites superior/inferior, tiempo, preajuste de contador |
| `unified_trend_page_1024x768.json` | 1024 x 768 | Página de tendencias: zona de tendencia, leyenda, valores en tiempo real |
| `unified_basic_tag_diagnostics_1024x768.json` | 1024 x 768 | Diagnóstico de tags: indicadores Bool, IOField Real |
| `hmi_tag_binding_snippets.json` | (para leer) Ejemplos de interconexión simbólica / direcciones absolutas, junto con `docs/hmi-plc-tag-binding-and-addressing.md` |

1. `EnsureUnifiedHmiConnection`
2. `EnsureUnifiedHmiTagTable`
3. `EnsureUnifiedHmiTag`
4. `EnsureUnifiedHmiScreen`
5. `ApplyUnifiedHmiScreenDesignJson`
6. `BindUnifiedHmiTagDynamization`
7. `EnsureUnifiedHmiButtonAction`
8. Comprueba leyendo de nuevo y guarda

## Bindings habituales de controles

| Control | Binding recomendado |
|---|---|
| `Btn_Enable` / `Btn_Start` | `Down=set-bit`, `Up=reset-bit` |
| `Btn_Disable` / `Btn_Stop` | `Down=set-bit`, `Up=reset-bit` |
| `Btn_Reset` | `Down=set-bit`, `Up=reset-bit` |
| `Btn_Apply` | `Down=set-bit`, `Up=reset-bit` |
| `Lamp_Active` / `Lamp_Run` | Estado Bool |
| `Lamp_Error` / `Lamp_Fault` | Estado Bool de fallo o error |
| `IO_Setpoint` / `IO_Actual` / `IO_Output` | Valor de proceso Real |
| `IO_OutputMin` / `IO_OutputMax` | Parámetro Real |
| `IO_CounterPreset` | Parámetro DInt |

## Especificaciones de pantallas

- Los colores usan `0xAARRGGBB`.
- Las claves de primer nivel son `screen` e `items`.
- Para tipos de control, se prefieren `Rectangle`, `Text`, `Button`, `IOField`.
- El tamaño de la página debe coincidir con el width/height de `EnsureUnifiedHmiScreen`.
- Las acciones de binding deben ejecutarse después de crear los controles de la pantalla.