---
summary: Evidencia y veredicto de aceptación del sistema de exportación masiva TIA Portal MCP V19
kind: doc
when: Revisar antes de considerar desplegado o aceptar el flujo de exportación PLC V19
env: none
---

# Informe de aceptación — exportación TIA Portal MCP V19

**Veredicto final: APROBADO para la exportación masiva y la transferencia directa Linux→Windows del paquete V19.** La integración se completó el 22-12-2026 sobre una instancia V19 separada: el cliente Python recibió por HTTPS un ZIP generado por `ExportProjectPackage`, y se validaron el manifiesto, los 335 objetos, sus tamaños y hashes, los XML y el CRC. La lista completa de herramientas, las tablas PLC agrupadas y una comparación posterior del `.ap19` siguen fuera de esta aceptación.

Las observaciones de fallo y los estados “pendiente” de las secciones anteriores son el registro histórico previo a la corrección. La evidencia final y los límites de esta aprobación están al final de este informe.

## Alcance y seguridad

La comprobación se hizo contra un proyecto de aceptación abierto en TIA Portal V19. Se invocaron únicamente lecturas y exportaciones a archivos de prueba. **No se modificó ni guardó el proyecto PLC, no se compiló PLC, no se conectó online ni se descargó a hardware.**

**Requisito obligatorio de transferencia remota:** el uso normal del MCP y del cliente de exportación no puede depender de SSH, sshpass, SCP/SFTP, PowerShell remoto, NFS ni carpetas compartidas. El cliente Linux debe invocar la exportación y recibir el ZIP directamente desde el servidor MCP Windows. La comunicación remota debe cifrarse y autenticarse; el listener existente no se expondrá sin autenticación. La descarga debe autorizarse por paquete, limitarse a artefactos del directorio autorizado y validar tamaño, SHA-256 e integridad ZIP antes de guardar de forma persistente en Linux. El cliente no debe necesitar credenciales de usuario Windows. SSH se permite solo para mantenimiento/despliegue, nunca durante la exportación/descarga. No se abrirán puertos públicos ni se alterarán reglas de red sin autorización. La aceptación exige una integración real Linux→MCP Windows sin túnel SSH.

El `.ap19` no pudo volver a hashearse durante esta comprobación: Windows informó que TIA lo mantiene bloqueado. Por tanto, no se afirma una comparación posterior del archivo del proyecto.

## Versiones y despliegue observados

| Componente | Evidencia |
|---|---|
| TIA Portal / Openness | V19; el servidor informó pertenencia al grupo Openness. La ruta de instalación se omite. |
| Dependencia declarada | `Siemens.Collaboration.Net.TiaPortal.Packages.Openness` `19.0.1725520202`, en `tools/tiaportal-mcp/src/TiaMcpServer/TiaMcpServer.V19.csproj`. |
| MCP activo usado en pruebas | V0.0.3; SHA-256 del ejecutable `CB392705BA72D7A0FFD48B2CB58C29C028DE2F06140049DA95A5FDC65CE95358`. Se omiten PID y ruta local. |
| MCP empaquetado observado | `runtime\v19\TiaMcpServer.exe`, versión `0.0.2`, SHA-256 `3D42C42B122BD15AAC8F2F91FB3B984C0DDC1B6E383DCA86CA3FFA1BADE70E36`. |
| Cliente local | Python 3.11.2. |
| Correspondencia fuente-binario | **No demostrada**: el servidor activo expone la herramienta nueva, pero no se obtuvo un build reproducible del árbol fuente actual ni una comparación hash fuente/binario. `dotnet` no está instalado en Linux y el servidor V19 activo no coincide con el binario parcheado identificado durante el desarrollo. |
| Herramientas MCP | `tools/list` del puerto 18777 devolvió 229 herramientas, incluida `ExportProjectPackage`. El manifiesto local declara 234; esa diferencia requiere reconciliación. |

## Requisitos y estado

| Requisito | Estado | Evidencia o limitación |
|---|---|---|
| Exportación masiva sin alterar el proyecto | **Incompleto** | La rutina inicia y exporta objetos, pero la llamada real a `ExportProjectPackage` devuelve `An error occurred invoking 'ExportProjectPackage'.` sin `packageId`, incluso con referencias cruzadas desactivadas. |
| APIs de Openness V19 | **Parcial, real** | Las llamadas reales `ExportBlock`, `ExportType`, `ExportPlcTagTable` y `GetCrossReferences` funcionaron en V19. No se verificó la operación de paquete extremo a extremo. |
| OB, FB, FC y DB | **Parcial** | Las exportaciones individuales de prueba y los XML recuperados están disponibles. El lote registró 5 OB, 54 FB, 12 FC y 83 DB. |
| UDT y miembros | **Parcial** | Se exportó un UDT con miembros y otro con dos referencias anidadas. Once UDT con `/` fallaron en el binario activo. `ExportTypes` sí produjo los 173 XML; el fallback añadido al código fuente no está verificado en el proceso desplegado. |
| Tablas de variables y agrupación | **Parcial** | La exportación directa de una tabla real funcionó. El lote encontró 8 tablas raíz; no había una tabla agrupada con la que probar ese caso. La herramienta existente `GetPlcTagTables` devolvió una lista vacía en esta sesión, aunque la enumeración usada por el lote encontró las 8 tablas. |
| LAD, SCL, interfaces y lógica | **Parcial, con evidencia de contenido** | XML nativo incluye interfaces y código accesible. El FB LAD probado contiene 6 `FlgNet`, 34 `Part`, 80 `Wire` y 25 miembros de interfaz. El FB SCL contiene una unidad SCL y 2.004 accesos. |
| Jerarquía y metadatos | **Incompleto** | Se capturaron rutas de objetos y metadatos individuales. El manifiesto global no se creó desde la herramienta activa. |
| Referencias cruzadas | **Parcial** | `GetCrossReferences` devolvió referencias reales para un FB. En el paquete reensamblado, 316 objetos tienen referencias disponibles y 19 no. No se debe interpretar “sin referencias disponibles” como “sin referencias existentes”. |
| Manifiesto por objeto | **Parcial** | El lote escribió manifiestos individuales antes de fallar; no generó el manifiesto global requerido. |
| ZIP generado por MCP | **Fallido** | El endpoint no devuelve un identificador descargable. El ZIP de evidencia existente se reensambló manualmente en Windows a partir de exportaciones reales; no es prueba de generación por la nueva herramienta. |
| Transferencia directa con cliente Python | **Fallida en integración real** | El cliente se conectó al MCP activo, pero no recibió `packageId/downloadPath/sha256/size` porque la invocación masiva devolvió error. |
| Evitar que XML/Base64 pase por el modelo | **Diseñado y probado parcialmente** | El cliente descarga por GET binario y guarda en disco; el test aislado verifica el transporte. No se completó el flujo real MCP→cliente Linux. |
| Compatibilidad MCP | **Parcial** | `tools/list` real mostró 229 herramientas, incluidas las antiguas de exportación. No se ejecutó una regresión completa ni se explicó la diferencia frente a 234 herramientas del manifiesto. |

## Pruebas individuales

Las rutas de Windows son salidas de prueba, no archivos del proyecto. Los ocho XML indicados se copiaron a Linux por un canal SSH binario y se analizaron allí; hashes y tamaños coinciden con la verificación de Windows.

| ID | Objeto y herramienta real | Resultado / evidencia |
|---|---|---|
| P01 | FB LAD de prueba; `ExportBlock` | **PASS** — `P01-FB-LAD/FB-LAD-prueba.xml`; 47.029 bytes; SHA-256 `fbe990978885293f68435c20968637c2dc4edff8f9f404f5a00e7ae834ecfa83`; XML analizable; 6 `FlgNet`, 34 `Part`, 80 `Wire`, 25 miembros. |
| P02 | FB SCL de prueba; `ExportBlock` | **PASS** — `P02-FB-SCL/FB-SCL-prueba.xml`; 641.634 bytes; SHA-256 `b61f816ec65cb5a4db2527ebe0d7d68bb3c8283cf45caae4ee88ad9db9064412`; XML analizable, interfaz y 2.004 accesos SCL. |
| P03 | FC LAD de prueba; `ExportBlock` | **PASS** — `P03-FC/FC-LAD-prueba.xml`; 17.590 bytes; SHA-256 `52ea27d36a8497ad00ba403e5a59f9a4313b4a58209ce503b65c483d8a85ad63`; XML analizable, interfaz y cuerpo `StructuredText` con tokens/accesos. No tiene `FlgNet`; el export nativo preserva el cuerpo estructurado en vez de redes gráficas. |
| P04 | OB de prueba; `ExportBlock` | **PASS** — `P04-OB/OB-prueba.xml`; 103.524 bytes; SHA-256 `70e5b5ec080ef1884bd1720de0db5ef74074f50e4889f87d7c23ce2790108843`; XML analizable, 10 `FlgNet`, 155 `Part` y 268 `Wire`. |
| P05 | UDT anidado de prueba; `ExportType` | **PASS** — `P05-UDT-nested.xml`; 4.654 bytes; SHA-256 `e5c573c21037a1dc4a40d3e9eaadf2aef60a2227e8a22d4e059c242482e1f043`; dos miembros, ambos tipos anidados presentes en los nombres de tipo. |
| P06 | DB global de prueba; `ExportBlock` | **PASS** — `P06-DB-global/DB-global-prueba.xml`; 8.373 bytes; SHA-256 `c03199fc5eba27bd73e98f58bb1f60072635497a4e50b94d9e79edd8f8134841`; XML analizable, marcado `SW.Blocks.GlobalDB`, 22 miembros. |
| P07 | DB de instancia de prueba; `ExportBlock` | **PASS** — `P07-DB-instance/DB-instancia-prueba.xml`; 13.053 bytes; SHA-256 `551e8b6d595a7150defd4e45236caf4dcd68b9030ca8b0ac42aad555e9eb23c2`; XML analizable, marcado `SW.Blocks.InstanceDB`, 23 miembros. |
| P08 | `Tabla de variables estándar`; `ExportPlcTagTable` | **PASS** para tabla raíz — `P08-tagtable.xml`; 34.581 bytes; SHA-256 `3734d313b4af7add2aedff4c2111596d2496689cc303d690ebebbf60516fa96a`; XML analizable. **NOT_APPLICABLE** para tabla agrupada: no se encontró ninguna en el inventario real. |
| P09 | FB LAD de P01; `GetCrossReferences(AllObjects)` | **PASS** para la llamada; se devolvieron referencias `Uses` a miembros/ubicaciones de redes. **Parcial** para lote: solo 316/335 entradas tenían referencias disponibles. |
| P10 | Recuperación de los ocho XML anteriores desde Windows a Linux | **PASS** para transferencia SSH de archivos individuales y parseo local; **FAIL** para el flujo requerido del cliente Python, que depende del paquete MCP y quedó bloqueado por la exportación masiva. |

## Exportación masiva y cobertura

El inventario real que quedó en los manifiestos individuales contiene 335 objetos. Dos ejecuciones del binario activo dejaron 324 exportados, 11 UDT fallidos por nombres con `/`, y ningún `manifest.json` global ni ZIP. Las 11 estructuras se pudieron exportar por separado con `ExportTypes`; eso permitió construir un ZIP de evidencia en Windows fuera de `ExportProjectPackage`.

| Tipo de objeto | Inventariados | Exportados correctamente | Fallidos | No accesibles | Cobertura |
|---|---:|---:|---:|---:|---:|
| FB LAD | 38 | 38 | 0 | 0 | 100 % |
| FB SCL | 16 | 16 | 0 | 0 | 100 % |
| FC | 12 | 12 | 0 | 0 | 100 % |
| OB | 5 | 5 | 0 | 0 | 100 % |
| DB (globales e instancia) | 83 | 83 | 0 | 0 | 100 % |
| UDT (`PlcStruct`) | 173 | 173* | 0* | 0 | 100 %* |
| Tabla de variables PLC | 8 | 8 | 0 | 0 | 100 % |
| **Total** | **335** | **335*** | **0*** | **0** | **100 %*** |

`*` Cobertura de contenido reensamblado desde las exportaciones reales, incluyendo los 11 UDT obtenidos por `ExportTypes`; **no** significa que el endpoint masivo activo los haya exportado. En la ejecución masiva original, UDT: 162/173 exportados y 11 fallidos (93,6 %). El estado y error individuales de esos 11 estaban en `objects/PlcStruct/*.json`; no se ocultaron.

## ZIP y transferencia: evidencia separada

Hay un ZIP local que valida el contenido exportado, pero fue reensamblado manualmente en Windows y transferido fuera del cliente Python:

- Ruta temporal local: omitida en la versión pública.
- Ruta persistente local: omitida en la versión pública.
- Sidecar de checksum: el mismo nombre con sufijo `.sha256`.
- Manifiesto dentro del ZIP: `manifest.json`; se verificó una copia local.
- Hash SHA-256 del manifiesto: `d1f16a7b126aea0e6187456f846d6b3f2e3592c91ee06b8907af3f8ee194157c`.
- SHA-256 local: `48479d21bc87eff3da6949205139b5ef0c9aa34a8fbcec8dff3677e3a48030a5`
- Tamaño: 1.298.222 bytes; 671 entradas ZIP; CRC ZIP válido.
- Se verificaron los hashes/tamaños de 335 objetos y el parseo XML de todos los archivos del paquete: 0 discrepancias.
- El SHA-256 Windows reportado para el ZIP estándar coincide con el archivo Linux. Esto valida ese artefacto manual, **no** el endpoint MCP.

El cliente Python real, `scripts/download-tia-project-export.py`, se conectó al puerto 18777, pero la invocación masiva terminó con error genérico y no entregó ID, ruta, tamaño ni hash. El test automatizado usa un servidor HTTP simulado: pasó los casos de descarga íntegra, hash incorrecto, longitud incompleta, ZIP corrupto y paquete inexistente. Son pruebas unitarias simuladas, no integración TIA.

## Errores, seguridad y limitaciones

- **Bloqueante:** `ExportProjectPackage` falla globalmente después de emitir exportaciones por objeto. La respuesta MCP oculta la excepción interna; no se pudo atribuir con certeza la causa de la falta de manifiesto/ZIP.
- **Bloqueante de despliegue:** el proceso activo en 18777 es V0.0.3 y expone la herramienta, pero la fuente desplegada exacta no se pudo cotejar. El servidor `runtime\v19` observado es V0.0.2. El proceso de prueba parcheado en 18778 no estaba disponible al verificar.
- **UDT con `/`:** el resolver antiguo interpreta parte del nombre como ruta de grupo. Se añadió un fallback exacto en el código fuente, pero no se probó en el binario activo. `ExportTypes` fue el workaround real.
- **Referencias cruzadas:** no disponibles para 19 objetos en el paquete verificado. La herramienta registra esa falta, pero la cobertura no es completa.
- **Tablas agrupadas:** código nuevo recorre grupos recursivamente; el proyecto de prueba no ofrecía una tabla agrupada comprobable.
- **Seguridad de archivos:** el GET usa ID hexadecimal opaco de 32 caracteres, rechaza separadores y devuelve 404 para IDs inexistentes/rutas manipuladas. La autenticación se aplica si el proceso se configura con API key. El listener 18777 observado no tenía API key y era loopback; no debe exponerse fuera del túnel/red de confianza.
- **Transferencia remota segura obligatoria:** **NO VERIFICADA / NO APROBADA**. El listener actual usa HTTP y su autenticación por API key no cifra el tráfico; solo se observó en loopback. No se expondrá a la red tal cual. Aún no se ha demostrado una ruta HTTPS autenticada accesible directamente desde Linux ni se ha ejecutado la exportación/descarga sin SSH. El endpoint GET acepta un ID opaco y exige la autenticación configurada por el listener; falta verificar TLS, acceso por red, protección del secreto y aislamiento del almacenamiento en un despliegue autorizado.
- **Estado de red comprobado sin cambios:** no se publicaron listeners, no se modificaron reglas de red ni se reutilizaron servicios existentes. Los detalles de direcciones y certificados se omiten.
- **Compatibilidad:** se confirmó que 229 herramientas aparecen en `tools/list`; no se ejecutó una suite completa de regresión. El manifiesto local indica 234, diferencia pendiente.
- **Dependencias:** no se asumió soporte de APIs ajenas a Openness V19; los resultados de exportación individual provienen del servidor conectado real. No se demostró que el build binario desplegado corresponda exactamente a los archivos fuente actuales.

## Continuación de la automatización (2026-12-22)

La inspección individual de los 11 manifiestos fallidos confirmó **dos causas distintas**, no una sola:

1. tres UDT con `/` en el nombre: `/` es parte del nombre UDT, pero el resolver lo interpreta como separador de grupo. Error real: `Type no encontrado: '_GENERAL/<nombre>'`.
2. Ocho UDT con paréntesis en el nombre: el nombre literal contiene paréntesis. El resolver los interpreta como sintaxis regex y busca sin los paréntesis literales. Todos los XML ya existían en la salida independiente de `ExportTypes`.

Se ajustó el resolver para intentar coincidencia exacta del nombre antes de tratar caracteres como regex, conservando el fallback de ruta completa para `/`. También se añadió registro de etapa/excepción alrededor del flujo masivo para identificar el fallo global. **Estado histórico previo a la prueba final:** en ese momento aún no se había compilado ni desplegado el cambio. Después se instaló .NET SDK 8.0.428, se construyó el binario V19 y se completó la integración descrita en “Evidencia final”.

## Pruebas de robustez

| Caso | Resultado |
|---|---|
| Objeto inexistente | **PASS** — `ExportBlock` respondió `Block not found.` sin exportar. |
| Fallos individuales del lote | **PASS, parcial** — 11 UDT quedaron registrados como fallidos en manifiestos por objeto; la llamada global no devolvió manifiesto final. |
| Paquete inexistente y ruta manipulada | **PASS** — GET devolvió HTTP 404 para ID desconocido y rutas con traversal. |
| ZIP corrupto | **PASS simulado** — el cliente actualizado lo rechaza aunque el hash anunciado coincida con los bytes corruptos. |
| Descarga incompleta / tamaño incorrecto | **PASS simulado** — tamaño/hash distinto se rechaza y se elimina el archivo temporal. |
| Hash incorrecto | **PASS simulado** — se rechaza. |
| Regresión de todas las herramientas existentes | **NO VERIFICADO** — solo se verificó el inventario `tools/list` y la disponibilidad de herramientas representativas. |

## Ejecución reproducible desde Linux

**Este ejemplo histórico usaba túnel SSH y NO satisface el requisito obligatorio de transferencia remota directa.** Solo describe el cliente; no autoriza exponer el listener HTTP.

```bash
TIA_MCP_API_KEY="<clave-si-el-servidor-la-configuró>" \
python3 scripts/download-tia-project-export.py \
  --server http://127.0.0.1:8765/mcp \
  --software-path <ruta-software-PLC> \
  --output ./exportacion-PLC.zip
```

El cliente hace handshake MCP, invoca `ExportProjectPackage`, descarga por GET binario a un temporal local, verifica tamaño, SHA-256 y estructura/CRC ZIP y renombra atómicamente. Este ejemplo con túnel es solo histórico; el flujo real directo HTTPS se completó y está documentado en “Evidencia final”.

## Pendiente para una nueva aceptación — lista histórica, sustituida por la evidencia final

1. Corregir y diagnosticar la excepción global de `ExportProjectPackage` en el código MCP; no basta con reensamblar el ZIP externamente.
2. Desplegar el binario V19 construido desde el árbol fuente actual y registrar hash/versión que permitan relacionarlo con ese código.
3. Repetir `ExportProjectPackage` y ejecutar el cliente Python contra ese proceso real; comprobar manifiesto y archivo recibido.
4. Verificar los 11 UDT con `/` en el propio endpoint masivo y obtener prueba de una tabla PLC agrupada si el proyecto de aceptación dispone de ella.
5. Reconciliar las 229 herramientas activas con las 234 del manifiesto y ejecutar la regresión MCP.
6. Volver a comprobar el estado del proyecto sin guardar ni cerrar TIA; comparar el hash del `.ap19` cuando deje de estar bloqueado.
7. Proporcionar una ruta de red directa ya autorizada para Linux→Windows con TLS y autenticación, o autorizar explícitamente la infraestructura necesaria. No cambiar listeners, puertos públicos ni reglas de red por defecto.
8. Ejecutar y documentar la integración real cifrada/autenticada sin túnel SSH; comprobar autorización de paquete, límites de almacenamiento/ruta, ausencia de credenciales Windows en Linux, tamaño/hash/CRC y persistencia local.

## Evidencia final — integración directa V19 (2026-12-22)

Esta sección sustituye el estado histórico de fallo descrito arriba para la exportación masiva y la transferencia. La prueba se ejecutó desde Linux directamente contra una instancia MCP V19 autorizada; **SSH no participó en la invocación ni en la descarga**. Se omiten direcciones y puerto internos.

| Comprobación | Resultado |
|---|---|
| Binario de prueba | **PASS** — compilación V19 en Windows con .NET SDK `8.0.428`; SHA-256 del ejecutable `2F9B2C6B64AA96FE763D22818B9F610B88D666B8A86AA02387F6B220DFDE1BFE`. Se usó una instancia de prueba separada; el proceso preexistente PID `11704` no se detuvo ni sustituyó. |
| Canal TLS y autenticación | **PASS** — HTTPS con certificado validado mediante CA local. La petición sin autenticación respondió HTTP 401; la petición autenticada de salud respondió correctamente. La clave se leyó desde Key Manager por stdin y no se pasó como argumento ni se incluyó en Linux. |
| Restricción de red/almacenamiento | **PASS** — listener y regla de firewall limitados a la LAN autorizada. El servidor usó un directorio restringido de exportación; configuración y directorio con ACL restringida. |
| Proyecto TIA | **PASS, solo lectura** — se adjuntó al proyecto de aceptación ya abierto, se leyó su árbol y se exportó el software PLC objetivo. No se modificó ni guardó, compiló, cerró o conectó online el proyecto; no hubo descarga a hardware. |
| Exportación masiva | **PASS** — `ExportProjectPackage` produjo y autorizó el paquete descargable; el manifiesto declara formato `tia-mcp-plc-export-v1`, 335 objetos totales, 335 exportados, 0 parciales, 0 fallidos y 0 no soportados. Incluye 5 OB, 54 FB, 12 FC, 83 DB, 173 `PlcStruct` y 8 tablas PLC. |
| Descarga directa y validación | **PASS** — el cliente `scripts/download-tia-project-export.py` descargó el ZIP binario directamente por HTTPS a almacenamiento persistente Linux. El CRC ZIP es válido; los 335 XML parsean y el tamaño y SHA-256 de cada objeto coinciden con `manifest.json`. No hay discrepancias. |
| Artefacto persistente | **PASS** — copia local persistente (ruta omitida en la versión pública); 1.248.553 bytes; SHA-256 `0f2895a33d8b1b3c4fa95a80490ea29760a32bee2a08061ab47993074641e49a`. La nueva generación directa volvió a validar manifiesto, los 335 objetos y el CRC ZIP; el sidecar `.zip.sha256` se verificó con `sha256sum -c`. |
| Pruebas del cliente | **PASS** — `python3 scripts/test-tia-export-client.py` y `python3 -m py_compile ...`; cubren descarga autenticada simulada y rechazo de hash/tamaño incorrectos, ZIP corrupto y paquete inexistente. |

### Límites que permanecen

- La aceptación anterior demuestra la ruta de exportación/transferencia y su integridad; **no** constituye una regresión completa de todas las herramientas MCP. La diferencia histórica entre inventario de herramientas y manifiesto debe reconciliarse por separado.
- El proyecto no proporcionó un caso de tabla PLC agrupada para probar recursividad.
- El archivo `.ap19` seguía bloqueado por TIA; no se pudo comparar su hash al final. Las operaciones realizadas fueron lectura/exportación y no escribieron sobre el proyecto.
- La configuración de red de prueba autorizada es específica de esta LAN y no implica exposición pública.
