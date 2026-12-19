# Planos de proyecto

Este directorio contiene planos para generar proyectos completos.

| Archivo | Finalidad |
|---|---|
| `full_plc_hmi_project.json` | Receta principal para crear un proyecto PLC + WinCC Unified, con hardware, PLC, HMI, acciones de botones, dinamización y criterios de aceptación. |

**Comprobación:** ejecuta `scripts\Validate-Bundle.ps1` desde la raíz del paquete y verifica que existan las rutas indicadas en `requiredBundleFiles` y que el JSON pueda analizarse.

Reglas de uso:

1. Lee primero `README.md` en la raíz, `tools/tiaportal-mcp/skill/SKILL.md` y este plano.
2. La primera herramienta MCP es `Bootstrap`.
3. Todas las rutas de proyectos, software y dispositivos deben obtenerse de la lectura de TIA.
4. Antes de escribir en el PLC, ejecuta dryRun y después realiza la importación real.
5. En HMI, crea primero las conexiones y variables, después las pantallas y, por último, vincula las acciones y la dinamización.
6. Antes de guardar el proyecto, compílalo y vuelve a leer los objetos importantes.
