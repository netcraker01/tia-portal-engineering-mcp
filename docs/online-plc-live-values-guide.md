# Lectura de valores en tiempo real en línea: guía de uso (solo lectura, sin modificar el PLC)

> Esta guía explica cómo usar la herramienta para **leer en línea los valores actuales de variables del PLC**, por ejemplo la posición de un eje, el valor de un latido o el estado de una parada de emergencia.
>
> **Todo el proceso es de solo lectura**: no escribe, descarga ni fuerza valores, y no cambia el modo de funcionamiento de la CPU; es seguro para equipos en funcionamiento.
>
> Dirigida a ingenieros que usan TIA Portal y quieren consultar rápidamente los valores actuales con ayuda de IA.

---

## 1. Principio básico

La interfaz de ingeniería del PLC (TIA Openness) sirve para modificar proyectos y **no permite leer valores en tiempo real**. Para leerlos se conecta directamente a la CPU mediante un **canal de ejecución**:

```text
                 ┌── Protocolo S7 (puerto 102) ────────────────┐
 Servicio IA/MCP ├── OPC UA (puerto 4840) ─────────────────────┤──→ Lectura directa de valores actuales en la CPU
                 └── Tabla de observación (direcciones) + S7 ──┘
```

Por tanto, **leer valores no depende de que el proyecto esté abierto** (véase la sección 5).

---

## 2. Herramientas y usos

| Herramienta | Función | Cuándo usarla |
|---|---|---|
| **ReadPlcLiveValuesS7** | La más rápida: lee directamente la CPU mediante direcciones absolutas | Cuando se conocen las direcciones y se necesita rapidez (decenas a cientos de ms). Es la primera opción |
| **ReadPlcLiveValuesOpcUa** | Lee mediante NodeId de OPC UA | Para leer mediante nombres simbólicos o leer estructuras y arrays |
| **MonitorWatchTableLiveS7** | Lee los puntos de una tabla de observación creada en TIA | Para leer toda una tabla de observación existente de una sola vez |
| **ProbeS7CpuIdentity** | Se conecta y lee el modelo y número de serie de la CPU | Para confirmar que la IP corresponde al PLC de destino antes de leer |
| **TraceTagCause** | Analiza sin conexión por qué una variable tiene un valor o quién escribe en ella | Para investigar causas como «¿por qué el código de fallo es 1?» |

> `ReadPlcWatchTableCurrentValuesReadOnly` lee mediante Openness las definiciones de entradas de la tabla de observación (dirección, nombre y formato), pero **no obtiene valores actuales**; para eso se utilizan S7 u OPC UA como se indica arriba.

---

## 3. Formato de las direcciones

### Direcciones absolutas S7 (ReadPlcLiveValuesS7)

| Formato | Significado |
|---|---|
| `M0.0` | Bit de memoria M0.0 (Bool) |
| `MW12` / `MD14` | Palabra / doble palabra M |
| `DB34.DBX98.1` | Bit 1 del byte 98 de DB34 (Bool) |
| `DB34.DBD116:DINT` | Doble palabra en el desplazamiento 116 de DB34, leída como entero **con signo** |
| `DB10.DBD0:REAL` | Doble palabra en el desplazamiento 0 de DB10, leída como **punto flotante** |
| `IW76` / `QW72` | Palabra de entrada / salida |

El sufijo de tipo es opcional: `REAL` (punto flotante), `DINT/INT/SINT` (con signo), `DWORD/WORD/BYTE` (sin signo). Si se omite, se usa por defecto un valor sin signo según el ancho de la dirección.

### NodeId de OPC UA (ReadPlcLiveValuesOpcUa)

Véase «Qué es un NodeId» en la sección 6. Dos formatos habituales:

- Cadena (sin crear una interfaz): `ns=3;s="数据"."DATA"`
- Número (asignado automáticamente por la interfaz del servidor): `ns=4;i=13`

---

## 4. Requisitos previos en el PLC

### Lectura mediante S7 (puerto 102)

1. Propiedades de la CPU → protección y seguridad → mecanismos de conexión → **✅ permitir acceso de comunicación PUT/GET desde interlocutores remotos**.
2. El **DB debe ser no optimizado** (acceso estándar) para leer por desplazamiento absoluto; un DB optimizado no tiene desplazamientos fijos.
   - En las propiedades del DB, desmarca el acceso optimizado al bloque.
   - **Las áreas M / I / Q no tienen esta restricción**.

### Lectura mediante OPC UA (puerto 4840)

1. Propiedades de la CPU → **OPC UA → servidor → ✅ activar servidor OPC UA**.
2. Las CPU 1200/1500 necesitan una **licencia de ejecución SIMATIC OPC UA**; sin ella se pueden configurar, pero no ejecutar el servidor.
3. Las variables pueden exponerse mediante el espacio de nombres estándar, disponible por defecto, o mediante una interfaz de servidor propia (véase la sección 6).

---

## 5. ¿Se pueden leer valores sin abrir el proyecto?

**Sí, siempre que se conozca la dirección o el NodeId.**

| Método | ¿Funciona sin abrir el proyecto? | Explicación |
|---|---|---|
| S7 `ReadPlcLiveValuesS7` | ✅ Sí | Conecta directamente a la CPU, utiliza direcciones absolutas y no depende de TIA |
| OPC UA `ReadPlcLiveValuesOpcUa` | ✅ Sí | Conecta directamente a la CPU, utiliza NodeId y no depende de TIA |
| Tabla de observación `MonitorWatchTableLiveS7` | ⚠️ El proyecto debe estar abierto para obtener las direcciones | Primero obtiene las direcciones de la tabla mediante Openness y después lee los valores mediante S7 |
| Análisis causal `TraceTagCause` | ❌ Debe estar abierto | Necesita exportar y analizar los bloques de código |

**Distinción importante: el PLC solo tiene direcciones y valores, no nombres simbólicos.**

Un nombre como `Rec_Data.HeartBeat` solo existe en el proyecto TIA; la CPU conoce `%DB34.DBD116`.

- Para **leer valores** no hace falta abrir el proyecto.
- El proyecto solo se necesita para **traducir un nombre simbólico a una dirección**. Si se registra el resultado, no se necesita el proyecto para lecturas posteriores.

> Consejo: pide a la IA que exporte una tabla de correspondencia «nombre simbólico ↔ dirección ↔ NodeId» para los puntos que consultas habitualmente; así podrás leerlos con el proyecto cerrado.

---

## 6. Qué es un NodeId y dónde se configura en el PLC

Un NodeId es la **dirección de un valor** en OPC UA. Cumple una función equivalente a `%DB34.DBD116` en S7, con otra sintaxis:

```text
ns=4 ; i=13
└┬┘   └┬─┘
Espacio de nombres  Identificador (i=número / s=cadena)
```

En los PLC Siemens hay dos fuentes de NodeId:

**① Espacio de nombres estándar (automático, sin configuración)**

Tras activar el servidor OPC UA, cada variable tiene automáticamente un **NodeId de cadena** igual a su ruta simbólica:

```text
ns=3;s="数据"."DATA"
ns=3;s="Machine_ComData"."Rec_Data"."HeartBeat"
```

Conociendo el nombre simbólico se puede construir el NodeId **sin crear una interfaz**.

**② Interfaz de servidor (selección de variables y asignación automática de NodeId numérico)**

Árbol del proyecto → PLC → **comunicación OPC UA → interfaces de servidor → añadir nueva interfaz de servidor** → arrastra las variables que quieras exponer. TIA asigna automáticamente un NodeId numérico (`ns=4;i=13`).

> El NodeId numérico no se introduce manualmente: se configuran las variables expuestas y el sistema genera el NodeId.

**Cómo consultar el NodeId real**

- Usa un cliente para **explorar** la CPU: no hace falta abrir el proyecto; se solicita directamente la lista de nodos a la CPU.
- O bien, en TIA, usa «interfaz de servidor → exportar»; el XML enumera el NodeId de cada nodo.

---

## 7. Ejemplos habituales

**Consultar posición / frecuencia actuales (más rápido, S7)**

> Usa ReadPlcLiveValuesS7 para leer `DB1.DBD0:DINT`, `DB1.DBD4:DINT` y `DB1.DBX8.1` en 192.0.2.32.

**Leer una tabla de observación completa (S7)**

> Usa MonitorWatchTableLiveS7 para leer `ExampleWatchTable` del PLC `ExamplePLC`, IP 192.0.2.32.

**Leer datos expuestos mediante OPC UA**

> Usa ReadPlcLiveValuesOpcUa para leer `ns=2;i=1` en opc.tcp://192.0.2.32:4840.

**Investigar por qué un código de fallo vale 1**

> Usa TraceTagCause para analizar `FaultCode` del PLC `ExamplePLC`, obtener las redes que escriben y sus condiciones de habilitación, y después usa ReadPlcLiveValuesS7 para comprobar cuál de esas condiciones es True.

> Nota: `ExampleWatchTable`, `ExamplePLC` y `FaultCode` son identificadores ficticios. Sustitúyelos por los nombres exactos del proyecto TIA que vayas a consultar.

---

## 8. Garantías de seguridad

- Las cuatro herramientas de lectura **solo llaman a servicios de lectura**: `ReadArea`/`GetCpuInfo` de S7 y `Read` de OPC UA. **Nunca** llaman a `WriteArea` ni escriben, fuerzan, arrancan o detienen.
- La respuesta incluye `safety:{readOnly:true, writesValues:false, usesForce:false, changesCpuMode:false}` como evidencia.
- Protección de identidad `expectModuleContains`: indica un modelo (por ejemplo, `1211C`) para comprobarlo antes de leer. Si no coincide, se interrumpe la operación y se evita leer otro PLC por error.
- Los ejemplos anteriores son sintéticos y no documentan una instalación o red de producción. Valida las lecturas primero en un PLC de prueba; estas herramientas están diseñadas para lectura y no deben ejecutarse contra un sistema de producción sin la autorización y verificación correspondientes.

---

## 9. Rendimiento y observaciones

- **S7**: una operación de ida y vuelta tarda de decenas a cientos de ms; es la opción más rápida para consultas frecuentes.
- **OPC UA**: las sesiones se **almacenan y reutilizan por endpoint**. La primera conexión tarda aproximadamente 1,7 s; las siguientes lecturas, unos 150–220 ms cada una.
- Es normal que un contador de **latido** cambie en cada lectura, ya que se incrementa continuamente.
- Para explorar o leer mediante OPC UA **no hace falta nada más que la licencia Runtime**, pero el propio servidor necesita esa licencia para funcionar.

---

## 10. Resolución de problemas de lectura

| Síntoma | Causa / solución |
|---|---|
| S7 no conecta (puerto 102) | PUT/GET no está activado en la CPU, la IP o subred no es accesible, o el cortafuegos bloquea el puerto 102 |
| S7 informa «Address out of range» al leer un DB | El DB no existe, está optimizado (cámbialo a no optimizado) o el desplazamiento está fuera de rango |
| S7 lee el símbolo correcto pero el valor parece incorrecto | Tipo incorrecto: añade `:DINT/:INT` para valores con signo o `:REAL` para punto flotante |
| OPC UA no conecta (puerto 4840) | El servidor OPC UA no está activado o falta la licencia OPC UA |
| Un nodo OPC UA informa «Bad status» | El NodeId es incorrecto o la variable no está expuesta en la interfaz o el espacio de nombres estándar |
| La tabla de observación devuelve 0 entradas | La tabla está vacía o el proyecto no está abierto (obtener direcciones requiere Openness) |
| La protección de identidad interrumpe la operación | El modelo de CPU no coincide con `expectModuleContains`; confirma que la IP corresponde al PLC de destino |

---

## Apéndice: contraste con la tabla de observación de TIA

En un equipo real se contrastaron los valores en tiempo real de la tabla de observación y los DB de TIA mediante tres métodos, con resultados coincidentes:

- **Array de datos DB15**: S7 y OPC UA coincidieron **byte por byte** en el mismo instante (por ejemplo, `DA C1 56 1F 53 01 04 E0`) y con lo mostrado por la tabla de observación de TIA.
- **DB34 Rec_Data**: `EMG_STOP`=True y `DownAllow`=1 coincidieron con TIA; `HeartBeat` es un latido autoincremental y se lee su valor instantáneo.
- **En el mismo instante**, la lectura S7 de `DB34.DBD116` y la lectura OPC UA de `Rec_Data.HeartBeat` dieron **el mismo valor**, lo que demuestra que ambos canales leían los mismos datos en tiempo real.

> Las políticas de seguridad relacionadas están en [`online-monitoring-safety.md`](online-monitoring-safety.md); los límites de Openness, en [`openness-limitations.md`](openness-limitations.md).
