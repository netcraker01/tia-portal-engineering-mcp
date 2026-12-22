# TIA Portal Engineering MCP

> Este repositorio se mantiene a partir del proyecto original `tia-portal-openness-mcp`.
> La primera fase tiene como objetivo admitir TIA Portal V19 y permitir su uso desde
> clientes locales en Windows y agentes remotos mediante MCP por HTTP autenticado.

[Presentación](README.md) · [Instalación](README.en.md) · [Índice de documentación](docs/INDEX.md) · [Registro de cambios](CHANGELOG.md)

[![Licencia: MIT](https://img.shields.io/badge/License-MIT-yellow.svg?style=flat-square)](LICENSE)
[![TIA Portal](https://img.shields.io/badge/TIA_Portal-V18%20%7C%20V19%20%7C%20V20%20%7C%20V21-009999.svg?style=flat-square)](https://www.siemens.com)
[![.NET Framework](https://img.shields.io/badge/.NET_Framework-4.8-512BD4.svg?style=flat-square)](https://dotnet.microsoft.com)
[![MCP](https://img.shields.io/badge/MCP-stdio%20%2B%20HTTP-000000.svg?style=flat-square)](https://modelcontextprotocol.io)
[![Herramientas](https://img.shields.io/badge/tools-234%20%2F%20228%20%2F%20206-2f8f46.svg?style=flat-square)](#herramientas)
[![Versión](https://img.shields.io/badge/version-0.0.4-blue.svg?style=flat-square)](CHANGELOG.md)

Servidor MCP basado en Siemens Openness que permite a clientes de IA (WorkBuddy / Claude Desktop / Cursor / VS Code, entre otros)
leer y escribir directamente proyectos TIA Portal: consultar estructuras, exportar bloques, generar programas PLC, modificar la configuración de hardware, compilar y diagnosticar, y auditar proyectos.

La compilación específica de V19 está terminada y se ha verificado en un equipo Windows con TIA Portal V19.
El instalador configura el uso local por `stdio` y el endpoint TCP autenticado para agentes remotos.

---

<a id="herramientas"></a>

## Herramientas

Hay 234 herramientas en las compilaciones V20/V21, distribuidas en tres niveles: `L0` arranque 7 · `L1` uso habitual 58 · `L2` especializadas 169.
La compilación V19 oculta las funciones de V20+ de importación de documentos SIMATIC SD y objetos asignados de Version Control y expone 228;
la compilación V18 oculta 28 funciones que V18 no admite y expone 206.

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
| Exportación | `ExportProjectPackage` `ExportBlocks` `ExportTypes` `ExportBlockSourceUtf8` `SaveExport` `GetExport` | Paquetes PLC ZIP con manifiesto y SHA-256; exportación de bloques y respuestas grandes |

### Primera conexión en línea

Antes del primer `GoOnline`, TIA Portal puede pedir que la conexión con la CPU
se marque como **de confianza**. Acepte esa solicitud en la sesión interactiva
de TIA y con la misma cuenta de Windows que ejecuta el MCP. Si no se acepta,
Openness puede devolver `Changing to online mode failed` aunque la CPU responda
por red. El MCP no omite ni automatiza esta confirmación de seguridad.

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
    ├── OpenProject(.ap18) ──► motor secundario TiaMcpServer.exe (bin-v18)  206 herramientas
    ├── OpenProject(.ap19) ──► motor secundario TiaMcpServer.exe (bin-v19)  228 herramientas
   └── OpenProject(.ap20) ──► motor secundario TiaMcpServer.exe (bin-v20)  234 herramientas
```

Los ensamblados Openness de una versión de TIA solo pueden cargarse en un proceso, por lo que cambiar de versión implica cambiar el motor secundario.
Antes se guarda y cierra el proyecto. Cada proceso TIA de la misma versión puede conectarse a un motor; se rechaza que dos motores compitan por el mismo proceso TIA
(nombre del bloqueo: `TiaMcpServer.SingleAttach.V{major}.P{pid}`).

---

## Instalación en Windows

> **Situación actual:** la versión 0.0.4 incluye un instalador gráfico
> `TiaMcp-Setup-0.0.4.exe`. También se conserva `install-mcp.ps1` como flujo
> heredado y alternativo.

### Antes de empezar

| Requisito | Cómo comprobarlo |
|---|---|
| Windows 10 1903+ / Windows 11, 64 bits | El instalador admite Windows PowerShell 5.1 (`powershell.exe`), no PowerShell 7 (`pwsh`). |
| TIA Portal V18, V19, V20 o V21 con **Openness** instalado | V16/V17 no son compatibles. Elige la misma versión que usarás con el servidor. |
| .NET Framework 4.8 | Normalmente viene incluido en las versiones compatibles de Windows. |
| Cuenta Windows en `Siemens TIA Openness` | Si acabas de añadirla, cierra sesión y vuelve a entrar antes de instalar. |
| Firewall: los tres perfiles activos y entrada bloqueada por defecto | El instalador no activa perfiles ni cambia la política. |
| Acceso al paquete | El repositorio es privado; necesitas acceso a GitHub para descargar el ZIP o el instalador. |

Comprueba el estado del firewall en PowerShell:

```powershell
Get-NetFirewallProfile | Format-Table Name, Enabled, DefaultInboundAction
```

Los tres perfiles deben mostrar `Enabled=True` y `DefaultInboundAction=Block`.
Si alguno está desactivado o permite entrada por defecto, el instalador se
detiene antes de registrar clientes o crear el endpoint. **No cambies la política
del firewall solo para superar esta comprobación**; solicita la aprobación del
administrador de la máquina.

Comprueba también .NET Framework 4.8 o posterior:

```powershell
$release = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -Name Release -ErrorAction SilentlyContinue).Release
if ($release -ge 528040) { ".NET Framework 4.8 o posterior detectado (Release=$release)" } else { "Falta .NET Framework 4.8 (Release=$release)" }
```

Consulta las versiones de TIA detectadas desde la carpeta descomprimida:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\tiaportal-mcp\detect_tia_version.ps1 -List
```

### Instalación recomendada con wizard

1. Descarga `TiaMcp-Setup-0.0.4.exe` desde el asset de la
   [versión 0.0.4](https://github.com/netcraker01/tia-portal-engineering-mcp/releases/tag/v0.0.4).
   Los artefactos de Actions son temporales; los assets de Releases no usan esa caducidad.
2. Ejecuta el instalador en la misma cuenta Windows que usa TIA Portal. Se
   necesita conexión a NuGet para descargar de forma verificada la biblioteca
   OPC UA que no se distribuye con el instalador. No
   instales TIA ni Openness desde este wizard: deben estar instalados previamente.
   Si falta .NET Framework 4.8 o posterior, el wizard ofrece abrir la página
   oficial de Microsoft; Python y el SDK de .NET no son requisitos de uso normal.
3. En la página de red, deja seleccionada la configuración de LAN si necesitas
   conectar clientes MCP desde otros equipos. Lee la advertencia y confirma el
   cambio: activa los tres perfiles de Windows Firewall y fija la entrada
   predeterminada en `Block`; esto afecta al equipo completo y puede interrumpir
   otros servicios. El wizard crea una reserva HTTP para la cuenta elevada y
   permite TCP 8765 solo desde `LocalSubnet`, en perfiles Domain/Private. El
   acceso del servicio es por puerto, no por ejecutable. La desinstalación retira
   la regla y la reserva que sigan coincidiendo con las creadas por el instalador,
   pero **no revierte los valores globales del Firewall**.
4. Finaliza la instalación y abre el acceso directo **TIA Portal MCP**. No hay
   arranque automático al iniciar sesión. El lanzador detecta las versiones de
   TIA instaladas y pide elegir una; después, el icono de bandeja abre los logs,
   muestra los datos de conexión y permite copiarlos. Salir detiene solo el
   proceso MCP iniciado por el lanzador; nunca termina TIA.
5. Configura el cliente remoto con la URL y `X-API-Key` que muestra el lanzador.
   La configuración de clientes no se modifica automáticamente. **HTTP no cifra
   ni el token ni los datos**: usa únicamente una LAN de confianza o VPN; nunca
   reenvíes el puerto a Internet.

El paquete se identifica como versión 0.0.4. Por indicación del usuario, V18,
V20 y V21 conservan los motores originales del proyecto base (versiones de
ensamblado 2.5.3.0, 2.5.3.0 y 2.3.0.0); V19 se compila desde este código como
0.0.4. El manifiesto registra su procedencia y huellas. La instalación limpia,
la reserva URLACL, el Firewall efectivo y la conexión desde otro equipo aún
requieren una prueba en Windows.

### Instalación PowerShell heredada

1. En GitHub, descarga el ZIP de la rama `main` (`Code` → `Download ZIP`) y
   descomprímelo en una carpeta local. No ejecutes el instalador desde dentro
   del ZIP.
2. Cierra los clientes de IA que vayas a configurar. Abre **Windows PowerShell
   5.1 como administrador con la misma cuenta Windows que usa TIA Portal**.
   No elijas otra cuenta en el diálogo de UAC: el runtime y la tarea pertenecen
   a la cuenta actual.
3. Entra en la carpeta descomprimida y ejecuta el instalador, sustituyendo `19`
   por la versión de TIA elegida:

   ```powershell
   cd "C:\ruta\carpeta-descomprimida"
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\install-mcp.ps1 -TiaMajorVersion 19
   ```

   Si prefieres que el instalador muestre las versiones detectadas y pregunte
   cuál usar, ejecuta `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\install-mcp.ps1`
   sin el parámetro. Cuando hay varias versiones instaladas, el endpoint HTTP
   debe quedar fijado a una de ellas.
4. Lee el resultado. El instalador conserva los clientes locales en `stdio`,
   crea el endpoint TCP autenticado y muestra su URL y token. Guarda el token
   inmediatamente en un gestor de contraseñas; no lo pongas en archivos
   compartidos, incidencias ni capturas.
5. **No muevas ni borres la carpeta descomprimida.** Los clientes locales usan
   desde allí `tia_mcp_launcher.bat`; cambiar la ruta deja esas conexiones rotas.
6. Vuelve a abrir el cliente de IA. Para OpenCode u otro agente remoto, configura
   la URL y el encabezado Bearer siguiendo
   [la guía de clientes MCP](docs/mcp-ide-and-tool-visibility.md).

Para revisar el plan sin modificar el equipo, ejecuta:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\install-mcp.ps1 -DryRun -TiaMajorVersion 19
```

`-DryRun` no descarga el paquete, no escribe archivos, no genera el token ni
inicia la tarea. Debe ejecutarse desde el paquete ya descomprimido y no sustituye
la instalación real.

### Qué instala y cómo comprobarlo

- Registra los clientes locales detectados por `stdio` y crea copias `.bak` de
  sus configuraciones antes de editarlas.
- Copia el motor de la versión elegida en un directorio privado de la cuenta
  Windows, guarda allí el token y registra una reserva HTTP.sys, una tarea al
  iniciar sesión y una regla del Firewall limitada a Domain/Private y
  `LocalSubnet`.
- No se conecta a TIA, no abre proyectos y no invoca herramientas de ingeniería
  durante la instalación. El endpoint solo se ejecuta mientras la cuenta tenga
  una sesión iniciada.

Comprueba la salud HTTP local con:

```powershell
Invoke-WebRequest -UseBasicParsing http://127.0.0.1:8765/mcp/health
```

La respuesta debe ser HTTP 200 y mostrar el servicio TIA Portal MCP. En
`http://<IP-de-Windows>:8765/mcp`, la petición sin token debe rechazarse. El
token se transmite por HTTP sin cifrar: usa solo una LAN de confianza o una VPN;
no reenvíes el puerto a Internet. Para cambiar el token o reparar una
instalación incompleta, detén y elimina la instalación existente antes de
volver a instalar; no sustituyas manualmente su runtime privado.

### Solución de problemas

| Síntoma | Acción |
|---|---|
| «Use Windows PowerShell 5.1» | Abre `powershell.exe`; no uses PowerShell 7 (`pwsh`). |
| No detecta TIA | Confirma que Openness está instalado. Para una ruta no estándar, ejecuta `setx TiaPortalLocation "D:\Siemens\Automation\Portal V19"`, abre una terminal nueva y vuelve a ejecutar. |
| Firewall desactivado o entrada no bloqueada por defecto | El instalador falla deliberadamente sin cambiar la política. Pide al administrador que revise el firewall. |
| No se puede descargar el ZIP | Comprueba que tu cuenta tenga acceso al repositorio privado o descarga el ZIP en otro equipo autorizado y cópialo a la VM. |
| La tarea o el puerto 8765 ya existen | No los borres a ciegas. El instalador se detiene ante componentes que no puede identificar como propios. |
| El cliente no ve el servidor | Reinicia el cliente después de instalar y revisa que su configuración apunte al launcher extraído. |

Para retirar la configuración, vuelve a ejecutar
`powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\install-mcp.ps1 -Remove`
desde la carpeta descomprimida y con elevación. Si la tarea HTTP está ejecutándose,
detén primero **solo esa tarea** desde el Programador de tareas; el instalador no
la interrumpe por su cuenta.

### Estado de validación del wizard

El código fuente del wizard Inno Setup, el lanzador de bandeja y el workflow de
Windows están en el repositorio. La prueba pendiente es descargar el artefacto
de Actions y ejecutar instalación, selección de TIA, conexión MCP desde otro
equipo, cierre del proceso hijo y desinstalación en un snapshot limpio. El
instalador antiguo de PowerShell descrito arriba es distinto: configura una
tarea al iniciar sesión y no representa el flujo manual con acceso directo.

La primera llamada después de instalar puede ser de solo lectura:

```text
ConnectIsolated(withUserInterface=false)
OpenProject("D:\\Work\\Line1\\Line1.ap19")
GetProjectTree()
```

`OpenProject` también acepta una carpeta si contiene exactamente un archivo
`.apXX` o `.alsXX`; si contiene varios, indica el archivo concreto para evitar
abrir el proyecto equivocado:

```text
OpenProject("D:\\Work\\Line1\\")  # descubre Line1.ap19 automáticamente
```

### Configuración local manual (registra **una sola** entrada):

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
| V18 | `bin-v18` | V18 | 206 | 23 herramientas Unified HMI y 5 VersionControl ocultas |
| V19 | `bin-v19` | V19 | 228 | No incluye las funciones SIMATIC SD y Version Control exclusivas de V20+ |
| V20 | `bin-v20` | V20 | 234 | Conjunto completo de herramientas |
| V21 | `bin` | V21 | 234 | Compilación del proyecto original |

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
| **Este proyecto** | **0.0.4** | Cuatro compilaciones V18/V19/V20/V21 y encaminamiento automático · ventana obligatoria para escritura · auditoría sin conexión |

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
