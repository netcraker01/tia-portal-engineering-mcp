# TIA Portal Engineering MCP

> Este repositorio se mantiene a partir del proyecto original `tia-portal-openness-mcp`.
> La primera fase tiene como objetivo admitir TIA Portal V19 y permitir su uso desde
> OpenCode en Linux mediante un servicio MCP por HTTP alojado en Windows.

[Documento principal](README.md) · [Documento alternativo](README.en.md) · [Índice de documentación](docs/INDEX.md) · [Registro de cambios](CHANGELOG.md)

[![Licencia: MIT](https://img.shields.io/badge/License-MIT-yellow.svg?style=flat-square)](LICENSE)
[![TIA Portal](https://img.shields.io/badge/TIA_Portal-V18%20%7C%20V19%20%7C%20V20%20%7C%20V21-009999.svg?style=flat-square)](https://www.siemens.com)
[![.NET Framework](https://img.shields.io/badge/.NET_Framework-4.8-512BD4.svg?style=flat-square)](https://dotnet.microsoft.com)
[![MCP](https://img.shields.io/badge/MCP-stdio-000000.svg?style=flat-square)](https://modelcontextprotocol.io)
[![Herramientas](https://img.shields.io/badge/tools-232%20%2F%20227%20%2F%20204-2f8f46.svg?style=flat-square)](#herramientas)
[![Versión](https://img.shields.io/badge/version-2.6.3-blue.svg?style=flat-square)](CHANGELOG.md)

Servidor MCP basado en Siemens Openness que permite a clientes de IA (WorkBuddy / Claude Desktop / Cursor / VS Code, entre otros)
leer y escribir directamente proyectos TIA Portal: consultar estructuras, exportar bloques, generar programas PLC, modificar la configuración de hardware, compilar y diagnosticar, y auditar proyectos.

La compilación específica de V19 está terminada y se ha verificado en un equipo Windows con TIA Portal V19.
El transporte HTTP remoto en Windows y la documentación de despliegue se están incorporando por etapas.
Consulta el plan detallado en la [hoja de ruta del proyecto](docs/project-roadmap.md).

---

<a id="herramientas"></a>

## Herramientas

Hay 232 herramientas en las compilaciones V20/V21, distribuidas en tres niveles: `L0` arranque 7 · `L1` uso habitual 57 · `L2` especializadas 168.
La compilación V19 oculta las funciones de V20+ de importación de documentos SIMATIC SD y objetos asignados de Version Control y expone 227;
la compilación V18 oculta 28 funciones que V18 no admite y expone 204.

| Categoría | Herramientas representativas | Descripción |
|---|---|---|
| Conexión y proyecto | `ConnectIsolated` `OpenProject` `AttachToOpenProject` `SaveProject` `CloseProject` `GetState` | Instancias con o sin ventana; ciclo de vida del proyecto |
| Lectura de estructura | `GetProjectTree` `GetSoftwareTree` `GetBlocksWithHierarchy` `GetTypes` | Árboles de proyecto y software; jerarquía de bloques con indicadores de coherencia y protección |
| Operaciones con bloques | `PlcBuildAndImport` `ImportBlock` `DeletePlcBlock` `SetBlockNumber` `MoveBlocksToGroup` `RegenerateBlockFromSource` | Crear, modificar, eliminar, numerar y agrupar bloques |
| Lectura de lógica | `DescribeBlockLogic` `GetBlockInfo` `AnalyzeBlockImpact` `GetCallChain` | Leer LAD/SCL como texto y consultar el alcance de los cambios antes de editar |
| Tipos y tablas de variables | `ImportType` `ImportPlcTagTable` `GetPlcTagTables` `ImportPlcExternalSource` | UDT, tablas de variables y fuentes externas |
| Hardware y red | `AddDevice` `PlugDeviceItem` `SetDeviceItemIoAddress` `EnsureSubnet` `ConnectDeviceNodesToProfinetSubnet` `SetDriveParameter` | Dispositivos, módulos, E/S, subredes y accionamientos |
| HMI | `EnsureUnifiedHmiScreen` `ApplyUnifiedHmiLayout` `EnsureClassicHmiConnection` `ImportHmiScreen` `ImportAlarmClasses` | Classic / Comfort / Unified |
| Conexión en línea y diagnóstico | `GoOnline` `GoOffline` `DownloadToPlc` `GetPlcLiveValuesS7` `CompileAndDiagnosePlc` `GetCrossReferences` | Transferencias, valores en línea, mensajes de compilación y referencias cruzadas |
| Exportación | `ExportBlocks` `ExportTypes` `ExportBlockSourceUtf8` `SaveExport` `GetExport` | Exportación por lotes o de bloques individuales; almacenamiento en disco de respuestas grandes |

**Instrucciones de flujo de trabajo** (no son herramientas; establecen para la IA el orden y las condiciones de parada):
`Workflow_AuditProject` · `Workflow_ExportForReview` · `Workflow_EditBlock`

---

## Seguridad de escritura

Un proyecto TIA es un recurso de producción. Este proyecto aplica cuatro restricciones a las operaciones de escritura:

- **Modificar el programa requiere una ventana.** `ConnectIsolated(withUserInterface=false)` solo permite lectura; las **65 herramientas** de la lista de escritura
  se rechazan en una instancia sin ventana, con instrucciones para ejecutar primero `Disconnect` y volver a conectar con `withUserInterface=true`.
- **Solo se cierra lo iniciado por el propio servidor.** Los proyectos del usuario a los que se conecta nunca se cierran automáticamente; antes de cambiar de versión se ejecuta `CloseProject(saveBeforeClose=true)`.
  **Si falla el guardado, se cancela el cambio** sin forzar el cierre.
- **Que la herramienta indique éxito no basta: debe comprobarse el disco.** La exportación devuelve `filesWritten / emptyFiles / unparsableFiles / totalBytes / diskVerified`;
  si no hay archivos nuevos o hay alguno incorrecto, devuelve `success=false`. `SaveExport` rechaza raíces de unidades y directorios del sistema, de programas o de instalación de TIA.
- **No se adivinan contraseñas de bloques protegidos por know-how.** Ante un bloque cifrado, se detiene y solicita la contraseña, sin diccionarios ni enumeración.

---

## Arquitectura

```
Cliente MCP
   │  stdio
   ▼
tia_mcp_launcher.bat        busca TIA en todas las unidades fijas (el disco prevalece sobre el registro)
   │
   ▼
tia_router.py               un servidor MCP
    ├── OpenProject(.ap18) ──► motor secundario TiaMcpServer.exe (bin-v18)  204 herramientas
    ├── OpenProject(.ap19) ──► motor secundario TiaMcpServer.exe (bin-v19)  227 herramientas
   └── OpenProject(.ap20) ──► motor secundario TiaMcpServer.exe (bin-v20)  232 herramientas
```

Los ensamblados Openness de una versión de TIA solo pueden cargarse en un proceso, por lo que cambiar de versión implica cambiar el motor secundario.
Antes se guarda y cierra el proyecto. Cada proceso TIA de la misma versión puede conectarse a un motor; se rechaza que dos motores compitan por el mismo proceso TIA
(nombre del bloqueo: `TiaMcpServer.SingleAttach.V{major}.P{pid}`).

---

## Inicio rápido

### 1. Requisitos previos

| Elemento | Requisito | Consecuencia si falta |
|---|---|---|
| Windows | 10 1903+ / 11, x64 | — |
| TIA Portal | V18 / V19 / V20 / V21, con **Openness** seleccionado durante la instalación | No se detecta; V16/V17 no son compatibles |
| .NET Framework | 4.8 | El motor no arranca |
| Grupo de usuarios | El usuario actual pertenece a `Siemens TIA Openness` | Se rechaza la conexión; tras cambiarlo hay que cerrar sesión y volver a entrar |
| Disco | Unos 40 MB | — |

### 2. Instalación

```powershell
# Consultar primero lo detectado (solo lectura, sin escribir configuración)
powershell -File tools\tiaportal-mcp\detect_tia_version.ps1 -List

# Instalación interactiva: listar las versiones locales de TIA → confirmar → escribir la configuración MCP
powershell -ExecutionPolicy Bypass -File .\install-mcp.ps1
```

Configuración manual (registra **una sola** entrada):

```json
{
  "mcpServers": {
    "tia-portal": {
      "command": "cmd",
      "args": ["/c", "<directorio_extracción>\\tools\\tiaportal-mcp\\tia_mcp_launcher.bat"],
      "env": { "TIA_MCP_ATTACH_TIMEOUT_MS": "8000" }
    }
  }
}
```

### 3. Primera llamada

```
ConnectIsolated(withUserInterface=false)      # Solo lectura, sin ventana
OpenProject("D:\\Work\\Line1\\Line1.ap20")    # Se dirige automáticamente al motor V20
GetProjectTree()                              # Obtener softwarePath
GetBlocksWithHierarchy(softwarePath)          # Lista de bloques e indicadores de coherencia y protección
```

Para modificar el programa, usa `ConnectIsolated(withUserInterface=true)`; de lo contrario, las herramientas de escritura rechazarán la operación y mostrarán un aviso.

---

## Compatibilidad

| Compilación | Directorio de salida | TIA | Herramientas | Descripción |
|---|---|---|---|---|
| V18 | `bin-v18` | V18 | 204 | 23 herramientas Unified HMI y 5 VersionControl ocultas |
| V20 | `bin-v20` | V20 | 232 | Conjunto completo de herramientas |
| V21 | `bin` | V21 | 232 | Compilación del proyecto original |

---

## Auditoría de proyectos

Motor de reglas sin conexión, apto para CI; puede ejecutarse sin conectar a TIA.

```powershell
python scripts\tia_project_audit.py --collect --project "<proyecto.apXX>" --software <nombrePLC> --out report.md
python scripts\tia_project_audit.py --skeleton s.json --hierarchy h.json --out report.md
```

| Regla | Descripción |
|---|---|
| R0 / R0b | **Conciliación de fuentes de datos** entre esqueleto y jerarquía (número de bloques y número por tipo); una discrepancia es P1 |
| R1 / R3 / R5 | Bloques sueltos en la raíz, numeración sin particionar y espacio de números disperso |
| R7 | Bloques sin compilar (`isConsistent=false`) |
| R8 | Bloques protegidos por know-how |
| R11 / R12 | Grupos vacíos y distribución por lenguaje |
| R13 / R13b | Posibles bloques huérfanos (heurística) y declaración de cobertura del grafo de llamadas |

Las convenciones de nombres no se comprueban por defecto, pues pertenecen al marco de trabajo propio; añade `--naming-check` para incluirlas.

---

## Documentación

| Archivo | Contenido |
|---|---|
| [docs/INDEX.md](docs/INDEX.md) | Índice generado de documentos, scripts y manifiestos |
| [docs/user-directives.md](docs/user-directives.md) | Restricciones obligatorias de verificación, seguridad, proceso y estilo |
| [docs/lessons-and-shortcuts.md](docs/lessons-and-shortcuts.md) | Problemas y atajos (síntoma → causa → solución → evidencia) |
| [CHANGELOG.md](CHANGELOG.md) | Cambios de cada versión |
| [AGENTS.md](AGENTS.md) | Primera lectura al hacerse cargo del repositorio |

---

## Otras herramientas

Proyectos comparables de código abierto (consultados el 2026-10-29 mediante la API de GitHub):

| Proyecto | Última versión | Características |
|---|---|---|
| [Czarnak/tia-portal-mcp](https://github.com/Czarnak/tia-portal-mcp) | v4.2.0 | .NET 10 · TIA V21 · pocas herramientas compuestas + vista previa→aplicación |
| [asckye/TIA_Portal_Openness_MCP](https://github.com/asckye/TIA_Portal_Openness_MCP) | v3.3.0 | V14 SP1–V21 · Workbench + MCP |
| [renanlido/tia-openness](https://github.com/renanlido/tia-openness) | app-v1.7.0 | V21 · motor HTTP/JSON + puente |
| [a4webdev/tiacommander-mcp](https://github.com/a4webdev/tiacommander-mcp) | v3.42.0 | 16 herramientas / 166 operaciones · V15.1–V21 |
| **Este proyecto** | **2.6.3** | Cuatro compilaciones V18/V19/V20/V21 y encaminamiento automático · ventana obligatoria para escritura · auditoría sin conexión |

Como orientación: para **una versión, pocas herramientas y tokens de vista previa**, usa Czarnak; para **varias versiones, control detallado y auditoría integrada**, usa este proyecto.

---

## Contribuciones

Envía problemas y sugerencias mediante GitHub Issues. Al cambiar el número de herramientas, mantén sincronizados
`manifest/tools-list.json` y `docs/tool-capability-matrix.md`.
Antes de enviar los cambios, ejecuta `python scripts/Check-VersionConsistency.py`, `Check-ManifestConsistency.py`, `Check-DeadToolReferences.py`
y la batería de pruebas sin conexión (actualmente 228 superadas).

---

## Licencia y aviso de responsabilidad

Licencia MIT: consulta [LICENSE](LICENSE).

Esta herramienta **escribe realmente en los proyectos TIA**. Una persona debe revisar el código PLC generado por IA antes de usarlo en producción;
haz una copia de seguridad antes de escribir (`ArchiveProject` o control de versiones) y valida primero en un equipo que no esté en uso.
