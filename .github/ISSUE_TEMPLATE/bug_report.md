---
name: Reporte de error
about: Reporta un problema con el servidor MCP o una herramienta
title: "[bug] "
labels: bug
---

**Entorno**
- Versión de TIA Portal: V20 / V21
- Ejecutable usado: `bin/Release` (V21) / `bin-v20/Release` (V20)
- Cliente MCP: Cursor / VS Code / Claude Desktop / otro
- Versión del servidor (del registro de arranque, p. ej. `TiaMcpServer 0.0.30`):

**Qué ocurrió**
Una descripción clara del error, incluidos el nombre de la herramienta y el texto completo del error
(el servidor desenrolla la excepción real de Openness: péguela literalmente).

**Cómo reproducirlo**
1. Herramienta llamada + argumentos (omite secretos)
2. ...

**Comportamiento esperado**

**Registros**
Ejecute con `--logging 1` y pegue las líneas relevantes de stderr.