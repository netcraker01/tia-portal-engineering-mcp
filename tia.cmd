@echo off
chcp 65001 >nul
rem Punto de entrada del comando `tia` (V21). Tras añadir la raíz del paquete a PATH, ejecute: tia gen spec.yaml
rem Los usuarios de V20 deben usar tia-v20.cmd del mismo directorio. Todos los parámetros se transmiten sin cambios al ejecutable del motor.
"%~dp0tools\tiaportal-mcp\src\TiaMcpServer\bin\Release\net48\TiaMcpServer.exe" %*
exit /b %ERRORLEVEL%
