# MCP Full E2E Verify (material de verificación)

Este directorio proporciona ejemplos de importación de **LAD / SCL / Tag** para verificar la cadena de importación y compilación MCP en un **proyecto existente**. Es independiente del **proyecto principal generado por el plano `full_plc_hmi_project.json`**.

## Relación con los recetarios de la skill

| Ubicación | Finalidad |
|------|------|
| `templates/mcp-full-e2e-verify/` | Validación del paquete: las rutas relativas son fijas para facilitar su uso en scripts o documentación. |
| `tools/tiaportal-mcp/skill/lad-cookbook/`, `scl-cookbook/` | Fuentes de los ejemplos homónimos de la documentación SKILL; su contenido debe mantenerse coherente con los bloques de verificación. |

Al importar con **`ImportBlock`** / **`ImportPlcExternalSource`**, utiliza **rutas absolutas**. **No importes dos veces un FC/FB con el mismo nombre**, pues se producirá un conflicto de nombres (puedes eliminar antes la fuente externa o el bloque).

## Orden recomendado (PLC)

1. Tabla de tags (si existe `import/*.xml`).
2. Archivos XML de `plc/blocks/`, según sus dependencias: primero FC y después FB con instancias.
3. `plc/scl/*.scl`: importa la fuente externa y ejecuta **`GenerateBlocksFromExternalSource`**.
4. **`CompileAndDiagnosePlc`**.

Consulta `tools/tiaportal-mcp/skill/SKILL.md` desde la raíz, §9–§11 (LAD), §10 (SCL DSL) y §14 (SCL externo).
