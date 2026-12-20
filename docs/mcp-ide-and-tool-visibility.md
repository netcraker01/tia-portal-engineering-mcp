---
summary: Configura los clientes MCP y controla qué herramientas de TIA Portal se exponen a un agente.
kind: doc
when: Al conectar un cliente MCP o al reducir la superficie de herramientas visibles.
env: none
---

# Visibilidad de clientes MCP y herramientas

## Clientes stdio locales

Los clientes MCP locales en Windows deben lanzar
`tools/tiaportal-mcp/tia_mcp_launcher.bat`. Usa el ejemplo de
`cursor-mcp.example.json` como punto de partida y sustituye
`<repository-root>` por la ruta absoluta del checkout.

## Servidor TCP en Windows

El instalador de Windows conserva el registro local por `stdio` y, además,
prepara el endpoint HTTP autenticado para agentes que se ejecutan en otro equipo.
Ejecuta el instalador con permisos de administrador para que pueda registrar la
reserva de URL de HTTP.sys y la regla de entrada del firewall:

```powershell
powershell -ExecutionPolicy Bypass -File .\install-mcp.ps1
```

Al finalizar, el instalador muestra el token que debe guardarse en un gestor de
contraseñas y entregarse al configurar el cliente remoto. No guardes ese token en
el repositorio, en scripts compartidos ni en incidencias. El endpoint usa el
puerto TCP `8765` y queda disponible en:

```text
http://<dirección-ip-del-Windows>:8765/mcp
```

El servidor arranca al iniciar sesión en Windows. El instalador no habilita el
firewall ni abre el perfil público; crea una regla limitada a los perfiles
Domain/Private y a la subred local. Exige que los tres perfiles del firewall ya
estén habilitados y bloqueen por defecto el tráfico entrante; si no se cumple,
rechaza la instalación sin cambiar la política del equipo. HTTP no cifra el
token ni el tráfico, por lo que el endpoint solo debe usarse en una LAN de
confianza o una VPN. No publiques el puerto directamente en Internet.

## Cliente OpenCode remoto

En OpenCode V2, configura el endpoint como servidor remoto y proporciona el
token en el encabezado Bearer:

```jsonc
{
  "mcp": {
    "servers": {
      "tia-portal": {
        "type": "remote",
        "url": "http://<windows-lan-ip>:8765/mcp",
        "oauth": false,
        "headers": {
          "Authorization": "Bearer <token-mostrado-por-el-instalador>"
        }
      }
    }
  }
}
```

Sustituye la dirección y el token por los valores del host instalado. Otros
agentes MCP deben apuntar a la misma URL Streamable HTTP y enviar
`Authorization: Bearer <token>`. Si el agente solo admite `stdio`, debe
ejecutarse localmente en Windows o usar un puente compatible.

La instalación y el handshake MCP no conectan automáticamente con TIA ni abren
un proyecto. Las herramientas de ingeniería solo acceden a TIA cuando el agente
las invoca.

## Reducir la superficie de herramientas

Prefiere el perfil lite del servidor o los permisos de OpenCode cuando un agente
solo necesite inspección del proyecto de solo lectura. La visibilidad de
herramientas no es una frontera de autorización: el servidor debe hacer cumplir
las políticas de seguridad y de escritura de forma independiente.
