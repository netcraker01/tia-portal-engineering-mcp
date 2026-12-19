using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TiaMcpServer.ModelContextProtocol
{
    // ───────────────────────────────────────────────────────────────────────────
    //  Capa de integración del diagnóstico de argumentos; la validación reside en ArgDiagnostics.cs, comprobable sin dependencias externas.
    //
    //  Problema observado: si faltan argumentos o sus nombres son incorrectos, el cliente solo recibe
    //        Se ha producido un error al invocar 'GetSoftwareTree'.
    //  sin saber qué falta ni cuál es el nombre correcto. El SDK falla al enlazar los argumentos,
    //  antes de ejecutar el método, por lo que la validación interna llega demasiado tarde.
    //  El cliente de IA acaba adivinando los nombres por ensayo y error.
    //
    //  Se aplica al registrar las herramientas, en lugar de añadir validaciones individuales:
    //  una omisión dejaría un error sin contexto, especialmente al añadir herramientas nuevas.
    //  Centralizarlo garantiza que toda herramienta disponible para el modelo pase por esta capa.
    //
    //  Criterio conservador: si no se puede leer InputSchema, se permite la llamada sin validarla.
    //  Es preferible omitir un diagnóstico a bloquear una llamada válida.
    // ───────────────────────────────────────────────────────────────────────────
    public static partial class McpServer
    {
        /// <summary>Único punto de registro: diagnóstico de argumentos por fuera y protección de respuestas grandes por dentro.
        /// Todos los registros de herramientas MCP deben pasar por aquí para no omitir ninguna de las dos protecciones.
        /// El diagnóstico se sitúa fuera para interceptar la llamada antes del enlace de argumentos,
        /// sin permitir ningún efecto secundario.</summary>
        public static IList<McpServerTool> WrapTools(IList<McpServerTool> tools) =>
            WrapWithArgDiagnostics(WrapWithWindowPolicy(WrapWithResponseGuard(tools)));

        /// <summary>Envuelve cada herramienta para proporcionar errores de argumentos comprensibles.</summary>
        public static IList<McpServerTool> WrapWithArgDiagnostics(IList<McpServerTool> tools)
        {
            if (tools == null) return new List<McpServerTool>();
            var outList = new List<McpServerTool>(tools.Count);
            foreach (var t in tools)
            {
                if (t == null) continue;
                outList.Add(new ArgDiagnosticTool(t));
            }
            return outList;
        }
    }

    internal sealed class ArgDiagnosticTool : McpServerTool
    {
        private readonly McpServerTool _inner;

        public ArgDiagnosticTool(McpServerTool inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        // El protocolo conserva la descripción original: esta capa solo interviene ante errores y no cambia el contrato público.
        public override Tool ProtocolTool => _inner.ProtocolTool;

        public override async ValueTask<CallToolResult> InvokeAsync(
            RequestContext<CallToolRequestParams> request,
            CancellationToken cancellationToken = default)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            var tool = ProtocolTool;
            var known = new List<string>();
            var required = new List<string>();
            var types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (ReadSchema(tool, known, required, types))
            {
                var supplied = new List<string>();
                var args = request.Params?.Arguments;
                if (args != null)
                    foreach (var kv in args)
                        if (!IsProtocolField(kv.Key))
                            supplied.Add(kv.Key);

                // Las herramientas sin argumentos requieren un caso específico. ArgDiagnostics.Check interpreta
                // known vacío como un esquema ilegible y permite la llamada: si no puede validarla, no la bloquea.
                // Sin embargo, un esquema legible sin argumentos también produce una colección vacía.
                // Sin distinguir ambos casos, GetState / Connect / Disconnect / SaveProject /
                // CloseProject aceptarían argumentos inexistentes y ejecutarían la operación igualmente
                // (SaveProject escribiría en disco).
                // Esta distinción se mantiene aquí: la semántica de Check está fijada por sus pruebas sin dependencias externas.
                if (known.Count == 0)
                {
                    if (supplied.Count > 0)
                        return TextError((tool?.Name ?? "(herramienta)")
                            + " no acepta argumentos, pero recibió: " + string.Join(", ", supplied)
                            + ". Se habrían IGNORADO SIN AVISO (no se ha ejecutado nada).");
                }
                else
                {
                    string problem = ArgDiagnostics.Check(tool?.Name ?? "(herramienta)", known, required, supplied, types);
                    if (problem.Length > 0)
                        return TextError(problem);
                }
            }

            // Si los argumentos son válidos, delega y devuelve el resultado original, sin modificarlo ni envolverlo de nuevo.
            return await _inner.InvokeAsync(request, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Campos añadidos por el protocolo que no cuentan como argumentos de la herramienta.</summary>
        private static bool IsProtocolField(string key) =>
            string.Equals(key, "_meta", StringComparison.OrdinalIgnoreCase);

        /// <summary>Extrae los nombres de propiedades, la lista required y los tipos del esquema JSON de la herramienta.
        /// Devuelve false si no puede leerlo, en cuyo caso esta llamada no se valida.</summary>
        private static bool ReadSchema(Tool? tool, List<string> known, List<string> required,
                                      Dictionary<string, string> types)
        {
            if (tool == null) return false;
            try
            {
                JsonElement schema = tool.InputSchema;
                if (schema.ValueKind != JsonValueKind.Object) return false;
                // La ausencia de properties indica una herramienta sin argumentos, no un esquema ilegible.
                // El SDK siempre incluye properties cuando hay argumentos, así que aquí el vacío es válido para decidir.
                if (!schema.TryGetProperty("properties", out var props)) return true;
                if (props.ValueKind != JsonValueKind.Object) return false;

                foreach (var p in props.EnumerateObject())
                {
                    known.Add(p.Name);
                    if (p.Value.ValueKind == JsonValueKind.Object
                        && p.Value.TryGetProperty("type", out var ty)
                        && ty.ValueKind == JsonValueKind.String)
                    {
                        var s = ty.GetString();
                        if (!string.IsNullOrEmpty(s)) types[p.Name] = s!;
                    }
                }

                if (schema.TryGetProperty("required", out var req) && req.ValueKind == JsonValueKind.Array)
                    foreach (var r in req.EnumerateArray())
                        if (r.ValueKind == JsonValueKind.String)
                        {
                            var s = r.GetString();
                            if (!string.IsNullOrEmpty(s)) required.Add(s!);
                        }

                return true;
            }
            catch
            {
                return false;   // No poder leer el esquema nunca debe bloquear la llamada.
            }
        }

        private static CallToolResult TextError(string message) =>
            new CallToolResult
            {
                IsError = true,
                Content = new List<ContentBlock> { new TextContentBlock { Text = message } }
            };
    }
}
