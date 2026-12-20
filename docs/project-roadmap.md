---
summary: Identidad, alcance, arquitectura y plan por fases del proyecto para el soporte de TIA Portal V19.
kind: doc
when: Al planificar la implementación, el despliegue o la verificación de este proyecto.
env: none
---

# MCP de ingeniería de TIA Portal — Hoja de ruta del proyecto

## Identidad del proyecto

- **Nombre visible:** TIA Portal Engineering MCP
- **Repositorio:** `netcraker01/tia-portal-engineering-mcp`
- **Base inicial:** `1748477582/tia-portal-openness-mcp`
- **Base de licencia:** MIT; conserva la licencia y el aviso de copyright originales.

## Objetivo

Construir un servidor MCP mantenido que controle Siemens TIA Portal mediante Openness,
con TIA Portal V19 como primer objetivo compatible y OpenCode como cliente principal.

La primera versión debe soportar esta topología de despliegue:

```text
OpenCode en Linux
        │
        │ MCP Streamable HTTP por la LAN de confianza
        ▼
Host Windows (TIA Portal V19 + Openness)
        │
        ▼
TIA Portal V19
```

## Estado actual

El soporte de V19 está implementado como una compilación específica de versión de .NET Framework.
El host Windows con V19 ha compilado y cargado la compilación sin problemas. El código
original usa compilaciones específicas por versión porque los ensamblados de Siemens Openness están
vinculados a una versión principal de TIA Portal.

## Fases de entrega

1. **Entorno**
   - Instalar el SDK de .NET, el pack de destino de .NET Framework, Git y Python
     en el host de compilación de Windows.
   - Verificar TIA Portal V19, Openness y la pertenencia al grupo
     `Siemens TIA Openness`.

2. **Compilación de V19**
   - Añadir `TiaMcpServer.V19.csproj`.
   - Referenciar Siemens Openness V19.
   - Añadir la salida de runtime de V19 y el soporte del lanzador consciente de la versión.
   - Auditar las API protegidas actualmente como V20+ y producir una matriz de capacidades de V19.
   - Exclusiones en tiempo de compilación para V19: importación de documentos SIMATIC SD, objetos
     mapeados de Version Control y `CommunicationConnections` de hardware.

3. **Transporte remoto**
   - Ejecutar el servidor MCP en el host Windows.
   - Exponer el endpoint `/mcp` en la dirección LAN de Windows.
   - Admitir el acceso sin autenticación solo cuando se habilite explícitamente y esté protegido
     por una red de confianza y reglas del Firewall de Windows.

4. **Verificación**
   - Ejecutar las comprobaciones sin conexión en Linux y Windows.
   - Ejecutar la compilación de V19 y su proyecto de pruebas administrado en el host Windows.
   - Validar las operaciones de proyecto de solo lectura antes de habilitar escrituras.
   - Probar el handshake MCP remoto y las llamadas a herramientas desde OpenCode en Linux.

5. **Documentación**
   - Documentar los requisitos previos de Windows y los pasos de compilación.
   - Documentar el despliegue asistido por SSH.
   - Documentar la configuración remota de OpenCode.
   - Documentar copia de seguridad, seguridad de escritura, exposición de red y reversión.

## Frontera de seguridad

Este MCP puede modificar proyectos de ingeniería y puede descargar software a PLC.
Ninguna operación de escritura debe probarse contra un proyecto de producción. Todo
cambio en la ruta de escritura debe incluir una copia de seguridad y un paso de verificación real.