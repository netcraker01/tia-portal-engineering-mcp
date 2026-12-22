---
summary: Punto de entrada para quien asuma el repositorio: qué contiene, qué leer, cómo comprobarlo, reglas y obligaciones al añadir contenido
kind: entry
when: Leer primero al conocer el repositorio o cambiar de ordenador, agente o responsable
env: none
---

# AGENTS.md — Punto de entrada para asumir el repositorio

> **Este archivo está escrito para quien venga después**: puede cambiar el ordenador, reinstalarse un agente de IA o cambiar la persona responsable.
> El objetivo es saber qué hay aquí, cómo ejecutarlo y qué no se debe tocar **sin preguntar a nadie ni depender de conversaciones anteriores**.
>
> Si solo lees un archivo, que sea este; después sigue los cuatro pasos del §1.

---

## 0. Qué es

**Servicio MCP de TIA Portal Openness**: expone las operaciones de ingeniería de Siemens TIA Portal (V18 / V19 / V20 / V21) como herramientas MCP,
para que cualquier cliente MCP (WorkBuddy / Claude / Cursor / VS Code) gestione proyectos PLC en lenguaje natural: crear proyectos, importar bloques, compilar, descargar y leer valores en línea.

- **El código fuente está en el mismo árbol**; cuatro csproj corresponden a las cuatro versiones de TIA: `TiaMcpServer.V18.csproj` / `.V19.csproj` / `.V20.csproj` / `TiaMcpServer.csproj` (V21).
- **Los binarios no son intercambiables entre versiones** por la vinculación de ensamblados con nombre seguro; hay cuatro directorios de salida: `bin-v18/` `bin-v19/` `bin-v20/` `bin/`.
- **Versión actual 0.0.4**, con **234 herramientas** en V20/V21; V19 expone 228 y V18 expone 206.

---

## 1. Cambio de ordenador o primeros pasos: sigue estas cuatro etapas

> **Si solo vas a instalarlo para otra persona**, sigue la sección **Instalación en Windows** de `README.md`; no necesitas esta sección.
> El repositorio distribuye `TiaMcp-Setup-0.0.4.exe` en la release `v0.0.4`; `install-mcp.ps1` se conserva como alternativa heredada.

```powershell
# 1) Instalar MCP: detectar las versiones de TIA locales → pedir confirmación → elegir una versión sin preseleccionarla
powershell -ExecutionPolicy Bypass -File install-mcp.ps1

#   · En ejecución no interactiva o mediante scripts hay que indicar la versión explícitamente; de lo contrario se rechaza
powershell -ExecutionPolicy Bypass -File install-mcp.ps1 -TiaMajorVersion 20
powershell -ExecutionPolicy Bypass -File install-mcp.ps1 -FollowOpenTia
#   · Consultar el plan sin escribir archivos:
powershell -ExecutionPolicy Bypass -File install-mcp.ps1 -DryRun -FollowOpenTia

# 2) Comprobar que el motor y TIA coincidan
<raíz-de-entrega>\tools\tiaportal-mcp\src\TiaMcpServer\bin-v20\Release\net48\TiaMcpServer.exe doctor

# 3) Comprobar el estado del repositorio (cuatro comandos)
python scripts\Check-DeadToolReferences.py
python scripts\Check-ManifestConsistency.py
python scripts\Check-VersionConsistency.py
python scripts\Generate-DocIndex.py --check

# 4) Ejecutar las pruebas sin conexión (no requieren TIA)
dotnet run --project tools\tiaportal-mcp\tests\TiaMcpServer.OfflineChecks\TiaMcpServer.OfflineChecks.csproj -c Release
```

**Cambiar de versión de TIA** (después de instalar se puede cambiar en cualquier momento modificando una variable):

```powershell
powershell -ExecutionPolicy Bypass -File switch-version.ps1              # Elegir de forma interactiva
powershell -ExecutionPolicy Bypass -File switch-version.ps1 -Show       # Mostrar únicamente la versión actual
powershell -ExecutionPolicy Bypass -File switch-version.ps1 -TiaMajorVersion 18
powershell -ExecutionPolicy Bypass -File switch-version.ps1 -FollowOpenTia
```

Si todo aparece en verde, el entorno está preparado. Si falla algún paso, busca primero las palabras clave del error en la base interna de experiencias (no distribuida con el repositorio).

**Requisitos previos, para no confundir su ausencia con un repositorio dañado**:
- Los pasos 1–2 solo necesitan **TIA Portal V18+ (con Openness) y PowerShell**; para instalar y usar MCP basta con llegar al paso 2.
- Los pasos 3–4 necesitan **.NET SDK 8** y **Python 3.8+**. Si faltan en el equipo nuevo, pueden omitirse sin afectar al uso.
- Si el paso 1 indica **«No se encontró TIA Portal»**, probablemente esté instalado en un directorio no estándar. Indícalo con `setx TiaPortalLocation "<directorio-de-instalación>"` (por ejemplo, `D:\Siemens\Automation\Portal V20`), vuelve a abrir el terminal y repite.
- Si solo hay **una versión instalada**, el instalador la **fija automáticamente**: el valor alternativo de detección del lanzador es V18 y, sin fijarla, cuando TIA no está abierto cargaría por error la compilación V18 (si no existe su directorio, no arrancaría). Con varias versiones no se fija ninguna y el lanzador sigue la versión de TIA abierta.

---

## 2. Orden de lectura (según sea necesario, no hace falta leerlo todo de una vez)

| Orden | Archivo | Finalidad | Cuándo leerlo |
|---|---|---|---|
| 1 | **`AGENTS.md`** (este documento) | Entrada y reglas obligatorias | Al conocer el repositorio |
| 2 | **Lista interna de restricciones (no distribuida con el repositorio)** | **Restricciones expresas del usuario** sobre verificación, seguridad, proceso, estilo y almacenamiento | **Revisar antes de cada tarea y comprobar punto por punto antes de entregar** |
| 3 | **`docs/INDEX.md`** | **Índice de todo el contenido**: finalidad, momento de uso y entorno requerido de cada documento, script o manifiesto | Para buscar material existente |
| 4 | **Base interna de experiencias (no distribuida con el repositorio)** | Problemas y atajos: síntomas, causas, soluciones y pruebas | **Antes de trabajar**, especialmente con TIA, envíos y scripts |
| 5 | `tools/tiaportal-mcp/skill/SKILL.md` | Niveles de herramientas, dificultades con parámetros, esquema HMI y orden de llamadas | Antes de usar las herramientas |
| 6 | `docs/tool-capability-matrix.md` | Matriz de capacidades de 234 herramientas (índice estático) | Para buscar una herramienta concreta |
| 7 | `docs/CLI_quickstart.md` | Uso de la línea de comandos del mismo ejecutable (subcomandos `tia`) | Para usar la línea de comandos en lugar de MCP |
| 8 | `CHANGELOG.md` | Cambios y modificaciones de comportamiento de cada versión | Al actualizar o investigar regresiones |

**Para buscar scripts o documentos existentes**, consulta primero `docs/INDEX.md` (generado automáticamente, 57 elementos, con información sobre uso y entorno) en lugar de recorrer directorios.

---

## 3. Reglas obligatorias (incumplirlas puede causar pérdidas reales)

| # | Regla | Consecuencia del incumplimiento |
|---|---|---|
| 1 | **Nunca cierres el TIA que está usando el usuario**: termina solo el árbol de procesos iniciado por ti (`_iso_cleanup.safe_cleanup(engine_pid)`; si se desconoce el PID del motor, no termines nada); **nunca llames a `Dispose()` sobre un portal obtenido con `Attach()`** | Pérdida de cambios no guardados del usuario; ya ocurrió dos veces |
| 2 | **Nunca transfieras un RCW de Openness entre hilos**: extrae las propiedades como cadenas o diccionarios dentro de `_sta.Run`; usa `CollectCompilerMessagesOnSta` para los mensajes de compilación | El proceso desaparece sin excepción visible (`0xE0434352`) |
| 3 | **Antes de enviar cambios, audita cuál versión es más reciente**: algunos archivos locales son **subconjuntos** de los remotos (los csproj V20/V21 solo difieren en la línea de versión); modifica únicamente la línea necesaria | Reversión silenciosa de contenido remoto más reciente |
| 4 | **Cambiar una herramienta exige sincronizar las tres fuentes**: `tools/list` del motor = `manifest/tools-list.json` = `docs/tool-capability-matrix.md`, incluso al cambiar una descripción | Falla CI o la documentación no coincide con la realidad |
| 5 | **Ante bloques cifrados con know-how, pide primero la contraseña al usuario**; no uses diccionarios ni enumeración y no añadas herramientas para quitar la protección | Exceso de autorización expresamente rechazado por el usuario |
| 6 | **No uses `git push`**: este equipo no conecta a github.com:443; usa Git Database API (`tools/tiaportal-mcp/push_repo.py`) y configura `HTTPS_PROXY` | Falla el envío o se cree erróneamente que se ha enviado |
| 7 | **Las instrucciones expresas del usuario son obligatorias**: consulta la lista interna de restricciones (no distribuida con el repositorio). Entre ellas: verificar independientemente sus afirmaciones, declarar con honestidad la profundidad de verificación, ajustar el resumen a lo que hay en disco, evitar el estilo artificial en repositorio y documentación y confirmar antes de escribir | Todas se han incumplido antes y han tenido consecuencias |

Los detalles, pruebas y alternativas están en la base interna de experiencias (no distribuida con el repositorio), §0 / §1 / §7 / §12; los requisitos concretos del usuario están en la lista interna de restricciones.

---

## 4. Mapa de directorios

| Ruta | Contenido |
|---|---|
| `install-mcp.ps1` | Instalador de un archivo: detecta TIA, configura clientes y comprueba el estado |
| `configure-mcp*.bat` | Configuración directa por versión (V18 / V19 / V20 / V21) |
| `README.md` / `README.en.md` | Presentación pública, instalación y versiones |
| `CHANGELOG.md` | Cambios de versión, incluidos los de comportamiento |
| `AGENTS.md` | **Este documento**: punto de entrada para agentes |
| `CLAUDE.md` / `llms.txt` / `.cursorrules` / `.cursor/rules/tia-mcp.mdc` / `.github/copilot-instructions.md` | **Archivos de lectura automática de los distintos agentes**: son referencias ligeras a `AGENTS.md`, con una sola fuente para evitar divergencias |
| `docs/` | Manuales, biblioteca de instrucciones, matriz de capacidades, **INDEX.md** y **lessons-and-shortcuts.md** |
| `manual/` | Guías operativas del paquete y límites conocidos de Openness |
| `scripts/` | Comprobaciones (`Check-*.py`), generadores (`Generate-*`) y pruebas de humo |
| `manifest/` | `tools-list.json` (lista autorizada de herramientas) y `package-manifest.json` (versión y resumen de capacidades) |
| `tools/tiaportal-mcp/src/TiaMcpServer/` | Código fuente (cuatro csproj + `Siemens/` + `ModelContextProtocol/`) |
| `tools/tiaportal-mcp/skill/SKILL.md` | Documentación de la habilidad para el modelo: niveles y orden de llamadas |
| `tools/tiaportal-mcp/tia_mcp_launcher.bat` | Lanzador multiversión, selecciona la compilación leyendo `TIA_MCP_VERSION` |
| `runtime/` | Entornos de ejecución incluidos (v18 / v19 / v20 / v21), compilados para cada versión de TIA |
| `.github/workflows/` | CI con comprobaciones sin conexión, sin necesidad de TIA |

---

## 5. Obligaciones al añadir contenido (**mantienen el índice actualizado**)

1. **Añade metadatos iniciales** al archivo (4 líneas; consulta el principio de cualquier `docs/*.md`):
   ```yaml
   ---
   summary: Descripción en una frase (≤120 caracteres)
   kind: doc | script | entry | manifest | skill
   when: Cuándo leer o ejecutar
   env: none | python | dotnet | tia
   ---
   ```
2. **Ejecuta `python scripts/Generate-DocIndex.py`** para regenerar `docs/INDEX.md` y `docs/index.json`.
3. **Ejecuta `python scripts/Generate-DocIndex.py --check`**; debe devolver 0 (CI también lo comprueba en `content-index`).
4. Si añades una **herramienta**, sincroniza las tres fuentes según la regla obligatoria #4 y ejecuta las comprobaciones.
5. Si cambias el **comportamiento** (valores predeterminados, significado de errores o reglas de rechazo), explícalo en la sección de cambios de `CHANGELOG.md`, no solo en el mensaje de confirmación.

> Omitir el paso 1 no provoca un fallo porque se usa el primer párrafo como alternativa, pero **omitir el paso 2 hará fallar CI** deliberadamente:
> un índice que no coincide con los archivos deja de ser útil.

---

## 6. Por dónde empezar las tareas habituales

| Tarea | Dónde empezar |
|---|---|
| Instalar para un compañero o equipo nuevo | Sigue la sección de instalación de `README.md`; consulta primero con `-DryRun` |
| Consultar parámetros o existencia de una herramienta | `FindTools(query)` o `docs/tool-capability-matrix.md` |
| **Cambiar de versión de TIA** | `switch-version.ps1` enumera las versiones instaladas y permite elegir; solo modifica `TIA_MCP_VERSION` |
| Cambiar una herramienta | Regla obligatoria #4 y procedimiento completo de la base interna de experiencias (no distribuida con el repositorio), §4.5 |
| Enviar los cambios | `python tools/tiaportal-mcp/push_repo.py --plan` → `--push --message-file <msg>` → volver a ejecutar `--plan` para confirmar que no quedan diferencias |
| Verificar en un equipo real sin afectar al TIA del usuario | Base interna de experiencias (no distribuida con el repositorio), §9, y plantilla `_upstream_diff/verify_*.py` |
| Investigar un error | Busca primero en la base interna de experiencias (no distribuida con el repositorio) y después en `CHANGELOG.md` |

---

## 7. Lista de traspaso (qué llevar al cambiar de ordenador)

| Elemento | Descripción |
|---|---|
| **Repositorio completo o ZIP** | Incluye código fuente, motores precompilados en `runtime/`, documentación y scripts. **Con esto basta para ejecutarlo** |
| Instalación de TIA Portal | V18 o V20 con la opción Openness. **V16/V17 no son compatibles** |
| .NET Framework 4.8 | Incluido en Windows 10/11 |
| Python 3.8+ (opcional) | Solo necesario para comprobaciones, generadores o scripts de verificación |
| Token de GitHub (opcional) | Solo necesario para **enviar cambios**: configura `GITHUB_TOKEN` o usa `TIA_MCP_TOKEN_FILE` para apuntar a un archivo que contenga `ghp_...`. **No incluyas el token en el repositorio** |

**Elementos que no están en el repositorio** y deben configurarse de nuevo al cambiar de equipo: la entrada del conector en `~/.workbuddy/mcp.json` (reinstálala con `install-mcp.ps1`),
el token de GitHub y el puerto del proxy local. Los tres están documentados en la base interna de experiencias (no distribuida con el repositorio).
