# TIA Openness — Límites de capacidades

Este documento lista lo que la API pública Siemens TIA Openness **no puede hacer**, a partir de
la inspección estática de `D:\app\TIA21\Portal V21\PublicAPI\V21\net48\*.xml`.

Si una capacidad aparece como **NO ADMITIDA**, no intente añadir una herramienta MCP
que finja hacerla por reflexión: no existe ninguna ruta documentada. Estas
operaciones requieren un canal alternativo (servidor OPC UA en la CPU, biblioteca
de comunicación S7 o interacción con el panel físico).

> Última verificación: 2026-05-09 contra TIA Portal V21.0 PublicAPI

---

## Operaciones en línea: lo que sí se admite

| Capacidad | Tipo/Método API | Herramienta MCP |
|---|---|---|
| Ir en línea / sin conexión | `OnlineProvider.GoOnline / GoOffline` | `GoOnline`, `GoOffline` |
| Leer estado de conexión (Offline/Online/Connecting/...) | `OnlineProvider.State` | `GetOnlineState` |
| Descargar el proyecto a la CPU (completa) | `DownloadProvider.Download(...)` | `DownloadToPlc` |
| Comprobación de preparación previa a la descarga | (sonda propia) | `CheckDownloadReadiness` |
| Comparar proyecto sin conexión vs CPU real | `PlcSoftware.CompareToOnline()` | `CompareSoftwareToOnline` |
| Establecer contraseña de acceso a la CPU (para módulos protegidos) | `OnlinePasswordConfiguration.SetPassword(SecureString)` | parámetro `password` en `GoOnline` y `DownloadToPlc` |
| Leer valores de tablas de observación en línea | reflexión sobre `PlcWatchTableEntry` | `ReadPlcWatchTableCurrentValuesReadOnly` |
| Editar valores de modificación de tablas de observación (definición sin conexión) | `PlcWatchTableEntry.ModifyValue` | `SetWatchTableModifyValue` |
| Editar valores de tablas de forces (definición sin conexión) | `PlcForceTableEntry.ForceValue` | `SetForceTableEntry` |

`GoOnline` conserva la llamada normal y, si devuelve un estado de falta de alcance,
reintenta automáticamente las rutas disponibles en la `ConnectionConfiguration`
de Openness: `ConfigurationTargetInterface` y, cuando existen, direcciones de
subred o puerta de enlace. Esto cubre equipos con varias interfaces PG/PC y
topologías enrutadas; no cambia el proyecto ni descarga nada. Para restringir
los intentos a una interfaz cuyo nombre exponga TIA, puede establecerse
`TIA_MCP_PGPC_INTERFACE`.

Antes del primer `GoOnline`, TIA Portal puede exigir que la conexión con la CPU
se marque como **de confianza**. Esa confirmación debe aceptarse en la sesión
interactiva de TIA y con la misma cuenta de Windows que ejecuta el MCP. Si queda
pendiente, Openness puede devolver `Changing to online mode failed` aunque la
CPU sea alcanzable por red; el MCP no puede omitir esta confirmación.

> Nota sobre Watch/Force: TIA Openness expone la **definición de la tabla**, pero ningún
> método documentado para «enviar modificación ahora» o «aplicar force ahora» como
> comando discreto de tiempo de ejecución. Los valores surten efecto cuando TIA Portal está
> en línea y se activa el disparador de la tabla. Si necesita un push preciso de runtime, use OPC UA.

---

## Operaciones en línea: NO admitidas vía Openness

Se investigaron y **no están presentes** en el XML PublicAPI de V21:

| Capacidad | Qué se buscó | Solución alternativa |
|---|---|---|
| **Leer el modo de operación de la CPU (RUN/STOP/STARTUP)** | `CpuOperatingState`, `OperatingMode`, `RequestStateChange` — nada | cliente OPC UA; o lectura del panel físico |
| **Cambiar el modo de operación de la CPU (Run/Stop)** | `Run()`, `Stop()`, `RequestStateChange()` en proveedores en línea — nada | cliente OPC UA; manual vía UI de TIA Portal |
| **Borrar todos los forces / unforce** | `ClearForces`, `Unforce`, `RemoveForce` — nada | borrar las entradas de la tabla de forces desde el proyecto y descargar después |
| **Leer buffer de diagnóstico / de fallos** | `DiagnosticBuffer`, `FaultBuffer`, `DiagnosticEntry` — nada en ningún XML | namespace `Server` de OPC UA; o petición S7 SZL |
| **Descarga selectiva por bloque** | `DownloadSelectionConfiguration` existe, pero sin API de filtrado documentada | use `DownloadToPlc` completa; la sonda por reflexión es frágil |

Si un usuario pide una de estas, el servidor MCP debe rechazarlo cortésmente con una
referencia a este documento, **no** fallar en silencio ni devolver un
«éxito» engañoso. No implemente stubs basados en reflexión que parezcan funcionar.

---

## Conexiones HMI Classic y acceso PUT/GET

Estas dos capacidades necesitan distinguir entre una limitación de la API pública y una
limitación de una herramienta concreta:

| Capacidad | Veredicto | Evidencia / procedimiento |
|---|---|---|
| Crear una conexión HMI Classic mediante `ConnectionComposition.Create` | **No admitido en algunas versiones, incluido el caso V19 probado** | Openness documenta `HmiTarget.Connections.Import(FileInfo, ImportOptions.Override)` para importar conexiones XML. `Create` puede devolver `EngineeringNotSupportedException`. `EnsureClassicHmiConnection` acepta ahora `importPath` y usa la ruta de importación documentada cuando se proporciona. |
| Importar una conexión HMI Classic desde XML | **Admitido por Openness** | El XML debe proceder de una conexión exportada desde TIA o de un documento válido; la conexión integrada y el partner deben ser compatibles con el proyecto. El servidor no inventa un XML de conexión porque los identificadores y el controlador dependen del proyecto. |
| Activar «Permit access with PUT/GET communication» en S7-1200 | **No expuesto por Openness en la CPU/firmware probado** | La documentación pública de Openness expone `PlcAccessLevelProvider` para el nivel de protección, pero no un atributo o servicio público para este mecanismo de conexión. En S7-1200 V4.5 la inspección de `GetAttributeInfos()` tampoco devuelve un atributo PUT/GET. Debe activarse en TIA (`Protection & Security > Connection mechanisms`) y descargarse el hardware. |

No se debe etiquetar la importación de conexiones HMI como una limitación general de
Openness: la API sí la admite. La limitación anterior era del helper MCP, que solo
intentaba `Create`. En cambio, PUT/GET permanece como limitación real de la superficie
Openness expuesta por la CPU probada.

---

## Operaciones de hardware: NO admitidas

| Capacidad | Estado |
|---|---|
| Leer en remoto el estado de los LED de diagnóstico de la CPU | No expuesto |
| Leer la salud de ranuras de módulo (en línea) | No expuesto |
| Identificar nodos PROFINET en línea desde un escaneo de descubrimiento | Limitado; solo lo que hay en la configuración de hardware del proyecto |

---

## Cuándo sugerir OPC UA en su lugar

La API TIA Openness es fundamentalmente una API de **ingeniería / modificación de proyectos**.
Modela «el proyecto que estoy editando en TIA Portal», no «la CPU que se está ejecutando
ahora mismo». Cuando un usuario pida datos de runtime (valor actual de una variable, estado
RUN, alarmas, historial de diagnósticos), rediríjalo a:

1. Habilitar el servidor OPC UA de la CPU (herramienta MCP `SetOpcUaInterfaceEnabled`)
2. Conectar con un cliente OPC UA (componente aparte, no este servidor MCP)

Esta frontera es por diseño: Siemens publica OPC UA como canal de datos de
runtime y Openness como canal de ingeniería.

---

## Cómo mantener este documento exacto

Cuando se publique una nueva versión de TIA Portal:

1. Vaya a ejecutar la inspección estática de la API sobre el nuevo directorio `PublicAPI\V<n>\net48`
2. Compare con las listas actuales de «admitido» / «no admitido»
3. Actualice este archivo antes de anunciar soporte de la versión

Patrones de búsqueda que resultaron útiles (úselos sobre los archivos `*.xml`):

- `OperatingState|OperatingMode|RunStop|RequestStateChange` — modo de CPU
- `ForceValue|ModifyValue|ClearForce|ApplyForce` — force/watch
- `CompareToOnline|CompareTo` — APIs de comparación
- `OnlinePassword|SetPassword|OnlineCredentials` — autenticación
- `DiagnosticBuffer|FaultBuffer|DiagnosticEntry` — diagnósticos
- `DownloadSelectionConfiguration|DownloadConfiguration` — configuraciones de descarga
