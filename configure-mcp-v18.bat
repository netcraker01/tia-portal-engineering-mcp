@echo off
chcp 65001 >nul
rem Registra este MCP V18 en los clientes instalados: WorkBuddy, Claude Desktop, Claude Code, Cursor y VS Code.
rem Para V20 use configure-mcp-v20.bat; para V21 use configure-mcp.bat.
rem Combina la ruta del ejecutable con la configuración existente y crea una copia *.bak.
rem No requiere permisos de administrador; reinicie el cliente después.
if not exist "%~dp0install-mcp.ps1" (
    echo [ERROR] No se encuentra install-mcp.ps1. Descomprima el paquete completo.
    pause
    exit /b 1
)
if not exist "%~dp0tools\tiaportal-mcp\src\TiaMcpServer\bin-v18\Release\net48\TiaMcpServer.exe" (
    echo [ERROR] No se encuentra el motor V18. Descomprima el paquete completo.
    pause
    exit /b 1
)

rem Se fija V18 para evitar seleccionar otra versión.
powershell -ExecutionPolicy Bypass -File "%~dp0install-mcp.ps1" -TiaMajorVersion 18 %*

echo.
echo Al finalizar, reinicie el cliente de IA correspondiente.
echo Para modelos menos capaces o clientes con límite de herramientas, use -Lite.
echo Para previsualizar los cambios, agregue -DryRun.
echo Para otros clientes no configurados automáticamente, use install-mcp.ps1 -Client cursor.
pause
