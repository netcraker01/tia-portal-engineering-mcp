# TIA Portal Engineering MCP

> Este repositorio es una derivación mantenida del proyecto original
> `tia-portal-openness-mcp`. La compatibilidad con TIA Portal V19 y el despliegue
> remoto de OpenCode son los primeros objetivos del proyecto.

[Chino](README.md) · [Inglés](README.en.md) · [Índice de documentación](docs/INDEX.md) · [Registro de cambios](CHANGELOG.md)

[![Licencia: MIT](https://img.shields.io/badge/License-MIT-yellow.svg?style=flat-square)](LICENSE)
[![TIA Portal](https://img.shields.io/badge/TIA_Portal-V18%20%7C%20V19%20%7C%20V20%20%7C%20V21-009999.svg?style=flat-square)](https://www.siemens.com)
[![.NET Framework](https://img.shields.io/badge/.NET_Framework-4.8-512BD4.svg?style=flat-square)](https://dotnet.microsoft.com)
[![MCP](https://img.shields.io/badge/MCP-stdio-000000.svg?style=flat-square)](https://modelcontextprotocol.io)
[![Herramientas](https://img.shields.io/badge/tools-232%20%2F%20227%20%2F%20204-2f8f46.svg?style=flat-square)](#tools)
[![Versión](https://img.shields.io/badge/version-2.6.3-blue.svg?style=flat-square)](CHANGELOG.md)

Servidor MCP basado en Siemens Openness. Permite a clientes MCP y agentes de IA (WorkBuddy, Claude Desktop,
Cursor, VS Code, etc.) leer y escribir proyectos TIA Portal: inspeccionar su estructura, exportar bloques, generar código PLC,
editar la configuración de hardware, compilar y auditar proyectos.

La compilación específica para **V19** está implementada y se ha verificado en el
equipo Windows con TIA Portal V19. El transporte HTTP alojado en Windows y la documentación
de despliegue se están incorporando gradualmente. Consulta la [hoja de ruta del proyecto](docs/project-roadmap.md).

---

<a id="tools"></a>

## Herramientas

Las compilaciones V20/V21 ofrecen 232 herramientas en tres niveles: `L0` arranque 7 · `L1` uso habitual 57 · `L2` especializadas 168.
La compilación V19 oculta las funciones de V20+ de importación de documentos SIMATIC SD y objetos asignados de Version Control y expone 227.
La compilación V18 oculta 28 funciones que V18 no admite y expone 204.

| Área | Herramientas representativas | Notas |
|---|---|---|
| Conexión / proyecto | `ConnectIsolated` `OpenProject` `AttachToOpenProject` `SaveProject` `CloseProject` `GetState` | Instancia sin interfaz o visible; ciclo de vida del proyecto |
| Estructura | `GetProjectTree` `GetSoftwareTree` `GetBlocksWithHierarchy` `GetTypes` | Árboles de proyecto y software, jerarquía de bloques e indicadores de coherencia y protección |
| Bloques | `PlcBuildAndImport` `ImportBlock` `DeletePlcBlock` `SetBlockNumber` `MoveBlocksToGroup` `RegenerateBlockFromSource` | Crear, modificar, eliminar, renumerar y reagrupar |
| Lectura de lógica | `DescribeBlockLogic` `GetBlockInfo` `AnalyzeBlockImpact` `GetCallChain` | LAD/SCL como texto; alcance de los cambios antes de editar |
| Tipos y tablas de variables | `ImportType` `ImportPlcTagTable` `GetPlcTagTables` `ImportPlcExternalSource` | UDT, tablas de variables y fuentes externas |
| Hardware y red | `AddDevice` `PlugDeviceItem` `SetDeviceItemIoAddress` `EnsureSubnet` `ConnectDeviceNodesToProfinetSubnet` `SetDriveParameter` | Dispositivos, módulos, E/S, subredes y accionamientos |
| HMI | `EnsureUnifiedHmiScreen` `ApplyUnifiedHmiLayout` `EnsureClassicHmiConnection` `ImportHmiScreen` `ImportAlarmClasses` | Classic / Comfort / Unified |
| Conexión en línea y diagnóstico | `GoOnline` `GoOffline` `DownloadToPlc` `GetPlcLiveValuesS7` `CompileAndDiagnosePlc` `GetCrossReferences` | Descarga, valores en tiempo real, mensajes de compilación y referencias cruzadas |
| Exportación | `ExportBlocks` `ExportTypes` `ExportBlockSourceUtf8` `SaveExport` `GetExport` | Exportación individual o por lotes; respuestas almacenadas en disco |

**Instrucciones de flujo de trabajo** (no son herramientas: establecen el orden y las condiciones de parada para el agente):
`Workflow_AuditProject` · `Workflow_ExportForReview` · `Workflow_EditBlock`

---

## Seguridad de escritura

Un proyecto TIA es un recurso de producción. Toda operación de escritura debe cumplir cuatro restricciones:

- **Para escribir se necesita una ventana.** `ConnectIsolated(withUserInterface=false)` solo permite lectura. Las **65 herramientas de escritura**
  se rechazan en una instancia sin interfaz y se indica que hay que usar `Disconnect` y volver a conectar con
  `withUserInterface=true`.
- **Solo se cierra lo iniciado por el propio servidor.** Los proyectos del usuario a los que se conecta nunca se cierran automáticamente. Antes de cambiar de versión,
  el motor llama a `CloseProject(saveBeforeClose=true)`; si falla el guardado, se cancela el cambio en vez de forzarlo.
- **La evidencia está en el disco, no en que «la herramienta dijo que todo estaba bien».** Las exportaciones informan de
  `filesWritten / emptyFiles / unparsableFiles / totalBytes / diskVerified`; si no hay archivos nuevos o hay alguno incorrecto,
  se devuelve `success=false`. `SaveExport` rechaza raíces de unidades, carpetas del sistema o de programas y carpetas de instalación de TIA.
- **No se adivinan contraseñas de bloques protegidos por know-how.** La herramienta se detiene y solicita la contraseña; no utiliza diccionarios ni enumeración.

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

Los ensamblados Openness de una versión de TIA solo pueden cargarse en un proceso, por lo que cambiar de versión implica cambiar
el motor secundario. Primero se guarda y cierra el proyecto abierto. Cada proceso TIA de la misma versión puede
tener un motor propio; se sigue rechazando que dos motores compitan por el mismo proceso TIA
(mutex `TiaMcpServer.SingleAttach.V{major}.P{pid}`).

---

## Instalación en Windows

> **Situación actual:** todavía no hay un `setup.exe`. La instalación se realiza
> con `install-mcp.ps1`; más abajo se describe el instalador gráfico propuesto
> para una etapa posterior.

### Antes de empezar

| Requisito | Cómo comprobarlo |
|---|---|
| Windows 10 1903+ / Windows 11, 64 bits | Usa Windows PowerShell 5.1 (`powershell.exe`), no PowerShell 7 (`pwsh`). |
| TIA Portal V18, V19, V20 o V21 con **Openness** instalado | V16/V17 no son compatibles. |
| .NET Framework 4.8 | Normalmente viene incluido en las versiones compatibles de Windows. |
| Cuenta Windows en `Siemens TIA Openness` | Si acabas de añadirla, cierra sesión y vuelve a entrar. |
| Firewall: los tres perfiles activos y entrada bloqueada por defecto | El instalador no activa perfiles ni cambia la política. |
| Acceso al paquete | El repositorio es privado: debes tener acceso a GitHub para descargar el ZIP. |

Comprueba el estado del firewall:

```powershell
Get-NetFirewallProfile | Format-Table Name, Enabled, DefaultInboundAction
```

Los tres perfiles deben mostrar `Enabled=True` y `DefaultInboundAction=Block`.
Si no, el instalador se detiene sin cambiar la política.

Comprueba .NET Framework 4.8 o posterior:

```powershell
$release = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -Name Release -ErrorAction SilentlyContinue).Release
if ($release -ge 528040) { ".NET Framework 4.8 o posterior detectado (Release=$release)" } else { "Falta .NET Framework 4.8 (Release=$release)" }
```

### Instalación paso a paso

1. En GitHub, descarga el ZIP de `main` (`Code` → `Download ZIP`) y
   descomprímelo. No ejecutes el instalador desde dentro del ZIP.
2. Cierra los clientes de IA que vayas a configurar. Abre Windows PowerShell
   5.1 como administrador con **la misma cuenta Windows que usa TIA Portal**.
3. Entra en la carpeta descomprimida y elige la versión correcta:

   ```powershell
   cd "C:\ruta\carpeta-descomprimida"
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\install-mcp.ps1 -TiaMajorVersion 19
   ```

   Sin parámetro, el instalador detecta TIA y pregunta qué versión usar.
4. Guarda el token que muestra en un gestor de contraseñas. Los clientes locales
   siguen usando `stdio`; para configurar un agente remoto usa la URL y el
   encabezado Bearer de la
   [guía de clientes MCP](docs/mcp-ide-and-tool-visibility.md).
5. No muevas ni borres la carpeta descomprimida: los clientes locales usan desde
   allí el launcher. Después, reinicia el cliente de IA.

Vista previa sin escrituras (requiere el paquete ya descomprimido):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\install-mcp.ps1 -DryRun -TiaMajorVersion 19
```

El instalador configura un runtime privado, una reserva HTTP.sys, una tarea al
iniciar sesión y una regla de Firewall limitada a Domain/Private y `LocalSubnet`.
No conecta con TIA ni abre un proyecto. La tarea funciona mientras la cuenta
Windows tenga una sesión iniciada.

Verifica el endpoint local:

```powershell
Invoke-WebRequest -UseBasicParsing http://127.0.0.1:8765/mcp/health
```

Debe responder HTTP 200. La petición a `/mcp` sin token debe rechazarse. HTTP no
cifra el token ni el tráfico: usa solo una LAN de confianza o VPN; nunca
reenvíes el puerto a Internet.

Si no detecta TIA, confirma Openness o define `TiaPortalLocation` con
`setx TiaPortalLocation "D:\Siemens\Automation\Portal V19"` y abre una terminal
nueva. Si la tarea o el puerto 8765 ya existen, no los elimines a ciegas: revisa
el conflicto antes de volver a instalar.

Para retirar la configuración, ejecuta
`powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\install-mcp.ps1 -Remove`
desde la carpeta descomprimida y con elevación. Si la tarea HTTP está ejecutándose,
detén primero solo esa tarea; el instalador no la interrumpe.

### Instalador gráfico `.exe`

El diseño solicitado es viable. El `setup.exe` debe comprobar requisitos,
instalar en una ruta estable y crear un acceso directo **TIA Portal MCP**. Al
abrirlo, el lanzador detectará las versiones de TIA, preguntará cuál usar e
iniciará el motor correspondiente; no se iniciará automáticamente al iniciar
sesión. Una ventana de logs minimizada a la bandeja permitirá consultar el
diagnóstico y salir; salir detendrá el proceso MCP iniciado, no TIA.

Para uso normal se comprobarán .NET Framework 4.8 o posterior compatible, TIA
con Openness y la política del Firewall requerida. Si falta .NET, se podrá
ofrecer su instalador oficial. Python y .NET SDK quedan fuera de la instalación
normal; TIA y Openness se instalan por separado. Inno Setup es una opción para
crear el paquete, pero hay que reemplazar la tarea actual de inicio de sesión
por el lanzador manual y probar instalación, reparación, actualización y
desinstalación en snapshots limpios de la VM para cada versión de TIA. Ese
ejecutable todavía no está implementado.

Configuración local manual (registra **una** entrada):

```json
{
  "mcpServers": {
    "tia-portal": {
      "command": "cmd",
      "args": ["/c", "<extract-dir>\\tools\\tiaportal-mcp\\tia_mcp_launcher.bat"],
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

Para modificar el programa, vuelve a conectar con `ConnectIsolated(withUserInterface=true)`; de lo contrario, se rechazan las herramientas de escritura.

---

## Compatibilidad

| Compilación | Salida | TIA | Herramientas | Notas |
|---|---|---|---|---|
| V18 | `bin-v18` | V18 | 204 | 23 herramientas Unified HMI + 5 de VersionControl ocultas |
| V19 | `bin-v19` | V19 | 227 | No incluye las funciones SIMATIC SD y Version Control exclusivas de V20+ |
| V20 | `bin-v20` | V20 | 232 | Conjunto completo de herramientas |
| V21 | `bin` | V21 | 232 | Compilación del proyecto original |

---

## Auditoría de proyectos

Motor de reglas sin conexión, apto para CI; la etapa de análisis no necesita TIA.

```powershell
python scripts\tia_project_audit.py --collect --project "<project.apXX>" --software <plcName> --out report.md
python scripts\tia_project_audit.py --skeleton s.json --hierarchy h.json --out report.md
```

| Regla | Significado |
|---|---|
| R0 / R0b | **Conciliación de fuentes** entre el esqueleto y la jerarquía (número de bloques y número por tipo); una discrepancia es P1 |
| R1 / R3 / R5 | Bloques sueltos en la raíz, numeración sin particionar y espacio de números disperso |
| R7 | Bloques sin compilar (`isConsistent=false`) |
| R8 | Bloques protegidos por know-how |
| R11 / R12 | Grupos vacíos y distribución por lenguaje |
| R13 / R13b | Posibles huérfanos (heurística) y declaración de cobertura del grafo de llamadas |

Las convenciones de nombres no se comprueban por defecto (pertenecen a tu propio marco de trabajo); usa `--naming-check` para habilitarlas.

---

## Documentación

| Archivo | Contenido |
|---|---|
| [docs/INDEX.md](docs/INDEX.md) | Índice generado de documentos, scripts y manifiestos |
| [docs/mcp-ide-and-tool-visibility.md](docs/mcp-ide-and-tool-visibility.md) | Configuración local y remota de clientes MCP |
| [docs/project-roadmap.md](docs/project-roadmap.md) | Estado actual y fases futuras del proyecto |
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
| **Este proyecto** | **2.6.3** | Compilaciones V18/V19/V20/V21 + encaminamiento automático · ventana obligatoria para escritura · auditoría sin conexión |

Como orientación: una sola versión, pocas herramientas y tokens de vista previa → Czarnak. Varias versiones TIA en un equipo,
control detallado y auditoría integrada → este proyecto.

---

## Contribuciones

Envía incidencias y sugerencias mediante GitHub Issues. Al modificar herramientas, mantén sincronizados `manifest/tools-list.json` y
`docs/tool-capability-matrix.md`, y ejecuta `scripts/Check-VersionConsistency.py`,
`Check-ManifestConsistency.py`, `Check-DeadToolReferences.py` y la batería de pruebas sin conexión (actualmente 228 superadas)
antes de enviar los cambios.

---

## Licencia y aviso de responsabilidad

Licencia MIT: consulta [LICENSE](LICENSE).

Esta herramienta **escribe realmente en los proyectos TIA**. Una persona debe revisar el código PLC generado por IA antes de usarlo en producción.
Haz una copia de seguridad antes de escribir (`ArchiveProject` o control de versiones) y valida en una máquina que no controle la planta.
