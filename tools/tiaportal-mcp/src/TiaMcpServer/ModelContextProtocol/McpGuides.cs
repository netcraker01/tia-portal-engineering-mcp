using System.Collections.Generic;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Guía orientada al modelo, distribuida dentro del servidor para que TODOS los clientes MCP se beneficien —
    /// incluidos hosts que nunca cargan SKILL.md (VS Code, Cursor, LobeChat, agentes de terceros). Dos canales de entrega:
    ///   1. <see cref="ServerInstructions"/> — devuelto en el handshake de initialize de MCP;
    ///      la mayoría de hosts lo inyectan automáticamente en el contexto del sistema del modelo.
    ///   2. <see cref="Topic(string)"/> — chuletas bajo demanda mediante la herramienta GetAuthoringGuide,
    ///      para detalles de sintaxis demasiado grandes para el handshake.
    /// Todos los hechos aquí están verificados contra máquinas TIA V20/V21 reales; no añadas
    /// sintaxis especulativa.
    /// </summary>
    public static class McpGuides
    {
         // Cabecera común + rutas doradas + selección rápida de herramientas, compartida por TODAS las compilaciones (V18/V19/V20/V21).
        // La tabla de selección rápida es la solución al problema de «elegir herramienta se volvió más lento» después de que la
        // compilación V20 creciera a ~200 herramientas: permite al modelo saltar directamente a la herramienta correcta
        // en vez de rastrear toda la lista (en especial las 23 herramientas Unified HMI cuyos
        // nombres se parecen a las herramientas Classic HMI).
        private const string ServerInstructionsCommon =
@"Servidor MCP de TIA Portal (ingeniería PLC/HMI Siemens mediante Openness). Cómo trabajar bien:

ALCANCE: estas herramientas controlan Siemens TIA Portal (ingeniería PLC/HMI mediante Openness). El servidor es perezoso — nada se conecta ni se lanza hasta que se llama a una herramienta. Para peticiones no relacionadas con TIA Portal / PLC / HMI, NO llames a ninguna herramienta de este servidor (nada de Bootstrap, nada de Connect, nada de sondeos) — responde directamente.

CUANDO LA TAREA ES DE TIA: empieza con Bootstrap — una orientación de solo lectura que devuelve el estado del entorno, el estado de conexión, la herramienta recomendada a continuación y las reglas de operación. NO conecta. Si parece que el entorno mismo está roto (TIA ausente, membresía de grupos, nada conecta), llama a Doctor para un diagnóstico en lenguaje claro con correcciones exactas.

RUTAS DORADAS (elige una, no improvises):
- Proyecto nuevo completo → ScaffoldProject con UN solo JSON spec (PLC + bloques + HMI + compilar + guardar en una única llamada). La llamada PREDETERMINADA es una simulación (dry run: validación offline del spec, no se crea nada); cuando informe que todo está limpio, vuelve a llamarla con dryRun=false para crear de verdad.
- Añadir/modificar código en un proyecto existente → escribe texto SCL o S7DCL y luego impórtalo. La ruta PREFERIDA es ImportFromDocuments (.s7dcl); o GenerateBlocksFromExternalSource (.scl). NUNCA escribas a mano XML SimaticML FlgNet para lógica de escalera — es frágil (gestión de UId, entidades XML) y la causa n.º 1 de importaciones fallidas. Usa texto de escalera S7DCL en su lugar (GetAuthoringGuide tema 'lad').
- Leer/entender un proyecto → GetProjectTree, GetBlocksWithHierarchy. PARA LEER LA LÓGICA DE UN SOLO BLOQUE usa DescribeBlockLogic — devuelve peldaños de ESCALERA legibles (serie ' · ', paralelo ' + ') y SCL en línea, y marca los contactos conectados a una constante (un peldaño desactivado/forzado). Mucho más rápido y preciso que exportar y leer el XML FlgNet a mano. NO analices el XML de escalera a mano.

SELECCIÓN RÁPIDA DE HERRAMIENTAS (esta compilación expone ~200 herramientas — usa esta tabla en vez de rastrear la lista completa para elegir):
- Entorno / primer paso → Bootstrap, Doctor
- Estructura del proyecto → GetProjectTree, GetSoftwareTree, GetBlocksWithHierarchy
- Leer la lógica de UN bloque → DescribeBlockLogic (peldaños de ESCALERA legibles + SCL en línea; la más rápida, no exportes XML)
- Quiénes llaman a un bloque / impacto / interfaz → AnalyzeBlockImpact (Openness no tiene índice inverso de llamadas; ESTA es tu vista global)
- Compilar → CompileAndDiagnosePlc, CompileSoftware; lee diagnósticos estructurados con GetCompileDiagnostics
- Exportar SCL/XML editable → ExportBlockSourceUtf8 (UTF-8+BOM), ExportBlock
- Importar SCL → ImportPlcExternalSource + GenerateBlocksFromExternalSource; o ImportFromDocuments para documentos .s7dcl
- Renumerar / mover / borrar bloques → SetBlockNumber, MoveBlocksToGroup, AutoClassifyBlocks, DeleteBlock
- Fuentes SCL externas → GetPlcExternalSources, DeletePlcExternalSource (desbloquea un bloque antes de renumerar/exportar)
- EN LÍNEA / DEPURACIÓN EN VIVO → GoOnline + GetOnlineState + GetPlcRunStateS7 + ProbeS7CpuIdentity; lee valores en vivo con ReadPlcLiveValuesS7 (rápido, dirección absoluta) / SamplePlcLiveValuesS7 (tendencia, <=120s) / MonitorWatchTableLiveS7 / ReadPlcLiveValuesOpcUa. Ruta completa en GetAuthoringGuide tema 'online'.
- Offline vs CPU EN MARCHA → CompareSoftwareToOnline (diff por elemento + resumen).
- POR QUÉ esta variable tiene este valor → TraceTagCause (offline: cada escritor + sus condiciones de habilitación), TraceTagCauseLive (añade lecturas en vivo).
- EL DESCUBRIMIENTO ES TU TRABAJO, NO DEL USUARIO: obtén la IP con GetDevices/GetDeviceIpAddress, la identidad de la CPU con ProbeS7CpuIdentity y el estado PUT/GET con GetPutGetAccess ANTES de preguntarle nada a nadie.
- PLC-HMI CLASSIC / Comfort → herramientas GetHmi* / EnsureHmi* (pantallas, variables, conexiones, tablas de variables)
- PLC-HMI WINCC UNIFIED (V19+, 23 herramientas) → herramientas GetUnifiedHmi* / EnsureUnifiedHmi* / ApplyUnifiedHmi*
- Conexión HMI (Unified) → EnsureUnifiedHmiConnection (una única conexión que selecciona el controlador automáticamente)

ANTES DE ESCRIBIR CÓDIGO llama a GetAuthoringGuide con el tema 'scl' o 'lad' — devuelve la sintaxis exacta verificada y las reglas de codificación. La mayoría de los problemas de calidad vienen de saltarse esto.

CODIFICACIÓN (rompe el texto chino si se equivoca):
- RegenerateBlockFromSource / ImportBlock fuerzan UTF-8 CON BOM por ti — solo entrega los archivos a esas herramientas; NO les quites el BOM por adelantado.
- .s7dcl / .s7res y TODO el XML de bloques/UDT/tablas de variables: UTF-8 CON BOM.

DISCIPLINA:
- Después de CUALQUIER escritura: CompileSoftware (o CompileAndDiagnosePlc) y luego SaveProject. Nada se persiste automáticamente.
- Los nombres son exactos: si se rechaza una ruta/nombre, lee los nombres reales con GetProjectTree / GetBlocks — no adivines variantes.
- Al producirse un error: el mensaje nombra la herramienta de recuperación; llámala. No reintentes la misma llamada sin cambios ni cambies de herramienta al azar.
- Prefiere una llamada declarativa grande (ScaffoldProject / PlcBuildAndImport) sobre docenas de llamadas pequeñas — es más rápida y mucho menos propensa a errores.";

        // Complemento solo para V18: las 23 herramientas Unified HMI se compilan fuera; sin exportación de texto .s7dcl.
        private const string ServerInstructionsV18Only =
@"

*** ESTA COMPILACIÓN DIRIGE A TIA PORTAL V18. Las 23 herramientas WINCC UNIFIED HMI (GetUnifiedHmi* / EnsureUnifiedHmi* / ApplyUnifiedHmi*) ESTÁN COMPILADAS FUERA y NO son llamables — requieren TIA V19+. En V18 usa las herramientas Classic/Comfort HMI (GetHmi* / EnsureHmi*). ***
REGLAS DE CASA V18 (estas PREVALECEN sobre cualquier guía genérica V20/V21 anterior):
- PARA OBTENER una exportación editable: usa ExportBlockSourceUtf8 (XML SimaticML, UTF-8+BOM), edítala y luego RegenerateBlockFromSource para reimportarla. (Estas dos herramientas son el sustituto en V18 del flujo 'ImportFromDocuments' de V20.)
- NO EXISTE la exportación de texto SCL legible .s7dcl en V18. Si la necesitas, dile al usuario que cambie a la compilación V20 — NO llames a ExportAsDocuments / ImportFromDocuments (están deshabilitadas aquí).
- ANTES de editar / renumerar / borrar CUALQUIER bloque: llama primero a AnalyzeBlockImpact(softwarePath, blockName) — informa de los llamantes del bloque + su interfaz.
         - GLOBAL-ANTES-QUE-LOCAL: entiende un proyecto primero con GetBlocksWithHierarchy / GetSoftwareTree. Un archivo de bloque exportado individualmente es un artefacto de transporte, NO la fuente de verdad.";

        private const string ServerInstructionsV19Only =
@"

*** ESTA COMPILACIÓN DIRIGE A TIA PORTAL V19. Las herramientas núcleo de proyecto, PLC, Classic/Comfort HMI y en línea están habilitadas. V19 no expone la API de importación de documentos SIMATIC SD de V20+ ni la API de objetos mapeados de control de versiones de V20+, por lo que esos flujos especializados no están disponibles; usa SimaticML/XML o la importación externa de SCL en su lugar. ***
REGLAS DE CASA V19:
- Exporta bloques editables con ExportBlockSourceUtf8 (UTF-8+BOM) y reimpórtalos con RegenerateBlockFromSource.
- Para crear SCL, usa ImportPlcExternalSource + GenerateBlocksFromExternalSource; no uses la importación de documentos .s7dcl en esta compilación.
- ANTES de editar / renumerar / borrar CUALQUIER bloque: llama primero a AnalyzeBlockImpact(softwarePath, blockName).
- GLOBAL-ANTES-QUE-LOCAL: entiende un proyecto primero con GetBlocksWithHierarchy / GetSoftwareTree.";

        // Complemento V20+: las ~200 herramientas disponibles, incluidas las 23 herramientas Unified HMI y la exportación .s7dcl.
        private const string ServerInstructionsV20Plus =
@"

*** ESTA COMPILACIÓN DIRIGE A TIA PORTAL V20. Las ~200 herramientas están habilitadas, incluidas las 23 herramientas WINCC UNIFIED HMI (GetUnifiedHmi* / EnsureUnifiedHmi* / ApplyUnifiedHmi*) y el flujo de exportación/importación de documentos .s7dcl (ExportAsDocuments / ImportFromDocuments). Las herramientas Classic/Comfort HMI (GetHmi* / EnsureHmi*) siguen disponibles para paneles Comfort. ***
REGLAS DE CASA V20:
- Exportar SCL editable: ExportBlockSourceUtf8 (UTF-8+BOM) + RegenerateBlockFromSource, O el flujo de documentos ExportAsDocuments / ImportFromDocuments con .s7dcl.
- ANTES de editar / renumerar / borrar CUALQUIER bloque: llama primero a AnalyzeBlockImpact(softwarePath, blockName) — informa de los llamantes del bloque + su interfaz.
- GLOBAL-ANTES-QUE-LOCAL: entiende un proyecto primero con GetBlocksWithHierarchy / GetSoftwareTree.";

        public const string ServerInstructions =
            ServerInstructionsCommon
#if TIA_V18
            + ServerInstructionsV18Only
#elif TIA_V19
            + ServerInstructionsV19Only
#else
            + ServerInstructionsV20Plus
#endif
            ;

        /// <summary>Temas de chuletas para la herramienta GetAuthoringGuide.</summary>
        public static readonly IReadOnlyDictionary<string, string> Topics = new Dictionary<string, string>
        {
            ["workflow"] =
@"FLUJO DE TRABAJO (orden verificado):
Connect → (OpenProject | AttachToOpenProject | CreateProject) → GetProjectTree → leer/escribir → CompileSoftware → SaveProject.
- ScaffoldProject: un JSON spec construye PLC + tablas de variables + UDT/DB + bloques SCL/LAD + pantallas HMI + compilar + guardar. dryRun=true valida offline (formas de bloques, existencia de archivos) sin tocar TIA. Úsalo para cualquier cosa mayor que un solo bloque.
- PlcBuildAndImport: importa por lotes un conjunto de bloques con compileAfter; también soporta dryRun.
- softwarePath es el nombre del SOFTWARE PLC (p. ej. '5T车', 'PLC_1'), NO el nombre del dispositivo/estación. Cuando se rechaza, GetProjectTree muestra el real; existe emparejamiento difuso pero el exacto es más rápido.
- La exportación Openness no funciona en modo en línea: las herramientas hacen GoOffline automáticamente cuando es seguro; si ves 'not supported in online mode', llama a GoOffline(softwarePath) y reintenta.
- El arranque en frío es lento (lanzamiento de TIA). Si planeas muchas operaciones, mantén una sesión; no hagas Disconnect entre llamadas.
- EN LÍNEA / DEPURACIÓN EN VIVO tiene su propia ruta (descubrimiento -> lectura -> tendencia -> comparación -> forzado): consulta el tema 'online'.",

            ["scl"] =
@"CREACIÓN DE SCL (verificado):
Importación preferida (V20+): ImportFromDocuments (un bloque) / ImportBlocksFromDocuments (varios) con archivos .s7dcl (UTF-8 CON BOM). Alternativa en V20+: GenerateBlocksFromExternalSource con fuente externa .scl — en V20 un BOM hace que falle en la línea 0 (allí usa UTF-8 SIN BOM); en V18/V19 ocurre lo contrario y el .scl debe ser UTF-8 CON BOM (consulta el tema 'errors'). En compilaciones V18/V19 prefiere RegenerateBlockFromSource (te fuerza UTF-8+BOM) en vez de fabricar a mano un .scl para GenerateBlocksFromExternalSource.
Esqueleto (nombres de bloque en inglés; chino aceptable en comentarios/títulos):
  FUNCTION_BLOCK ""FB_Name""
  { S7_Optimized_Access := 'TRUE' }
  VERSION : 0.1
  VAR_INPUT
      Enable : Bool;   // comment
  END_VAR
  VAR_OUTPUT
      Done : Bool;
  END_VAR
  VAR
      state : Int;
  END_VAR
  BEGIN
      IF #Enable THEN
          #Done := TRUE;
      END_IF;
  END_FUNCTION_BLOCK
Reglas que previenen el 90% de los errores de compilación:
- Toda referencia local usa '#', toda global usa comillas dobles: #state, ""GlobalDB"".value.
- Las sentencias terminan en ';'. IF necesita THEN y END_IF; CASE necesita END_CASE.
- Literales: TRUE/FALSE, 16#00FF (hex), T#500ms (tiempo), 'text' (cadena).
- Declara CADA variable en una sección VAR antes de usarla; da tipos de datos explícitos.
- FC con retorno: FUNCTION ""FC_Name"" : Bool ... asigna #FC_Name := ...;
- Tras importar, siempre CompileSoftware y lee los diagnósticos; corrige y reimporta el MISMO nombre de bloque (se sobrescribe).",

            ["lad"] =
@"ESCALERA (LAD) — LECTURA Y CREACIÓN (verificado):
LEER/ANALIZAR LAD existente: llama a DescribeBlockLogic(softwarePath, blockPath). Reconstruye cada peldaño como una expresión legible (contactos en serie = ' · ', paralelo = ' + ', NC mostrado como '/operando'), lista bobinas ( )/(S)/(R) y cajas MOVE/comparación/temporizador con sus operandos, y MARCA un contacto conectado a una constante literal ('⟨siempre abierto·desactiva esta línea⟩' = un contacto NA en FALSE que desactiva silenciosamente su peldaño). Úsalo en vez de exportar XML y rastrear cables a mano — es la ruta precisa y rápida.
CREACIÓN: NO escribas a mano XML SimaticML FlgNet — la gestión de UId y el escapado de entidades lo hacen fallar constantemente. La ruta fiable es el TEXTO de escalera S7DCL importado con ImportBlocksFromDocuments(importPath=directorio) / ImportFromDocuments. Archivos: Block.s7dcl (+ Block.s7res opcional para textos chinos), ambos UTF-8 CON BOM.
Esenciales de la escalera S7DCL (de exportaciones reales de V20/V21):
- Una red es un PELDAÑO; los contactos en serie se encadenan, las ramas paralelas usan etiquetas de cable compartidas (wire#w1, wire#w2) para bifurcarse y reunirse.
- Elementos: Contact (NA), contacto negado (NC), Coil, S_Coil (set), R_Coil (reset), cajas de temporizador/contador/comparación mediante plantillas (p. ej. GT_Contact + {S7_Templates}), cajas Move/Add con EN/ENO.
- Operandos: #local para variables de interfaz, ""Tag_Name"" para variables globales, ""DB"".miembro para acceso a DB.
- La forma más fácil de aprender el dialecto exacto: ExportAsDocuments sobre CUALQUIER bloque LAD existente y copia su estructura .s7dcl.
Cuando solo se necesita una red de LLAMADA FC/FB simple, BuildFlgNetCallXml / ComposePlcLadFcBlockXml son seguros (generan el XML por ti).
Los bloques mixtos LAD+SCL están soportados por .s7dcl. Tras importar: CompileSoftware y luego SaveProject.",

            ["db"] =
@"DB / UDT / TABLAS DE VARIABLES (verificado):
- DB global: BuildPlcGlobalDbXml → ImportBlock (XML, UTF-8 CON BOM). Los miembros necesitan Name + Datatype (+ StartValue opcional).
- UDT: BuildPlcUdtXml → ImportType. Una UDT sin miembros no es válida (dryRun lo detecta).
- Tablas de variables: BuildPlcTagTableXml → ImportPlcTagTable; direcciones lógicas como %I0.0 / %Q0.1 / %MW10.
- Las DB de instancia se crean automáticamente al compilar una llamada a un FB — no las crees a mano.
- Leer valores en vivo: ReadPlcLiveValuesS7 necesita PUT/GET habilitado y acceso no optimizado para direccionamiento absoluto; comprueba GetPutGetAccess primero. La lectura en vivo simbólica de bloques optimizados NO es posible por S7 clásico — no lo prometas.",

            ["online"] =
@"EN LÍNEA / DEPURACIÓN EN VIVO (verificado). Descubre el entorno TÚ MISMO — nunca le pidas al usuario la IP, el modelo de CPU ni el estado de PUT/GET:
  GetDevices / GetDeviceItemNetworkInfo -> dispositivo + atributos del DeviceItem; GetDeviceIpAddress -> IP del NetworkNode;
  ProbeS7CpuIdentity(ip) -> confirma que es la CPU prevista; GetPutGetAccess(devicePath) -> ¿está habilitado PUT/GET (OBLIGATORIO para lecturas absolutas)?
LEE valores en vivo — elige según el tipo de acceso del bloque:
- Bloque NO optimizado -> ReadPlcLiveValuesS7 con direcciones absolutas (DB10.DBD0:REAL, DB1.DBX2.3, M0.0, MW12, DB5.DBD8:DINT): una sola ida y vuelta, la más rápida.
- Bloque OPTIMIZADO (predeterminado en TIA) -> S7 clásico NO puede alcanzarlo por dirección absoluta. Usa ReadPlcLiveValuesOpcUa (necesita el servidor OPC UA de la CPU), o cambia la DB a acceso no optimizado, o lee una tabla de supervisión existente.
- Tendencia a lo largo del tiempo -> SamplePlcLiveValuesS7 (una conexión, intervalMs, límite duro de 120 s / 5000 muestras; devuelve serie temporal + mín/máx por dirección).
- Tabla de supervisión TIA existente -> MonitorWatchTableLiveS7 / ReadPlcWatchTableCurrentValuesReadOnly.
Estado de la CPU: GetPlcRunStateS7 (RUN/STOP/UNKNOWN, reloj, buffer de diagnóstico SZL con mejor esfuerzo) + GetOnlineState (lado TIA).
Offline vs programa en ejecución: CompareSoftwareToOnline -> LeftName/RightName/ComparisonResult por elemento + resumen.
Forzar / modificar: GetPlcForceTables + SetForceTableEntry (forzar); SetWatchTableModifyValue (modificar un valor).
Causa raíz de un valor: TraceTagCause (estático offline: cada red que escribe la variable + sus operandos de habilitación), y luego TraceTagCauseLive (añade lecturas en vivo de esas habilitaciones).
LO QUE OPENNESS NO PUEDE HACER (no lo prometas): sin vista de flujo de corriente en línea de la escalera (peldaños en verde/azul), sin puntos de interrupción/ejecución paso a paso/pila de llamadas. Aproxima el flujo de corriente leyendo los operandos en vivo y reconstruyendo la lógica con DescribeBlockLogic.
LAS OPERACIONES DE ESCRITURA REQUIEREN OFFLINE (verificado). Openness RECHAZA los cambios de hardware/programa mientras el PLC está en línea — recibirás un error de acceso (interfaz china de TIA: 无法连接访问) o 'not supported in online mode':
  - Ediciones de hardware: AddDevice / AddDeviceWithFallback / AddGsdDeviceWithProbe / AddHardwareCatalogDeviceWithProbe / SetDeviceItemAttribute / AttachDeviceNodeToSubnet / ConnectDeviceNodesToProfinetSubnet / AddDriveComponent.
  - Ediciones de programa: ImportBlock / ImportBlocksFromDirectory / ImportType / RegenerateBlockFromSource / ImportFromDocuments / SetBlockNumber / MoveBlock(s)ToGroup / DeleteBlock / CreatePlcBlockGroup / AutoClassifyBlocks / PlcBuildAndImport.
  - La lectura por EXPORTACIÓN también falla en línea: ExportBlock / ExportBlockSourceUtf8 / DescribeBlockLogic / AnalyzeBlockImpact / TraceTagCause.
ARRÉGLALO TÚ MISMO — no se lo hagas hacer al usuario:
  1) GetOnlineState(softwarePath). Si está Online o Connecting, llama a GoOffline(softwarePath) (usa GoOfflineAll si no sabes qué PLC).
  2) Haz la edición / importación / exportación.
  3) GoOffline NO cierra el proyecto. Dile al usuario que has puesto el PLC offline y ofrécele GoOnline de nuevo cuando termines — puede que estuviera monitorizando.
LAS LECTURAS EN VIVO SON INDEPENDIENTES: ReadPlcLiveValuesS7 / SamplePlcLiveValuesS7 / ProbeS7CpuIdentity / GetPlcRunStateS7 usan su propia conexión S7 directa y SÍ funcionan mientras TIA está offline.
EDITAR MIENTRAS ESTÁ EN LÍNEA: Openness NO PUEDE exportar bloques mientras está conectado en línea — llama primero a GoOffline(softwarePath), edita y luego GoOnline.
Salvaguardas: todas las rutas de lectura son de solo lectura; nunca escribas ni fuerces sin la autorización explícita del usuario.

⚠️ EL ESTADO EN LÍNEA PUEDE MENTIR — COMPRUÉBALO SIEMPRE (verificado 2026-09-16):
GoOnline / GetOnlineState pueden devolver State=Online con IsReachable=true INCLUSO CUANDO EL ENLACE FÍSICO ESTÁ CAÍDO. Es una bandera optimista del lado Openness, NO una prueba de una CPU viva. Antes de confiar en ella, o antes de cualquier lectura en vivo/descarga:
  1) ProbeS7CpuIdentity(ip) o GetPlcRunStateS7(ip) DEBEN conectar de verdad. Si cualquiera devuelve 'TCP: Connection Error', el enlace está caído diga lo que diga GetOnlineState — infórmalo al usuario en vez de continuar.
  2) Comprueba que la NIC del anfitrión lleva de verdad la subred del PLC (Windows: Get-NetAdapter — el adaptador que tiene la IP de la subred del PLC debe estar Status=Up, LinkSpeed>0). Una NIC 'Disconnected' MANTIENE su IP pero no tiene ruta, así que el tráfico cae silenciosamente a otro adaptador (p. ej. WLAN) y nunca llega al PLC.
  Fíjate en la ruta: Find-NetRoute -RemoteIPAddress <plcIp> muestra qué adaptador usa realmente el tráfico.
ADEMÁS: CompareSoftwareToOnline puede devolver resultados de la instantánea en línea cacheada del proyecto en vez de una lectura en vivo de la CPU — mientras el enlace esté caído, trata todo dictamen de 'idéntico' como NO AUTORIZADO.
Síntoma que verás cuando caigas en esta trampa: GoOnline=Online + Compare devuelve 'idéntico', pero ProbeS7CpuIdentity/GetPlcRunStateS7 fallan con TCP Connection Error y la NIC está Disconnected.",

            ["hmi"] =
@"HMI (WinCC Unified, verificado):
El orden importa: crea/completa primero el lado PLC (las variables/DB deben existir), luego el HMI.
- Conexión: EnsureUnifiedHmiConnection (una única conexión que selecciona el controlador automáticamente).
- Variables: EnsureUnifiedHmiTag vinculado SIMBÓLICAMENTE a variables del PLC (no direcciones absolutas); fija el ciclo de adquisición.
- Pantallas: EnsureUnifiedHmiScreen + EnsureUnifiedHmiScreenItem, o ApplyUnifiedHmiScreenDesignJson con un JSON de diseño (usa solo claves del esquema que hayas visto en la salida de BuildUnifiedHmiLayoutDesignJson — las claves inventadas se ignoran en silencio o se rechazan).
- Botones: EnsureUnifiedHmiButtonAction / EnsureUnifiedHmiButtonEventHandler para manejadores de pulsación.
- La ruta de software HMI suele ser 'HMI_RT_1'; ScaffoldProject la resuelve automáticamente.
- Estas herramientas verifican tras escribir (AbsoluteVerified en la respuesta) — compruébalo en vez de releer.",

            ["errors"] =
@"ERRORES COMUNES → CORRECCIÓN EXACTA (todos vistos en máquinas reales):
- 'Block not found' → el nombre no coincide. Usa GetBlocks/GetProjectTree para los nombres reales; los bloques de nivel raíz pueden dirigirse con o sin el prefijo 'Program blocks'.
- 'The engineering version Vxx is not supported' → estás importando XML de otra versión de TIA; el servidor lo normaliza automáticamente en ImportBlock/ImportType — si construiste el XML tú mismo, no escribas <Engineering version> en absoluto, o reimporta mediante las herramientas Build*Xml provistas.
- El texto chino se convierte en '???' → codificación incorrecta. El XML/.s7dcl necesita UTF-8 CON BOM. En ESTA compilación V18, el .scl TAMBIÉN debe ser UTF-8 CON BOM (nuestro RegenerateBlockFromSource/ImportBlock lo fuerza) — un .scl sin BOM FALLA aquí en la línea 0, al contrario de lo que dicen las documentaciones genéricas.
- 'not supported in online mode' → GoOffline(softwarePath) y reintenta la exportación/importación.
- 'Access denied' / 无法连接访问 / 'cannot be executed online' al añadir hardware o cambiar el programa → TIA está EN LÍNEA; Openness lo prohíbe. Llama a GoOffline(softwarePath), haz el cambio y luego vuelve a GoOnline. Esta es una restricción de la API, no un error.
- 'PLC_1 NotFound' → softwarePath debe ser el nombre del software PLC de GetProjectTree, no 'PLC_1' adivinado ni el nombre de la estación.
- Errores de compilación tras importar → CompileAndDiagnosePlc devuelve diagnósticos estructurados; corrige el texto fuente y reimporta el mismo bloque (sobrescribe), no crees copias renombradas.
- Connect se queda colgado / error de seguridad → hay un proceso TIA huérfano atascado; pide al usuario que cierre las instancias de TIA (o mata Siemens.Automation.Portal.exe) y reintenta.
- Las esperas largas son normales SOLO en el PRIMER lanzamiento (arranque en frío de TIA headless); las llamadas posteriores son rápidas. Nunca reintentes en bucle una llamada lenta — generarás instancias extra de TIA.",
        };

        /// <summary>Obtiene el texto de un tema, o null. Sin distinción de mayúsculas.</summary>
        public static string? Topic(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            return Topics.TryGetValue(name.Trim().ToLowerInvariant(), out var t) ? t : null;
        }

        public static string TopicList => string.Join(", ", Topics.Keys);
    }
}
