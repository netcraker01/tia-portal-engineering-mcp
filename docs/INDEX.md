# Índice de contenido (generado automáticamente; no editar a mano)

> Generado por `scripts/Generate-DocIndex.py`; `--check` comprueba su vigencia en `content-index` de CI.
> Al cambiar de equipo o agente, **lee primero este índice**: finalidad, uso y entorno de cada archivo.
> Tras añadir archivos, vuelve a ejecutar el generador para mantener actualizado el índice.

| 60 elementos | Entorno: `none` local · `python` requiere Python · `dotnet` requiere .NET SDK · `tia` requiere TIA Portal |

## entry（1）

| Archivo | Descripción | Cuándo usarlo | Entorno |
|---|---|---|---|
| [`AGENTS.md`](../AGENTS.md) | Punto de entrada para quien asuma el repositorio: qué contiene, qué leer, cómo comprobarlo, reglas y obligaciones al añadir contenido | Leer primero al conocer el repositorio o cambiar de ordenador, agente o responsable | `none` |

## doc（22）

| Archivo | Descripción | Cuándo usarlo | Entorno |
|---|---|---|---|
| [`ACCEPTANCE_REPORT.md`](../ACCEPTANCE_REPORT.md) | Evidencia y veredicto de aceptación del sistema de exportación masiva TIA Portal MCP V19 | Revisar antes de considerar desplegado o aceptar el flujo de exportación PLC V19 | `none` |
| [`CHANGELOG.md`](../CHANGELOG.md) | Registro de versiones, novedades, cambios de comportamiento, correcciones, eliminaciones y número total de herramientas | Antes de actualizar, al investigar regresiones o para identificar desde qué versión cambió un comportamiento | `none` |
| [`MCP_HANDOFF.md`](../MCP_HANDOFF.md) | Operative handoff for a Linux OpenCode agent using the read-only TIA V19 PLC package export | Before connecting an independent agent to the authorized TIA V19 MCP export endpoint | `python` |
| [`README.en.md`](../README.en.md) | Servidor MCP basado en Siemens Openness. Permite a clientes MCP y agentes de IA (WorkBuddy, Claude Desktop, | — | `none` |
| [`README.md`](../README.md) | Servidor MCP basado en Siemens Openness que permite a clientes de IA (WorkBuddy / Claude Desktop / Cursor / VS Code, ent… | — | `none` |
| [`docs/AI_spec_prompt.md`](AI_spec_prompt.md) | Pega el siguiente texto junto con la salida de tia schema en cualquier IA | — | `none` |
| [`docs/CLI_quickstart.md`](CLI_quickstart.md) | Desde la versión v2.0, el mismo ejecutable del paquete funciona como servicio MCP y como línea de comandos tia. | — | `none` |
| [`docs/basic-plc-template-library.md`](basic-plc-template-library.md) | Esta guía acompaña a templates/plc/ para generar estructuras genéricas de programas PLC. Las plantillas cubren SCL, rede… | — | `none` |
| [`docs/full-project-generation-runbook.md`](full-project-generation-runbook.md) | Este manual describe el proceso completo para generar un proyecto PLC + WinCC Unified desde un proyecto vacío. Todos los… | — | `none` |
| [`docs/hmi-connection-driver-matrix.md`](hmi-connection-driver-matrix.md) | Este documento describe cómo elegir el controlador de comunicación (CommunicationDriver) al crear conexiones HMI mediant… | — | `none` |
| [`docs/hmi-plc-tag-binding-and-addressing.md`](hmi-plc-tag-binding-and-addressing.md) | Este paquete utiliza direcciones absolutas para conectar las variables de WinCC Unified con el PLC. Motivos: | — | `none` |
| [`docs/hmi-unified-screen-generation-spec-and-template.md`](hmi-unified-screen-generation-spec-and-template.md) | Esta especificación sirve para generar pantallas, variables, acciones de botón y enlaces de dinamización de WinCC Unifie… | — | `none` |
| [`docs/mcp-ide-and-tool-visibility.md`](mcp-ide-and-tool-visibility.md) | Configura los clientes MCP y controla qué herramientas de TIA Portal se exponen a un agente. | Al conectar un cliente MCP o al reducir la superficie de herramientas visibles. | `none` |
| [`docs/online-plc-live-values-guide.md`](online-plc-live-values-guide.md) | Guía de lectura en línea：cómo leer variables actuales del PLC sin modificar el programa | Al leer valores en tiempo real en un equipo físico | `none` |
| [`docs/optional-reference-materials.md`](optional-reference-materials.md) | Directrices para mantener proyectos y bibliotecas de referencia opcionales de TIA Portal fuera del paquete de entrega. | Al añadir ejemplos específicos de proyecto, bloques exportados o bibliotecas de referencia. | `tia` |
| [`docs/plc-network-patterns-expanded.md`](plc-network-patterns-expanded.md) | Esta página complementa docs/basic-plc-template-library.md y tools/tiaportal-mcp/skill/SKILL.md (LAD §9–11, SCL §10) con… | — | `none` |
| [`docs/profinet-networknode-address.md`](profinet-networknode-address.md) | Cambiar direcciones IP PROFINET mediante los atributos dinámicos de NetworkNode en Openness | Consultar al editar la IP o máscara de un PLC/HMI desde el MCP | `tia` |
| [`docs/project-roadmap.md`](project-roadmap.md) | Identidad, alcance, arquitectura y plan por fases del proyecto para el soporte de TIA Portal V19. | Al planificar la implementación, el despliegue o la verificación de este proyecto. | `none` |
| [`docs/tool-capability-matrix.md`](tool-capability-matrix.md) | Este archivo se genera mediante extracción estática de McpServerTool en el código fuente; en ejecución prevalece tools/l… | — | `none` |
| [`docs/tool-usage-and-overview.md`](tool-usage-and-overview.md) | Una herramienta para realizar proyectos de automatización con TIA Portal de Siemens: conectar con TIA, crear proyectos, … | — | `none` |
| [`tools/tiaportal-mcp/launcher/README.md`](../tools/tiaportal-mcp/launcher/README.md) | Manual Windows tray launcher for the version-matched TIA MCP server | Building or running the standalone tray launcher | `dotnet` |
| [`tools/tiaportal-mcp/skill/SKILL.md`](../tools/tiaportal-mcp/skill/SKILL.md) | Esta es la habilidad operativa para la automatización de TIA Portal MCP. El | — | `none` |

## script（32）

| Archivo | Descripción | Cuándo usarlo | Entorno |
|---|---|---|---|
| `bootstrap.ps1` | Entrada de instalación en una línea: puede descargarse de GitHub e invocar install-mcp.ps1; sin versión solo detecta y muestra el siguiente comando (sin adivinar) | Cuando otra persona quiere instalar este MCP en su equipo; basta copiar la línea de comando del README | `python` |
| `configure-mcp-v18.bat` | Registra MCP en los clientes instalados según la versión de TIA (invoca install-mcp.ps1 y crea copias) | — | `python` |
| `configure-mcp-v20.bat` | Registra MCP en los clientes instalados según la versión de TIA (invoca install-mcp.ps1 y crea copias) | — | `python` |
| `configure-mcp.bat` | Registra MCP en los clientes instalados según la versión de TIA (invoca install-mcp.ps1 y crea copias) | — | `python` |
| `install-mcp.ps1` | Instalador de un solo archivo: detecta TIA local (≥V18) → elige compilación/lanzador → escribe en los clientes instalados → comprobación; idempotente, con copia previa | Cuando hay que instalar este MCP en un equipo nuevo o en el de un compañero (primero -DryRun para ver el plan) | `python` |
| `installer/InstallLoopbackUrlAcl.ps1` | Reserva de forma segura la URL HTTP local requerida por TIA Portal MCP | Durante la instalación y desinstalación de TIA Portal MCP | `none` |
| `installer/InstallOpcUaDependency.ps1` | [CmdletBinding()] | — | `none` |
| `installer/PrepareUserApiKeyStore.ps1` | Prepara el almacenamiento privado de la clave MCP para el usuario actual | Setup va a guardar una clave personal en el perfil del usuario | `none` |
| `installer/build.ps1` | Compila el instalador a partir de los artefactos locales ya construidos. | — | `none` |
| `installer/firewall.ps1` | Los cambios del Firewall afectan a todo el equipo y pueden interrumpir la | — | `none` |
| `installer/test_installer_source.py` | Comprobaciones estáticas del instalador; la integración aún requiere Windows. | — | `python` |
| `scripts/Check-DeadToolReferences.py` | Comprueba que las herramientas nombradas en las descripciones estén registradas. | — | `python` |
| `scripts/Check-LiteProfile.py` | Comprobación del perfil lite：el conjunto reducido debe permitir completar el recorrido principal | Al cambiar el perfil lite o las herramientas principales | `python` |
| `scripts/Check-ManifestConsistency.py` | Barrera de coherencia de manifiestos: los dos manifiestos deben ser coherentes entre sí. | — | `python` |
| `scripts/Check-VersionConsistency.py` | Comprobación de versiones：las versiones de csproj y package-manifest deben coincidir | Al publicar o cambiar la versión | `python` |
| `scripts/Generate-DocIndex.py` | Genera y comprueba docs/INDEX.md y docs/index.json como índice de documentos, scripts y manifiestos | Tras añadir o renombrar documentos, scripts o manifiestos; content-index de CI también ejecuta --check | `python` |
| `scripts/Generate-ToolCapabilityMatrix.ps1` | Regenera docs/tool-capability-matrix.md a partir de atributos [McpServerTool]. | — | `none` |
| `scripts/Generate-ToolsList.py` | Regenera manifest/tools-list.json desde la respuesta tools/list del motor MCP. | — | `python` |
| `scripts/Set-TiaVersion.ps1` | Set-TiaVersion.ps1 | — | `tia` |
| `scripts/Smoke-ArgDiagnostics.py` | Comprueba de extremo a extremo la integración del diagnóstico de argumentos. | — | `python` |
| `scripts/Smoke-ConnectIsolated.py` | Prueba de humo en equipo real de ConnectIsolated: **ejecútala solo de forma manual en local; nunca la incluyas en CI**. | — | `python` |
| `scripts/Smoke-ResponseParking.py` | Comprueba de extremo a extremo la integración del almacenamiento de respuestas grandes. | — | `python` |
| `scripts/Validate-Bundle.ps1` | Validación sin conexión: archivos requeridos, JSON, lista de archivos y número de herramientas. | — | `none` |
| `scripts/download-tia-project-export.py` | Exporta un software PLC por MCP y descarga el ZIP autenticado directamente a Linux | Cuando un cliente Linux necesite guardar un paquete PLC sin pasar sus bytes por el modelo | `python` |
| `scripts/test-tia-export-client.py` | Verifica el handshake MCP y la descarga autenticada del cliente de exportación | Al cambiar el cliente Python de paquetes TIA o su protocolo HTTP | `python` |
| `scripts/tia_project_audit.py` | Auditoría de proyectos TIA (solo lectura) v0.2: recopilación, análisis e informe. | — | `python` |
| `switch-version.ps1` | Cambia la versión de TIA usada por MCP: enumera las instaladas, permite elegir y modifica solo TIA_MCP_VERSION | Al cambiar de versión de TIA o fijar una versión después de elegir el seguimiento automático | `python` |
| `tia-v20.cmd` | Entrada de línea de comandos: subcomandos tia del mismo ejecutable (como doctor) | — | `python` |
| `tia.cmd` | Entrada de línea de comandos: subcomandos tia del mismo ejecutable (como doctor) | — | `python` |
| `tools/tiaportal-mcp/detect_tia_version.ps1` | Detección de instalaciones de TIA Portal para tia_mcp_launcher.bat | — | `tia` |
| `tools/tiaportal-mcp/launcher/test_launcher.py` | Focused source contract checks; these do not replace Windows integration tests. | — | `python` |
| `tools/tiaportal-mcp/tia_mcp_launcher.bat` | Entrada de línea de comandos: subcomandos tia del mismo ejecutable (como doctor) | — | `python` |

## manifest（3）

| Archivo | Descripción | Cuándo usarlo | Entorno |
|---|---|---|---|
| `cursor-mcp.example.json` | Ejemplo de configuración del cliente MCP (formato Cursor/mcp.json) | — | `none` |
| `manifest/package-manifest.json` | Metadatos del paquete: versión, capacidades, entradas y comprobaciones | — | `none` |
| `manifest/tools-list.json` | Lista autorizada de herramientas (generada desde tools/list del motor; regenerar tras cambios) | — | `none` |

## build（2）

| Archivo | Descripción | Cuándo usarlo | Entorno |
|---|---|---|---|
| `installer/TiaMcp.iss` | ; Paquete de instalación. Se compila con build.ps1. | — | `none` |
| `tools/tiaportal-mcp/launcher/TiaMcpLauncher.csproj` | <Project Sdk="Microsoft.NET.Sdk.WindowsDesktop"> | — | `dotnet` |

---

## Cómo añadir contenido

1. Añade metadatos iniciales al archivo: `summary` / `kind` / `when` / `env`.
2. Ejecuta `python scripts/Generate-DocIndex.py`.
3. Ejecuta `python scripts/Generate-DocIndex.py --check`; debe devolver 0.

Omitir el paso 1 no provoca un fallo (se usa el primer párrafo), pero **omitir el paso 2 hace fallar CI**:
un índice que no coincide con los archivos deja de ser útil.
