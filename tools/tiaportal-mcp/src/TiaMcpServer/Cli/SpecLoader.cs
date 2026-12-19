using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using YamlDotNet.Serialization;

namespace TiaMcpServer.Cli
{
    /// <summary>
    /// Carga una especificación de proyecto desde un archivo .json (se devuelve sin cambios) o .yaml/.yml y devuelve una cadena
    /// JSON adecuada para <c>McpServer.ScaffoldProject</c> / <c>McpServer.PatchProject</c>.
    /// JSON es la forma canónica y sin ambigüedades (las IA deben emitirla); YAML es una comodidad para las personas.
    /// </summary>
    public static class SpecLoader
    {
        public static string LoadAsJson(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException($"no se encontró el archivo de especificación: {path}");

            var text = File.ReadAllText(path); // ReadAllText elimina el BOM UTF-8 si existe
            text = ResolveBundleToken(text);
            var ext = Path.GetExtension(path).ToLowerInvariant();

            if (ext == ".json")
                return text; // pass-through, no YAML round-trip

            if (ext == ".yaml" || ext == ".yml")
                return YamlToJson(text);

            // Extensión desconocida: se infiere por el contenido. Si empieza por { o [ es JSON; en caso contrario se trata como YAML.
            var trimmed = text.TrimStart();
            if (trimmed.StartsWith("{") || trimmed.StartsWith("["))
                return text;
            return YamlToJson(text);
        }

        // Las plantillas de especificación incluidas hacen referencia a archivos .scl/.s7dcl empaquetados mediante el token "__BUNDLE__",
        // de modo que funcionan sin editar rutas absolutas a mano. Se resuelve a la raíz del
        // paquete (se localiza subiendo desde el exe hasta un directorio que contenga templates/ y tools/).
        // Se usan barras normales para que el resultado siga siendo válido dentro de valores de cadena JSON (sin escapes con \)
        // y para que las API de archivos de Windows las acepten. Si no se encuentra la raíz, el token se deja
        // sin cambios y el usuario debe sustituirlo manualmente.
        private static string ResolveBundleToken(string text)
        {
            if (!text.Contains("__BUNDLE__")) return text;
            var root = FindBundleRoot();
            if (root == null) return text;
            return text.Replace("__BUNDLE__\\\\", root + "/")  // JSON "__BUNDLE__\\templates" -> root + "/templates"
                       .Replace("__BUNDLE__/", root + "/")      // forma YAML / con barras normales
                       .Replace("__BUNDLE__", root);
        }

        private static string? FindBundleRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 12 && dir != null; i++, dir = dir.Parent)
                if (Directory.Exists(Path.Combine(dir.FullName, "templates")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "tools")))
                    return dir.FullName.Replace('\\', '/');
            return null;
        }

        public static string YamlToJson(string yaml)
        {
            var graph = new DeserializerBuilder().Build().Deserialize<object?>(yaml);
            return ToNode(graph)?.ToJsonString() ?? "{}";
        }

        // YamlDotNet convierte los mapeos en Dictionary<object,object>, las secuencias en List<object>
        // y todos los escalares en cadenas. Se reconstruye un JsonNode y se infieren los tipos escalares para que
        // el JSON entregado a ScaffoldProject vuelva a interpretar correctamente números y booleanos.
        private static JsonNode? ToNode(object? o)
        {
            switch (o)
            {
                case null:
                    return null;
                case IDictionary<object, object> map:
                {
                    var obj = new JsonObject();
                    foreach (var kv in map)
                        obj[Convert.ToString(kv.Key, CultureInfo.InvariantCulture) ?? ""] = ToNode(kv.Value);
                    return obj;
                }
                case string s:
                    return InferScalar(s);
                case IEnumerable<object> list:
                {
                    var arr = new JsonArray();
                    foreach (var item in list)
                        arr.Add(ToNode(item));
                    return arr;
                }
                default:
                    return JsonValue.Create(o);
            }
        }

        private static JsonNode? InferScalar(string s)
        {
            if (s.Length == 0) return JsonValue.Create("");
            switch (s)
            {
                case "null": case "Null": case "NULL": case "~": return null;
                case "true": case "True": case "TRUE": return JsonValue.Create(true);
                case "false": case "False": case "FALSE": return JsonValue.Create(false);
            }
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l))
                return JsonValue.Create(l);
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                return JsonValue.Create(d);
            return JsonValue.Create(s);
        }
    }
}
