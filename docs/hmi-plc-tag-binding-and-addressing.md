# Vinculación de variables HMI ↔ PLC (direcciones absolutas por defecto)

Este paquete utiliza **direcciones absolutas** para conectar las variables de WinCC Unified con el PLC. Motivos:
- Tras entregar el proyecto, las **direcciones absolutas son únicas, legibles y verificables**.
- En la automatización con MCP / Openness, la **vinculación simbólica** depende del acceso optimizado, el controlador de comunicación y la resolución de nombres, entre otros factores, por lo que es más probable que aparezca texto rojo.
- Las direcciones absolutas requieren un DB global de **acceso no optimizado** en el PLC, de acuerdo con la práctica habitual de entrega del equipo.

## 1. Requisitos previos

| Elemento | Valor |
|----|------|
| DB de interfaz HMI | Nombre: `DB_HMI_Interface`; número: `200`; **`MemoryLayout = Standard` (no optimizado)** |
| Distribución de bytes | Consulta la sección `absoluteLayout` de `templates/plc/plcbuild-json/db_hmi_interface.json` |
| Controlador de comunicación | Consulta `docs/hmi-connection-driver-matrix.md` |
| Subred | Los puertos PN del PLC y la HMI están en la misma subred PROFINET |
| Compilación | 0 errores de compilación en el PLC y 0 en la HMI |

## 1.1 `EnsureUnifiedHmiTag` de MCP y símbolos `DB_…` (defecto de implementación corregido)

Si se pasaba a `plcTag` un **símbolo** como **`DB_HMI_Interface.CmdEnable`** (cuyo nombre de bloque empieza por una letra), las versiones antiguas de `TiaMcpServer` interpretaban erróneamente cualquier cadena que comenzara por `DB` como una dirección absoluta. En consecuencia, establecían el modo de acceso en **Absolute** e introducían todo el símbolo en **Address**; así **no coincidía con la tabla de símbolos del PLC**, lo que provocaba texto rojo o valores sin actualizar.

Regla correcta: un **símbolo** tiene la forma `DB_MyBlock.Member`; una dirección **absoluta** tiene la forma `%DB200.DBX0.0` o `DB200.DBX0.0` (con un número inmediatamente después de `DB`). La comprobación se corrigió en `Portal.cs` → `BindUnifiedHmiTagToPlcSymbol`; utiliza un `TiaMcpServer.exe` **recién compilado**.

## 2. Lista de direcciones absolutas (conforme al plano)

| Variable HMI | Tipo de datos | Dirección absoluta |
|---------|-----------|-----------|
| `HMI_CmdEnable`     | Bool | `%DB200.DBX0.0` |
| `HMI_CmdDisable`    | Bool | `%DB200.DBX0.1` |
| `HMI_CmdReset`      | Bool | `%DB200.DBX0.2` |
| `HMI_CmdApply`      | Bool | `%DB200.DBX0.3` |
| `HMI_StatusActive`  | Bool | `%DB200.DBX1.0` |
| `HMI_StatusError`   | Bool | `%DB200.DBX1.1` |
| `HMI_StatusWarning` | Bool | `%DB200.DBX1.2` |
| `HMI_StepNo`        | Int  | `%DB200.DBW2` |
| `HMI_ValueSetpoint` | Real | `%DB200.DBD4` |
| `HMI_ValueActual`   | Real | `%DB200.DBD8` |
| `HMI_ValueOutput`   | Real | `%DB200.DBD12` |
| `HMI_OutputMin`     | Real | `%DB200.DBD16` |
| `HMI_OutputMax`     | Real | `%DB200.DBD20` |
| `HMI_CounterPreset` | DInt | `%DB200.DBD24` |
| `HMI_CounterValue`  | DInt | `%DB200.DBD28` |

Reglas de distribución de direcciones:

- Bool utiliza direccionamiento por bits dentro del byte (`.0` a `.7`).
- Int ocupa 2 bytes y se alinea a **palabra**; Real / DInt ocupan 4 bytes y se alinean a **doble palabra**.
- Si hay separación entre grupos de Bool, deben conservarse los bits de relleno para la alineación (la plantilla del plano ya reserva `_pad1_0_4` a `_pad1_0_7`).

## 3. Crear variables en MCP (direcciones absolutas)

La implementación actual de `EnsureUnifiedHmiTag` acepta el parámetro `plcTag` (simbólico). Para forzar el uso de direcciones absolutas, sigue este orden:

1. Llama a `EnsureUnifiedHmiTag` para crear la variable inicialmente **sin vinculación PLC**, indicando solo `hmiSoftwarePath`, `tagTableName`, `tagName`, `hmiDataType` y `connectionName`.
2. A continuación, usa `InvokeObject` o `DescribeObject` para escribir la propiedad `LogicalAddress` de esa variable HMI con el valor `%DBn.DBxx.x` / `%DBn.DBWnn` / `%DBn.DBDnn` correspondiente a la tabla anterior.
3. Usa `DescribeHmiTag` para leer `LogicalAddress` y verificarlo.

> Nota: el nombre de `LogicalAddress` puede variar ligeramente entre compilaciones de MCP (por ejemplo, `Address` o `PlcTagSymbolic`). Consulta `DescribeObject(HmiTag)` y selecciona una propiedad de cadena **modificable**.

## 4. Consulta rápida de problemas

| Síntoma | Pasos de resolución |
|------|----------|
| Una variable aparece en rojo | Comprueba el ancho de la dirección, la alineación de bytes y si el DB no optimizado se ha cambiado a optimizado |
| Todas las variables aparecen en rojo | Comprueba CommunicationDriver, Partner, Node, la subred y si el PLC está en línea |
| Cambiar a símbolos en TIA | Depende de los requisitos de la instalación; si vuelves a la vinculación simbólica, asegúrate de que los nombres del DB y sus miembros sean estables |

## 5. Relación con la vinculación simbólica

La vinculación simbólica no es incorrecta; simplemente **no se usa por defecto**. Si el equipo la necesita expresamente (por ejemplo, para un DB de acceso optimizado o para seguir los cambios de nombre de los miembros), debe:

- Confirmar en TIA que los símbolos del PLC compilan correctamente.
- Comprobar que `plcName` en la HMI coincide con el nombre del nodo de software del PLC en `GetProjectTree`.
- Verificar que el estado de resolución en `DescribeHmiTag` ya no aparece en rojo.

Una vez cumplidas estas condiciones, se puede conservar también la dirección absoluta como campo de respaldo para facilitar comprobaciones posteriores.
