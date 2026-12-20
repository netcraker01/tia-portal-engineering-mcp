# Recetas de acciones HMI unificado

Id del documento: `hmi-unified-actions`

Este documento es el contrato estable de las recetas de acciones de botón WinCC Unified en el servidor MCP de TIA.
Es conservador a propósito: solo los comandos de bit deterministas son directamente aplicables por la herramienta segura de alto nivel.

## Selección de herramienta

| Herramienta | Uso | Escribe en el proyecto |
|---|---|---|
| `BuildUnifiedHmiButtonActionScript` | Generación y linting offline de recetas | No |
| `RunHmiActionScriptRecipeSafetySelfTest` | Prueba offline de las fronteras de seguridad de las acciones | No |
| `EnsureUnifiedHmiButtonAction` | Aplicar una receta segura de bit determinista a un evento real de botón HMI | Sí |
| `SetUnifiedHmiButtonEventScriptCode` | Establecedor de ScriptCode de bajo nivel con SyntaxCheck de TIA | Sí |
| `BindUnifiedHmiTagDynamization` | Vincular una propiedad de un elemento HMI a una variable HMI | Sí |

## Recetas directamente aplicables

Estos son los únicos tipos de acción que `EnsureUnifiedHmiButtonAction` puede aplicar:

| `actionKind` | Requisito | Script generado |
|---|---|---|
| `set-bit` | Exactamente una variable HMI verificada | `HMIRuntime.Tags.SysFct.SetBitInTag("<tag>", 0);` |
| `reset-bit` | Exactamente una variable HMI verificada | `HMIRuntime.Tags.SysFct.ResetBitInTag("<tag>", 0);` |
| `toggle-bit` | Exactamente una variable HMI verificada | `HMIRuntime.Tags.SysFct.ToggleBitInTag("<tag>", 0);` |

Antes de aplicar:

1. Ejecute `GetProjectTree` y resuelva la ruta real del software HMI.
2. Ejecute `GetHmiScreens`, `GetHmiTagTables` y la lectura de vuelta de las variables HMI.
3. Verifique que la variable HMI de destino existe.
4. Verifique que la variable HMI se mapea a una variable PLC o miembro de DB real; nunca vincule a bits M adivinados.
5. Aplique a través de `EnsureUnifiedHmiButtonAction`.
6. Compruebe los metadatos SyntaxCheck/lectura de vuelta de `SetUnifiedHmiButtonEventScriptCode`.

## Recetas bloqueadas o de marcador de posición

Los siguientes tipos de acción pueden analizarse o representarse, pero la herramienta segura de alto nivel no debe aplicarlos directamente:

| `actionKind` | Estado | Motivo |
|---|---|---|
| `set-value` | Bloqueado | Requiere validación de rango, permisos, confirmación del operador, SyntaxCheck y lectura de vuelta. |
| `confirm-write` | Bloqueado | Igual que `set-value`; requiere una confirmación de UI específica del proyecto. |
| `goto-screen` | Bloqueado hasta su descubrimiento | La API de navegación de WinCC Unified debe descubrirse y leerse de vuelta en un proyecto temporal. |
| `open-popup` | Bloqueado hasta su descubrimiento | La API de popups debe descubrirse y leerse de vuelta en un proyecto temporal. |
| `script` | No determinista | Los scripts genéricos no pueden demostrarse seguros solo con los metadatos de la acción. |
| `project-binding-placeholder` | Solo estructural | No se genera ni aplica ningún ScriptCode ejecutable. |

## Líneas rojas de seguridad

- Los scripts generados no deben contener `Force`.
- Los scripts generados no deben referenciar `WatchTable` ni `ForceTable`.
- Está prohibida la modificación en línea de tablas de observación/monitorización.
- Las acciones de escritura HMI no deben promocionarse de bloqueado a aplicable sin comprobaciones explícitas de rango, confirmación del operador, permisos, SyntaxCheck de TIA y evidencia de lectura de vuelta.
- Las recetas de navegación y popups son específicas del proyecto hasta que un proyecto temporal de TIA V21 demuestre la API exacta y la forma del ScriptCode.

## Ejemplo de receta offline

Entrada:

```text
BuildUnifiedHmiButtonActionScript(
  actionKind: "set-bit",
  eventType: "Tapped",
  targetTag: "Cmd_Start"
)
```

Campos de receta segura esperados:

```json
{
  "recipeKind": "set-bit",
  "event": "Tapped",
  "targetTags": ["Cmd_Start"],
  "script": "HMIRuntime.Tags.SysFct.SetBitInTag(\"Cmd_Start\", 0);",
  "safetyLevel": "command",
  "requiresApiDiscovery": false,
  "requiresSafetyPolicy": false,
  "applyBlocked": false,
  "requiresSyntaxCheckInTia": true,
  "requiresReadback": true
}
```

## Lista de comprobación para una aplicación real

Use esta lista antes de llamar a `EnsureUnifiedHmiButtonAction`:

1. `Connect`
2. `GetProjectTree`
3. `ValidateAutomationContext`
4. `GetHmiScreens`
5. `GetHmiTagTables`
6. Verifique la variable HMI de destino y el mapeo del símbolo PLC.
7. Ejecute `BuildUnifiedHmiButtonActionScript` e inspeccione `Meta.errors`, `Meta.warnings`, `Meta.applyBlocked`.
8. Llame a `EnsureUnifiedHmiButtonAction` solo para `set-bit`, `reset-bit` o `toggle-bit`.
9. Confirme los metadatos SyntaxCheck/lectura de vuelta de `SetUnifiedHmiButtonEventScriptCode`.
10. Guarde solo después de que la lectura de vuelta tenga éxito.

## Validación en proyecto temporal

Para las recetas actualmente bloqueadas por descubrimiento de API:

1. Cree o abra un proyecto TIA V21 desechable.
2. Añada una pantalla Unified mínima y un botón.
3. Configure el evento de navegación/popup manualmente o mediante una ruta Openness verificada.
4. Lea de vuelta el ScriptCode del evento y la forma de la API.
5. Rearrójelo a una pantalla desechable mediante `SetUnifiedHmiButtonEventScriptCode`.
6. Ejecute SyntaxCheck y lea de vuelta el ScriptCode.
7. Solo entonces actualice este contrato y la autoprueba de seguridad.