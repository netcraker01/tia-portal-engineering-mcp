---
name: tiaportal-mcp
description: Controla Siemens TIA Portal de extremo a extremo mediante el complemento MCP TiaMcpServer. Úsala cuando el usuario mencione TIA Portal, STEP 7, WinCC, S7-1200/1500, PLC, HMI, SCL, LAD, STL u Openness, o pida crear, modificar, compilar o descargar un proyecto. Para tareas de TIA empieza con `Bootstrap`, que devuelve el estado del entorno y la siguiente herramienta recomendada. No llames a herramientas de este servidor para solicitudes ajenas a TIA Portal.
---

# TIA Portal MCP — Habilidad única

Esta es la habilidad operativa para la automatización de TIA Portal MCP. El
complemento asociado está en `tools/tiaportal-mcp/`. Ofrece aproximadamente
**~201** herramientas MCP (perfil lite: ~43; para conocer el conjunto exacto en ejecución, llame a `tools/list` en el servidor), que cubren
operaciones de proyecto, hardware, PLC, HMI y conexión en línea.

## 0. Empiece siempre aquí (solo para tareas relacionadas con TIA; nunca se conecte de forma proactiva para solicitudes ajenas)

```
1. Llame a Bootstrap                     ← devuelve entorno, estado del proyecto y siguiente paso (solo lectura, NO conecta)
2. Siga RecommendedNextTool              ← p. ej. AttachToOpenProject, GetProjectTree; Connect solo si no hay TIA en ejecución
3. Llame a GetProjectTree                ← resuelva las rutas reales (PLC_1, HMI_RT_1)
4. Ciclo leer-antes-de-escribir          ← inspeccione, cambio mínimo, compile, guarde
```

**Ruta más corta dentro del paquete (si solo se leen archivos incluidos)**  
`README.md` en la raíz (inicio en tres pasos) → `scripts/Validate-Bundle.ps1` (validación sin conexión) → use `cursor-mcp.example.json` para que `command` apunte al `TiaMcpServer.exe` del paquete → consulte el orden de ejecución en `docs/full-project-generation-runbook.md` y `templates/project-blueprints/full_plc_hmi_project.json`.

Nunca adivine rutas ni invente XML de SCL/LAD. Si existe una herramienta para la tarea, úsela;
de lo contrario, inspeccione primero con `DescribeObject`/`DescribeService` y después llame a
`InvokeObject`/`InvokeService`.

## 0.1 Modelos menos capaces / principiantes: solo necesita estas 15 herramientas (ignore las demás por ahora)

Este servidor ofrece ~190 herramientas. **NO necesita la mayoría.** Un modelo pequeño o
no especializado debe elegir **solo** de esta lista y pasar por alto las demás,
salvo que la salida de una de estas herramientas indique expresamente que llame a otra:

| Tarea | Use esta herramienta, no las demás |
|---|---|
| Inicio / comprobar el entorno | `Bootstrap` → siga el `recommendedNextTool` devuelto (no llame a ninguna herramienta para solicitudes ajenas a TIA) |
| Conectar con TIA | Si TIA ya está abierto, la mayoría de las herramientas se adjuntan automáticamente; use `Connect` explícitamente solo si no hay ningún TIA en ejecución; para un proyecto abierto use `AttachToOpenProject` |
| Ver el contenido del proyecto | `GetProjectTree` (obtenga el `softwarePath` real, por ejemplo `PLC_1`); para más detalle use `GetSoftwareTree` / `GetBlocks` |
| **Crear un proyecto completo** | `ScaffoldProject` (PLC+HMI en una llamada, véase §0.5) |
| Añadir lógica PLC / variables / DB / UDT | `PlcBuildAndImport` (primero `dryRun=true`, véanse §6.2/§10) |
| SCL complejo (con FOR/CASE/expresiones) | `ImportPlcExternalSource` → `GenerateBlocksFromExternalSource` (§14) |
| Compilar y verificar | `CompileAndDiagnosePlc` (debe cumplirse `errorCount=0`) |
| Guardar / finalizar | `SaveProject` → `Disconnect` |
| Error de entorno / instalación | **`Doctor`** — diagnóstico completo (instalación de TIA / grupo Openness / estado de conexión), con soluciones para cada punto; `fix=true` (predeterminado) añade automáticamente al usuario al grupo Openness (puede aparecer UAC) |

**Reglas obligatorias (especialmente para modelos menos capaces):** ① Para tareas de TIA, empiece con `Bootstrap` (o `Doctor` si falla la instalación) y siga
`recommendedNextTool`; para solicitudes ajenas a TIA **no llame a ninguna herramienta de este servidor ni vuelva a conectarse**. ② Obtenga las rutas solo de `GetProjectTree`, nunca las invente. ③ Antes de escribir, use
`dryRun=true`. ④ Termine con `CompileAndDiagnosePlc` (0 errores) + `SaveProject`. ⑤ Si duda del
nombre de un parámetro, copie el nombre exacto de esta tabla o de §8; no lo adivine. Para diseño de HMI, véase §12; para reutilizar bibliotecas, §15.

**Tres ayudas integradas para facilitar el uso a modelos menos capaces:**
- **Perfil de herramientas Lite** — al iniciar el servidor, configure `TIA_MCP_PROFILE=lite`; `tools/list`
  expone solo ~42 herramientas básicas L0/L1 (en lugar de las ~200), lo que reduce errores de selección y evita superar
  el límite de 128 herramientas de VS Code. El valor predeterminado sigue siendo full; para todas las herramientas no configure esta variable. Para escribir la configuración del cliente:
  `tia config --lite`. (Comprobación de v2.2.8: full=201 herramientas incluidas L2, lite=43 herramientas sin L2.)
- **Tolerancia en parámetros** — `softwarePath` admite espacios sobrantes y diferencias entre mayúsculas y minúsculas; en proyectos con un solo PLC o una única coincidencia,
  pasar "PLC" también identifica automáticamente `PLC_1`; si no se encuentra, el error **enumera las rutas PLC disponibles**. Algunas herramientas propensas a errores
  aceptan alias (`tableJson`↔`tagTableJson`, `screenJson`↔`designJson`,
  `blockJson`↔`fcBlockJson`, `name`↔`projectName`). Aun así, **prefiera los valores exactos**.
- **Autodiagnóstico y reparación en una llamada** — véase `Doctor` en la tabla anterior.

## 0.5 La ruta más rápida: generar un proyecto completo en UNA llamada (`ScaffoldProject`)

Cuando el usuario pida **crear/generar un proyecto completo** (PLC + HMI, «crear un proyecto de arranque/parada, motor o control»), **no** organice manualmente el procedimiento de 20 pasos. Llame una vez a **`ScaffoldProject`** con un único JSON `spec`; se conecta automáticamente, crea el proyecto, añade hardware PLC (+ Unified HMI opcional), construye UDT, DB y tablas de variables, importa bloques SCL + LAD, compila, configura la conexión, pantallas y variables HMI y guarda el proyecto. Devuelve un informe por pasos con el número de errores de compilación. Esto requiere un turno del modelo en lugar de veinte y reduce considerablemente los errores.

**Especificaciones preparadas** (cópielas y sustituya `__BUNDLE__` por la ruta absoluta de la raíz del paquete; se ha verificado que todos los bloques y HMI compilan con 0 errores):

```
templates/project-blueprints/scaffold_spec_start_stop.json   Control de arranque/parada (PLC+HMI)
templates/project-blueprints/scaffold_spec_motor.json        Control de motor (enclavamiento de arranque/parada + calibración de velocidad + HMI)
```

Especificación mínima (el resto tiene valores predeterminados; solo se requiere `projectName`):

```json
{ "projectName": "MyProj",
  "plcName": "PLC_1", "plcFamily": "S7-1500",
  "hmiName": "HMI_1", "hmiSoftwarePath": "HMI_RT_1",
  "udt": [ { /* mismo JSON que PlcBuildAndImport kind=udt */ } ],
  "globalDb": [ { /* JSON kind=globaldb */ } ],
  "tagTable": [ { /* JSON kind=tagtable */ } ],
  "sclSourceFiles": [ "C:\\bundle\\templates\\plc\\scl-examples\\FB_BasicLatch.scl" ],
  "ladDocs": [ { "importPath": "C:\\bundle\\...\\skill\\lad-cookbook", "name": "MCPVerify_FC_LAD" } ],
  "hmiScreens": [ { "screenName": "主画面", "width": 800, "height": 480, "designJson": { /* esquema §6.3 */ } } ],
  "hmiTags": [ { "tagTableName": "Default tag table", "tagName": "Tag_Run", "hmiDataType": "Bool", "address": "%DB100.DBX0.0" } ],
  "compile": true, "save": true }
```

Notas:
- Omita `hmiName` para prescindir de todo el HMI. Omita cualquiera de `udt/globalDb/tagTable/sclSourceFiles/ladDocs/hmiScreens/hmiTags` para saltarse esa parte.
- Los elementos de `udt/globalDb/tagTable` tienen las estructuras JSON **exactas** de §6.2 (las que acepta `PlcBuildAndImport`).
- `designJson` es el esquema Unified HMI de §6.3. Ajuste la pantalla a la resolución nativa del panel (valor predeterminado de WinCC Unified PC: 800×480) o quedará recortada.
- Variables HMI: utilice una dirección PLC absoluta (`%DB100.DBX0.0`, `%MD10`) para verificar la vinculación mediante lectura posterior.
- Los fallos en pasos críticos (connect/createProject/dispositivo PLC) interrumpen la operación y lanzan una excepción; los fallos por elemento se recopilan en `steps`, para saber qué corregir antes de volver a ejecutar.
- Para conexiones rápidas por sesión, mantenga en ejecución una instancia sin interfaz precalentada (`_prewarm_tia.py`); véase §0. ⚠️ Mientras el precalentamiento mantiene el mutex de conexión única, se rechaza `Connect` de otras instancias MCP. No lo ejecute mientras se use un conector de IA (mantener TIA abierto permite la misma conexión de ~1 s sin conflicto).

Recurra al procedimiento manual (`docs/full-project-generation-runbook.md`) solo cuando el usuario necesite algo que `ScaffoldProject` no cubra.

## 1. Capas de herramientas

La `Description` de cada herramienta comienza con una de estas tres etiquetas de capa:

| Etiqueta | Significado | Cuándo usarla |
|---|---|---|
| `[L0]` | Bootstrap / diagnóstico de solo lectura | Primera llamada de una sesión y comprobaciones del entorno |
| `[L1]` | Herramienta de flujo habitual | El 80 % de las sesiones normales solo necesita L0+L1 |
| `[L2]` | Herramienta especializada / avanzada | Úsela por nombre solo cuando falle L0/L1 o surja una necesidad concreta |

¿No sabe qué herramienta existe o no encuentra la que recuerda? **`FindTools(query, limit=12)`** busca en
toda la lista por palabras de capacidad y devuelve el nombre exacto, la firma de parámetros y un indicador de riesgo de cada coincidencia:
`read-only` / `reads the project, writes a file` / `writes or overwrites engineering data` /
`RISK changes CPU, deletes data or closes project - call by name`. No cambia las herramientas
ofrecidas, por lo que es un recurso alternativo, no un paso obligatorio.

Conjunto básico L0/L1:

```
L0  Bootstrap, GetState, RunCapabilitySelfTest, RunOnlineMonitoringSafetySelfTest,
    GenerateAcceptanceReport, GenerateErrorReport
L1  Connect, Disconnect, AttachToOpenProject, OpenProject, CreateProject,
    ScaffoldProject, SaveProject, CloseProject, GetProjectTree, GetSoftwareTree, GetSoftwareInfo,
    PlcBuildAndImport, CompileSoftware, CompileAndDiagnosePlc,
    DownloadToPlc, CheckDownloadReadiness, GoOnline, GoOffline, GetOnlineState,
    EnsureOpennessUserGroup, ListPortalProcessProjects, GetProject,
    GetDevices, AddDeviceWithFallback, SearchHardwareCatalog,
    ImportBlock, ImportType, ImportPlcTagTable,
    ConnectDeviceNodesToProfinetSubnet, ValidateAutomationContext
```

## 2. Conexión de un cliente de IA al servidor MCP

### stdio (Claude Desktop, Cursor, VS Code MCP)

```json
{
  "mcpServers": {
    "tia-portal": {
      "command": "C:\\path\\to\\TiaMcpServer.exe",
      "args": []
    }
  }
}
```

### HTTP (cualquier cliente compatible con JSON-RPC)

```powershell
TiaMcpServer.exe --transport http --http-prefix http://127.0.0.1:8765/ --http-api-key <secret>
```

Puntos de acceso:

| Método + ruta | Finalidad |
|---|---|
| `POST /mcp` | Un mensaje JSON-RPC por solicitud |
| `GET /mcp/files/{packageId}` | Descarga binaria autenticada de un ZIP creado por `ExportProjectPackage` |
| `GET /mcp/health` | Disponibilidad + número de sesiones + versión de compilación |
| `DELETE /mcp` | Finalizar la sesión (sin garantía) |

Autenticación (cuando se establece `--http-api-key`): ambas cabeceras funcionan; elija la que admita su
cliente:

```
Authorization: Bearer <secret>
X-API-Key: <secret>
```

Establezca `Accept: text/event-stream` para recibir la respuesta como un único evento de mensaje SSE
(para clientes conformes con la especificación). De lo contrario, la respuesta es JSON sin formato adicional.

`Mcp-Session-Id` se genera en la primera llamada y se devuelve en la respuesta; las llamadas posteriores
pueden incluirlo para correlacionarlas en el cliente. El estado **no** está aislado
entre sesiones porque TIA Portal comparte el estado de todo el proceso.

Para guardar un paquete PLC en Linux sin pasar el ZIP por el modelo, usa el cliente
`scripts/download-tia-project-export.py`. Hace el handshake MCP, llama a
`ExportProjectPackage`, descarga el ZIP por `GET /mcp/files/{packageId}` y comprueba
tamaño y SHA-256 antes de renombrarlo al destino. En una conexión remota, conserva
el listener HTTP en loopback y usa el túnel SSH ya autorizado; no expongas un puerto
público. El identificador de descarga caduca a las 24 horas.

```bash
TIA_MCP_API_KEY="<secret-from-secure-store>" \
python3 scripts/download-tia-project-export.py \
  --server http://127.0.0.1:8765/mcp \
  --software-path PLC_1 \
  --output ./PLC_1-export.zip
```

### Cómo elegir el método de llamada (para evitar problemas)

| Situación | Recomendación |
|------|------|
| **Cursor / Claude Desktop / VS Code (MCP stdio)** | `mcpServers.command` apunta al `TiaMcpServer.exe` del paquete, `args: []`. El cliente realiza el intercambio inicial MCP y llama directamente a `tools/call`. |
| **Comprobación de estado / si está iniciado** | `GET /mcp/health` (solo comprueba la disponibilidad, no sustituye al protocolo MCP) |
| **Scripts HTTP propios** | Debe implementarse una sesión MCP JSON-RPC **completa** (por ejemplo, `initialize` y, en algunos casos, SSE / `Mcp-Session-Id`). **No** espere una respuesta enviando únicamente una llamada `tools/call` aislada a `POST /mcp`, ya que puede bloquearse durante mucho tiempo. |

## 3. Flujo de lectura antes de escritura (el único que importa)

```
GetProjectTree                       resolver rutas PLC/HMI
ExportBlock|GetBlockInfo|...         inspeccionar lo que ya existe
PlcBuildAndImport (kind=fc|udt|...)  cambio seguro mínimo
CompileSoftware                      debe terminar con errors=0 warnings=0
SaveProject                          guardar en disco
```

`PlcBuildAndImport` es el punto de entrada recomendado para objetos PLC declarativos (UDT,
tabla de variables, GlobalDB, FC, FB): genera XML de Openness y lo importa en una sola
llamada. Use las herramientas de nivel inferior `ImportBlock`/`ImportType`/`ImportPlcTagTable` solo
cuando ya disponga de XML creado manualmente.

## 4. Qué no puede hacer este MCP (límites de PublicAPI V21)

Estas funciones NO tienen API de Openness; no intente inventar soluciones mediante reflexión:

- Leer o cambiar el modo de funcionamiento de la CPU (RUN/STOP/STARTUP) → use OPC UA
- Leer el búfer de fallos o diagnóstico de la CPU → use OPC UA
- ClearForces / Unforce / per-block selective download
- Iniciar la compilación de Safety F-CPU (debe hacerse manualmente en la interfaz de TIA)

Las herramientas de tablas Force/Watch editan la definición del proyecto; los valores solo
surten efecto cuando el proyecto está en línea y se activa el disparador de la tabla.

Lista completa (en este paquete): `manual/openness-limitations.md` (raíz del paquete: la misma carpeta que `README.md`).

## 5. Problemas de codificación y PowerShell (solo scripts controladores)

- El propio servidor establece `Console.InputEncoding = Console.OutputEncoding = UTF-8`
  al iniciarse (desde v0.0.27 + el parche de 2026-05-11). Sin ello, los nombres chinos
  de proyectos y dispositivos y los datos de `commentZhCn` se convierten en `???` a través de stdio.
  Si crea una variante de una compilación anterior, debe añadirlo usted mismo.
- Las fuentes externas `.scl` generadas y cualquier texto chino destinado a importarse
  en TIA deben estar en **UTF-8 con BOM**.
- PowerShell 5.1 lee los archivos `.ps1` con la página de códigos del sistema (GBK en Windows zh-CN)
  salvo que el archivo esté en UTF-8 con BOM. Cualquier ruta con caracteres chinos hace fallar
  `Process.Start` si el propio script está en UTF-8 sin BOM.
- `.NET Framework 4.8` NO dispone de `ProcessStartInfo.StandardInputEncoding`
  (API exclusiva de Core). Para enviar UTF-8 a stdin de un servidor hijo desde PowerShell:

  ```powershell
  $proc = [System.Diagnostics.Process]::Start($psi)
  $stdinUtf8 = New-Object System.IO.StreamWriter(
      $proc.StandardInput.BaseStream,
      (New-Object System.Text.UTF8Encoding($false)))
  $stdinUtf8.AutoFlush = $true
  $stdinUtf8.WriteLine($jsonRpcLine)   # use esto; NO use $proc.StandardInput
  ```

- Lectura de respuestas stdio: conserve la tarea `ReadLineAsync` pendiente entre
  iteraciones. Llamar dos veces a `ReadLineAsync` en el mismo flujo antes de que
  termine la primera llamada provoca `"流正在由其上的前一操作使用"`.

  ```powershell
  if ($null -eq $script:pending) { $script:pending = $proc.StandardOutput.ReadLineAsync() }
  if (-not $script:pending.Wait($remainMs)) { continue }
  $line = $script:pending.Result; $script:pending = $null
  ```

- Los fallos de herramientas suelen aparecer como `result.isError = true` con
  `content[0].text = "An error occurred invoking 'X'"` en lugar de un
  `error` JSON-RPC. Compruebe ambas formas; el texto real de la excepción está en stderr.
- No lea el texto de respuesta de una herramienta mediante expresiones regulares: el servidor codifica
  los caracteres chinos en JSON como `\uXXXX`. Aplique siempre `ConvertFrom-Json` al campo `text` primero y después
  lea las propiedades por nombre (`.items[0].name`, `.tree`, ...).

## 6. Documentación del paquete + JSON para copiar y pegar en `PlcBuildAndImport` / Unified HMI

Las rutas siguientes son relativas a la **raíz del paquete de entrega** (la carpeta que contiene `README.md`, `manual/` y `tools/`).

### 6.1 Archivos de referencia incluidos en este paquete

| Necesidad | Ruta |
|---|---|
| Instalación y configuración de MCP | `manual/quickstart.md` |
| Limitaciones de Openness | `manual/openness-limitations.md` |
| Modelo de errores | `manual/error-model.md` |
| Lenguaje natural → secuencias de herramientas (16 casos) | `manual/TIA_NL_INTENT_RECIPES.md` |
| Lista estática de herramientas | `manifest/tools-list.json` |
| Matriz de capacidades de herramientas | `docs/tool-capability-matrix.md` |
| Plantilla de proyecto completo PLC+HMI | `templates/project-blueprints/full_plc_hmi_project.json` |
| Procedimiento de proyecto completo | `docs/full-project-generation-runbook.md` |
| Validación del paquete sin conexión (sin iniciar TIA) | `scripts/Validate-Bundle.ps1` |
| Referencia de MCP y lista de herramientas independiente del IDE | `docs/mcp-ide-and-tool-visibility.md` |
| Diagnóstico de vinculación HMI↔PLC simbólica / absoluta / variables rojas | `docs/hmi-plc-tag-binding-and-addressing.md` |
| Proyectos de ejemplo opcionales en `reference/` (fuera del paquete) | `docs/optional-reference-materials.md` |
| Patrones de ampliación de redes e instrucciones PLC | `docs/plc-network-patterns-expanded.md` |
| Edición de IP/máscara del nodo PROFINET | `docs/profinet-networknode-address.md` |
| Ejemplos XML LAD importables | `tools/tiaportal-mcp/skill/lad-cookbook/*.xml` |
| Fuentes SCL externas (UTF-8 con BOM en disco) | `tools/tiaportal-mcp/skill/scl-cookbook/*.scl` |

Los archivos estáticos sirven para planificar y fundamentar el análisis; ejecute `tools/list` en el
servidor MCP activo para obtener la lista de referencia en tiempo de ejecución. El paquete **no** incluye
el árbol de manuales Siemens STEP7/WinCC.

### 6.2 `PlcBuildAndImport` — estructuras mínimas de `json` (siempre primero `dryRun=true`)

Pase `json` como **cadena** (escape las comillas en los argumentos MCP). Sustituya
`softwarePath` y las rutas de grupo por los valores de `GetProjectTree`.

**`kind=udt`**

```json
{"name":"UDT_MCP_Demo","members":[{"name":"Speed","datatype":"Int","externalWritable":false}]}
```

**`kind=tagtable`**

```json
{"tableName":"MCP_DemoTags","tags":[{"name":"DemoRun","dataTypeName":"Bool","logicalAddress":"%M0.0"}]}
```

**`kind=globaldb`**

```json
{"dbName":"GDB_MCP_Demo","dbNumber":1,"staticMembers":[{"name":"Counter","datatype":"Int","startValue":"0"}]}
```

**`kind=fc`** (cuerpo ST desde `structuredText.operations`; `op` incluye `if`,
`elsif`, `else`, `endif`, `assignment`, `line`, …)

```json
{
  "blockName":"FC_MCP_Demo",
  "blockNumber":1,
  "inputs":[{"name":"InRun","datatype":"Bool"}],
  "outputs":[{"name":"OutOk","datatype":"Bool"}],
  "structuredText":{"operations":[{"op":"assignment","target":"OutOk","literalValue":"TRUE"}]}
}
```

**`kind=fb`**

```json
{
  "blockName":"FB_MCP_Demo",
  "blockNumber":2,
  "inputs":[{"name":"En","datatype":"Bool"}],
  "outputs":[{"name":"Busy","datatype":"Bool"}],
  "statics":[],
  "structuredText":{"operations":[{"op":"assignment","target":"Busy","literalValue":"FALSE"}]}
}
```

### 6.3 Unified HMI — `designJson` mínimo para `ApplyUnifiedHmiScreenDesignJson`

Las claves están en **minúsculas**. Colores: cadenas ARGB hexadecimales como `0xAARRGGBB`. Llame a
`EnsureUnifiedHmiScreen` antes de aplicar el diseño. Acciones de bit de botón:
`EnsureUnifiedHmiButtonAction` con `eventType` **`Down` / `Up` / `Tapped`**
( **`Pressed` / `Released` son incorrectos** ). Procedimiento y esquema completos: **§12** más abajo.

```json
{
  "screen":{"BackColor":"0xFFF8FAFC"},
  "items":[
    {"type":"Rectangle","name":"Panel","left":24,"top":80,"width":400,"height":200,"properties":{"BackColor":"0xFFFFFFFF","BorderWidth":1}},
    {"type":"Text","name":"Lbl","left":40,"top":100,"width":200,"height":28,"text":"Demo","font":{"Size":16}},
    {"type":"Button","name":"StartBtn","left":40,"top":160,"width":120,"height":44,"text":"Start"},
    {"type":"IOField","name":"SpFld","left":180,"top":160,"width":100,"height":40}
  ]
}
```

## 7. Flujos completos habituales

### Crear un proyecto nuevo mínimo

```
Bootstrap → Connect → CreateProject(<dir>, <name>_<timestamp>)
→ AddDeviceWithFallback(CPU)
→ AddHardwareCatalogDeviceWithProbe(HMI)       (opcional)
→ ConnectDeviceNodesToProfinetSubnet           (opcional)
→ PlcBuildAndImport(kind=tagtable, ...)
→ PlcBuildAndImport(kind=globaldb, ...)
→ PlcBuildAndImport(kind=fc|fb, ...)           (uno por unidad lógica)
→ CompileSoftware                              (debe ser 0/0)
→ SaveProject → Disconnect
```

### Crear un proyecto de ejemplo *completo* (no un ejemplo trivial con dos variables)

Cuando el usuario pida un «proyecto de demostración o ejemplo», el procedimiento mínimo anterior
produce algo que parece vacío. Un buen ejemplo **debe** incluir, como mínimo:

- **PLC:** ≥1 UDT (por ejemplo, `UDT_Motor`), un DB global instanciado a partir de él, una tabla de variables
  con E/S identificadas por nombre (no solo `%I0.0`) y ≥2 bloques lógicos (por ejemplo, un FB con la
  lógica de control + un FC u OB1 que lo llame). Reutilice los bloques verificados de
  `demo-assets/plc/` (`UDT_Motor`, `FB_StartStop`, `FC_StartStop`, `Main`).
- **HMI:** una pantalla Main diseñada según el procedimiento estético de §12 (barra de título +
  tarjetas de estado + botones + IOField + indicadores luminosos), **no** uno o dos botones
  aislados. No se detenga en `EnsureStartStopUnifiedHmi`; es un atajo de conexión, no una
  pantalla terminada. Continúe siempre con `ApplyUnifiedHmiScreenDesignJson` (§12).
- **Vinculación:** cada variable HMI debe estar vinculada a una variable PLC real mediante la conexión (véase abajo).
- Compile hasta obtener `0/0` y ejecute `SaveProject` antes de dar el trabajo por terminado.

#### Conexión y controlador estándar de variables HMI (hágalo siempre)

La vinculación no estándar que causa quejas se debe a omitir estos pasos:

1. **Una conexión, el controlador correcto.** `EnsureUnifiedHmiConnection` (Unified) /
   `HMI_Connection_1` (Classic) selecciona automáticamente el controlador PLC a partir del
   `TypeIdentifier` de la CPU (S7-1200/1500 frente a 300/400). Nunca indique un nombre de controlador manualmente ni
   apunte dos tablas de variables a nombres de conexión improvisados distintos.
2. **Vinculación simbólica, no absoluta.** Vincule cada variable HMI a una **variable PLC con nombre**
   (`ControllerTag` = `Conveyor.Start`, `AddressAccessMode=Symbolic`), nunca a una
   dirección directa como `%DB1.DBX0.0`. Las direcciones absolutas dejan de funcionar al recompilar o reordenar el PLC.
3. **Ciclo de adquisición de 100 ms** para controles interactivos; más lento (1 s) para
   indicadores de solo lectura. No deje todo con el valor predeterminado.
4. La variable PLC o miembro del DB **debe existir antes** de vincular la variable HMI, o la
   vinculación se pierde sin aviso. Construya primero la parte PLC y después la HMI.

### Descargar en una CPU real

```
Bootstrap → AttachToOpenProject
→ CompileSoftware
→ CheckDownloadReadiness
→ DownloadToPlc(keepActualValues=true)
→ GetOnlineState → SaveProject
```

### Supervisar o forzar valores

```
Bootstrap → AttachToOpenProject → GoOnline
→ SetForceTableEntry(address, value)           forzado persistente hasta su eliminación
→ SetWatchTableModifyValue(address, value)     modificación única
→ GoOffline
```

Para más situaciones (alarmas, OPC UA, texto multilingüe y páginas Unified HMI),
consulte `manual/TIA_NL_INTENT_RECIPES.md` (raíz del paquete).

## 8. Herramientas de uso frecuente — nombres exactos de parámetros

La siguiente tabla muestra **nombres exactos de parámetros** que suelen causar problemas de análisis. En caso
de duda, compruébelos con `tools/list` / `Bootstrap` en su compilación.

| Capa | Herramienta | Argumentos requeridos (nombres verificados) | Notas |
|---|---|---|---|
| L0 | `Bootstrap` | — | Orientación de solo lectura; devuelve `{ready, environment, portal, recommendedNextTool, toolLayers, knownLimits}` |
| L0 | `GetState` | — | Comprobación ligera; devuelve `{isConnected, project, session}` |
| L0 | `RunCapabilitySelfTest` | `inspectPortalProcesses=false`, `includeProjectTree=false` | ~15 ms en modo ligero; indica éxito o fallo por capacidad |
| L1 | `Connect` | — | Se adjunta a un proceso TIA en ejecución; la primera llamada puede abrir el diálogo de autorización de Openness en TIA |
| L1 | `AttachToOpenProject` | `projectName` (debe coincidir con el nombre final mostrado en el título de la ventana TIA) | Opción más limpia si ya hay un proyecto abierto. Evita crear elementos innecesarios con `CreateProject` |
| L1 | `GetProject` | — | Lista proyectos abiertos y sesiones multiusuario |
| L1 | `GetProjectTree` | — | Devuelve una cadena de árbol ASCII; analícela con los marcadores `Devices`/`PLC Software` |
| L1 | `GetDevices` | — | Devuelve `items[].name` (por ejemplo, `PLC_1`) y `description` |
| L1 | `SearchHardwareCatalog` | `keyword` (por ejemplo, `"1211C"`) | ~500 ms; necesita Connect; devuelve `count` + `items[]` |
| L1 | `GetSoftwareInfo` | `softwarePath` (por ejemplo, `"PLC_1"`) | Devuelve el nombre de clase (por ejemplo, `Siemens.Engineering.SW.PlcSoftware`) |
| L1 | `GetSoftwareTree` | `softwarePath` | Devuelve un árbol ASCII con `Program blocks`, `PLC tags`, etc. |
| L1 | `GetBlocks` | `softwarePath` | Devuelve `items[]` con `typeName`/`name`/`programmingLanguage` (LAD/SCL/STL) |
| L1 | `PlcBuildAndImport` | `softwarePath`, `kind=tagtable`, `json={tableName,tags:[{name,dataTypeName,logicalAddress}]}`, `dryRun=true` | dryRun escribe XML en `%TEMP%\tia_mcp_plc_build_import_*` sin modificar el proyecto |
| L1 | `PlcBuildAndImport` | `softwarePath`, `kind=globaldb`, `json={dbName,dbNumber,staticMembers:[{name,datatype,startValue}]}`, `dryRun=true` | Mismo patrón |
| L1 | `PlcBuildAndImport` | `softwarePath`, `kind=fc`, `json={blockName,blockNumber,inputs,outputs,structuredText:{operations:[...]}}`, `dryRun=true` | `op` ∈ `if`/`elsif`/`endif`/`assignment`/`line` |
| L2 | `BuildPlcTagTableXml` | `tagTableJson` (nota: NO `tableJson`) | Totalmente sin conexión; devuelve `{xml}` |
| L2 | `ComposePlcFcBlockXml` | `fcBlockJson` | Totalmente sin conexión; devuelve `{xml}` |
| L2 | `BuildClassicHmiScreenXml` | `designJson={Screen:{Name,Width,Height},Items:[{Type,Name,Left,Top,Width,Height,Text}]}` (PascalCase) | Totalmente sin conexión; para HMI Classic/Basic |
| L2 | `GetOnlineState` | `softwarePath` | Devuelve `{state:"Offline"\|"Online", isOnline, isReachable, message}` |
| L2 | `CheckDownloadReadiness` | `softwarePath` | Devuelve `{ready, hasDownloadProvider, hasConfiguration, isConsistent}` |
| L1 | `SaveProject` | — | Verificado como seguro en proyectos adjuntos |
| L1 | `Disconnect` | — | Finalice siempre con esta herramienta |

### Flujo en modo de conexión a un proyecto existente (sin elementos innecesarios; preferido cuando TIA ya tiene un proyecto abierto)

```
Bootstrap                                     ← entorno + recommendedNextTool
Connect                                       ← puede requerir aceptar la interfaz de Openness en la primera llamada
GetProject  →  items[0].name                  ← Project.Name interno; el título de la ventana TIA puede diferir
AttachToOpenProject(projectName=<that name>)  ← reutilizar el proyecto existente
GetProjectTree                                ← nunca adivinar rutas
                                               regex 'PlcSoftware:\s*([^\s\[]+)' → todos los softwarePath de PLC
GetDevices                                    ← devuelve contenedores de estación, no CPU
                                               → usar GetProjectTree para encontrar los nombres PLC reales
GetSoftwareTree / GetBlocks / GetSoftwareInfo ← inspeccionar
PlcBuildAndImport(dryRun=true)                ← validar XML sin modificar el proyecto
GetOnlineState / CheckDownloadReadiness       ← diagnóstico de solo lectura
Disconnect
```

### Escritura de prueba en una CPU ficticia

```
Connect
GetProject                                     → obtener el nombre del proyecto abierto
AttachToOpenProject(projectName=<nombre devuelto>)
GetProjectTree                                → descubrir la ruta real del PLC
PlcBuildAndImport(softwarePath="ExamplePLC", kind="tagtable", json=…, dryRun=true) → validar
PlcBuildAndImport(softwarePath="ExamplePLC", kind="globaldb", json=…, dryRun=true) → validar
PlcBuildAndImport(softwarePath="ExamplePLC", kind="fc",       json=…, dryRun=true) → validar
GetBlocks(softwarePath="ExamplePLC", namePattern="MCPVerify_*") → revisar los bloques importados
CompileSoftware(softwarePath="ExamplePLC")      → comprobar errores antes de guardar
SaveProject → Disconnect
SaveProject → Disconnect
```

Use un prefijo único (`MCPVerify_`, `MCP_`, etc.) para cualquier objeto que escriba en un
proyecto real compartido; el usuario podrá encontrarlo y eliminarlo después en la interfaz de TIA.

### Errores habituales en nombres de parámetros

| Herramienta | Incorrecto (error 500 sin aviso) | Correcto |
|---|---|---|
| `BuildPlcTagTableXml` | `tableJson` | `tagTableJson` |
| `BuildClassicHmiScreenXml` | `screenJson` | `designJson` |
| `ComposePlcFcBlockXml` | `blockJson` | `fcBlockJson` |
| `AttachToOpenProject` | `name` | `projectName` |

En PowerShell: formato de llamada que funciona con `tools/call`:

```powershell
$resp = Send-Request 'tools/call' @{ name='PlcBuildAndImport'; arguments=@{
    softwarePath='PLC_1'; kind='tagtable'; dryRun=$true
    json='{"tableName":"DefaultTagTable","tags":[{"name":"Start","dataTypeName":"Bool","logicalAddress":"%I0.0"}]}'
} } 30000
```

## 9. Generación de LAD — prefiera texto S7DCL a XML FlgNet

**Regla de decisión (lea esto primero):**

| Si necesita… | Use | Motivo |
|---|---|---|
| Cualquier diagrama de contactos, bobinas, SR, comparación, Move o matemáticas | **Texto S7DCL** (`.s7dcl` + `.s7res`), importado mediante `ImportBlocksFromDocuments` (ruta de documentos) | Conciso, escribible por un LLM, admite exportación e importación y no requiere gestionar UId ni conexiones. Es la única forma práctica de crear diagramas generales. |
| Una red que solo *llame a un FC con parámetros* | Herramienta `ComposePlcLadFcBlockXml` / `BuildFlgNetCallXml` | Es el único generador XML admitido y **solo** crea redes de llamada a FC |
| Diagrama general como XML FlgNet escrito a mano | **evítelo** | Es frágil (`UId` decimal o hexadecimal, grafo de conexiones manual y escape de entidades). Es la causa habitual de errores en diagramas de contactos. |

**No existe ninguna herramienta MCP que genere XML FlgNet de contactos, bobinas o comparaciones** (`LadNetworkBuilder` no está conectado). Por tanto, para diagramas normales, **escriba `.s7dcl`**; no cree XML FlgNet a mano.

### 9a. LAD mediante S7DCL (PREFERIDO; exportación e importación verificadas en V21)

Cree dos archivos asociados, **ambos en UTF-8 *con* BOM**:
- `Name.s7dcl` — declaración de bloque y redes LAD
- `Name.s7res` — identificadores de texto `MLC_*` → cadenas localizadas (**aquí van los comentarios y títulos chinos**)

Referencias verificadas: cópielas y cambie nombres y lógica:
```
skill/lad-cookbook/MCPVerify_FC_LAD.s7dcl    + .s7res  (FC: serie/paralelo/SR/comparación/Move/Add)
skill/lad-cookbook/MCPVerify_FB_LAD_v3.s7dcl + .s7res  (FB: temporizador en Static)
skill/lad-cookbook/MCPVerify_Mixed_LADSCL.s7dcl + .s7res  (FB: mezcla LAD+SCL — enclavamiento/comparación y temporización/aritmética SCL/flancos,
                                                          todas las formas verificadas para importación; compilación con 0 errores el 2026-06-11)
```

Gramática (extraída del ejemplo verificado):
```
{ S7_BlockComment := "MLC_548"; S7_BlockNumber := "901";
  S7_BlockTitle := "MLC_4Vm"; S7_Optimized := "TRUE";
  S7_PreferredLanguage := "LAD"; S7_Version := "0.1" }
FUNCTION "MCPVerify_FC_LAD" : Void
    VAR_INPUT  "A" : Bool; SET : Bool; VAL : Int; END_VAR
    VAR_OUTPUT OUT_AND : Bool; OUT_SR : Bool; DST : Int; END_VAR

    { S7_Language := "LAD"; S7_NetworkComment := "MLC_4X9"; S7_NetworkTitle := "MLC_3fA" }
    NETWORK
        RUNG wire#powerrail                       -- AND en serie
            Contact( #"A" ) Contact( #"B" ) Coil( #OUT_AND )
        END_RUNG
    END_NETWORK

    NETWORK                                        -- OR paralelo mediante wire#w1
        RUNG wire#powerrail Contact( #"A" ) wire#w1 Coil( #OUT_OR ) END_RUNG
        RUNG wire#powerrail Contact( #"B" )        END_RUNG wire#w1
    END_NETWORK

    NETWORK RUNG wire#powerrail Contact( #SET )   S_Coil( #OUT_SR ) END_RUNG END_NETWORK
    NETWORK RUNG wire#powerrail Contact( #RESET ) R_Coil( #OUT_SR ) END_RUNG END_NETWORK

    NETWORK                                        -- comparación: VAL > 100
        RUNG wire#powerrail
            { S7_Templates := "SrcType := Int" }
            GT_Contact( in1 := #VAL, in2 := 100 ) Coil( #OUT_GT )
        END_RUNG
    END_NETWORK

    NETWORK RUNG wire#powerrail Move( in := 42, out1 => #DST ) END_RUNG END_NETWORK
    NETWORK
        RUNG wire#powerrail
            { S7_Templates := "SrcType := Int" }
            Add( in1 := #V1, in2 := #V2, out => #SUM )
        END_RUNG
    END_NETWORK
END_FUNCTION
```
Vocabulario de elementos: `Contact`/`Coil`/`S_Coil`/`R_Coil`, ramas paralelas unidas por una
etiqueta `wire#wN`, `GT_Contact`/`LT_Contact`/… + `{ S7_Templates := "SrcType := Int" }`,
`Move( in:=, out1=> )`, `Add`/`Sub`/`Mul`/`Div( in1:=, in2:=, out=> )`. Los valores `id:` de `.s7res`
deben coincidir con cada `MLC_*` referenciado en `.s7dcl`. Para instrucciones no mostradas aquí
(contacto normalmente cerrado o negado, flancos, temporizadores, `Calc`…), **exporte un bloque real que las use con
`ExportBlocksAsDocuments` y copie la sintaxis exacta de `.s7dcl`**. PERO tenga cuidado: **la forma exportada de
varias instrucciones NO se puede volver a importar** (la gramática de exportación ≠ la de importación). Verificado el 2026-06-11:
`Gt`/`Lt`/`Ne`/`Eq{ SrcType }( IN1, IN2 )`, `PBox(...)` y `Move{ Card:=1; DisableENO:=TRUE }( IN, OUT1 )`
(todas procedentes de *exportaciones* de bloques reales) **fallan en `ImportFromDocuments`** con el mensaje genérico "Failed importing".
Las formas **verificadas para importación** aparecen a continuación.

**Formas de IMPORTACIÓN verificadas** (bloques de ejemplo compilados sin errores,
2026-06-11). ⚠️ Escriba la forma de importación (izquierda), nunca la de exportación (derecha):

| Necesidad | Forma S7DCL de **importación** (escriba esta) | Forma de exportación (NO la escriba) |
|---|---|---|
| Contacto normalmente abierto / cerrado | `Contact( #x )` / `I_Contact( #x )` | — |
| Negar flujo de energía | `Not()` | — |
| Bobina / activación / reinicio | `Coil( … )` / `S_Coil( … )` / `R_Coil( … )` | — |
| Comparación | `GT_Contact`/`LT_Contact`/`EQ_Contact`/`NE_Contact``{ SrcType := DInt }( in1 := …, in2 := … )` | `Gt`/`Lt`/`Eq`/`Ne{ … }( IN1, IN2 )` ✗ |
| Move | `Move( in := …, out1 => … )` | `Move{ Card:=1; DisableENO:=TRUE }( IN, OUT1 )` ✗ |
| Flanco ascendente | `P_Trig( #memBit )` (en serie; `#memBit` = bit de memoria del flanco) | `PBox( … )` ✗ |
| Temporizador IEC (DB global) | `"Global_Data".Global_TON[11].TON{ time_type := Time }( PT := T#2s, ET => )`; igual para `TOF`/`TP` | (igual) |
| Temporizador IEC (estático de FB) | `#tonInst.TON{ time_type := Time }( PT := T#500ms, ET => )` | (igual) |
| Operando global simbólico | `Contact( "DB".path.member )` / `Coil( "DB".path.member )` | — |
| Llamada a FC / FB | `"FCName"()` / `"InstanceDB"( p := …, o => … )` | — |

`Neg` no está verificado para importación; mantenga las redes de negación en SCL.

**Modelo de ramificación (conexiones)** — `wire#wN` es una unión: derivación de *salida* (`RUNG wire#wN …` = rama paralela desde
ese punto) + unión de *entrada* (`… END_RUNG wire#wN` = OR de vuelta a la unión wN).

**Los títulos deben ser referencias `MLC_*` (en `.s7res`) o deben omitirse**: los títulos literales en línea
(`S7_NetworkTitle := "Título de ejemplo"`) **fallan al importar**; elimínelos o conviértalos a `MLC_*`.

**LAD+SCL mixto (verificado en V21):** un bloque con `S7_PreferredLanguage := "LAD"` puede intercalar
`{ S7_Language := "SCL" } NETWORK <scl statements> END_NETWORK` con redes LAD. Un bloque exclusivamente SCL
no puede contener redes LAD; créelo en LAD cuando necesite mezclarlos. Véase el ejemplo
`MCPVerify_Mixed_LADSCL.s7dcl`.

**Elección LAD/SCL por red** — escriba **LAD** para lógica de enclavamiento, límites, temporizador de freno, disparo de etapas
e indicadores (los electricistas leen el flujo de energía); reserve **SCL** para aritmética y escalado, llamadas FC/FB
con múltiples parámetros, máquinas de estados, comunicaciones y combinación de condiciones complejas. **No fuerce LAD.**

Importación (flujo MCP verificado el 2026-06-11):
```
# 1) escribir Name.s7dcl + Name.s7res, AMBOS en UTF-8 *con* BOM, en un directorio
ImportFromDocuments(softwarePath="<plc>", groupPath="<group path or empty>",
                    importPath="<dir>", fileNameWithoutExtension="<BlockName>",
                    importOption="Override")   # Override sustituye el bloque homónimo y conserva su número
#   por lotes: ImportBlocksFromDocuments(softwarePath=, groupPath=, importPath=, regexName="")
CompileAndDiagnosePlc(softwarePath="<plc>")     ← errorCount debe ser 0
```
- `.s7res` debe existir incluso si se omiten los títulos (mínimo: un `MLC_x` con `zh-CN:` + `en-US:`).
- `ImportBlockFromScl` / `ImportBlocksFromScl` son alias simples de las dos herramientas de importación anteriores.

> **Límite (limitación conocida de TIA):** la importación de **LAD** desde documentos SD puede fallar
> si cada elemento `.s7res` no tiene también una etiqueta **`en-US`**, además de `zh-CN`. Los
> ejemplos incluidos se exportaron e importaron en una máquina V21 zh-CN solo con `zh-CN`, pero si
> `ImportBlocksFromDocuments` falla en un bloque LAD, **añada una línea `en-US:` junto a cada
> `zh-CN:` en `.s7res`** y vuelva a intentarlo. (Véase "Known Limitations" en README.)

### 9b. LAD mediante XML FlgNet (alternativa: herramienta de llamada a FC o edición manual como último recurso)

Los bloques LAD se encuentran en `<FlgNet xmlns="http://.../FlgNet/v5">` con dos colecciones:
`Parts` (operandos + instrucciones) y `Wires` (flujo de energía entre pines).

Hay un FC de referencia de 7 redes que se importa sin problemas (`errorCount=0`) y cubre el
conjunto básico de instrucciones en:

```
tools/tiaportal-mcp/skill/lad-cookbook/MCPVerify_FC_LAD.xml
```

Incluye:

| Red | Instrucción(es) | Nombre(s) de Part | Conjunto de pines |
|---|---|---|---|
| 1 | Dos contactos en serie → bobina | `Contact`, `Contact`, `Coil` | `in/out/operand` |
| 2 | Dos contactos en paralelo (OR) → bobina | `Contact`, `Contact`, `O`, `Coil` | Bloque OR: `in1/in2/out` |
| 3 | Bobina de activación | `Contact`, `SCoil` | `in/operand` |
| 4 | Bobina de reinicio | `Contact`, `RCoil` | `in/operand` |
| 5 | Comparar `>` literal → bobina | `Gt` (`<TemplateValue Name="SrcType" Type="Type">Int</TemplateValue>`), `Coil` | Comparación: `pre/in1/in2/out` |
| 6 | Transferir literal → variable | `Move` (`<TemplateValue Name="Card" Type="Cardinality">1</TemplateValue>`) | Move: `en/eno/in/out1` |
| 7 | Sumar Int+Int → Int | `Add` (plantillas SrcType+Card) | Add/Sub/Mul/Div: `en/eno/in1/in2/out` |

Registro verificado de `Part Name` (existen más; estos se han probado en vivo):

```
Contact          Contacto normalmente abierto (añadir <Negated Name="operand"/> para normalmente cerrado)
Coil / SCoil / RCoil   Bobina / activación / reinicio
O                Bloque OR en paralelo (TemplateValue Name="Card" = número de entradas)
PBox / NBox      Flanco ascendente / descendente
Gt / Lt / Eq / Ne / Ge / Le   Comparación (TemplateValue SrcType=Int|DInt|Real|Word|...)
Add / Sub / Mul / Div         Aritmética (plantillas SrcType + Card)
Move             Transferencia (normalmente Card=1)
TON / TOF / TP   Temporizador IEC (requiere <Instance Scope="LocalVariable|GlobalVariable" UId="…"><Component Name="..."/></Instance>; solo dentro de FB o con IDB explícito)
Calc             Bloque de expresión (<Equation>...</Equation> + Card + SrcType)
Serialize / Deserialize / SCATTER / GATHER   Conversión a nivel de bytes
```

Referencia de conexiones (reglas de `Wires`):

```
<Wire UId="…">
  <Powerrail/>                Barra izquierda (entrada de flujo de energía)
  <NameCon UId="P" Name="…"/> Conectar al pin nombrado de Part P
  <NameCon UId="P2" Name="…"/> Varios NameCon = activar varios Part en paralelo
</Wire>

<Wire><IdentCon UId="V"/><NameCon UId="P" Name="operand"/></Wire>
                                     Variable o literal V conectado a operand/in/... de P
<Wire><NameCon UId="P1" Name="out"/><NameCon UId="P2" Name="in"/></Wire>
                                     P1.out en serie con P2.in
```

### Problemas habituales de LAD (léalos una vez para ahorrar horas)

1. **`UId` dentro de `<FlgNet>` DEBE ser decimal `xs:int`**, NO hexadecimal. Los atributos
   `ID` de nivel de bloque SÍ son cadenas hexadecimales (`"A"`, `"B"`, `"10"`, `"1A"`...) y
   pertenecen a otro espacio de nombres. Mezclarlos produce el críptico error de Simatic ML:
   `UId 属性无效 - 类型 …XMLSchema:int 的值 "2A" 无效`.
2. **Elimine todos los comentarios XML `<!-- -->`** antes de importar: Openness los rechaza.
3. **Escape `&` `<` `>`** en cualquier `<Text>` o comentario; TIA informa
   `分析 EntityName 时出错。 第 N`.
4. El elemento `ProgrammingLanguage` aparece **dos veces**: una a nivel de bloque
   (`<SW.Blocks.FC>/AttributeList/ProgrammingLanguage>LAD`) y otra por cada
   `CompileUnit` (`AttributeList/ProgrammingLanguage>LAD`). Se permite mezclar redes SCL y LAD
   si se establece el valor correspondiente para cada CompileUnit.
5. Importar `Contact + Coil + Compare/Move/Add` a un grupo estándar de bloques de un **PLC de seguridad**
   funciona: son instrucciones estándar; los F-FC de seguridad necesitan
   otros generadores que aún no se incluyen.
6. Después de `ImportBlock`, el servidor muestra la cadena real de excepciones
   de Openness (Portal.cs `UnwrapImportError`, desde 2026-05-11). No reinterprete
   `"Import failed"`; lea todo lo que aparece después de los dos puntos.

Para crear un FC LAD nuevo, copie `MCPVerify_FC_LAD.xml`, cambie `Name`, `Number`,
`Interface/Sections` y reconstruya las redes. Después:

```
ImportBlock(softwarePath="<plc>", groupPath="", importPath="<your.xml>")
CompileSoftware(softwarePath="<plc>")        ← errorCount debe ser 0
```

## 10. SCL mediante DSL (verificado el 2026-05-11)

`PlcBuildAndImport(kind=fc, json={…structuredText.operations})` es el
DSL admitido. Operaciones verificadas: `assignment`, `if`, `else`, `endif`, `line`, `token`,
`blank`, `newline`, `symbol`, `local`, `global`, `literal`.

```jsonc
{
  "blockName": "MyFc", "blockNumber": 902,
  "inputs":  [{"name":"Reset","datatype":"Bool"}, {"name":"Speed","datatype":"Real"}],
  "outputs": [{"name":"Out","datatype":"Real"}, {"name":"Mode","datatype":"Int"}],
  "structuredText": { "operations": [
    {"op":"assignment","target":"Out","literalValue":"0.0"},
    {"op":"if","condition":"Reset"},
      {"op":"assignment","target":"Out","literalValue":"0.0","indent":1},
      {"op":"assignment","target":"Mode","literalValue":"0","indent":1},
    {"op":"else"},
      {"op":"line","indent":1,"items":[
        {"sym":"Out"},{"token":":="},{"sym":"Speed"},{"token":"*"},{"lit":"1.5"}
      ]},
      {"op":"assignment","target":"Mode","literalValue":"1","indent":1},
    {"op":"endif"}
  ]}
}
```

### Límites conocidos del DSL de SCL

- `condition` de `if/elsif` y `source` de `assignment` aceptan **un solo nombre
  de variable**, NO expresiones como `Mode = 1`, `Setpoint - Actual`,
  `Disable OR FaultLatch`, `ABS(x)` ni los literales `TRUE`/`FALSE`.
  **El generador ahora produce un error inmediato durante la construcción o `dryRun`** con esas entradas (por ejemplo,
  `Símbolo local SCL no válido: "RawMax <> RawMin"`) en vez de emitir silenciosamente una
  variable cuyo nombre sea toda la expresión; antes esto superaba
  `dryRun` y fallaba solo al compilar en TIA como `Tag #"…" not defined`.
- Para condiciones con varias variables, recurra a `op:"line"` (lista de tokens
  libre, pero siempre añade `;` y un salto de línea, por lo que no puede emitir cabeceras
  `IF cond THEN` independientes).
- `for`, `while`, `case`, `return`, `exit`, `continue`, `repeat` NO están
  admitidos por el DSL. **Ruta preferida: escriba un `.scl` nativo e impórtelo mediante
  `ImportPlcExternalSource` + `GenerateBlocksFromExternalSource` (§14)**; consulte
  `templates/plc/scl-examples/*.scl` para ejemplos FC/FB preparados. (Escribir manualmente el
  AST de tokens `<StructuredText>` también funciona, pero es mucho más propenso a errores.)
- Las salidas `String`/`WString` pueden provocar errores de compilación en algunos grupos estándar de seguridad;
  pruebe primero con `dryRun=true`.

## 11. LAD v2 — instrucciones ampliadas

Un segundo FC de ejemplo añade 10 instrucciones a las de §9. Se importa correctamente
y compila con errorCount=0 en la parte estándar del PLC de seguridad:

```
tools/tiaportal-mcp/skill/lad-cookbook/MCPVerify_FC_LAD_v2.xml   ← FC 902
```

| Red | Instrucción | Nombre de Part y valores de plantilla requeridos | Conjunto de pines |
|---|---|---|---|
| 1 | Eq Int | `Eq` `<TemplateValue Name="SrcType" Type="Type">Int</TemplateValue>` | `pre/in1/in2/out` |
| 2 | Ne Int | `Ne` SrcType=Int | igual |
| 3 | Le Int | `Le` SrcType=Int | igual |
| 4 | Ge Int | `Ge` SrcType=Int | igual |
| 5 | Sub Int | `Sub` `DisabledENO="true"` SrcType=Int | `en/eno/in1/in2/out` |
| 6 | Mul Int | `Mul` SrcType=Int + `Card=2` | igual |
| 7 | Div Int | `Div` SrcType=Int | igual |
| 8 | Mod Int | `Mod` SrcType=Int | igual |
| 9 | Conversión Int→Real | `Convert` `<TemplateValue Name="SrcType">Int</TemplateValue>` `<TemplateValue Name="DestType">Real</TemplateValue>` | `en/eno/in/out` |
| 10 | Contacto negado | `Contact` + elemento hijo `<Negated Name="operand"/>` | `in/out/operand` |

Junto con §9, el conjunto verificado de instrucciones LAD nativas es:
contactos (NO/NC) · bobinas S/R · bloque OR · comparación (Eq/Ne/Lt/Gt/Le/Ge) ·
aritmética (Add/Sub/Mul/Div/Mod) · Convert · Move.

Importe `skill/lad-cookbook/MCPVerify_FC_LAD.xml` mediante `ImportBlock` y compile;
el FC contiene el conjunto de instrucciones v2 (8 redes).

### LAD v3 — los temporizadores **no deben** estar en `Temp` de FC en F-CPU; use `Static` de FB o un DB

**Regla (F-CPU / PLC de seguridad):** las **instancias de temporizadores IEC** `TON` / `TOF` / `TP`
**no** deben declararse en la sección `Temp` de un **FC** (no está permitido → errores de compilación).
Opciones válidas: **(1)** `TON_TIME` en **`FB` → `Static`** (con `SetPoint` en el
miembro estático cuando la exportación lo muestre; véase `Speed_Ctrl.xml`), **(2)** temporizador
en un **DB global** e `Instance Scope="GlobalVariable"` en LAD (véase
`07-操作选择.xml`), **(3)** crearlo en TIA y usar `ExportBlock`.

**Archivos del repositorio:**

| Archivo | Función |
|---|---|
| `skill/lad-cookbook/MCPVerify_FC_LAD_v3.xml` | FC **59990**, solo **Lt**: comprobación rápida de importación LAD |
| `skill/lad-cookbook/MCPVerify_FB_LAD_v3.xml` | FB **59989**, **Static** `tonInst : TON_TIME` + redes **TON**, **`PBox`**, **`Not`**, **`Lt`** |

Copie ambos archivos XML a una carpeta temporal, importe **primero el FC y después el FB** con
`ImportBlock` en la ruta de software PLC obtenida de `GetProjectTree` y ejecute
`CompileSoftware` hasta obtener `errorCount=0`.

**Conexión de `PBox`:** usar el mismo operando para el contacto y `bit` requiere **dos** entradas `Access`
con `UId` **diferentes** (dos `IdentCon`); consulte `07-操作选择.xml` en una
exportación completa del repositorio si dispone de ella; de lo contrario siga la exportación `MCPVerify_FB_LAD_v3`
de `lad-cookbook`.

## 12. Flujo de Unified HMI (verificado el 2026-05-11 con `HMI_RT_1`, 20/20 PASS)

El HMI del proyecto es **WinCC Unified**, NO Classic. Las herramientas `BuildClassicHmi*` /
`ImportHmi*` son exclusivas de Classic y fallarán sin aviso en destinos Unified.
Use la familia `EnsureUnifiedHmi*`.

### Procedimiento completo para una pantalla con diseño cuidado

```
EnsureUnifiedHmiConnection(hmiSoftwarePath="HMI_RT_1",
                           connectionName="HMI_Conn_X",
                           plcName="<PLC name from GetProjectTree>")
EnsureUnifiedHmiTagTable(hmiSoftwarePath="HMI_RT_1", tagTableName="MyTags")
EnsureUnifiedHmiTag(hmiSoftwarePath="HMI_RT_1", tagTableName="MyTags",
                    tagName="StartCmd", hmiDataType="Bool",
                    plcName="<PLC software node>",
                    plcTag="DB_HMI_Interface.CmdEnable",
                    connectionName="HMI_Conn_X",
                    address="%DB200.DBX0.0")
                    ← omitir la vinculación PLC si la variable PLC aún no existe
EnsureUnifiedHmiScreen(hmiSoftwarePath="HMI_RT_1",
                       screenName="Main", width=1024, height=768)
ApplyUnifiedHmiScreenDesignJson(hmiSoftwarePath="HMI_RT_1",
                                screenName="Main",
                                designJson="<see schema below>")
EnsureUnifiedHmiButtonAction(hmiSoftwarePath="HMI_RT_1", screenName="Main",
                             buttonName="StartBtn",
                             eventType="Down", actionKind="set-bit",
                             targetTag="StartCmd")
SaveProject
```

### Esquema de `ApplyUnifiedHmiScreenDesignJson` (verificado)

Todas las claves están en **minúsculas**. Los colores son cadenas hexadecimales TIA ARGB `0xAARRGGBB`.

```jsonc
{
  "screen": { "BackColor": "0xFFF8FAFC" },
  "items": [
    {
      "type": "Rectangle" | "Text" | "Button" | "IOField" | "<full CLR type>",
      "name": "TitleBar",                    // único en esta pantalla
      "left": 0, "top": 0, "width": 1024, "height": 72,
      "text": "Texto opcional, encapsulado automáticamente como MultilingualText zh-CN",
      "textProperty": "Text",                // opcional, valor predeterminado "Text"
      "properties": {                         // se pasa al asignador por reflexión
        "BackColor": "0xFF0F172A",
        "ForeColor": "0xFFF8FAFC",
        "BorderColor": "0xFFCBD5E1",
        "BorderWidth": 1
      },
      "font":    { "Size": 22 },             // → componente ScreenItem.Font
      "content": { "..." : "..." },          // → componente ScreenItem.Content
      "padding": { "..." : "..." }           // → componente ScreenItem.Padding
    }
  ]
}
```

Devuelve `meta.changed[]` (elementos creados o actualizados) y `meta.failed[]` (fallos de escritura
por propiedad, por ejemplo, un nombre de propiedad desconocido).

#### `designJson` de panel completo (cópielo; no entregue un botón aislado)

Un punto de partida de 1024×768 con aspecto terminado: barra de título oscura, dos tarjetas de estado,
botones de arranque/parada, un `IOField` de velocidad y un indicador de marcha. Usa **solo** las
claves verificadas anteriores; ajuste textos y posiciones, y después vincule los botones (`EnsureUnifiedHmiButtonAction`)
y las variables del IOField y el indicador. Este es el objetivo de diseño completo y cuidado; no se quede a medias.

```jsonc
{
  "screen": { "BackColor": "0xFFF1F5F9" },
  "items": [
    { "type": "Rectangle", "name": "TitleBar", "left": 0, "top": 0, "width": 1024, "height": 72,
      "properties": { "BackColor": "0xFF0F172A" } },
    { "type": "Text", "name": "TitleText", "left": 24, "top": 20, "width": 600, "height": 36,
      "text": "Control del motor", "font": { "Size": 22 },
      "properties": { "ForeColor": "0xFFF8FAFC", "BackColor": "0x000F172A" } },

    { "type": "Rectangle", "name": "CardRun", "left": 32, "top": 110, "width": 300, "height": 150,
      "properties": { "BackColor": "0xFFFFFFFF", "BorderColor": "0xFFCBD5E1", "BorderWidth": 1 } },
    { "type": "Text", "name": "CardRunLabel", "left": 52, "top": 126, "width": 260, "height": 28,
      "text": "Estado de marcha", "font": { "Size": 16 }, "properties": { "ForeColor": "0xFF334155", "BackColor": "0x00FFFFFF" } },
    { "type": "Rectangle", "name": "RunLamp", "left": 52, "top": 170, "width": 40, "height": 40,
      "properties": { "BackColor": "0xFF22C55E", "BorderColor": "0xFF15803D", "BorderWidth": 2 } },
    { "type": "Text", "name": "RunLampText", "left": 104, "top": 176, "width": 200, "height": 28,
      "text": "RUN", "font": { "Size": 18 }, "properties": { "ForeColor": "0xFF166534", "BackColor": "0x00FFFFFF" } },

    { "type": "Rectangle", "name": "CardSpeed", "left": 364, "top": 110, "width": 300, "height": 150,
      "properties": { "BackColor": "0xFFFFFFFF", "BorderColor": "0xFFCBD5E1", "BorderWidth": 1 } },
    { "type": "Text", "name": "CardSpeedLabel", "left": 384, "top": 126, "width": 260, "height": 28,
      "text": "Velocidad (rpm)", "font": { "Size": 16 }, "properties": { "ForeColor": "0xFF334155", "BackColor": "0x00FFFFFF" } },
    { "type": "IOField", "name": "SpeedIO", "left": 384, "top": 168, "width": 180, "height": 44,
      "properties": { "BackColor": "0xFFF8FAFC", "BorderColor": "0xFFCBD5E1", "BorderWidth": 1 }, "font": { "Size": 20 } },

    { "type": "Button", "name": "StartBtn", "left": 720, "top": 120, "width": 260, "height": 64,
      "text": "Arranque", "font": { "Size": 20 },
      "properties": { "BackColor": "0xFF16A34A", "ForeColor": "0xFFFFFFFF", "BorderColor": "0xFF15803D", "BorderWidth": 1 } },
    { "type": "Button", "name": "StopBtn", "left": 720, "top": 200, "width": 260, "height": 64,
      "text": "Parada", "font": { "Size": 20 },
      "properties": { "BackColor": "0xFFDC2626", "ForeColor": "0xFFFFFFFF", "BorderColor": "0xFFB91C1C", "BorderWidth": 1 } }
  ]
}
```

(Para mostrar el color o valor dinámico del indicador, vincúlelo mediante `BindUnifiedHmiTagDynamization`;
los fondos de tarjetas usan `0xFF…` opaco y el texto sobre las tarjetas usa `0x00…` transparente para que
se vea la tarjeta.)

### `HmiButtonEventType` (consultado en Openness V21; solo se aceptan estos valores)

```
None, Activated, Deactivated, Tapped, KeyDown, KeyUp, Down, Up, ContextTapped
```

`Down` = pulsar, `Up` = soltar. **`Pressed` / `Released` / `Press` / `Release` /
`Click` NO son válidos** en V21 y producen `System.ArgumentException: 未找到请求的值`
en el interior de `SetUnifiedHmiButtonEventScriptCode`.

### Valores de `actionKind` de `EnsureUnifiedHmiButtonAction`

`set-bit`, `reset-bit`, `toggle-bit` (el control de seguridad rechaza otras
opciones). La herramienta construye y aplica el script mediante
`SetUnifiedHmiButtonEventScriptCode`, es decir, escribe JS en el controlador del evento
y después ejecuta SyntaxCheck.

### Problemas habituales de Unified HMI

1. `EnsureUnifiedHmiConnection` — `plcName` debe ser el nombre del nodo de **software PLC**
   de `GetProjectTree` (por ejemplo, `"PLC_1"` o `"PLC_Main"`). La herramienta identifica el dispositivo
   PLC real, la estación, el nodo PROFINET y la familia de CPU del proyecto antes de escribir
   `Partner` / `Station` / `Node` y `CommunicationDriver`. Vuelva a ejecutarla después de añadir hardware
   o cambiar la subred y compruebe que la lectura posterior indique el PLC asociado real en lugar de
   Partner/Station/Node vacíos.
2. `EnsureUnifiedHmiTag` — para la plantilla de entrega, pase tanto `plcTag` como `address`.
   `plcTag` es el miembro simbólico de DB, como `DB_HMI_Interface.CmdEnable`; `address` es
   la dirección de ejecución verificada, como `%DB200.DBX0.0`. El DB de interfaz HMI usa acceso estándar
   (`MemoryLayout=Standard`, `DB200`), por lo que las direcciones HMI absolutas se conectan a memoria PLC
   real incluso cuando la lectura simbólica de Unified está vacía en una compilación local de TIA.
3. `EnsureStartStopUnifiedHmi` — primero llama a `EnsureUnifiedHmiConnection` y después escribe la **interconexión simbólica**
   con las **mismas** reglas que `EnsureUnifiedHmiTag` (elimina direcciones absolutas `%DB1…` incorrectas).
   Parámetros opcionales: `plcName`, `connectionName` (predeterminado `HMI_Connection_1`). El nombre predeterminado
   de la tabla HMI es `默认变量表` y los símbolos PLC deben coincidir con `StartPB`/`StopPB`/`EStop`/`RunOut`.
4. **Diseño completo frente a «JSON mínimo del chat»** — `ApplyUnifiedHmiScreenDesignJson` solo dibuja
   lo que se pasa en `designJson`. Los **diseños seleccionados de varias páginas** están en
   `templates/hmi/unified_*.json` (sombras, tarjetas, campos de E/S y pies). Para pantallas similares
   a producción, **lea una plantilla → minifíquela → pásela como `designJson`** y después vincule
   las dinamizaciones y `EnsureUnifiedHmiButtonAction` / `SetUnifiedHmiButtonEventScriptCode`.
   Unos pocos rectángulos en el chat no significan que «la plantilla sea fea»; significa que se ha omitido.
5. Aplique el diseño ANTES de conectar las acciones de botones. El botón debe existir como
   ScreenItem antes de que `EnsureUnifiedHmiButtonAction` pueda resolverlo; de lo contrario
   aparecerá `Screen item 'StartBtn' not found on screen '...'`.
6. `BackColor` y similares en `properties` usan ARGB hexadecimal como `0xFFRRGGBB`. Las ternas RGB
   (`"30, 41, 59"`) terminan silenciosamente en `meta.failed[]`.
7. Consulte la superficie de API disponible con
   `ListUnifiedHmiApiTypes(nameContains="<filter>")` cuando encuentre un nombre de enumeración o
   propiedad del que no esté seguro; por ejemplo:
   `nameContains="ButtonEvent"` devolvió la enumeración `HmiButtonEventType` y su familia.

El procedimiento completo (Connect → variables → pantalla → diseño → acciones de botones → Save)
corresponde a **§12** de este archivo; pruébelo en su propio proyecto Unified RT.

## 13. Descarga real — error de conversión en V21 (CORREGIDO el 2026-06-17, verificado en una CPU real)

`DownloadToPlc(softwarePath=…)` fallaba antes en V21 con:

```
类型 "Siemens.Engineering.Connection.ConnectionConfiguration" 的对象
无法转换为类型 "Siemens.Engineering.Connection.IConfiguration"
```

Causa raíz y corrección en `Portal.cs::DownloadToPlc` (cada paso verificado con PublicAPI V21):
1. **Conversión**: `ConnectionConfiguration` NO implementa `IConfiguration`, pero
   `ConfigurationTargetInterface` (`Modes → PcInterfaces → TargetInterfaces`) SÍ.
   `TrySelectDownloadTargetInterface` navega al primer destino y lo pasa a
   `Download()`. (⚠ selecciona automáticamente la PRIMERA interfaz PG/PC; en un PC con varias NIC confirme el adaptador).
2. **Solicitud de parada**: `StopModulesSelections` es `{ NoAction, StopAll }`; el controlador usaba
   `"StopModule"`, inexistente, que se analizaba sin resultado ni aviso, dejando la solicitud sin gestionar
   y abortando todas las descargas. Se corrigió a `StopAll`.
3. Los fallos de invocación por reflexión se desenvuelven ahora (`TargetInvocationException`) para que quien llama vea
   la causa real.

La descarga a una CPU física modifica su estado operativo. Use `CheckDownloadReadiness`
y solicite autorización explícita antes de ejecutar `DownloadToPlc`.

`CheckDownloadReadiness` solo comprueba el proyecto (`ready=true` ⇒ bloques coherentes y configuración
de red existente). Tenga en cuenta que `GetOnlineState` informa de la sesión de **supervisión en línea** de TIA, no
de la accesibilidad directa; por ello puede indicar `Offline` incluso cuando la descarga funciona.

## 14. Archivos de fuente externa SCL (`DeletePlcExternalSource` / `ImportPlcExternalSource` / `GenerateBlocksFromExternalSource`)

**Causa raíz (corregida en el complemento el 2026-05-11):** Siemens documenta
`PlcExternalSourceComposition.CreateFromFile(string name, string path)`: el
**primer argumento es el nombre de la fuente externa** (normalmente `MyBlock.scl`) y el
segundo es la **ruta completa** en disco. Antes, el servidor MCP construía
listas de argumentos `(string, string)` como `(FullPath, titleWithoutExtension)`, lo que
invoca un orden de sobrecarga incorrecto y produce una `EngineeringTargetInvocationException`
engañosa: *"method … Create … not supported by the current version"*.

**Corrección en `Portal.cs`:** `BuildExternalSourceImportArguments` emite ahora
`(fi.Name, fi.FullName)` y `(fileTitleWithoutExtension, fi.FullName)` para
firmas de dos cadenas; `ImportPlcExternalSource` prueba la composición `ExternalSources`
**antes** que el grupo padre; `GenerateBlocksFromExternalSource`
prueba `GenerateBlocks()` y después `GenerateBlocksFromSource(PlcBlockUserGroup,
GenerateBlockOption)` mediante reflexión cuando no hay un generador sin parámetros.

**Verificación:** con TIA en ejecución y un proyecto abierto, importe los archivos
`.scl` UTF-8 con BOM de `skill/scl-cookbook/` mediante `ImportPlcExternalSource`, ejecute
`GenerateBlocksFromExternalSource` y después `CompileSoftware` hasta obtener
`errorCount=0`. Si falla Connect/`GetProject`, arregle primero el entorno;
eso **no** demuestra que el proceso de importación sea incorrecto.

**Notas operativas:**

- Los archivos `.scl` en disco para importar deben estar en **UTF-8 con BOM** (requisito de TIA;
  coincide con la regla del usuario para SCL generado en este repositorio).
- `GetPlcExternalSources` devuelve nombres **con extensión** (por ejemplo, `Ramp.scl`).
  Pase la misma cadena a `GenerateBlocksFromExternalSource`; el servidor también
  hace coincidir `MCPVerify_FC_SCL_v2` ↔ `MCPVerify_FC_SCL_v2.scl`.
- Volver a importar el mismo nombre de archivo falla con **“The name is not unique”**;
  llame primero a `DeletePlcExternalSource(softwarePath, name)` (es idempotente: funciona si
  la fuente nunca se importó).
- Para lógica que siga sin encajar en el DSL de `PlcBuildAndImport` (§10), prefiera
  **`.scl` externo + generación** o **creación en la interfaz + `ExportBlock` +
  `ImportBlock`**; escribir XML de tokens `<StructuredText v4>` a mano es posible, pero
  extremadamente prolijo.

## 15. Bibliotecas reutilizables, copias maestras y tipos (reutilización entre proyectos)

No vuelva a crear el mismo UDT/FB/pantalla para cada proyecto. Las herramientas ya
ofrecen una vía de reutilización; documéntela y úsela en vez de regenerar.

| Necesidad | Herramienta(s) | Notas |
|---|---|---|
| Inspeccionar una biblioteca `.al`/global antes de obtener elementos | `ProbeGlobalLibrary`, `AnalyzeGlobalLibraryPackage` | Solo lectura; lista copias maestras, tipos y estructura de carpetas |
| Planificar qué elementos de biblioteca corresponden al proyecto | `PlanGlobalLibraryTemplateReuse` | Devuelve un plan de copia; revíselo antes de importar |
| Incorporar una copia maestra (bloque/pantalla/faceplate) al proyecto | `ImportMasterCopyFromGlobalLibrary` | Incorpora un objeto listo para usar; mucho más económico que reconstruirlo |
| Mover UDT / tipos de datos entre proyectos | `ExportType` / `ImportType` (`ExportTypes`/`GetTypes`/`GetTypeInfo` para operaciones masivas o inspección) | Los tipos son la unidad portable; exporte una vez e importe donde corresponda |

**Flujo — adoptar una biblioteca empresarial o de proveedor en un proyecto nuevo:**
```
Bootstrap → AttachToOpenProject → GetProjectTree
ProbeGlobalLibrary(path=<.al>) → AnalyzeGlobalLibraryPackage   ← consultar el contenido
PlanGlobalLibraryTemplateReuse                                  ← revisar el plan de copia
ImportMasterCopyFromGlobalLibrary(<item>)  / ImportType(<udt>)  ← importar, no reconstruir
CompileSoftware → SaveProject
```
Esta es la forma más económica de «crear un proyecto completo» cuando existe una biblioteca preparada;
prefiérala a regenerar con `ScaffoldProject` si el usuario ya tiene estándares.

## 16. Comparación sin conexión y control de versiones (equivalencia Git/VCI)

Los competidores (T-IA Connect VCI, Openness Manager) incluyen Git nativo y comparación
de huellas. Este MCP **no tiene Git nativo**, pero los objetos TIA pueden convertirse a **texto**
y compararse en cualquier VCS, lo que cubre la mayor parte de la necesidad real.

| Necesidad | Herramienta(s) | Resultado |
|---|---|---|
| Capturar bloques como texto comparable | `ExportBlocksAsDocuments` / `ExportAsDocuments` | Texto SIMATIC SD `.s7dcl`/`.scl` comparable línea por línea |
| Capturar un programa PLC completo | `ExportBlocks` + `ExportPlcTagTable` + `ExportTypes` | Conjunto XML/SD importable de nuevo |
| Comparar el proyecto (sin conexión) con la CPU (en línea) | `CompareSoftwareToOnline` | Diferencias por bloque |
| Buscar referencias a una variable o bloque | `GetCrossReferences` | Análisis de impacto antes de un cambio |

**Flujo — versionar un proyecto en Git (exportación e importación de texto):**
```
ExportBlocksAsDocuments(softwarePath, outDir)   ← .s7dcl/.scl por bloque (UTF-8 BOM)
ExportTypes / ExportPlcTagTable                 ← tipos y variables junto a ellos
<commit outDir to git>                          ← diferencias reales y revisables a lo largo del tiempo
# restauración/revisión de PR: ImportBlocksFromDocuments / ImportType para recrear
```
Mantenga estable el directorio de exportación de cada proyecto para comparar limpiamente los commits. Esto proporciona
revisión de código e historial sin la función VCI sujeta a licencia.

## 17. Alarmas y texto multilingüe

| Necesidad | Herramienta(s) |
|---|---|
| Clases de alarma (exportación e importación) | `ExportAlarmClasses` / `ImportAlarmClasses` |
| Listas de textos de alarma | `ExportAlarmTextLists` / `ImportAlarmTextLists` |
| Textos de alarma por instancia | `ExportAlarmInstanceTexts` |
| Listas de textos y gráficos HMI | `ExportAlarmTextLists` (parte HMI) + herramientas de listas de texto Unified |

Regla multilingüe (coherente con §9a): los títulos y comentarios de bloques y redes se guardan
como identificadores `MLC_*` en el `.s7res` asociado (`zh-CN:` + `en-US:`); los textos HMI son
elementos `MultilingualText`. Para importaciones LAD, **añada `en-US:` junto a cada `zh-CN:`**
o puede fallar la importación SD (nota de límite en §9a). Exporte y vuelva a importar las alarmas y textos
con estas herramientas en lugar de editar manualmente el XML del proyecto.

## 18. Límites de capacidades frente a competidores (leer antes de prometer)

Alcance realista para no prometer de más. Cite esta tabla cuando un usuario pregunte si se puede hacer algo.

| Capacidad | Este MCP | T-IA Connect | Openness Manager |
|---|---|---|---|
| Creación de proyecto/PLC/HMI, bloques, variables y tipos | ✅ (`ScaffoldProject` en una llamada) | ✅ | ✅ |
| DSL SCL + generación desde fuente externa | ✅ (§10/§14) | ✅ | ✅ |
| Creación LAD (texto S7DCL) | ✅ verificado (§9a) | ✅ (texto LAD) | ✅ (S7DCL) |
| Diseño JSON de Unified HMI y vinculaciones | ✅ (§12) | ✅ | ✅ (pantallas JSON) |
| Lectura OPC UA (valores en vivo, supervisión) | ✅ solo lectura (`ReadPlcLiveValuesOpcUa`) | ✅ | ✅ exploración, suscripción y tendencias |
| Descarga a CPU | ✅ corregida y verificada en CPU real (§13) | ✅ | ✅ |
| **Creación / compilación / firma de bloques F de seguridad** | ✕ **no se hace (excluido deliberadamente)** | ✅ completo | ✅ completo |
| **Simulación PLCSIM / pruebas unitarias** | ✕ **no se hace (excluido deliberadamente)** | ✅ simulación | ✅ pruebas PLCSIM Advanced |
| Git / VCI nativo | ✕ no se hace (se sustituye por exportación de texto §16) | ✅ Git+CI | ✅ interfaz Git completa |
| Protección de bloques / almacén cifrado | ❌ | parcial | ✅ almacén AES |
| Usuarios y derechos UMAC, pantallas automáticas SiVArc | ❌ | ✅ | parcial |

**Ventajas:** `ScaffoldProject` en una llamada, LAD S7DCL y LAD/SCL mixto verificados,
distinción honesta entre lo verificado y lo no verificado, y un MCP real sin licencia de pago.
**Las filas ✕ son deliberadas, no tareas pendientes:** los bloques F de seguridad, PLCSIM y Git-VCI nativo
están **intencionadamente fuera de alcance** por su escaso beneficio real para esta herramienta de automatización
de ingeniería y por el riesgo en una máquina en funcionamiento. **No** los anuncie como funciones futuras. Justificación en
`docs/server-maturity-roadmap.md` (raíz del paquete).

## 19. Reglas obligatorias

1. **Nunca** llame a herramientas de escritura antes de `Bootstrap` + `GetProjectTree`.
2. **Nunca** use una ruta temporal o con marca de tiempo en el proyecto real de trabajo
   del usuario; use un directorio de pruebas separado.
3. **Nunca** invente llamadas de reflexión de Openness para los elementos de §4.
4. **Siempre** termine una sesión de edición con `CompileSoftware` mostrando
   `errors=0` (se permiten advertencias) y `SaveProject` devolviendo éxito.
5. **Siempre** cite las etiquetas Description exactamente al filtrar herramientas por capa
   (`[L0]`, `[L1]`, `[L2]`).
6. **Para diagramas de contactos, escriba texto S7DCL (`.s7dcl` + `.s7res`, ambos en UTF-8 *con* BOM)
   e importe con `ImportBlocksFromDocuments`** (§9a). **No** escriba XML FlgNet manualmente
   para contactos, bobinas, comparación o aritmética; el único generador XML LAD
   (`ComposePlcLadFcBlockXml`) solo crea redes de llamada a FC.

Si un paso tarda más de 90 segundos sin salida, deténgase. La causa más probable
es un diálogo de autorización de Openness que el usuario no ha aceptado. Infórmelo
y no repita el proceso en bucle.
