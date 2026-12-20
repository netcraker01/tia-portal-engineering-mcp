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

## Cliente OpenCode remoto

OpenCode en Linux debe usar el endpoint HTTP del host Windows en lugar de
lanzar un proceso de Windows localmente:

```jsonc
{
  "mcp": {
    "servers": {
      "tia-portal-engineering": {
        "type": "remote",
        "url": "http://<windows-lan-ip>:8765/mcp",
        "oauth": false,
        "protocol": "legacy"
      }
    }
  }
}
```

El modo de red sin autenticación solo debe habilitarse en una LAN de confianza y
debe restringirse con reglas del Firewall de Windows. El endpoint expone
operaciones reales de escritura sobre proyectos y de descarga a PLC.

## Reducir la superficie de herramientas

Prefiere el perfil lite del servidor o los permisos de OpenCode cuando un agente
solo necesite inspección del proyecto de solo lectura. La visibilidad de
herramientas no es una frontera de autorización: el servidor debe hacer cumplir
las políticas de seguridad y de escritura de forma independiente.