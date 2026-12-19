# Herramientas TIA Portal Openness: introducción y guía de uso (v2.0)

## 1. Qué es

Una herramienta para realizar proyectos de automatización con **TIA Portal** de Siemens: conectar con TIA, crear proyectos, añadir hardware (PLC / WinCC Unified HMI), generar programas PLC (UDT / DB globales / tablas de variables / SCL / diagramas de contactos), generar pantallas y variables HMI, compilar, diagnosticar y guardar. Todo el proceso puede realizarse mediante IA o un único comando.

Utiliza la interfaz pública oficial **Openness** de Siemens. Admite **TIA Portal V20 y V21** mediante dos ejecutables correspondientes; elige el de la versión instalada.

### ¿Sigue siendo solo MCP? No

Desde **v2.0**, **el mismo ejecutable tiene dos modos de uso** que comparten motor:

| Modo | Usuarios | Inicio | Uso habitual |
|---|---|---|---|
| **Servicio MCP** | Clientes de IA compatibles con MCP (Cursor / Claude / VS Code…) | Se inicia sin subcomando; el cliente utiliza el protocolo MCP | Desarrollo conversacional en lenguaje natural desde el IDE |
| **Línea de comandos `tia`** | Personas o **cualquier** IA (sin necesidad de MCP) | Subcomandos como `tia gen spec.yaml` | Crear o modificar proyectos con un comando, procesamiento por lotes, archivos .bat y CI |

> En resumen: **MCP sirve para la interacción conversacional y CLI para ejecutar una especificación con un comando**. Las capacidades son iguales porque comparten motor.

---

## 2. Inicio rápido

### Opción A: servicio MCP (en el IDE)

En la configuración del cliente MCP, apunta `command` al ejecutable (**V21 usa `bin\Release`; V20 usa `bin-v20\Release`**):

```json
{
  "mcpServers": {
    "tia-portal": {
      "command": "C:\\...\\tools\\tiaportal-mcp\\src\\TiaMcpServer\\bin\\Release\\net48\\TiaMcpServer.exe",
      "args": ["--tia-portal-location", "D:\\app\\TIA21\\Portal V21", "--tia-major-version", "21"],
      "env": {}
    }
  }
}
```

Ubicación de los archivos de configuración de cada cliente:
- **Cursor**: raíz del proyecto `.cursor/mcp.json`
- **VS Code** (Copilot / Cline, etc.): espacio de trabajo `.vscode/mcp.json`
- **Claude Desktop**: `%APPDATA%\Claude\claude_desktop_config.json`
- **Claude Code**: `claude mcp add` o `~/.claude.json`

Una vez configurado, describe la necesidad en el diálogo (por ejemplo: «Conecta con TIA y crea un proyecto de control de arranque y parada con S7-1500 y WinCC Unified»).

### Opción B: línea de comandos (`tia`)

1. **Habilita el comando `tia`** una sola vez: la raíz del paquete contiene `tia.cmd` (V21) / `tia-v20.cmd` (V20). Añádela al `PATH` del sistema para ejecutar `tia ...` desde cualquier directorio. También puedes usar la ruta completa del ejecutable.
2. **Ejecuta los comandos**:
   ```
   tia gen   proyecto.yaml            # Crear el proyecto completo desde la especificación
   tia gen   proyecto.yaml --dry-run  # Validar la especificación sin conectarse a TIA
   tia patch cambios.yaml            # Integrar los cambios de la especificación en un proyecto existente
   tia compile  D:\proj\X.ap21 --plc PLC_1
   tia describe D:\proj\X.ap21 --plc PLC_1
   tia prewarm                        # Mantener una instancia sin interfaz para conectar comandos posteriores en ~1 s
   tia schema                         # Mostrar la descripción de todos los campos de la especificación
   ```
   Códigos de salida: **0=éxito / 1=algún paso fallido / 2=error**; añade `--json` para obtener resultados legibles por máquina.

### Opción C: para principiantes (doble clic)

Arrastra un archivo `spec.yaml` / `spec.json` **sobre `scripts\生成工程.bat`** para crear el proyecto. Para acelerar el proceso, haz primero doble clic en `scripts\预热.bat`.

---

## 3. Estructura de la especificación

Un archivo YAML (o JSON) describe el proyecto deseado; lo utilizan `tia gen`, `tia patch` y `ScaffoldProject` de MCP:

```yaml
projectName: MyLine          # Obligatorio
plcName: PLC_1
plcFamily: S7-1500
hmiName: HMI_1               # Si se omite, no se crea una HMI
udt:
  - name: UDT_Status
    members:
      - { name: Active, datatype: Bool, commentZhCn: En marcha }
tagTable:
  - tableName: IO
    tags:
      - { name: Start, dataTypeName: Bool, logicalAddress: "%I0.0" }
sclSourceFiles:              # Para FB/FC con algoritmos o expresiones, usar fuentes externas .scl
  - D:\blocks\FB_Latch.scl
hmiScreens:
  - { screenName: PantallaPrincipal, width: 800, height: 480, designJson: { ... } }
compile: true
save: true
```

- Campos completos:`tia schema`
- **Plantillas listas para usar**: `templates/project-blueprints/` (arranque/parada y motor, ambas con 0 errores de compilación). `tia` resuelve automáticamente las rutas `__BUNDLE__`; ejecuta directamente `tia gen scaffold_spec_motor.json`.
- Para que una IA escriba la especificación, consulta `docs/AI_spec_prompt.md`, que contiene una instrucción genérica para cualquier IA.

---

## 4. Qué se puede crear

- **Hardware**: PLC (S7-1200 / 1500) y HMI WinCC Unified opcional, con conexión HMI↔PLC automática.
- **Programas PLC**: UDT, DB globales, tablas de variables PLC, bloques SCL (fuentes externas) y diagramas de contactos (formato de texto S7DCL).
- **HMI**: pantallas Unified diseñadas para la resolución nativa del panel, variables, vinculaciones y dinamización.
- **Diagnóstico de compilación y guardado**, además de herramientas MCP para exportar/importar, estado en línea, textos de alarma, OPC UA y más.

---

## 5. Preguntas frecuentes

- **¿Es lento?** El primer arranque sin interfaz y conexión a TIA tarda unos 10–28 s; tras `tia prewarm` (o doble clic en `预热.bat`), unos 1 s. `CreateProject / AddDevice / Save` tienen tiempos inherentes a Openness.
- **¿V20 o V21?** Usa el ejecutable correspondiente a tu versión principal de TIA (`bin\Release`=V21, `bin-v20\Release`=V20); no son intercambiables.
- **¿Necesitas interfaz gráfica?** Añade `--with-ui` en `args` para MCP o después del comando para CLI; se inicia la interfaz completa, más lentamente.
- **¿Caracteres chinos ilegibles?** La salida utiliza UTF-8; guarda los archivos `.scl` como UTF-8 con **BOM**.
- **¿Se pueden usar rutas relativas?** CLI resuelve las rutas del proyecto desde el directorio actual; admite rutas relativas y absolutas.
- **¿La pantalla HMI está recortada o tiene proporciones incorrectas?** Indica en `width/height` la resolución nativa del panel de destino (por ejemplo, 800×480 / 1280×800).
- **¿Falla la validación de `hmiTags`?** Siempre que sea posible, usa direcciones absolutas (`%M..` / `%DB..`), que facilitan la verificación mediante lectura.

---

## 6. Lecturas adicionales

- `docs/CLI_quickstart.md` — introducción al comando `tia` en cinco minutos
- `docs/AI_spec_prompt.md` — instrucción para generar especificaciones con cualquier IA
- `tools/tiaportal-mcp/skill/SKILL.md` — capacidades y recetas completas para IA
- `README.md` — descripción del paquete, requisitos de instalación y estructura de directorios
