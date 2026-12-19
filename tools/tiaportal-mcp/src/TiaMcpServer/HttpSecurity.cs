using System;
using System.Net;

namespace TiaMcpServer
{
    /// <summary>
    /// Decisiones de seguridad del transporte HTTP, separadas de HttpListener para que sean fáciles de razonar
    /// (y de fijar desde el conjunto de pruebas sin conexión). Este endpoint puede descargar a un PLC y eliminar bloques,
    /// así que «quién puede llamarlo» no es un detalle menor.
    /// Portado del repositorio original bulaofen0036-coder/TIA_Portal_Openness_MCP (commit 53731356).
    /// </summary>
    internal static class HttpSecurity
    {
        /// <summary>Los navegadores adjuntan Origin a las solicitudes entre sitios; una página de cualquier otro sitio no debe
        /// poder controlar este servidor (un POST text/plain no necesita comprobación previa CORS). Los clientes que no son
        /// navegadores no envían Origin y se permiten.</summary>
        public static bool IsAllowedOrigin(string? origin)
        {
            if (string.IsNullOrEmpty(origin)) return true;
            // Los marcos aislados y las páginas file:// envían el literal "null", en el que no confiamos.
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
            return IsLoopbackHost(uri.Host);
        }

        public static bool IsLoopbackHost(string? host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            string h = host!.Trim('[', ']');
            if (string.Equals(h, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
            return IPAddress.TryParse(h, out var ip) && IPAddress.IsLoopback(ip);
        }
    }
}
