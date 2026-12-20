@echo off
chcp 65001 >nul
rem Registra este MCP V20 en Claude Desktop, Claude Code, Cursor y VS Code. Para V21 use configure-mcp.bat.
rem Combina la ruta del ejecutable con la configuración existente y crea una copia *.bak.
if not exist "%~dp0tools\tiaportal-mcp\src\TiaMcpServer\bin-v20\Release\net48\TiaMcpServer.exe" (
    echo [ERROR] No se encuentra el motor. Descomprima el paquete completo.
    pause
    exit /b 1
)
echo Registrando TIA Portal MCP V20 en los clientes de IA detectados...
echo.
"%~dp0tools\tiaportal-mcp\src\TiaMcpServer\bin-v20\Release\net48\TiaMcpServer.exe" config %*
echo.
echo Al finalizar, reinicie el cliente de IA correspondiente.
echo Para modelos menos capaces o límites de herramientas, ejecute: configure-mcp-v20.bat --lite
echo Si hay errores de conexión, ejecute: tia-v20.cmd doctor  ^(agregue --fix para reparar el grupo Openness^)
echo Para configurar otros clientes manualmente, ejecute: configure-mcp-v20.bat --print
pause
