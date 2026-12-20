# Línea de comandos tia: primeros pasos en 5 minutos

Desde la versión v2.0, **el mismo ejecutable** del paquete funciona como servicio MCP y como línea de comandos `tia`.
No necesitas instalar un cliente MCP ni saber programar: **una IA escribe una especificación y tú ejecutas un comando**.

## Preparar el comando `tia` (una sola vez)

La raíz del paquete contiene estos puntos de entrada:

- **`tia.cmd`** (V21) / **`tia-v20.cmd`** (V20): elige el correspondiente a la versión principal de TIA instalada.

Hay dos formas de utilizarlos:

1. **Usar el nombre directamente**: ejecuta `tia gen spec.yaml` en la raíz del paquete (en V20, `tia-v20 gen spec.yaml`).
2. **Añadirlo a PATH para usarlo desde cualquier lugar** (recomendado): añade la raíz del paquete a la variable de entorno del sistema `PATH`; después podrás ejecutar `tia gen ...` desde cualquier directorio.

> A continuación se usa `tia`; en V20, sustitúyelo por `tia-v20`. Ambos archivos `.cmd` transmiten los parámetros a
> `…\bin\Release\net48\TiaMcpServer.exe` (V21) / `…\bin-v20\…` (V20) y devuelven el mismo código de salida.
> Si prefieres no configurar nada, invocar directamente la ruta completa del ejecutable tiene el mismo efecto.

---

## Tres formas de uso, de menor a mayor complejidad

### 1. La más sencilla: doble clic en un archivo .bat
- **Arrastra** un archivo `spec.yaml` o `spec.json` **sobre `scripts\生成工程.bat`** para crear el proyecto automáticamente.
- Para conectar más rápido, haz primero doble clic en `scripts\预热.bat` y déjalo abierto; las conexiones posteriores para crear proyectos tardarán aproximadamente 1 segundo.

### 2. Un comando
```
tia gen  proyecto.yaml           # crea el proyecto completo desde la spec
tia gen  proyecto.yaml --dry-run # valida la spec sin conexión: no conecta a TIA ni crea nada
tia patch  cambios.yaml          # fusiona la spec de forma incremental en un proyecto existente (escribe projectPath en la spec)
tia compile  D:\proj\X.ap21 --plc PLC_1
tia describe D:\proj\X.ap21 --plc PLC_1
tia prewarm                     # mantiene una instancia headless; los comandos siguientes conectan en ~1 s
tia doctor                      # chequeo integral: instalación de TIA/coincidencia de versión del exe/grupo Openness/registro del host (--fix repara el grupo de usuarios automáticamente)
tia config                      # registra el MCP en Claude Desktop/Claude Code/Cursor/VS Code en un paso (--lite = perfil reducido de 42 herramientas)
tia schema                      # muestra la descripción de todos los campos de la spec
```
Códigos de salida: **0=correcto, 1=algún paso fallido, 2=error**, para facilitar su interpretación en scripts o CI.
Añade `--json` para obtener resultados legibles por máquina que una IA pueda usar para corregirse.

### 3. Pedir a una IA que genere la especificación
Pega en cualquier IA la instrucción de `docs/AI_spec_prompt.md` junto con la salida de `tia schema`
y describe el proyecto. La IA generará `spec.yaml`; después usa el método 1 o 2.

---

## Estructura de la especificación

Ejemplo mínimo (YAML):
```yaml
projectName: MyLine
plcName: PLC_1
plcFamily: S7-1500
udt:
  - name: UDT_Status
    members:
      - { name: Active, datatype: Bool, commentZhCn: 运行 }
tagTable:
  - tableName: IO
    tags:
      - { name: Start, dataTypeName: Bool, logicalAddress: "%I0.0" }
compile: true
save: true
```
Consulta todos los campos en `tia schema` y las plantillas preparadas en `templates/project-blueprints/` (arranque/parada y motor, ambas compiladas sin errores).
Estas plantillas **funcionan directamente**: las rutas a `.scl`/`.s7dcl` usan `__BUNDLE__\...`,
que `tia` resuelve automáticamente como la raíz del paquete. Basta ejecutar `tia gen scaffold_spec_motor.json`
sin sustituir rutas manualmente. También funciona al copiarlas a otro lugar, siempre que `tia` permanezca en el paquete.

Consejos:
- `tia gen` crea desde cero; `tia patch` modifica un proyecto existente (añade `projectPath: D:\...\X.ap21` a la especificación).
- Usa la resolución nativa del panel para `width/height` de la pantalla HMI; de lo contrario, se recortará.
- Las direcciones absolutas (`%M..`) en `hmiTags` facilitan la validación mediante lectura posterior.
- JSON es el formato preferido por su ausencia de ambigüedad y la estabilidad de su generación por IA; YAML facilita la lectura y escritura humanas.

---

## Preguntas frecuentes

- **¿Es lento?** La primera conexión, con arranque en frío de TIA sin interfaz, tarda unos 10–28 s; después de `tia prewarm`, aproximadamente 1 s. `CreateProject/AddDevice/Save` tienen tiempos propios de Openness.
- **¿Los caracteres chinos aparecen corruptos?** La salida usa UTF-8 forzosamente; guarda los archivos `.scl` como UTF-8 con BOM.
- **¿V20 o V21?** Usa el ejecutable correspondiente a la versión principal de TIA (`bin\Release`=V21, `bin-v20\Release`=V20). Puedes forzarlo con `--tia-major-version 20|21` o `--tia-portal-location <raíz-de-instalación>`.
- **¿Necesitas la interfaz gráfica?** Añade `--with-ui` para iniciar la interfaz completa; es más lento.
- **¿Se pueden usar rutas de proyecto relativas?** Sí. Las rutas de `tia describe/compile/export/import` y `tia patch`
  se resuelven desde el directorio actual; se corrigió en v2.0, pues antes solo se utilizaba el directorio del ejecutable y podía aparecer `Projects.Open failed`.
- **¿Cómo se detiene `tia prewarm`?** Pulsa `Ctrl+C` en su ventana para cerrarlo correctamente. Si se inició en segundo plano o con doble clic,
  `tia prewarm --stop` solo cierra esa instancia TIA sin interfaz; el **proceso de precalentamiento** debe terminarse manualmente (`TiaMcpServer.exe` en el administrador de tareas).
