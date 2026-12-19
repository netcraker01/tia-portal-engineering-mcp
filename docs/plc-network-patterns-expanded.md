# Ampliación de programas PLC: patrones de redes e instrucciones

Esta página complementa `docs/basic-plc-template-library.md` y `tools/tiaportal-mcp/skill/SKILL.md` (LAD §9–11, SCL §10) con **estructuras de red habituales** y **posibles ampliaciones de instrucciones**, para ampliar segmentos de programa con `PlcBuildAndImport` / `ImportBlock` / SCL externo sin acumular repeticiones innecesarias.

## 1. LAD: patrones recomendados de división en redes

| Segmento de red | Contenido habitual | Indicaciones sobre instrucciones |
|--------|-----------|-----------|
| Habilitación y enclavamiento | Parada de emergencia, modo, permiso | Contactos en serie → `Coil` / `SCoil` / `RCoil` |
| Señales analógicas y límites | Consigna, límites superior e inferior | `Gt`/`Lt`/`Move`/`Add`/`Sub`/`Mul`/`Div` |
| Temporización y flancos | Eliminación de rebotes, pulsos | **TON/TOF/TP** solo en **FB.Static** o **DB global** (véase SKILL: no usar FC.Temp con F-CPU) |
| Cadena de comparaciones | Varios umbrales | Combinación de `Eq`/`Ne`/`Ge`/`Le` + caja OR `O` |
| Conversión de tipos de datos | Entero ↔ real | `Convert` (SrcType/DestType) |

**Ampliación recomendada**: a partir de los archivos `MCPVerify_FC_LAD*.xml` existentes, copia cada red, cambia su nombre y sus operandos y añade redes independientes para, por ejemplo, retención de alarmas, contador de horas de funcionamiento o matriz de enclavamientos. Cada red debe tener una sola responsabilidad.

## 2. SCL: DSL de `PlcBuildAndImport` y funciones fuera del DSL

- El DSL admite `assignment`, `if`/`else`/`endif`, `line` (tokens libres) y `elsif` (condición de un **solo Bool**).
- **No admite** `FOR`/`WHILE`/`CASE`, entre otros → usa **`.scl` externo + ImportPlcExternalSource + Generate** o **escribe en TIA y después ejecuta ExportBlock**.

**Ampliación recomendada**: divide el proceso en varios **FC**, por ejemplo `FC_AlarmLatch`, `FC_ScaleReal` y `FC_Ramp`, cada uno de 30 a 80 líneas SCL, y llámalos secuencialmente desde OB/Main. Esto facilita la compilación y descarga frente a una lógica enorme en un único FC.

## 3. Uso junto con proyectos de referencia (`reference`)

Abre, por ejemplo, `reference\Siemens Standard Template V5_V21\*.ap21` y busca en TIA:

- Uso de bloques como `TON`, `CTU`, `MOVE`, `SEL`, `LIMIT`, `NORM_X` y `SCALE_X`.
- Alarmas multilingües y estructura de DB de interfaz para objetos tecnológicos.

Alinear los **nombres de los miembros del DB de interfaz** con `templates/plc/plcbuild-json/db_hmi_interface.json` puede reducir las ambigüedades de símbolos al vincular HMI.

## 4. Bloques existentes en el plano y ampliaciones recomendadas

| Existente (`templates/plc/plcbuild-json`) | Posible ampliación |
|----------------------------------------|------------|
| `fb_timer_counter_demo` | Añadir **CTU en cascada** y valores predefinidos procedentes del DB de HMI |
| `fb_step_sequence_demo` | Añadir pasos de **enclavamiento**, tiempo de espera y alarma |
| `fc_math_compare_demo` | Añadir **cadenas de comparación Real** y un patrón de banda muerta con `ABS` (implementado en SCL) |

Las ampliaciones concretas de JSON dependen del proceso del proyecto. Esta página solo establece principios de **estructura y selección de instrucciones**, para evitar generar bloques únicos de miles de líneas difíciles de mantener.
