@echo off
chcp 65001 >nul
rem Punto de entrada del comando `tia` (V20). Tras añadir la raíz del paquete a PATH, ejecute: tia-v20 gen spec.yaml
rem Los usuarios de V21 deben usar tia.cmd del mismo directorio. Todos los parámetros se transmiten sin cambios al ejecutable del motor.
"%~dp0tools\tiaportal-mcp\src\TiaMcpServer\bin-v20\Release\net48\TiaMcpServer.exe" %*
exit /b %ERRORLEVEL%
