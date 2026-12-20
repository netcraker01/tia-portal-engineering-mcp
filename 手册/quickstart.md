# Inicio rápido — TIA Portal MCP (edición paquete de entrega)

Este documento está alineado con el **`README.md` de la raíz del paquete**: el paquete de entrega ya incluye **`TiaMcpServer.exe`**, por lo que en general **no necesitas** ejecutar `dotnet build` tú mismo. Solo si vas a desarrollar el servidor a partir del código fuente proporcionado por Siemens tendrás que compilarlo (fuera del alcance de los pasos de este paquete).

---

## 1. Requisitos previos

- **Windows**, **.NET Framework 4.8**
- **TIA Portal** (recomendado **V21**; otros versiones principales según el entorno y el PublicAPI)
- El usuario pertenece al grupo **`Siemens TIA Openness`**: `whoami /groups | findstr Openness`
- Variable de entorno de usuario **`TiaPortalLocation`** = raíz de instalación de Portal, por ejemplo:  
  `D:\app\TIA21\Portal V21` o `C:\Program Files\Siemens\Automation\Portal V21`
- En la primera conexión, permite el acceso de **Openness** dentro de TIA

---

## 2. Verificación del paquete (sin conexión)

Desde la **raíz del paquete de entrega** (la carpeta que contiene `README.md`):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Validate-Bundle.ps1
```

---

## 3. Conectar el MCP — **se recomienda stdio**

Copia `cursor-mcp.example.json` en la configuración de tu cliente. Indica en `command` la **ruta absoluta** de:

`tools\tiaportal-mcp\src\TiaMcpServer\bin\Release\net48\TiaMcpServer.exe`

Reinicia el cliente. Primeras llamadas de automatización: **`Bootstrap`** → **`Connect`** → **`GetProjectTree`**.

**Documentación estática incluida en este paquete:**

- `manifest/tools-list.json` — nombres de herramientas / capas  
- `docs/tool-capability-matrix.md` — matriz de capacidades  

Cuando el servidor esté en ejecución, **`tools/list`** (o el selector de herramientas de tu cliente) es la lista **autoritativa** en tiempo de ejecución: los recuentos pueden variar ligeramente entre compilaciones.

---

## 4. Transporte HTTP (avanzado)

```powershell
TiaMcpServer.exe --transport http --http-prefix http://127.0.0.1:8765/ --http-api-key <secret>
```

- **`GET /mcp/health`** — solo comprobación de vida  
- **`POST /mcp`** — sesión **MCP JSON-RPC** completa (no una sola llamada `tools/call` suelta). Los scripts personalizados deben implementar el protocolo (initialize, session/SSE según corresponda). Consulta **`tools/tiaportal-mcp/skill/SKILL.md`** §2.

---

## 5. Primeras comprobaciones dentro de la sesión de TIA

Pídele a tu asistente que ejecute:

1. `RunCapabilitySelfTest` — prueba de humo del entorno  
2. Con un proyecto abierto: `Connect` → `AttachToOpenProject`, o créalo con `CreateProject` → `GetProjectTree`

---

## 6. Lo que Openness no puede hacer

Leer/escribir RUN/STOP de la CPU, buffer de diagnósticos y borrar forces selectivos como operaciones discretas en tiempo de ejecución — consulta **`openness-limitations.md`**. Para datos en ejecución, prefiere **OPC UA**.

---

## 7. Solución de problemas

| Síntoma | Solución |
|---------|-----|
| `TIA Portal not running` | Inicia TIA primero |
| Árbol vacío | Abre un proyecto o usa `CreateProject` / `AttachToOpenProject` |
| Openness denegado | Grupo de Windows + diálogo de autorización de TIA |
| MCP HTTP se cuelga | No uses un POST suelto; usa un cliente stdio o un cliente MCP completo |

Más información: **`error-model.md`**. Recetas de lenguaje natural: **`TIA_NL_INTENT_RECIPES.md`**.