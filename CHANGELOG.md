---
summary: Registro de versiones, novedades, cambios de comportamiento, correcciones, eliminaciones y número total de herramientas
kind: doc
when: Antes de actualizar, al investigar regresiones o para identificar desde qué versión cambió un comportamiento
env: none
---

# Registro de cambios

> **Reglas obligatorias de mantenimiento**
> 1. **Cada publicación debe añadir una entrada aquí**, en las cuatro categorías «Novedades / Cambios / Correcciones / Eliminaciones», indicando claramente lo añadido y eliminado.
> 2. La versión de referencia es `bundleVersion` en `manifest/package-manifest.json`; ambas deben coincidir.
> 3. **Al añadir, eliminar o modificar una herramienta MCP, hay que sincronizar ambos manifiestos**:
>    `manifest/tools-list.json` (`toolCount` + `tools[]`) **y**
>    `manifest/package-manifest.json` (`capabilities.mcpToolCount` + `capabilities.mcpToolLayers`).
>    La comprobación `manifest-consistency` de CI los compara y falla si falta alguno.
> 4. Los cambios en el número total de herramientas o sus niveles (L0/L1/L2) deben registrarse aquí para identificar rápidamente las novedades de cada versión.

---

## [0.0.5] — 2026-12-22

### Novedades

- El instalador ofrece iniciar el lanzador al terminar; si solo detecta una versión de TIA, la selecciona automáticamente.
- El instalador permite conservar la clave automática o introducir una clave personal; esta debe tener 64 caracteres hexadecimales en minúsculas y se guarda en el perfil con permisos restringidos.

### Cambios

- El servidor MCP del lanzador escucha solo en loopback; los agentes remotos usan el túnel SSH autenticado existente.
- El instalador reserva únicamente `http://127.0.0.1:8765/` en HTTP.sys y deja intactos el Firewall y los demás servicios.

### Correcciones

- Se corrige el inicio fallido de v0.0.4: el lanzador pasaba `http://+:8765/` a `System.Uri`, que rechazaba el host comodín y terminaba el servidor con `UriFormatException`.
- Se recompila el motor V19 con AssemblyVersion `0.0.5.0`; el runtime distribuido ya coincide con la versión declarada por el paquete.

### Eliminaciones

- Se elimina del flujo de instalación la configuración global de perfiles del Firewall y la regla de acceso LAN.

## [0.0.4] — 2026-12-22

### Novedades

- `ExportProjectPackage` genera un paquete PLC de solo lectura con XML SimaticML, manifiesto por objeto, jerarquía, referencias cruzadas disponibles y SHA-256; el cliente Linux lo descarga directamente por HTTPS autenticado y valida el ZIP antes de guardarlo.

### Cambios

- Se actualiza el paquete a `0.0.4` y el inventario a 234 herramientas: V20/V21 234, V19 228 y V18 206.
- Los listeners HTTP no locales requieren HTTPS y autenticación; la ubicación de paquetes de exportación se puede restringir mediante configuración.

### Correcciones

- La exportación masiva resuelve nombres UDT literales con `/` y paréntesis sin interpretarlos como separadores o expresiones regulares.
- Se registran las etapas y excepciones de generación del paquete para diagnosticar fallos de exportación.
- El cliente de exportación admite CA privada y lectura de la clave API desde stdin; rechaza tamaño, hash o ZIP inválidos.

### Eliminaciones

- Ninguna.

## [0.0.3] — 2026-12-21

### Novedades

- `SetProfinetNodeNetworkConfiguration` permite configurar la IP, máscara de subred y puerta de enlace del primer nodo PROFINET/Ethernet; valida primero con `dryRun=true`.

### Cambios

- Se actualiza el paquete a `0.0.3` y el inventario MCP a 233 herramientas.

### Correcciones

- `ConnectPortal` ejecuta `Attach()` directamente en el STA persistente de Openness; evita la espera circular que impedía adjuntarse y ya no inicia otra instancia tras un timeout que no podía cancelar la llamada.
- `GenerateBlocksFromExternalSource` genera los bloques en el grupo PLC de usuario `MCP_ExternalSource` cuando la raíz de bloques de TIA V19 no es compatible con la API de Openness.
- La validación del instalador reconoce la nueva versión y huella SHA-256 del runtime V19.

### Eliminaciones

- Ninguna.

## [0.0.2] — 2026-12-21

### Novedades

- `OpenProject` acepta una carpeta que contenga exactamente un archivo `.apXX` o `.alsXX`.

### Cambios

- El instalador y el workflow de release derivan el nombre del instalador y el asset de `bundleVersion`, sin valores fijados a una versión concreta.

### Correcciones

- Las carpetas sin proyecto o con varios proyectos se rechazan con un diagnóstico claro para evitar abrir el archivo equivocado.
- `GenerateBlocksFromExternalSource` genera en el grupo PLC de usuario `MCP_ExternalSource` cuando la raíz de bloques de TIA V19 es un `PlcBlockSystemGroup` incompatible con la API de Openness.

### Eliminaciones

- Ninguna.

## [0.0.1] — 2026-12-20

- Novedad: se añade un wizard Inno Setup para instalar un lanzador de bandeja iniciado manualmente, con selección de TIA V18–V21, logs, copia de credenciales de conexión y cierre limitado al proceso MCP iniciado.
- Seguridad: el wizard comprueba .NET Framework 4.8 y ofrece la página oficial si falta; la configuración LAN requiere confirmación, reserva HTTP.sys para la cuenta elevada y crea una regla TCP limitada a Domain/Private y LocalSubnet. Advierte que HTTP no cifra datos, que el cambio global del Firewall puede afectar otros servicios y que esos valores no se revierten al desinstalar.
- Novedad: el workflow prepara `TiaMcp-Setup-0.0.1.exe` y adjunta los binarios de las etiquetas a GitHub Releases; los artefactos de Actions son temporales y no se usan como descarga permanente.
- Seguridad: `Workstation.UaClient.dll` no se incluye en el instalador; el instalador descarga el paquete NuGet oficial, comprueba su SHA-256 y conserva el aviso MIT junto a la instalación.
- Seguridad: el empaquetado elimina del runtime distribuido los símbolos `.pdb` y los logs de inicio locales, que pueden revelar rutas del equipo de compilación.
- Documentación: los README separan el nuevo wizard del instalador PowerShell heredado, que conserva su tarea al iniciar sesión.
- Cambio: se renombraron a nombres en inglés los directorios y archivos que aún tenían nombres en chino; se actualizaron sus referencias en scripts, manifiestos, plantillas, documentación e índice.
- Novedad: el instalador de Windows prepara también el endpoint MCP TCP autenticado para agentes remotos, además del registro local por `stdio`; almacena el token fuera del paquete y configura el arranque en el inicio de sesión.
- Seguridad: la regla de firewall del endpoint remoto se limita a Domain/Private y a la subred local; el instalador no habilita el firewall ni abre el perfil público.
- Documentación: se describe la configuración manual de agentes remotos con `Authorization: Bearer <token>` y se advierte que HTTP debe permanecer en una LAN de confianza o VPN.
- Novedad: `TiaMcpServer.V19.csproj` específico para TIA Portal V19, con el paquete Openness NuGet `19.0.1725520202`.
- Novedad: el lanzador, el enrutamiento de versiones y las pruebas parametrizadas admiten `bin-v19`.
- Cambio: la compilación V19 oculta la importación de documentos SIMATIC SD y la API de objetos de asignación de Version Control para V20+; V19 conserva las vías XML y SCL externo.
- Runtime: V19 se reconstruyó desde las fuentes 0.0.1 en el host Windows con TIA V19. V18, V20 y V21 conservan los motores del repositorio original (versiones de ensamblado 2.5.3.0, 2.5.3.0 y 2.3.0.0); sus hashes de origen y empaquetado están registrados en `manifest/package-manifest.json`.
- Validación: compilación correcta en un equipo Windows con V19, pruebas administradas de V19 `20/20`, suite sin conexión `228/228` y handshake MCP/tools/list con `227` herramientas.
- Corrección: `EnsureClassicHmiConnection` ya no trata `ConnectionComposition.Create` como única ruta; acepta `importPath` y usa la importación pública de conexiones XML (`Connections.Import(..., Override)`), que sí está documentada por Openness para HMI Classic.
- Corrección: `GoOnline` conserva el intento normal y reintenta las rutas PG/PC configuradas en `ConnectionConfiguration` —interfaces, direcciones de subred y puertas de enlace— cuando la ruta predeterminada devuelve `NotReachable`; no modifica el proyecto ni descarga.
- Documentación: el primer `GoOnline` requiere aceptar en TIA Portal la confirmación de conexión **de confianza**; Openness no puede omitirla.
- Novedad: `OpenProject` acepta una carpeta con un único archivo `.apXX` o `.alsXX` y rechaza carpetas sin proyecto o ambiguas con un diagnóstico claro.
- Limitación documentada: la CPU S7-1200 V4.5 probada no expone mediante Openness el ajuste «Permit access with PUT/GET communication»; el cambio debe hacerse en TIA y descargarse manualmente.
- Limitación conocida: al iniciar TIA Portal mediante una sesión SSH no interactiva, Openness informa `not executed in user interactive mode`; es necesaria una prueba básica de conexión a un proyecto real en una sesión interactiva de Windows.
- Seguridad: se sustituyeron identificadores e IP de una red de PLC de prueba por ejemplos sintéticos y se eliminó una ruta local con nombre de usuario.

## [2.6.3] — 2026-10-29

- Novedad: varias instancias de TIA de la misma versión pueden conectarse cada una a un motor; las instancias precalentadas y los conectores ya no son mutuamente excluyentes. Sigue rechazándose el acceso simultáneo a la misma instancia.
- Novedad: límites de escritura de exportaciones: se rechaza la escritura en directorios del sistema, de programas y de instalación de TIA.

## [2.6.2] — 2026-10-28

- Novedad: modificar programas requiere una ventana; las herramientas de escritura rechazan las instancias sin ventana e indican cómo cambiar de instancia.

## [2.6.1] — 2026-10-28

- Novedad: la exportación informa de los resultados en disco (número de archivos, archivos vacíos, archivos no analizables y bytes); el resultado determina si la operación tuvo éxito.
- Novedad: tres flujos de trabajo: revisión del proyecto, revisión de exportaciones y modificación de bloques.
- Cambio: las reglas de revisión de convenciones de nombres están desactivadas por defecto y se habilitan cuando se necesitan.

## [2.6.0] — 2026-10-28

- Novedad: revisión de bloques huérfanos (sin llamadores) y declaración de cobertura del grafo de llamadas.

## [2.5.9] — 2026-10-28

- Novedad: cotejo de las fuentes de datos de revisión, con aviso si el esqueleto y la jerarquía no coinciden.
- Novedad: reglas de revisión a nivel de bloque: sin compilar, protección know-how, grupos vacíos y distribución de lenguajes.
- Corrección: falsos positivos en la comprobación de nombres de bloques OB del sistema.

## [2.5.8] — 2026-10-28

- Corrección: la ruta del software no se podía resolver cuando el nombre del dispositivo contenía "/".
- Corrección: tres descripciones de parámetros que no coincidían con el comportamiento real: el destino de exportación es un directorio, la ruta del software es obligatoria para crear bloques y el parámetro JSON es una cadena.

## [2.5.7] — 2026-10-28

- Novedad: un único conector selecciona automáticamente el motor según la versión del proyecto (V18 / V20).
- Novedad: se rechazan explícitamente los proyectos de una versión superior a la del motor, con una explicación.
- Corrección: se cerraba el proyecto del usuario al que se había conectado antes de abrir otro proyecto.

## [2.5.6] — 2026-10-28

- Cambio: al desconectar, se cierran las instancias sin ventana; las instancias con ventana quedan para que las cierre el usuario.
- Cambio: antes de cambiar de versión se guarda y cierra el proyecto; si falla el guardado, se interrumpe la operación.

## [2.5.5] — 2026-10-28

- Novedad: la detección de versiones examina todas las unidades fijas y se basa en lo encontrado en disco, sin suposiciones ni selección de una versión inferior; informa explícitamente de las versiones no admitidas.
- Cambio: se eliminaron las rutas codificadas en el lanzador.

## [2.5.4] — 2026-10-27

- Corrección: leer 0 bloques ya no se informa como operación correcta.
- Corrección: no se cierra el proyecto del usuario al que se había conectado.


## [2.5.3] — 2026-10-22

> Cambios de código, entrada de instalación y documentación. El conjunto de herramientas no cambia (232 / V18 204).
> Puntos principales: un fallo al mover ya no pierde objetos, la descarga no cancela pruebas del usuario sin autorización y la comprobación de preparación ya no informa falsamente de éxito.

### Novedades
- **La instalación de una línea pasa a usar el paquete completo, sin depender de `raw.githubusercontent.com`**: en una prueba **sin proxy**,
  `raw` agotó el tiempo de espera (WinError 10053), mientras que `codeload` / `api.github.com` / `github.com` eran accesibles.
  La fórmula anterior descargaba el script desde raw en el primer paso y **fallaba directamente** en esa red. Ahora se recomienda:
  descargar el ZIP desde `codeload` → `Expand-Archive` → ejecutar `install-mcp.ps1` del paquete, sin acceder a raw ni usar `iex`.
  La versión sigue indicándola el usuario (`-TiaMajorVersion 20`) o se elige interactivamente, sin preselección.
- **`bootstrap.ps1 -Check` (comprobación de solo lectura previa a la instalación)**: informa de la versión de PowerShell, .NET Framework 4.8,
  la política de ejecución, la versión de TIA, el espacio libre, **cuáles de los cuatro canales de descarga funcionan y cuánto tardan**, y las configuraciones de cliente que se modificarán; además ofrece una conclusión.
  Convierte las precauciones previas a la instalación en comprobaciones ejecutables.
- **La documentación de instalación añade información previa a la instalación**: tabla de requisitos (sistema / TIA+Openness / .NET / disco / red / permisos de administrador),
  **archivos que se modificarán**, **procedimiento de reversión** e **instalación sin conexión**, transportando el ZIP en una memoria USB.
- **`bootstrap.ps1` (entrada de instalación de una línea)**: permite instalar copiando un único comando. Un uso típico consiste en enviar esta línea completa:
  `powershell -NoProfile -ExecutionPolicy Bypass -Command "Invoke-WebRequest -UseBasicParsing '<raw url>/bootstrap.ps1' -OutFile .\tia-bootstrap.ps1; & .\tia-bootstrap.ps1"`
  - **Sin versión**: solo detecta y enumera las instalaciones locales de TIA e imprime el siguiente comando con la versión cumplimentada; **no elige por el usuario**.
  - **Con `-Version 20`** / **`-FollowOpenTia`**: descarga el paquete a `%USERPROFILE%\tia-mcp` y llama a `install-mcp.ps1`, transmitiendo `-Lite/-DryRun/-Direct`.
  - No se usa `irm | iex` deliberadamente: algunas políticas de seguridad lo bloquean y no permite pasar parámetros; esta alternativa usa `Invoke-WebRequest` + `&`, admite parámetros y se puede verificar.
- **`AGENTS.md` (entrada para asumir el proyecto)**: punto de entrada único al cambiar de ordenador, agente o responsable. Incluye cuatro pasos iniciales (instalación → doctor → cuatro comprobaciones → suite sin conexión),
  orden de lectura, **seis reglas obligatorias** (no cerrar el TIA del usuario, no transferir RCW entre hilos, auditar las versiones antes de enviar, sincronizar tres fuentes al cambiar herramientas, pedir la contraseña de bloques cifrados y no usar git push),
  mapa de directorios, **obligaciones al añadir contenido**, entradas para tareas habituales y lista de traspaso entre equipos.
- **`docs/INDEX.md` + `docs/index.json` (índice de contenido generado automáticamente)**: reúne documentos, scripts, manifiestos, archivos de compilación y entradas por lotes
  en un catálogo consultable con **finalidad, momento de uso y entorno necesario** (`none` / `python` / `dotnet` / `tia`).
  `scripts/Generate-DocIndex.py` lo genera a partir de las descripciones de los archivos (front-matter en `.md` y marcador `# SUMMARY:` en scripts); **no se edita a mano**.
- **`scripts/Generate-DocIndex.py`**: generador con `--check`. Nueva tarea de **CI `content-index`**, que falla si el índice está desactualizado.
  El motivo es práctico: **un índice que puede divergir de los archivos equivale a no tener índice**; un catálogo aparentemente correcto pero incorrecto es peor que ninguno.
- **`docs/lessons-and-shortcuts.md` (problemas y atajos, edición completa v2)**: reúne las experiencias de 33 registros, 7 documentos temáticos y 9 paquetes de habilidades
  en un documento consultable organizado por **síntoma / causa raíz / solución correcta / evidencia**. Sus 15 capítulos incluyen:
  dos incidentes de **cierre del TIA del usuario** y reglas de decisión; identificación incorrecta del tipo RCW (`GetType()` devuelve `System.__ComObject`,
  no existe un tipo `Siemens.Engineering.Portal`); **límites de TIA/Openness** (prohibición de modificar en línea, `OpenProject` solo admite `.apXX`,
  `ExportAsDocuments` falla para SCL, prohibición de cambiar números de bloque en proyectos con numeración automática, intervalo `1;123-32767`, lista permitida de Acx/Startdrive);
  consultas de relaciones (`callers` en lugar de depth, ruta de grupo en nombres de bloques y grupos no capturantes en expresiones regulares); **problemas del entorno de compilación** (`MSB3027`, `CS0111`/`CS0579`,
  `BaseIntermediateOutputPath` sin efecto, `dotnet` que pierde espacios y telemetría `AccessViolation`); codificación y BOM;
  **siete dificultades de PS 5.1** (ternario / `<-` / comillas escapadas / asignación indexada de `Properties` / `.Value` del envoltorio / TLS / chcp); Git Bash y heredoc;
  envíos (conector de solo lectura, token que no es JSON, puerto proxy, dos causas de 404, `sha` 409, alternativa `Contents API`, semántica de fusión de `base_tree`,
  auditoría de versiones, cancelación por HEAD y fallos en envíos divididos); diseño de herramientas (sin sobrescritura silenciosa, valores predeterminados peligrosos, almacenamiento de respuestas grandes, coherencia de las etiquetas de riesgo,
  `McpPrompts` no es una herramienta y ausencia del host en la lista); harness de verificación real; **nueve lecciones de comportamiento**; dos tipos de cifrado DLP y alternativas;
  know-how y contraseñas; lista de comandos abreviados; métodos de cobertura y revisión; y **seis asuntos pendientes**.
- **`install-mcp.ps1`**: instalador de un solo archivo. Detecta las instalaciones locales de TIA (**solo ≥V18**, con aviso explícito de que V16/V17 no son compatibles) → localiza el motor y el lanzador →
  escribe la configuración de los clientes instalados (**WorkBuddy** / Claude Desktop / Claude Code / Cursor / VS Code) → ejecuta la comprobación `doctor`.
  Es idempotente, crea una copia `*.bak` antes de modificar y no toca otras entradas MCP ni estructuras anidadas del mismo archivo; escribe **sin BOM**, que provocaría errores del analizador JSON.
  Opciones: `-Client / -Lite / -DryRun / -Remove / -Direct / -TiaMajorVersion / -Source / -ConfigPath / -SkipDoctor`.
- **`configure-mcp-v18.bat`**: añade la entrada de configuración directa para V18 que faltaba; ya existían las de V21 / V20.
- **Documentación de instalación**: instrucción de una frase que se podía copiar íntegramente para el agente de otra persona, versión completa, desinstalación, ubicaciones de configuración y problemas habituales.
- **`tools/tiaportal-mcp/push_repo.py`**: herramienta de envío incluida en el repositorio (`--plan` / `--push`). Antes esta capacidad residía en dos scripts **solo presentes en el equipo local**,
  por lo que no se podía enviar desde otro equipo. Se conservan dos reglas de seguridad: **solo enviar archivos existentes en remoto y archivos nuevos indicados explícitamente con `--add`** (el árbol local puede ser un subconjunto del remoto
  y enviarlo entero podría revertir contenido silenciosamente), y **nunca eliminar automáticamente archivos remotos**.
- **`docs/user-directives.md` (instrucciones expresas del usuario y restricciones obligatorias)**: reúne los requisitos dispersos en los registros: verificación de entrega (comprobar independientemente las afirmaciones,
  declarar con honestidad la profundidad de verificación y hacer coincidir el resumen con el disco); seguridad (no cerrar el TIA del usuario, no divulgar claves, conexiones autorizadas de solo lectura y pedir contraseñas de bloques cifrados);
  proceso (planificar antes de ejecutar, detenerse tras tres intentos fallidos y no requerir recordatorios repetidos); estilo (sin tono artificial, lenguaje formal, sin detalles triviales ni mención de herramientas de IA);
  almacenamiento (prioridad a la nube y restricciones de Baidu Netdisk); y reglas del repositorio (mantener CHANGELOG, sincronizar tres fuentes al cambiar herramientas, una configuración para varias versiones y facilitar la localización al cambiar de equipo).
  Incluye **diez comprobaciones previas a la entrega** y un **registro de incumplimientos**. `AGENTS.md` lo sitúa como segunda lectura obligatoria.
- **Referencias de entrada para distintos agentes**: `CLAUDE.md`, `llms.txt`, `.cursorrules`, `.cursor/rules/tia-mcp.mdc` y
  `.github/copilot-instructions.md`. Cada cliente usa convenciones de lectura automática distintas; estos archivos permiten que el siguiente agente encuentre la entrada sin instrucciones adicionales.
  Solo apuntan a `AGENTS.md`, sin duplicar el contenido para evitar divergencias. `llms.txt` también indica el proyecto, el orden inicial y lo que no debe tocarse según la convención llmstxt.
  Están incluidos en el índice de contenido (55 entradas, `kind=entry`).

### Correcciones
- **`SetWatchTableModifyValue` informaba de que se había establecido el valor aunque no se pudiera escribir**: `Address` y `ModifyValue` usaban `TrySetProperty`
  (devuelve bool), mientras que `ModifyTrigger` usaba `SetEnumPropertyByName` (antes devolvía void y `catch {}` ocultaba todo).
  Se ignoraban los tres resultados. Ahora `SetEnumPropertyByName` devuelve bool y se comprueba cada resultado; si alguno falla, se lanza una excepción
  que identifica el campo y los valores válidos de trigger.
- **`ImportBlocksFromDirectory` registraba un resultado vacío como correcto**: si `Import` devolvía null o vacío porque `overwrite=false` rechazaba la importación
  o el XML no contenía bloques, antes se incluía el nombre del archivo en `imported`. Ahora se registra en `Failed` y se distinguen
  el rechazo de TIA por overwrite=false y la ausencia de bloques en el XML.
- Se corrigió un comentario obsoleto de `ImportBlocksFromDirectory` que afirmaba que se seguía usando la semántica Override, aunque ya se usaba `ImportOptions.None`.

- 🔴 **El alcance de recuperación era demasiado estrecho y cualquier excepción posterior al borrado podía perder el bloque**, según una prueba real de inyección de fallos: `block.Delete()` estaba **fuera**
  del `try` de recuperación. Si fallaba la importación se recuperaba el bloque, pero otras excepciones entre el borrado y la importación, como errores de reflexión,
  escapaban; el bloque ya se había borrado y `finally` eliminaba la exportación temporal. Ahora `Delete` y la importación comparten el mismo `try`:
  **si se ejecutó el borrado, cualquier excepción posterior activa la recuperación**.
- 🔴 **El envoltorio STA perdía el mensaje de la excepción interna**: `StaExecutor` solo conservaba `ex.GetType().FullName`, por lo que únicamente se veía
  una excepción genérica de Openness, sin identificar la operación fallida ni el mensaje interno. Ahora incluye tipo, mensaje y un nivel de excepción interna.
  Esta corrección permitió identificar que la exportación fallaba por bloques inconsistentes (`Inconsistent blocks ... cannot be exported`).
- **Nuevo interruptor de inyección de fallos, solo para pruebas**: con la variable de entorno `TIA_MCP_FAULT_MOVE_IMPORT=1`, se lanza una excepción después del borrado y antes de la importación
  para verificar la recuperación. No debe establecerse en producción.

### Prueba real (E://临时文件//项目1.ap20, motor V20 real, FB generado desde una fuente externa → compilación → fallo inyectado al mover)
- Tras compilar y mover con un fallo inyectado, se devuelve `Moving 'FB_MoveMe' to '02_Obj' failed; the block was put back into its original group.`
- La ruta resuelta en la limpieza posterior es `程序块/FB_MoveMe` ⇒ **el bloque volvió a su grupo original y no se perdió**.
- Comprobación contraria: un bloque sin compilar falla en la fase de exportación (`Inconsistent blocks ... cannot be exported`) y nunca llega a eliminarse, por lo que también está a salvo.

- 🔴 **Un fallo al mover bloques, tipos o pantallas podía perder el objeto** (detectado al comparar con upstream 2.7.4): `MoveBlockToGroup` / `MoveBlocksToGroup` /
  y los movimientos de tipos y pantallas siguen el ciclo «exportar → borrar → importar» porque Openness no permite cambiar el elemento padre; `finally`
  **eliminaba el directorio temporal con la única exportación**. Si fallaba la importación, tanto el objeto como la copia se perdían **permanentemente**.
  Ahora `RunBlockMoveRoundTrip` unifica el proceso: si falla la importación, **primero restaura el grupo original**; si no puede hacerlo, **conserva la exportación** e incluye en el error la ruta de recuperación
  y la sugerencia `ImportBlock(filePath=...)`. Los cuatro casos de tipos y pantallas también conservan la exportación al fallar, indicando
  `(export kept: …)` en el texto devuelto.
- 🔴 **`IsConsistent` de `CheckDownloadReadiness` estaba fijado en `true`**: incluso un proyecto sin compilar se consideraba preparado para descargar
  y solo fallaba durante la descarga. Ahora se lee `IsConsistent` bloque por bloque, recorriendo todos los grupos, y se enumeran hasta 8 bloques sin compilar en `Issues`.
- **`DownloadToPlc` ya no cancela por defecto las pruebas o sesiones de depuración activas del usuario**: antes respondía `AcceptAll` a `ActiveTestCanBeAborted` /
  `ActiveTestCanPreventDownload`, **cancelando las pruebas y funciones de depuración en ejecución** durante la carga.
  Se añade `abortActiveTests` (**false por defecto**), que debe activarse explícitamente para cancelar; de lo contrario se responde `RejectAll`.
  Si una prueba activa bloquea la descarga, esta falla explícitamente en vez de detenerla silenciosamente.
- 🔴 **La instalación desde el repositorio o ZIP no encontraba el motor**: `bin-v18`/`bin-v20` **no se incluyen en el repositorio** por las reglas de envío,
  que solo contiene `runtime/v18|v20|v21/TiaMcpServer.exe`. Sin embargo, `Find-Engine` de `install-mcp.ps1` solo reconocía
  `tools/.../bin-vXX/...`, por lo que la configuración quedaba escrita sin un motor disponible. Ahora reconoce ambas ubicaciones: primero bin-vXX y después runtime/vXX.
- 🔴 **El lanzador también reconocía solo `bin-vXX`**, apuntando a una ruta inexistente en el repositorio. Se añade `runtime/vXX` como alternativa;
  si no se encuentra ninguna, muestra **ambas rutas buscadas** y termina con código 3 en lugar de fallar silenciosamente.
- 🔴 **El lanzador no leía `TIA_MCP_PORTAL_LOCATION`**: el instalador escribía esa variable en la configuración, pero el lanzador solo usaba las rutas fijas
  `C:\...\Portal V18` / `D:\...\Portal V20`, inyectando un PATH incorrecto en equipos con otra unidad. Ahora tiene prioridad la variable explícita.
- **Alternativas de descarga en `bootstrap.ps1`**: `github.com/archive/...` no era accesible desde este equipo, algo frecuente en redes corporativas o locales.
  Ahora se prueban sucesivamente `codeload.github.com` → `api.github.com/zipball` → `github.com/archive`, con compatibilidad con `HTTPS_PROXY`;
  si ninguna funciona, se ofrecen instrucciones para descargar manualmente en lugar de mostrar solo un error de conexión al servidor remoto.
- 🔴 **El instalador ya no preselecciona la versión por el usuario**: antes elegía automáticamente la versión más alta detectada y después se añadió la fijación automática cuando solo había una.
  Ahora sigue **detección → confirmación del resultado por el usuario → elección de versión**;
  **en ejecución no interactiva sin versión se produce un error y se enumeran las opciones, sin adivinar** (`-TiaMajorVersion 18|20|21` o `-FollowOpenTia`).
  `-Remove` (desinstalación) no requiere elegir versión.
- **Nuevo `switch-version.ps1`**: permite cambiar de versión después de instalar. Enumera las versiones instaladas y los modos actuales de cada cliente
  para que el usuario elija; **solo cambia `env.TIA_MCP_VERSION`**, conserva comandos, parámetros, otras entradas MCP y claves superiores, y crea una copia `*.bak` antes de modificar.
  Admite `-Show` (consulta), `-TiaMajorVersion N`, `-FollowOpenTia` y `-ConfigPath` (personalización o pruebas).
- 🔴 **En un equipo con una sola versión no se podía iniciar tras instalar**: el orden de detección del lanzador es «env → TIA en ejecución → **V18 como alternativa**»,
  y esa alternativa estaba fijada en V18. Si solo estaba instalado V20 y TIA no estaba abierto al iniciar, se intentaba cargar `bin-v18`, pero no existía el directorio PublicAPI de V18,
  con un error poco intuitivo. **La solución anterior de fijar automáticamente una sola versión fue sustituida por la elección del usuario**:
  ahora decide el usuario; si elige seguir el TIA abierto y solo hay una versión instalada, el script advierte del riesgo de la alternativa.
- **Requisitos previos añadidos a `AGENTS.md`**: los pasos 1–2 solo requieren TIA + PowerShell; **solo los pasos 3–4, comprobaciones y suite sin conexión, requieren .NET SDK y Python**.
  Su ausencia en un equipo nuevo no significa que el repositorio esté dañado. También se añadió cómo resolver la ausencia de TIA Portal (`setx TiaPortalLocation`).
- **Falso positivo de `content-index` en CI**: el checkout del runner Windows podía usar CRLF y el generador escribía LF; la comparación carácter a carácter confundía la diferencia de saltos
  con contenido desactualizado (PASS local, FAIL en CI, mismos 49 archivos). Ahora **se normalizan los saltos antes de comparar**, para detectar cambios de contenido y no de formato.
- **`push_repo.py` excluía su propio archivo**: la regla `^push_.*\.py$` pretendía excluir scripts antiguos de envío de un solo uso, pero también coincidía con la herramienta,
  que se clasificaba como exclusiva del remoto y casi se trató como eliminada. Se añadió la excepción prioritaria `ALWAYS_INCLUDE`.
- **Corrección de la conclusión sobre DLP**: antes se documentó que los scripts cifrados según su contenido no se podían usar ni eliminar; se comprobó que **se cifran en disco y los procesos autorizados los descifran transparentemente**.
  `python _full_diff.py` se ejecuta y devuelve 0/0/0; solo la cadena de compilación los rechaza (`CS2015`). **Hay que comprobar la ejecución con el proceso de destino, no basarse en la cabecera de bytes.**
- **Registro incorrecto de `Validate-Bundle.ps1`**: las notes de `package-manifest` afirmaban que se había eliminado el 2026-09-28, pero **el script seguía existiendo**
  tanto localmente como en remoto (5198 B); ese día solo se **retiró de CI** porque necesita artefactos compilados. Se restauró `offlineValidationScript` para que apunte a él y se corrigió la explicación.


### Cambios
- 🔴 **La instalación usa el lanzador por defecto en lugar de fijar el exe de una versión**. `tia_mcp_launcher.bat` lee `env.TIA_MCP_VERSION` para elegir la compilación
  o la detecta automáticamente si no se establece, permitiendo **cambiar de versión de TIA con una sola configuración**. Antes, una configuración conectada directamente al exe de `bin-vXX` debía modificarse para cambiar de versión.
  Para fijar una versión sigue disponible `-Direct`, que evita los aproximadamente 1,3 segundos de detección del lanzador.
- **Cuando no se fija una versión tampoco se escribe `TIA_MCP_PORTAL_LOCATION`**, pues eso volvería a fijar en la configuración el resultado de la detección y contradiría su propósito.

### Explicación: por qué los binarios deben separarse por versión
El código fuente y el conjunto de herramientas son compatibles (**204 herramientas funcionan tanto en V18 como en V20**), pero los binarios no son intercambiables:
① Vinculación de ensamblados .NET con nombre seguro: cada compilación referencia `Siemens.Engineering.dll` del directorio de su versión; como las versiones de los ensamblados difieren,
el inicio con otra versión falla al no encontrar un ensamblado compatible. ② El ensamblado V18 no contiene `Siemens.Engineering.HmiUnified`,
por lo que las 23 herramientas Unified HMI y las 5 VCI se excluyen **en tiempo de compilación** mediante `#if !TIA_V18`.
Así pues, distinguir versiones se refiere a los artefactos compilados, no a una elección funcional.

---

## [2.5.0] — 2026-10-09 (**versión final**)

### Novedades
- **`FindTools`** (L0, Meta): busca en **todas** las herramientas por términos de capacidad y devuelve el nombre exacto, la firma de parámetros y la **clasificación de riesgo**
  (`read-only` / `reads the project, writes a file` / `writes or overwrites engineering data` /
  `RISK changes CPU, deletes data or closes project - call by name`). **La lista de herramientas anunciada externamente no cambia**; es una ampliación.
- **Tabla de clasificación de riesgos `ToolSafety`** (adaptada de la versión upstream 53731356, con los nombres realmente registrados en este repositorio):
  15 herramientas de alto riesgo se marcan como `DirectOnly` (operar sobre una CPU en ejecución, eliminar datos de ingeniería o cerrar o sustituir un proyecto exige llamarlas por su nombre para que el usuario lo vea).
- **`TempArtifactSweeper`**: al iniciar, limpia los artefactos de `%TEMP%` creados por este servidor con sufijo único y más de 24 horas de antigüedad
  (exportaciones de bloques, lecturas de interfaz y copias anteriores a la sobrescritura, incluidas las copias de bloques protegidos por know-how). No toca directorios de nombre fijo ni archivos de otros procesos.
- **Suite sin conexión de 219 → 228**: se añaden `ToolSafetyTests` (38 pruebas positivas y negativas) y `TempArtifactSweeperTests` (9 casos límite).
- **Comprobación reforzada**: dead-tool-reference comprueba ahora que cada nombre de `ToolSafety.DirectOnly` esté realmente registrado,
  evitando fallos silenciosos tras un cambio de nombre. Se verificó con una prueba negativa: falló con un nombre falso y pasó tras restaurarlo. **Una comprobación que nunca falla equivale a no tenerla.**

### Cambios
- 🔴 **El puente de reflexión ya no permite acceder a Portal / proyecto**: se rechazan todas las llamadas de `InvokeObject` / `InvokeService` a métodos de `TiaPortal` o `Project`;
  el error remite a `CloseProject` / `Disconnect` / `SaveProject` / `OpenProject`.
  Anteriormente, `InvokeObject(portal, Dispose, allowWrite=true)` **devolvió OK y cerró el proyecto abierto durante una prueba real**,
  por una vía del mismo tipo que el incidente del 2026-09-24. En la nueva prueba real se rechazaron `portal.Dispose` / `portal.Quit` / `project.Close` / `project.Save`,
  sin afectar al portal ni al proyecto. La decisión se basa en la **ruta de direccionamiento** (`resultKind`), no en el tipo de instancia: todos son RCW de COM CoClass;
  `GetType()` devuelve `System.__ComObject` y se comprobó que ni `instance is TiaPortal` ni `as Project` se cumplen.
- 🔴 **Ocho valores predeterminados peligrosos pasan a ser seguros cuando se omiten**: `overwrite` (`ImportBlocksFromDirectory`, `ImportHmiScreensFromDirectory`,
  `ImportHmiTagTablesFromDirectory`, `ImportTechnologyObjectsFromDirectory`, `ImportPlcTagTablesFromDirectory`),
  `autoCreateGroup` (`MoveBlockToGroup` / `MoveBlocksToGroup`) y `autoCreate` (`AutoClassifyBlocks`) pasan a `false` por defecto.
  **`saveBeforeClose=true` de `CloseProject` / `Disconnect` se mantiene deliberadamente**, porque ya es la opción segura y cambiarlo a false perdería los cambios sin guardar.
  Las llamadas internas, como `PlcBuildAndImport`, ya pasan `overwrite: true` explícitamente, por lo que no se ven afectadas.
  ⚠️ **Clientes existentes**: los flujos que dependían de sobrescribir al omitir el parámetro deben añadir `overwrite=true` explícitamente.
- Total de herramientas **231 → 232** (L0 6 → 7 / L1 57 / L2 168); compilación V18 **203 → 204**.

### Correcciones
- 🔴 **`WritePlcSclSourceFile` sobrescribía silenciosamente archivos fuente modificados a mano**: si el destino existe y difiere, se informa del error y se exige `overwrite=true` explícito;
  si el contenido coincide, la operación sigue siendo idempotente. Antes, el SCL regenerado sobrescribía sin aviso un archivo del mismo nombre modificado manualmente.
- **Falso éxito de la comprobación previa a la descarga**: `AlarmTextLibrariesDownload` / `UserManagementDownload` (que debían ser opciones) y
  `DownloadCertificate` (solo un aviso) se establecían conjuntamente en `Checked`, aunque esos tipos no tienen dicha propiedad.
  La llamada fallaba silenciosamente y la comprobación informaba de éxito. Ahora solo se establece `CheckBeforeDownload` en Checked; los otros tres **quedan explícitamente sin respuesta y se registran**.
- **`DownloadConfigSetChecked` / `DownloadConfigSetSelection` ya no ocultan excepciones**: devuelven bool y registran
  qué aviso no se pudo responder y por qué (propiedad ausente, valor no enumerado o excepción al aplicar).
- **`HttpMcpServer` usa `AddHeader` para `WWW-Authenticate`**: esta cabecera de respuesta está restringida en .NET Framework;
  asignarla mediante el indexador lanzaba una excepción e interrumpía el controlador, de modo que un cliente con una clave incorrecta veía **la conexión restablecida** en lugar de 401.
- **Lista permitida de `Origin` en el puente HTTP**: un navegador puede enviar un POST entre sitios con `text/plain` sin comprobación previa CORS, pero incluye Origin;
  el endpoint permite **descargar al PLC y eliminar bloques**. Se añade `HttpSecurity.IsAllowedOrigin` (adaptado de upstream 53731356).
- **`ImportBlocksFromDirectory(overwrite=false)` usa ahora `ImportOptions.None`**: antes solo se comprobaban el grupo actual y el nombre del archivo,
  aunque el nombre del bloque en XML podía ser distinto y el bloque podía estar en otro grupo; ahora TIA rechaza la sustitución.
- `InvokeService` admite parámetros `SecureString` (la familia `Protected` requiere contraseña) y permite controlar los métodos de escritura mediante `allowWrite`.

### Eliminaciones
- Ninguna.

### Total de herramientas
- **232** (L0 7 / L1 57 / L2 168); compilación V18 **204** (28 ocultas: 23 Unified HMI + 5 VCI).

### Validación
Compilaciones V18/V20 con 0 errores; suite sin conexión con **228 pruebas satisfactorias / 0 fallidas**; las tres comprobaciones y la sincronización de manifiestos y matriz pasaron correctamente.
Los cuatro grupos A/B/C/D se verificaron en una **instancia aislada en un equipo real**: protección del puente de reflexión, protección contra sobrescritura y cambios de valores predeterminados, con más de 30 aserciones satisfactorias.

---

## [2.4.0] — 2026-09-28 (**versión final**)

### Novedades
- **Cinco herramientas de control de versiones VCI** (**V20+**, ocultas en la compilación V18 mediante `#if !TIA_V18`):
  `GetVersionControlWorkspaces` / `CreateVersionControlWorkspace` / `GetVersionControlStatus` /
  `SyncVersionControlWorkspace` / `ConnectProjectToWorkspace`
  — convierten el proyecto TIA en un árbol de texto que Git puede comparar y registrar; la asignación y sincronización automáticas del proyecto completo usan **dryRun por defecto**.
- **`CompileAndDiagnoseHmi`** (V20+): compilación y diagnóstico del software HMI.
  La resolución del servicio de compilación de `CompileSoftware` también se unifica en `ResolveCompileService` (mismo origen para PLC / HMI; HMI recorre la jerarquía desde su propio dispositivo).

### Cambios
- 🔴 **Protecciones para las operaciones de escritura de accionamientos**: `AddDriveComponent` / `SetDriveParameter` usan ahora **`dryRun` igual a `true` por defecto**
  — **sin `dryRun=false` explícito solo se previsualiza, sin escribir**; los clientes existentes deben tenerlo en cuenta.
  Tras la inserción real, `AddDriveComponent` **verifica mediante lectura por ruta** y **no informa falsamente de éxito** si falla.
- 🔴 **`Connect` / `GetState` informan explícitamente del modo de conexión**: distinguen entre
  `attached (project X)` y **`started a NEW EMPTY instance` —el proyecto abierto no se ha vinculado—**, e incluyen una lista de comprobación;
  se añaden `connectMode` / `attached` / `project` / `attachTimeoutMs` a meta.
  (Antes ambos resultados devolvían únicamente `Connected to TIA-Portal`, lo que impedía verificar por qué las herramientas no veían el proyecto abierto).
- **Tiempo de espera de attach configurable**: de 30 s codificados a **120 s por defecto**, modificables mediante la variable de entorno `TIA_MCP_ATTACH_TIMEOUT_MS`
  (los valores inferiores a 5 s se ignoran como posibles errores tipográficos).
- **Generalización de las herramientas**:
  - El vocabulario semántico se externaliza en `SemanticLexicon`: por defecto solo contiene términos **neutros y aplicables a varios sectores**; los términos sectoriales se añaden mediante las variables de entorno
    `TIA_MCP_SEMANTIC_MOTION_EXTRA` / `TIA_MCP_SEMANTIC_PID_EXTRA`, sin modificar el código.
  - La tabla determinista de alias de plantillas HMI se externaliza: `TIA_MCP_HMI_TEMPLATE_ALIASES` apunta a un JSON; **por defecto la tabla está vacía** y se recurre a la puntuación.
  - Se eliminan del código y de la documentación los ejemplos sectoriales restantes, como las grúas.

### Correcciones
- 🔴 **`S7ResScanner` fallaba silenciosamente en V20**: se comprobó que los `.s7res` exportados por V20 son **XML**
  (`<Comment Id="MLC_xxx">` + `<MultiLanguageText Lang="en-US">`); **solo V21 usa YAML**.
  La implementación original solo reconocía YAML y devolvía resultados vacíos para todos los archivos reales, por lo que **la comprobación previa de en-US nunca advertía**. Ahora analiza **ambos formatos** según el contenido
  (primer carácter distinto de espacio `<` → XML); un `<root />` vacío sigue considerándose sin advertencias.
- 🔴 **Faltaban las exclusiones `obj-stage-*` / `bin-stage-*` en `TiaMcpServer.V20.csproj`**: cualquier compilación V20 stage incluía mediante glob su propio
  `AssemblyInfo.cs` generado y producía **CS0579**; se añadieron las exclusiones, como en V18.
- **Integración A2b en cuatro puntos**:
  - `LadTextRenderer` usa `SimaticMlText` para la lectura, corrigiendo la interpretación de `ABS(#a - #b)` como `#a.b`, un símbolo inexistente;
  - el recorrido de pantallas HMI usa `HmiScreenWalk`, por lo que ya se encuentran los grupos de pantallas anidados;
  - `S7ResScanner` se integra en la comprobación previa de en-US de `.s7res` (véase arriba);
  - `PortalFailureClassifier` se integra con `McpHints.Recovery` para distinguir entre el fallo de una llamada y la terminación del proceso TIA con pérdida de todos los cambios sin guardar.
- **Fallo de CI `dead tool references`**: al añadir herramientas no se habían sincronizado `manifest/tools-list.json` y
  `manifest/package-manifest.json` en el cambio de 222→225; se corrigió y se añadió a las reglas de mantenimiento anteriores.
- 🔴 **El recurso alternativo implícito de `Connect` podía abrir una ventana de TIA inesperadamente**: el usuario informó de ventanas que se abrían durante las tareas sin crear un proyecto.
  Cuando fallaba attach se iniciaba una instancia propia y esa rama **conservaba `--with-ui`**, por lo que **cada reconexión podía abrir una ventana TIA vacía**.
  Ahora **el recurso alternativo implícito siempre se ejecuta sin interfaz**; para tener ventana hay que establecer explícitamente `TIA_MCP_AUTOSTART_UI=1`.
  La meta de `Connect` añade `fallbackHeadless` y el mensaje indica `headless (no window)` o `WITH a user interface`;
  `ConnectIsolated` explícito sigue respetando `--with-ui`, que expresa la intención de mostrar una ventana.
- 🔴 **Una instancia nueva cargaba automáticamente el último proyecto utilizado**: el usuario informó de que la conexión automática de Openness apuntaba directamente a un programa de prueba.
  TIA recarga el último proyecto de ese usuario de Windows, por lo que la instancia alternativa podía abrir un proyecto anterior o ajeno,
  operar sobre él sin que nadie lo solicitara **y bloquear su archivo, impidiendo que el usuario lo abriera en su propia instancia TIA**.
  Ahora, después de iniciar la instancia alternativa, **se cierra cualquier proyecto cargado automáticamente, sin guardarlo**; sus nombres se registran en
  `Portal.AutoClosedProjects` y se comunican mediante `meta.autoClosedProjects` de `Connect`.

### Eliminaciones
- Ninguna; no se eliminó ninguna herramienta.

### Limitaciones conocidas (prueba local del 2026-09-25)
- 🔴 **El canal `Attach()` no está disponible en este equipo**: tanto la conexión a una instancia abierta mediante `Connect` como `AttachToOpenProject` **se bloquean siempre**.
  Una prueba comparativa confirmó que `Attach()` **no retorna** antes del tiempo límite tanto con **TIA abierto por el usuario** como con **una instancia limpia recién iniciada**,
  independientemente del estado del proyecto. `TiaPortal.GetProcesses()` sí detecta el proceso, de modo que el bloqueo ocurre en `Attach()`.
  ⇒ **En este equipo debe usarse `ConnectIsolated` + `OpenProject(path)` / `CreateProject`**, dejando que la herramienta cree su propia instancia para abrir el proyecto;
  el proyecto **no debe estar abierto en la interfaz de TIA**, porque el archivo estaría bloqueado.
- Por ello, `Connect` informa ahora en meta de **`attachAttempts`** por proceso: versión omitida, excepción de attach, tiempo agotado o conexión correcta con o sin proyecto;
  esto permite diagnosticar por qué no se ve un proyecto sin recurrir a conjeturas.

### Número de herramientas
| | Referencia 2.3.0 | 2.4.0 |
|---|---|---|
| Total de herramientas | ≈222 | **231** |
| L0 / L1 / L2 | — | **6 / 57 / 168** |

---

## [2.3.0] — 2026-07-04 (referencia de entrega anterior a este archivo)

- Referencia de entrega (≈222 herramientas). El historial detallado de versiones anteriores no figura en este archivo; consúltese el registro del proyecto y el historial de commits del repositorio.
- **Este archivo se mantiene versión por versión desde la 2.4.0.**
