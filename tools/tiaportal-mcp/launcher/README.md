---
summary: Manual Windows tray launcher for the version-matched TIA MCP server
kind: doc
when: Building or running the standalone tray launcher
env: dotnet
---

# Lanzador de bandeja de TIA MCP

Compila en Windows con las herramientas de destino de .NET Framework 4.8 y el
SDK de .NET:

```powershell
dotnet build tools/tiaportal-mcp/launcher/TiaMcpLauncher.csproj -c Release
```

El instalador ofrece iniciar `TiaMcpTray.exe` al terminar. También se puede
ejecutar desde el acceso directo. Selecciona una instalación de TIA detectada
y la raíz del paquete que contiene `runtime\v18` a `runtime\v21`; confirma la
configuración antes de iniciar. La variable `TiaPortalLocation` permite indicar
una instalación fuera de las rutas habituales. Si el instalador detecta una sola
versión de TIA, puede iniciarla automáticamente; con varias versiones solicita
la selección.

El lanzador copia el runtime de la versión elegida a una carpeta nueva con ACL
restringida bajo `%LOCALAPPDATA%`. La clave API se guarda en `appsettings.json`
y nunca se pasa como argumento del proceso. El instalador permite conservar la
clave automática —se genera si aún no existe— o introducir una clave personal
de 64 caracteres hexadecimales en minúsculas. La clave se conserva en
`%LOCALAPPDATA%\TiaMcpTray\api-key.txt`; se comprueba que el directorio y el
archivo pertenezcan al usuario actual y tengan permisos restrictivos.

El servidor escucha solo en **http://127.0.0.1:8765/mcp**. Para un agente MCP
remoto, utilice el túnel SSH autenticado configurado en el cliente; no exponga
el puerto directamente a la LAN. El menú de bandeja **Detalles de conexión**
muestra o copia el endpoint y la cabecera `X-API-Key`. Proteja el portapapeles
y comparta la clave de forma segura. El lanzador no modifica la configuración
de clientes.

El instalador reserva `http://127.0.0.1:8765/` en HTTP.sys para el usuario
actual, sin modificar el Firewall. Si otro servicio ya ocupa el puerto, el
servidor no podrá iniciar; consulte el registro y no detenga ese servicio sin
identificarlo y autorizarlo.

El icono de notificación abre el registro de salida estándar y errores. Cerrar
la ventana del registro la oculta; use **Salir** en el menú para detener solo
el proceso MCP directo. El lanzador no enumera ni termina procesos descendientes
ni TIA. El registro indica que se inició un proceso, pero la preparación actual
no confirma que el endpoint HTTP esté listo. El búfer es limitado y puede
descartar líneas bajo carga.

Al salir normalmente, se elimina el runtime temporal privado una vez terminado
el proceso MCP. Si el lanzador falla o no puede detener el proceso, el runtime
temporal y su clave pueden permanecer en `%LOCALAPPDATA%`; elimínelos manualmente
solo después de confirmar que ningún proceso los usa. El almacén persistente de
la clave no se elimina al salir; borrar su clave la rota en el siguiente inicio
y exige actualizar todos los clientes.
