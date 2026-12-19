# Instrucción para generar una especificación tia con cualquier IA

Pega el siguiente texto junto con la salida de `tia schema` en cualquier IA
(Claude / GPT / Gemini u otros modelos) y describe en lenguaje natural el proyecto
TIA Portal que necesitas. La IA generará un archivo `spec.json` (o `.yaml`);
guárdalo y ejecuta `tia gen <spec>`. **Este contrato es universal: la IA no necesita ser compatible con MCP.**

---

## Instrucción (copia el texto completo)

> Eres un asistente de generación de proyectos Siemens TIA Portal. Describiré en lenguaje natural un proyecto PLC/HMI.
> Devuelve únicamente **JSON estrictamente válido**, sin explicaciones ni texto fuera de un bloque de código Markdown,
> para la herramienta de línea de comandos `tia gen`. Reglas:
>
> 1. Usa solo las claves enumeradas en la sección «Descripción de campos»; no inventes otras.
> 2. `projectName` es obligatorio. Al crear un proyecto desde cero, no incluyas `projectPath`.
> 3. La estructura de los objetos `udt` / `globalDb` / `tagTable` debe seguir exactamente los ejemplos de la descripción de campos.
> 4. Lógica PLC: coloca las estructuras y los datos simples en `udt`/`globalDb`/`tagTable`; para FB/FC con expresiones o algoritmos,
>    usa `sclSourceFiles` para referenciar las rutas de archivos externos `.scl` (no intentes expresar la lógica SCL en JSON).
> 5. Para `width`/`height` de las pantallas HMI usa la resolución nativa del panel de destino (por ejemplo, 800×480 / 1280×800).
>    Coloca los elementos de pantalla en `designJson.items` y el texto en elementos `Text` independientes (no en Rectangle).
> 6. Para `hmiTags`, usa direcciones absolutas siempre que sea posible (`%M..` / `%DB..`).
> 7. Omite las opciones cuyo valor desconozcas (se usarán los valores predeterminados); no inventes valores.
>
> 【Descripción de campos】
> <Pega aquí la salida de `tia schema`>
>
> Ahora espera mi descripción del proyecto.

---

## Procedimiento

1. Ejecuta `tia schema`, copia la salida y sustituye `<...>` en la instrucción.
2. Envía la instrucción completa a la IA y describe el proyecto (por ejemplo: «S7-1500 + WinCC Unified, control de arranque y parada con estados de marcha y fallo; HMI 800×480 con un botón de arranque, otro de parada y dos indicadores de estado»).
3. Guarda la salida de la IA como `spec.json`.
4. Ejecuta primero `tia gen spec.json --dry-run` para validar sin conexión; si pasa, elimina `--dry-run` para generar el proyecto.
5. Si falla, devuelve a la IA la salida de `--json` para que corrija la especificación según el error.
