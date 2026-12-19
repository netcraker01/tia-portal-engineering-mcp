# Herramientas de tema y diseño de HMI Unified

Identificador del documento: `hmi-unified-theme-layout`

Este documento define el contrato estable de las herramientas de alto nivel para dar estilo a pantallas WinCC Unified.

## Selección de herramientas

| Herramienta | Uso | Escribe en el proyecto |
|---|---|---|
| `BuildUnifiedHmiThemeDesignJson` | Genera sin conexión el JSON de ejecución del tema o la paleta | No |
| `BuildUnifiedHmiLayoutDesignJson` | Genera sin conexión el JSON de ejecución del diseño de cuadrícula | No |
| `ApplyUnifiedHmiTheme` | Aplica un tema a una pantalla Unified real mediante `ApplyUnifiedHmiScreenDesignJson` | Sí |
| `ApplyUnifiedHmiLayout` | Aplica un diseño de cuadrícula a una pantalla Unified real mediante `ApplyUnifiedHmiScreenDesignJson` | Sí |
| `ApplyUnifiedHmiScreenDesignJson` | Ejecutor de diseño de bajo nivel utilizado por las herramientas de alto nivel | Sí |

## Entrada del tema

```json
{
  "name": "PlantClean",
  "palette": {
    "Page": "0xFFF4F6F8",
    "Surface": "0xFFFFFFFF",
    "Text": "0xFF172033",
    "Border": "0xFFD7DEE8"
  }
}
```

Los colores deben usar cadenas ARGB de TIA como `0xFFF4F6F8`.

## Entrada del diseño

```json
{
  "grid": 8,
  "left": 24,
  "top": 72,
  "gap": 16,
  "columns": 2,
  "cellWidth": 160,
  "cellHeight": 80,
  "items": [
    { "name": "Card_Run", "type": "Rectangle", "text": "En marcha" },
    { "name": "Card_Fault", "type": "Rectangle", "colSpan": 2, "text": "Fallo" }
  ]
}
```

El generador calcula `left`, `top`, `width` y `height` a partir de la configuración de filas y columnas y los ajusta a la cuadrícula configurada.

## Lista de comprobación para aplicar en un proyecto real

1. Ejecuta primero `BuildUnifiedHmiThemeDesignJson` o `BuildUnifiedHmiLayoutDesignJson`.
2. Inspecciona el JSON de ejecución generado.
3. Ejecuta `Connect`, `GetProjectTree` y `ValidateAutomationContext`.
4. Identifica la ruta real del software HMI y el nombre de la pantalla.
5. Aplica el diseño con `ApplyUnifiedHmiTheme` o `ApplyUnifiedHmiLayout`.
6. Lee los objetos modificados con `DescribeHmiScreenItem` para verificar los cambios.
7. Para botones y eventos, ejecuta el flujo de receta de acciones y conserva la evidencia de que `SyntaxCheck` tiene 0 errores.
8. Guarda solo después de verificar correctamente los cambios mediante lectura.

## Reglas de seguridad

- Las herramientas de tema y diseño no deben crear variables PLC ni enlaces basados en suposiciones.
- Las herramientas de diseño solo posicionan y dan estilo a los elementos de pantalla; la sincronización PLC-HMI corresponde al conjunto de comprobaciones previas de símbolos PLC.
- Las escrituras en proyectos reales requieren evidencia de lectura antes de guardar.
- Los scripts de eventos HMI siguen requiriendo el contrato de seguridad independiente de las recetas de acciones y evidencia de `SyntaxCheck`.
