using System;
using System.Linq;
using System.Net;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Validador sin conexión de planes de hardware y red.
    /// Antes de escribir en el proyecto TIA, detecta rutas supuestas, direcciones IP inválidas y escrituras ambiguas de atributos de CPU.
    /// </summary>
    public static class HardwareNetworkPlanValidator
    {
        public static JsonObject Validate(string planJson)
        {
            var errors = new JsonArray();
            var warnings = new JsonArray();
            JsonObject? root = null;

            try
            {
                root = JsonNode.Parse(planJson) as JsonObject;
            }
            catch (Exception ex)
            {
                errors.Add("JSON inválido: " + ex.Message);
            }

            var operations = root?["operations"] as JsonArray;
            if (root != null && operations == null)
                errors.Add("Falta el array operations.");

            if (operations != null)
            {
                for (var i = 0; i < operations.Count; i++)
                {
                    if (operations[i] is not JsonObject op)
                    {
                        errors.Add($"operations[{i}] debe ser un objeto.");
                        continue;
                    }

                    var type = op["type"]?.ToString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(type))
                    {
                        errors.Add($"operations[{i}].type es obligatorio.");
                        continue;
                    }

                    switch (type)
                    {
                        case "EnsureSubnet":
                            ValidateEnsureSubnet(op, i, errors, warnings);
                            break;
                        case "AttachDeviceNodeToSubnet":
                            ValidateAttach(op, i, errors, warnings);
                            break;
                        case "SetCpuCommonSettings":
                            ValidateCpuSettings(op, i, errors, warnings);
                            break;
                        default:
                            errors.Add($"operations[{i}].type '{type}' no es compatible. Usa EnsureSubnet, AttachDeviceNodeToSubnet o SetCpuCommonSettings.");
                            break;
                    }
                }
            }

            return new JsonObject
            {
                ["ok"] = errors.Count == 0,
                ["offlineOnly"] = true,
                ["connectsToTia"] = false,
                ["modifiesProject"] = false,
                ["requiresReadbackAfterApply"] = true,
                ["operationCount"] = operations?.Count ?? 0,
                ["errors"] = errors,
                ["warnings"] = warnings
            };
        }

        private static void ValidateEnsureSubnet(JsonObject op, int index, JsonArray errors, JsonArray warnings)
        {
            RequireResolvedPath(op, "anchorDeviceItemPath", index, errors);
            RequireNonEmpty(op, "subnetName", index, errors);

            var subnetType = op["subnetType"]?.ToString() ?? string.Empty;
            if (!IsSupportedSubnetType(subnetType))
                errors.Add($"operations[{index}].subnetType debe ser IndustrialEthernet/PROFINET/PN/IE.");

            ValidateOptionalNetworkFields(op, index, errors, warnings);
        }

        private static void ValidateAttach(JsonObject op, int index, JsonArray errors, JsonArray warnings)
        {
            RequireResolvedPath(op, "deviceItemPath", index, errors);
            RequireNonEmpty(op, "subnetName", index, errors);

            var node = op["interfaceIndex"];
            if (node == null || !int.TryParse(node.ToString(), out var interfaceIndex) || interfaceIndex < 0)
                errors.Add($"operations[{index}].interfaceIndex debe ser un entero no negativo con índice desde cero obtenido de la lectura de nodos de red.");

            if (op.ContainsKey("anchorDeviceItemPath"))
                RequireResolvedPath(op, "anchorDeviceItemPath", index, errors);

            ValidateOptionalNetworkFields(op, index, errors, warnings);
        }

        private static void ValidateCpuSettings(JsonObject op, int index, JsonArray errors, JsonArray warnings)
        {
            RequireResolvedPath(op, "cpuPath", index, errors);
            var settings = op["settings"] as JsonObject;
            var exact = settings?["exactAttributes"] as JsonObject;
            if (exact == null || exact.Count == 0)
                errors.Add($"operations[{index}].settings.exactAttributes es obligatorio. Los nombres de atributos deben proceder de la lectura de GetDeviceItemInfo/GetDeviceItemNetworkInfo.");

            if (settings != null)
            {
                foreach (var key in settings.Select(kv => kv.Key))
                {
                    if (!string.Equals(key, "exactAttributes", StringComparison.Ordinal))
                        errors.Add($"operations[{index}].settings.{key} no se admite. Usa únicamente exactAttributes.");
                }
            }

            if (exact != null)
            {
                foreach (var kv in exact)
                {
                    if (LooksLikeAlias(kv.Key))
                        errors.Add($"operations[{index}].settings.exactAttributes.{kv.Key} parece un alias. Usa el nombre exacto del atributo TIA obtenido de la lectura.");
                    if (string.IsNullOrWhiteSpace(kv.Value?.ToString()))
                        warnings.Add($"operations[{index}].settings.exactAttributes.{kv.Key} tiene un valor vacío.");
                }
            }
        }

        private static void ValidateOptionalNetworkFields(JsonObject op, int index, JsonArray errors, JsonArray warnings)
        {
            ValidateIp(op, "ip", index, errors);
            ValidateIp(op, "gateway", index, errors);

            var mask = op["mask"]?.ToString();
            if (!string.IsNullOrWhiteSpace(mask) && !IsValidSubnetMask(mask!))
                errors.Add($"operations[{index}].mask no es una máscara de subred IPv4 válida.");

            if (!string.IsNullOrWhiteSpace(op["gateway"]?.ToString()) && string.IsNullOrWhiteSpace(op["ip"]?.ToString()))
                warnings.Add($"operations[{index}].gateway se proporcionó sin ip; verifica el modelo de atributos de destino antes de aplicarlo.");
        }

        private static void ValidateIp(JsonObject op, string propertyName, int index, JsonArray errors)
        {
            var value = op[propertyName]?.ToString();
            if (string.IsNullOrWhiteSpace(value))
                return;

            if (!IPAddress.TryParse(value, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                errors.Add($"operations[{index}].{propertyName} no es una dirección IPv4 válida.");
        }

        private static void RequireNonEmpty(JsonObject op, string propertyName, int index, JsonArray errors)
        {
            if (string.IsNullOrWhiteSpace(op[propertyName]?.ToString()))
                errors.Add($"operations[{index}].{propertyName} es obligatorio.");
        }

        private static void RequireResolvedPath(JsonObject op, string propertyName, int index, JsonArray errors)
        {
            var value = op[propertyName]?.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add($"operations[{index}].{propertyName} es obligatorio.");
                return;
            }

            if (LooksGuessed(value))
                errors.Add($"operations[{index}].{propertyName} parece una ruta supuesta. Resuélvela primero mediante GetProjectTree/GetDeviceItemTree.");
        }

        private static bool LooksGuessed(string value)
        {
            var trimmed = value.Trim();
            if (trimmed.Contains("?", StringComparison.Ordinal) || trimmed.Contains("*", StringComparison.Ordinal))
                return true;
            if (trimmed.StartsWith("TODO", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("example", StringComparison.OrdinalIgnoreCase))
                return true;
            return trimmed.Equals("PLC", StringComparison.OrdinalIgnoreCase)
                   || trimmed.Equals("CPU", StringComparison.OrdinalIgnoreCase)
                   || trimmed.Equals("HMI", StringComparison.OrdinalIgnoreCase);
        }

        private static bool LooksLikeAlias(string value)
        {
            var lower = value.Trim().ToLowerInvariant();
            return lower is "ip" or "ipaddress" or "ipv4" or "mask" or "subnetmask" or "gateway" or "profinetname" or "devicename";
        }

        private static bool IsSupportedSubnetType(string subnetType)
        {
            var value = (subnetType ?? string.Empty).Trim();
            return value.Equals("PROFINET", StringComparison.OrdinalIgnoreCase)
                   || value.Equals("PN", StringComparison.OrdinalIgnoreCase)
                   || value.Equals("IndustrialEthernet", StringComparison.OrdinalIgnoreCase)
                   || value.Equals("Industrial Ethernet", StringComparison.OrdinalIgnoreCase)
                   || value.Equals("PN/IE", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsValidSubnetMask(string value)
        {
            if (!IPAddress.TryParse(value, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                return false;

            var bytes = ip.GetAddressBytes();
            var mask = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
            var inverted = ~mask;
            return (inverted & (inverted + 1)) == 0;
        }
    }
}
