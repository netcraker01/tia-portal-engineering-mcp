# TIA Portal MCP — Recetas de intenciones en lenguaje natural

Este documento relaciona las intenciones de los usuarios expresadas en lenguaje natural con secuencias deterministas de herramientas MCP.
Cada receta termina con un paso de lectura de comprobación y un criterio de éxito claro.

> **Convención de estado**: `verified` = probado en hardware real; `manual-derived` = derivado del conocimiento de la API; `probe-required` = requiere confirmación mediante una prueba con TIA en funcionamiento.

---

## Índice

1. [Crear un proyecto y añadir PLC + HMI](#1-crear-un-proyecto-y-añadir-plc--hmi)
2. [Abrir un proyecto existente y explorar su estructura](#2-abrir-un-proyecto-existente-y-explorar-su-estructura)
3. [Añadir un dispositivo hardware PROFINET y configurar la red](#3-añadir-un-dispositivo-hardware-profinet-y-configurar-la-red)
4. [Crear un bloque de función PLC (FB) y escribir lógica SCL](#4-crear-un-bloque-de-función-plc-fb-y-escribir-lógica-scl)
5. [Exportar en bloque el programa PLC y volver a importarlo tras modificarlo](#5-exportar-en-bloque-el-programa-plc-y-volver-a-importarlo-tras-modificarlo)
6. [Crear un bloque de datos global PLC (GlobalDB) y una tabla de variables](#6-crear-un-bloque-de-datos-global-plc-globaldb-y-una-tabla-de-variables)
7. [Crear una pantalla Unified HMI (botones, indicador y campo de E/S)](#7-crear-una-pantalla-unified-hmi-botones-indicador-y-campo-de-es)
8. [Vincular una variable PLC a un control HMI (dinamización)](#8-vincular-una-variable-plc-a-un-control-hmi-dinamización)
9. [Supervisar valores de variables PLC en línea y en solo lectura](#9-supervisar-valores-de-variables-plc-en-línea-y-en-solo-lectura)
10. [Compilar el PLC y diagnosticar errores](#10-compilar-el-plc-y-diagnosticar-errores)
11. [Validar antes de la publicación (suite sin conexión)](#11-validar-antes-de-la-publicación-suite-sin-conexión)
12. [Inicializar un programa PLC en un proyecto nuevo a partir de plantillas del paquete de entrega](#12-inicializar-un-programa-plc-en-un-proyecto-nuevo-a-partir-de-plantillas-del-paquete-de-entrega)
13. [Compilar y descargar el programa en la CPU (flujo completo de despliegue)](#13-compilar-y-descargar-el-programa-en-la-cpu-flujo-completo-de-despliegue)
14. [Depuración en línea: forzar o escribir valores de variables](#14-depuración-en-línea-forzar-o-escribir-valores-de-variables)
15. [Actualizar textos de alarma en bloque (importación multilingüe de Excel)](#15-actualizar-textos-de-alarma-en-bloque-importación-multilingüe-de-excel)
16. [Configurar la interfaz de servidor OPC UA](#16-configurar-la-interfaz-de-servidor-opc-ua)

---

## 1. Crear un proyecto y añadir PLC + HMI

**El usuario dice**: "Crea un proyecto de TIA Portal y añade una CPU S7-1200 y un panel HMI KTP700"

**Secuencia de herramientas**:
```
1. Connect
2. CreateProject(directoryPath, projectName)
3. AddDeviceWithFallback(preferredMlfb="", family="S7-1200", deviceName="PLC_1")
4. AddHardwareCatalogDeviceWithProbe(keyword="KTP700 Basic PN", deviceName="HMI_KTP700_1")
5. GetProjectTree                          ← registrar las rutas de PLC/HMI
6. ConnectDeviceNodesToProfinetSubnet(firstRootPath="PLC_1", secondRootPath=<nodo HMI del árbol>, subnetName="PN_IE_1")
7. SaveProject
```

**Criterio de éxito**: GetProjectTree muestra PLC_1 y HMI_KTP700_1 en la misma subred

**Tratamiento de errores**:
- AddDeviceWithFallback falla → buscar el MLFB exacto con SearchHardwareCatalog y después usar AddDevice
- ConnectDeviceNodesToProfinetSubnet falla → comprobar la ruta del puerto con GetDeviceItemTree y probar EnsureSubnet + AttachDeviceNodeToSubnet

**Estado**: `manual-derived`

---

## 2. Abrir un proyecto existente y explorar su estructura

**El usuario dice**: "Abre el proyecto D:\Projects\MyPlant.ap21 y muestra su contenido"

**Secuencia de herramientas**:
```
1. Connect
2. OpenProject(path="D:\Projects\MyPlant.ap21")
3. GetProjectTree                          ← vista general
4. GetSoftwareTree(softwarePath="PLC_1")   ← lista de bloques PLC
5. GetHmiProgramInfo(softwarePath="HMI_RT_1")  ← lista de pantallas HMI
```

**Criterio de éxito**: GetProjectTree devuelve un árbol no vacío y GetSoftwareTree enumera los bloques

**Nota**: softwarePath debe leerse del resultado de GetProjectTree; no debe adivinarse

**Estado**: `verified`

---

## 3. Añadir un dispositivo hardware PROFINET y configurar la red

**El usuario dice**: "Añade un codificador AFM60A al proyecto y conéctalo a la red PROFINET de PLC_1"

**Secuencia de herramientas**:
```
1. SearchInstalledGsdDevices(keyword="AFM60A")   ← confirmar que GSD está instalado
2. AddGsdDeviceWithProbe(keyword="AFM60A", deviceName="ENC_AFM60A_1")
3. GetProjectTree                                 ← obtener la ruta del dispositivo
4. ConnectDeviceNodesToProfinetSubnet(
     firstRootPath="PLC_1",
     secondRootPath=<ruta del puerto IE de ENC_AFM60A_1 en el árbol>
   )
5. SaveProject
```

**Criterio de éxito**: ConnectDeviceNodesToProfinetSubnet devuelve subnetName y nodePath no vacíos

**Tratamiento de errores**: GSD no está instalado → importar GSDML manualmente en TIA Portal y volver a intentarlo

**Estado**: `manual-derived`

---

## 4. Crear un bloque de función PLC (FB) y escribir lógica SCL

**El usuario dice**: "Crea un bloque de función llamado FB_MotorControl con entradas Start/Stop y salida Motor_On"

**Secuencia de herramientas**:
```
1. GetSoftwareTree(softwarePath="PLC_1")   ← confirmar la ruta de destino
2. PlcBuildAndImport(
     kind="fb",
     softwarePath="PLC_1",
     json={
       "blockName": "FB_MotorControl",
       "blockNumber": 10,
       "inputs": [
         {"name": "Start", "datatype": "Bool"},
         {"name": "Stop",  "datatype": "Bool"}
       ],
       "outputs": [
         {"name": "Motor_On", "datatype": "Bool"}
       ],
       "statics": [
         {"name": "State", "datatype": "Bool"}
       ],
       "structuredText": {
         "operations": [
           {"op": "if",        "condition": "Start"},
           {"op": "assignment","target": "State", "literalValue": "TRUE"},
           {"op": "endif"},
           {"op": "if",        "condition": "Stop"},
           {"op": "assignment","target": "State", "literalValue": "FALSE"},
           {"op": "endif"},
           {"op": "assignment","target": "Motor_On", "literalValue": "#State"}
         ]
       }
     },
     dryRun=true                           ← validar primero
   )
3. PlcBuildAndImport(..., dryRun=false, compileAfter=true)  ← importar definitivamente
4. CompileAndDiagnosePlc(softwarePath="PLC_1")
5. GetBlockInfo(softwarePath="PLC_1", blockPath="Program blocks/FB_MotorControl")
```

**Criterio de éxito**: CompileAndDiagnosePlc presenta errors=0 y GetBlockInfo devuelve IsConsistent=true

**Tratamiento de errores**: Error de compilación → exportar al directorio de trabajo con ExportBlock → comprobar la definición de la interfaz XML → corregir y ejecutar de nuevo PlcBuildAndImport

**Estado**: `manual-derived`

---

## 5. Exportar en bloque el programa PLC y volver a importarlo tras modificarlo

**El usuario dice**: "Exporta todos los bloques de PLC_1 a D:\Export y vuelve a importarlos tras modificarlos"

**Secuencia de herramientas (exportación)**:
```
1. CompileAndDiagnosePlc(softwarePath="PLC_1")    ← es necesario compilar antes de exportar
2. ExportBlocks(softwarePath="PLC_1",
                exportPath="D:\Export",
                regexName="",
                preservePath=true)
```

**Secuencia de herramientas (reimportación tras la modificación)**:
```
3. ImportPlcProgramFromDirectory(
     softwarePath="PLC_1",
     importDirectory="D:\Export",
     compile=true
   )
4. CompileAndDiagnosePlc(softwarePath="PLC_1")
5. SaveProject
```

**Criterio de éxito**: ImportPlcProgramFromDirectory informa importedBlocks > 0 y la compilación tiene errors=0

**Nota**: Al modificar XML no cambies el número de bloque (BlockNumber), pues se crearían bloques duplicados

**Estado**: `manual-derived`

---

## 6. Crear un bloque de datos global PLC (GlobalDB) y una tabla de variables

**El usuario dice**: "Crea un DB llamado DB_MotorData con las variables Motor.Start, Motor.Stop y Motor.Speed, y después crea la tabla de variables de E/S correspondiente"

**Secuencia de herramientas**:
```
1. PlcBuildAndImport(kind="globaldb", softwarePath="PLC_1", json={
     "dbName": "DB_MotorData",
     "dbNumber": 1,
     "staticMembers": [
       {"name": "Start", "datatype": "Bool", "startValue": "false"},
       {"name": "Stop",  "datatype": "Bool", "startValue": "false"},
       {"name": "Speed", "datatype": "Real", "startValue": "0.0"}
     ]
   }, dryRun=false, compileAfter=false)

2. PlcBuildAndImport(kind="tagtable", softwarePath="PLC_1", json={
     "tableName": "IO_Tags",
     "tags": [
       {"name": "StartBtn",  "dataTypeName": "Bool", "logicalAddress": "%I0.0"},
       {"name": "StopBtn",   "dataTypeName": "Bool", "logicalAddress": "%I0.1"},
       {"name": "MotorOut",  "dataTypeName": "Bool", "logicalAddress": "%Q0.0"}
     ]
   }, dryRun=false, compileAfter=false)

3. CompileAndDiagnosePlc(softwarePath="PLC_1")
4. SaveProject
```

**Criterio de éxito**: Ambas llamadas a PlcBuildAndImport tienen éxito y la compilación presenta errors=0

**Estado**: `manual-derived`

---

## 7. Crear una pantalla Unified HMI (botones, indicador y campo de E/S)

**El usuario dice**: "Crea en HMI_RT_1 una pantalla llamada MotorCtrl con botones de arranque y parada y un indicador de funcionamiento"

**Secuencia de herramientas**:
```
1. GetHmiProgramInfo(softwarePath="HMI_RT_1")     ← confirmar que es Unified HMI
2. EnsureUnifiedHmiConnection(
     hmiSoftwarePath="HMI_RT_1",
     connectionName="HMI_Connection_1",
     plcName="PLC_1"
   )
3. EnsureUnifiedHmiScreen(hmiSoftwarePath="HMI_RT_1", screenName="MotorCtrl")
4. EnsureUnifiedHmiTagTable(hmiSoftwarePath="HMI_RT_1", tagTableName="默认变量表")   ← "默认变量表" es el nombre de la tabla predeterminada en TIA con interfaz en chino; usa el nombre real de tu instalación
5. EnsureUnifiedHmiTag(hmiSoftwarePath="HMI_RT_1", tagTableName="默认变量表",
     tagName="StartPB", hmiDataType="Bool", plcName="PLC_1", plcTag="DB_MotorData.Start")
6. EnsureUnifiedHmiTag(... tagName="StopPB",  plcTag="DB_MotorData.Stop")
7. EnsureUnifiedHmiTag(... tagName="RunOut",  plcTag="DB_MotorData.Speed")
8. BuildUnifiedHmiLayoutDesignJson(layoutJson={
     "grid": true, "columns": 3, "cellWidth": 160, "cellHeight": 60, "gap": 12,
     "items": [
       {"name": "BTN_Start", "type": "Button",    "row": 0, "col": 0, "text": "Arrancar"},
       {"name": "BTN_Stop",  "type": "Button",    "row": 0, "col": 1, "text": "Parar"},
       {"name": "LMP_Run",   "type": "Rectangle", "row": 0, "col": 2, "text": "Marcha"}
     ]
   })
9. ApplyUnifiedHmiLayout(hmiSoftwarePath="HMI_RT_1", screenName="MotorCtrl")
10. SaveProject
```

**Criterio de éxito**: GetHmiScreens contiene "MotorCtrl" y ApplyUnifiedHmiLayout devuelve success=true

**Estado**: `manual-derived`

---

## 8. Vincular una variable PLC a un control HMI (dinamización)

**El usuario dice**: "Vincula el indicador LMP_Run de la pantalla MotorCtrl a la variable PLC DB_MotorData.Start"

**Secuencia de herramientas**:
```
1. EnsureUnifiedHmiTag(hmiSoftwarePath="HMI_RT_1", tagTableName="默认变量表",
     tagName="StartPB", hmiDataType="Bool",
     plcName="PLC_1", plcTag="DB_MotorData.Start")
2. EnsureUnifiedHmiDynamization(
     hmiSoftwarePath="HMI_RT_1",
     screenName="MotorCtrl",
     itemName="LMP_Run",
     propertyName="BackgroundColor"     ← o propiedades como Visible/Text
   )
3. BindUnifiedHmiTagDynamization(
     hmiSoftwarePath="HMI_RT_1",
     screenName="MotorCtrl",
     itemName="LMP_Run",
     propertyName="BackgroundColor",
     tagName="StartPB"
   )
4. SaveProject
```

**Criterio de éxito**: DescribeHmiScreenItem muestra la dinamización vinculada en las propiedades de LMP_Run

**Estado**: `probe-required`

---

## 9. Supervisar valores de variables PLC en línea y en solo lectura

**El usuario dice**: "Lee el valor actual de DB_MotorData.Speed en PLC_1"

**Secuencia de herramientas**:
```
1. PlanOnlineReadOnlyMonitoring(softwarePath="PLC_1", tags=["DB_MotorData.Speed"])
   ← comprobación previa sin conexión para confirmar que la ruta es válida
2. ProbePlcMonitorOnlineCapabilities(softwarePath="PLC_1")
   ← sondear la estructura de la API en línea
3. GetPlcWatchTables(softwarePath="PLC_1")
   ← buscar la tabla de observación que contiene la variable de destino
4. ReadPlcWatchTableCurrentValuesReadOnly(softwarePath="PLC_1", watchTableName=<nombre de la tabla>)
```

**Criterio de éxito**: ReadPlcWatchTableCurrentValuesReadOnly devuelve CurrentValue no vacío

**Limitación importante**: Esta receta es de supervisión de solo lectura y no permite escribir valores de variables PLC

**Estado**: `probe-required`

---

## 10. Compilar el PLC y diagnosticar errores

**El usuario dice**: "Compila PLC_1 y revisa los errores que haya"

**Secuencia de herramientas**:
```
1. CompileAndDiagnosePlc(softwarePath="PLC_1")
2. Evaluar el resultado:
   - errors=0, warnings=0 → terminado; ejecutar SaveProject
   - errors=0, warnings>0 → comunicar las advertencias y preguntar si deben corregirse
   - errors>0 →
     a. leer blockName y message de cada error
     b. ExportBlock(softwarePath="PLC_1", blockPath=<ruta del bloque con error>, exportPath=<directorio de trabajo>)
     c. revisar el contenido XML y localizar problemas de interfaz o lógica
     d. corregir con ComposePlcFbBlockXml / BuildPlcGlobalDbXml
     e. ImportBlock(softwarePath="PLC_1", importPath=<archivo corregido>)
     f. repetir CompileAndDiagnosePlc hasta obtener errors=0
3. SaveProject
```

**Criterio de éxito**: CompileAndDiagnosePlc errors=0

**Estado**: `verified`

---

## 11. Validar antes de la publicación (suite sin conexión)

**El usuario dice**: "El proyecto está listo para publicarse; ejecuta la validación"

**Secuencia de herramientas**:
```
1. RunOfflineReleaseValidationSuite(
     workspaceRoot="<directorio raíz del repositorio>",
     reportDirectory="<directorio de salida de informes>"
   )
2. BuildReleaseDiagnosticReport(offlineReleaseSuiteJsonPath=<JSON generado en el paso anterior>)
3. BuildReleaseRunbook(offlineReleaseSuiteJsonPath=<JSON>)
4. BuildReleaseManifest(offlineReleaseSuiteJsonPath=<JSON>)
5. Revisar las entradas pass/fail del informe, corregir todos los fallos y volver a ejecutar
```

**Criterio de éxito**: Todas las comprobaciones tienen status=pass

**Nota**: La suite sin conexión no se conecta a TIA Portal y puede ejecutarse en un entorno sin TIA Portal

**Estado**: `manual-derived`

---

## 12. Inicializar un programa PLC en un proyecto nuevo a partir de plantillas del paquete de entrega

**El usuario dice**: "Importa las plantillas PLC genéricas del paquete de entrega al proyecto nuevo"

**Secuencia de herramientas**:
```
1. GetSoftwareTree(softwarePath="PLC_1")   ← confirmar la estructura del PLC de destino
2. Leer templates/plc/plcbuild-json/*.json
3. Para cada plantilla, ejecutar PlcBuildAndImport(
     softwarePath="PLC_1",
     kind="<kind de la plantilla>",
     json="<cadena serializada del campo json de la plantilla>",
     dryRun=true
   )
4. Cuando todas las comprobaciones dryRun pasen, ejecutar con dryRun=false en el orden tagtable → udt → globaldb → fc → fb
5. CompileAndDiagnosePlc(softwarePath="PLC_1")
6. SaveProject
```

**Red de llamada LAD**:
```
Leer templates/plc/lad-recipes/lad_call_recipes.json
Usar BuildFlgNetCallXml para generar el XML de la red de llamada
Revisar el XML y después elegir la ruta adecuada de importación mediante ImportBlock o de bloques compuestos
```

**Criterio de éxito**: La compilación presenta errors=0 y GetSoftwareTree muestra los nombres de los bloques de plantilla

**Estado**: `manual-derived`

---

## 13. Compilar y descargar el programa en la CPU (flujo completo de despliegue)

**El usuario dice**: "El programa ya está modificado; descárgalo en PLC_1"

**Secuencia de herramientas**:
```
1. Connect
2. OpenProject(projectPath)
3. GetOnlineState(softwarePath="PLC_1")        ← comprobar el estado de conexión (opcional)
4. CompileSoftware(softwarePath="PLC_1")       ← compilar y comprobar que no haya errores
5. CheckDownloadReadiness(softwarePath="PLC_1") ← comprobar previamente la red y la configuración
   └─ Si Ready=false, revisar primero Issues y resolver los problemas de red
6. DownloadToPlc(
     softwarePath="PLC_1",
     keepActualValues=true,          ← conservar los valores actuales de los DB (valor predeterminado seguro)
     consistentBlocksOnly=true,
     startAfterDownload=true
   )
7. GetOnlineState(softwarePath="PLC_1")        ← verificar el estado en línea tras la descarga
8. SaveProject
```

**Criterio de éxito**: `DownloadToPlc` devuelve `State=Success` o `State=Warning` (sin Error), y `GetOnlineState` devuelve `State=Online`

**Advertencia de seguridad**:
- La CPU se detendrá brevemente durante la descarga; confirmar la seguridad de la instalación antes de ejecutarla
- `keepActualValues=false` restablece todos los valores actuales de los DB de forma irreversible; usar con precaución
- Antes de descargar, `CompileSoftware` debe finalizar correctamente

**Estado**: `manual-derived`

---

## 14. Depuración en línea: forzar o escribir valores de variables

**El usuario dice**: "Fuerza DB1.DBX0.0 a TRUE para hacer una prueba"

**Secuencia de herramientas (forzado continuo)**:
```
1. Connect
2. OpenProject(projectPath)
3. GetOnlineState(softwarePath="PLC_1")      ← confirmar que está en línea
4. SetForceTableEntry(
     softwarePath="PLC_1",
     tableName="Debug_FT",
     address="DB1.DBX0.0",
     forceValue="TRUE"
   )
5. GetPlcForceTables(softwarePath="PLC_1")   ← confirmar que la tabla se ha actualizado
   ← El forzado se aplica automáticamente cuando TIA Portal está en línea
```

**Secuencia de herramientas (escritura única)**:
```
4. SetWatchTableModifyValue(
     softwarePath="PLC_1",
     tableName="Debug_WT",
     address="DB1.DBX0.0",
     modifyValue="TRUE",
     trigger="OnceOnlyAtStart"          ← escribir una sola vez al inicio del ciclo
   )
```

**Eliminar el forzado**:
```
─ Eliminar manualmente las entradas de la tabla de forzado en la interfaz de TIA Portal (la API pública no admite eliminarlas mediante programación)
─ O bien: ejecutar DownloadToPlc elimina automáticamente todos los forzados
```

**Criterio de éxito**: `SetForceTableEntry` devuelve un Message que contiene "ForceValue set" y la variable muestra el valor forzado cuando TIA Portal está en línea

**Advertencia de seguridad**:
- El forzado anula la lógica del PLC y puede provocar movimientos inesperados de la máquina
- Forzar variables relacionadas con la seguridad solo en un entorno seguro (simulación o equipo aislado)
- Tras la depuración, desconectar la conexión en línea o volver a descargar para eliminar el forzado

**Estado**: `manual-derived`

---

## 15. Actualizar textos de alarma en bloque (importación multilingüe de Excel)

**El usuario dice**: "Importa a TIA Portal los textos de alarma traducidos al chino y al inglés"

**Secuencia de herramientas**:
```
1. Connect
2. OpenProject(projectPath)
3. ExportAlarmTextLists(
     softwarePath="PLC_1",
     exportPath="C:\\Temp\\AlarmTexts_backup.xlsx"
   )                                          ← hacer primero una copia de seguridad
4. ImportAlarmTextLists(
     softwarePath="PLC_1",
     importPath="C:\\Work\\AlarmTexts_CN_EN.xlsx"
   )                                          ← importar el Excel traducido
5. CompileSoftware(softwarePath="PLC_1")      ← validar la configuración de alarmas
6. SaveProject
```

**Herramientas complementarias**:
- `ExportAlarmClasses` / `ImportAlarmClasses` — definiciones de clases de alarma (gravedad/color)
- `ExportAlarmInstanceTexts` — exportar textos de alarma por instancia (incluye las columnas InfoText y AlarmClass)

**Formato de Excel**: El XLSX exportado contiene una columna por idioma y la primera columna contiene el ID/la dirección; editar las columnas de texto y volver a importar

**Criterio de éxito**: `ImportAlarmTextLists` devuelve `State=OK` y la compilación no presenta errores relacionados con alarmas

**Estado**: `manual-derived`

---

## 16. Configurar la interfaz de servidor OPC UA

**El usuario dice**: "Habilita el servidor OPC UA para PLC_1 y exporta la definición de la interfaz"

**Secuencia de herramientas**:
```
1. Connect
2. OpenProject(projectPath)
3. GetOpcUaConfig(softwarePath="PLC_1")       ← consultar la lista de interfaces existentes
4. SetOpcUaInterfaceEnabled(
     softwarePath="PLC_1",
     interfaceName="<nombre de ServerInterface>",   ← obtener el nombre del resultado del paso 3
     enabled=true,
     interfaceType="ServerInterface"
   )
5. DownloadToPlc(softwarePath="PLC_1")         ← descargar para aplicar la configuración de habilitación
6. ExportOpcUaInterface(
     softwarePath="PLC_1",
     interfaceName="<nombre>",
     exportPath="C:\\Temp\\OpcUa_PLC1.xml"
   )                                           ← exportar la definición de interfaz para uso del cliente
7. SaveProject
```

**Importar una interfaz personalizada**:
```
4. ImportOpcUaInterface(
     softwarePath="PLC_1",
     importPath="C:\\Work\\MyOpcUaInterface.xml",
     interfaceType="ServerInterface"
   )
5. SetOpcUaInterfaceEnabled(softwarePath="PLC_1", interfaceName="MyOpcUaInterface", enabled=true)
6. DownloadToPlc(softwarePath="PLC_1")
```

**Criterio de éxito**: `GetOpcUaConfig` muestra `Enabled=true` para la interfaz de destino y, tras una descarga correcta, se puede conectar al puerto OPC UA de la CPU (4840 por defecto)

**Estado**: `manual-derived`

---

## Apéndice: códigos de error frecuentes y su tratamiento

| Código de error | Significado | Tratamiento |
|--------|------|---------|
| `NotConnected` | No hay conexión con TIA Portal | Llamar primero a Connect |
| `ProjectNotOpen` | No hay ningún proyecto abierto | Llamar a OpenProject o CreateProject |
| `InvalidParams` | Ruta no válida o parámetros incorrectos | Obtener la ruta correcta con GetSoftwareTree/GetProjectTree |
| `NotFound` | El bloque/dispositivo/variable no existe | Confirmar el nombre con GetBlocks/GetDevices |
| `CompileError` | Error de compilación | Seguir el procedimiento de diagnóstico de la receta 10 |
| `ExportFailed` | El bloque es inconsistente y no se puede exportar | Ejecutar primero CompileAndDiagnosePlc |
| `HardwareCatalogNotFound` | No se ha encontrado el modelo de hardware | Confirmar primero el MLFB con SearchHardwareCatalog |
| `TiaSessionContention` | Conflicto de sesiones | No ejecutar simultáneamente el servicio MCP y la sonda CLI |
