using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using TiaMcpServer.Siemens;


namespace TiaMcpServer.ModelContextProtocol
{
    // Partial: devices. Extracted from McpServer.cs (god-file split); behavior unchanged.
    public static partial class McpServer
    {
        #region devices

        [McpServerTool(Name = "GetProjectTree"), Description("[L1][Project] Obtiene el árbol completo de dispositivos y software del proyecto como dibujo ASCII. Requiere: Connect + OpenProject. Llámala SIEMPRE primero después de abrir un proyecto para descubrir el softwarePath exacto (por ejemplo, 'PLC_1') y las rutas de dispositivos necesarias para todas las demás herramientas de PLC/HMI/hardware. Devuelve nombres de dispositivos, nodos de software y nodos HMI.")]
        public static ResponseProjectTree GetProjectTree()
        {
            try
            {
                var tree = Portal.GetProjectTree();

                if (!string.IsNullOrEmpty(tree))
                {
                    return new ResponseProjectTree
                    {
                        Message = "Project tree retrieved",
                        Tree = "```\n" + tree + "\n```",
                        Meta = new JsonObject
                        {
                            ["timestamp"] = DateTime.Now,
                            ["success"] = true
                        }
                    };
                }
                else
                {
                    throw new McpException("Failed retrieving project tree", McpErrorCode.InternalError);
                }
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error retrieving project tree: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "GetDeviceInfo"), Description("[L2][Hardware] Obtiene información de un dispositivo del proyecto o sesión actuales.")]
        public static ResponseDeviceInfo GetDeviceInfo(
            [Description("devicePath: defines the path in the project structure to the device")] string devicePath)
        {
            try
            {
                var device = Portal.GetDevice(devicePath);

                if (device != null)
                {
                    device.Message = $"Device info retrieved from '{devicePath}'";
                    device.Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true
                    };
                    return device;
                }
                else
                {
                    throw new McpException($"Device not found at '{devicePath}'", McpErrorCode.InternalError);
                }
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error retrieving device info from '{devicePath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "GetDeviceItemInfo"), Description("[L2][Hardware] Obtiene información de un elemento de dispositivo del proyecto o sesión actuales.")]
        public static ResponseDeviceItemInfo GetDeviceItemInfo(
            [Description("deviceItemPath: defines the path in the project structure to the device item")] string deviceItemPath)
        {
            // Openness compliance: enumerate DeviceItem attributes on the STA thread.
            return Portal.RunOnSta(() =>
            {
                try
                {
                    var deviceItem = Portal.GetDeviceItem(deviceItemPath);

                    if (deviceItem != null)
                    {
                        var attributes = Helper.GetAttributeList(deviceItem);

                        return new ResponseDeviceItemInfo
                        {
                            Message = $"Device item info retrieved from '{deviceItemPath}'",
                            Name = deviceItem.Name,
                            Attributes = attributes,
                            Description = deviceItem.ToString(),
                            Meta = new JsonObject
                            {
                                ["timestamp"] = DateTime.Now,
                                ["success"] = true
                            }
                        };
                    }
                    else
                    {
                        throw new McpException($"Device item not found at '{deviceItemPath}'", McpErrorCode.InternalError);
                    }
                }
                catch (Exception ex) when (ex is not McpException)
                {
                    throw McpError.WithRecovery(ex, $"Unexpected error retrieving device item info from '{deviceItemPath}': {ex.Message}{McpHints.Recovery(ex)}");
                }
            });
        }

        [McpServerTool(Name = "GetDeviceItemTree"), Description("[L2][Hardware] Obtiene una vista de subárbol de un elemento de dispositivo (componentes de hardware y elementos de dispositivo subordinados).")]
        public static ResponseTree GetDeviceItemTree(
            [Description("deviceItemPath: path in the project structure to the device item")] string deviceItemPath,
            [Description("maxDepth: recursion depth, default 4")] int maxDepth = 4)
        {
            try
            {
                var tree = Portal.GetDeviceItemTree(deviceItemPath, maxDepth);
                if (!string.IsNullOrEmpty(tree))
                {
                    return new ResponseTree
                    {
                        Message = $"Device item tree retrieved from '{deviceItemPath}'",
                        Tree = "```\n" + tree + "\n```",
                        Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
                    };
                }

                throw new McpException($"Device item not found at '{deviceItemPath}'", McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error retrieving device item tree from '{deviceItemPath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "GetDeviceItemNetworkInfo"), Description("[L2][Hardware] Obtiene los atributos relacionados con la red del DeviceItem mediante un filtro heurístico. No incluye los atributos dinámicos Address/SubnetMask del NetworkNode PROFINET; use GetDeviceIpAddress para leerlos y SetProfinetNodeNetworkConfiguration para cambiarlos.")]
        public static ResponseNetworkInfo GetDeviceItemNetworkInfo(
            [Description("deviceItemPath: path in the project structure to the device item")] string deviceItemPath)
        {
            try
            {
                var attrs = Portal.GetDeviceItemNetworkInfo(deviceItemPath);
                if (attrs != null)
                {
                    return new ResponseNetworkInfo
                    {
                        Message = $"Network info retrieved from '{deviceItemPath}'",
                        DeviceItemName = deviceItemPath.Split('/').LastOrDefault(),
                        Attributes = attrs,
                        Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
                    };
                }

                throw new McpException($"Device item not found at '{deviceItemPath}'", McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error retrieving network info from '{deviceItemPath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "ExportDeviceAml"), Description("[L2][Hardware] Solo lectura: exporta la configuración de hardware de un dispositivo a un archivo .aml de AutomationML (CAx). El archivo contiene la dirección IP configurada, la subred/máscara, el nombre del dispositivo PROFINET y la topología: información que GetDeviceItemNetworkInfo omite. devicePath es la ruta de estación o dispositivo de GetProjectTree (por ejemplo, 'S7-1200 station_3'). exportPath puede ser una carpeta (archivo llamado <device>.aml) o una ruta .aml completa. NO modifica el proyecto ni pasa a modo en línea.")]
        public static ResponseExportDeviceAml ExportDeviceAml(
            [Description("devicePath: station/device path from GetProjectTree, e.g. 'S7-1200 station_3'")] string devicePath,
            [Description("exportPath: target folder or full .aml file path")] string exportPath)
        {
            try
            {
                var result = Portal.ExportDeviceConfigurationAml(devicePath, exportPath);
                return new ResponseExportDeviceAml
                {
                    Message = $"Device '{result.DeviceName}' exported to AML at '{result.FilePath}' (state={result.State}, errors={result.ErrorCount}, warnings={result.WarningCount})",
                    DeviceName = result.DeviceName,
                    FilePath = result.FilePath,
                    Success = result.Success,
                    State = result.State,
                    ErrorCount = result.ErrorCount,
                    WarningCount = result.WarningCount,
                    Messages = result.Messages,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, $"CAx/AML export failed for '{devicePath}': {pex.Message}");
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error exporting AML from '{devicePath}': {ex.Message}");
            }
        }

        [McpServerTool(Name = "SetDeviceItemAttribute"), Description("[L2][Hardware] Establece un atributo exacto de DeviceItem por nombre, con coerción de tipo y detalle de error devuelto. No modifica los atributos dinámicos Address/SubnetMask de un NetworkNode PROFINET; para IP use SetProfinetNodeNetworkConfiguration.")]
        public static ResponseMessage SetDeviceItemAttribute(
            [Description("deviceItemPath: path in the project structure to the device item")] string deviceItemPath,
            [Description("attributeName: exact attribute name from GetDeviceItemInfo/GetDeviceItemNetworkInfo")] string attributeName,
            [Description("value: new value as string; converted based on current attribute type")] string value)
        {
            try
            {
                return Portal.SetDeviceItemAttribute(deviceItemPath, attributeName, value);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error setting device item attribute '{attributeName}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "SetProfinetNodeNetworkConfiguration"), Description("[L2][Hardware][Destructivo] Cambia la configuración IP del primer NetworkNode PROFINET/Ethernet del dispositivo mediante los atributos dinámicos Address y SubnetMask de Openness. No usa atributos de DeviceItem. Por defecto dryRun=true; para escribir pase dryRun=false. Después de escribir, relee los atributos y devuelve before/after. CompileSoftware y SaveProject son obligatorios después de una escritura.")]
        public static ResponseMessage SetProfinetNodeNetworkConfiguration(
            [Description("devicePath: exact station/device path from GetProjectTree, e.g. 'PLC_1' or 'HMI_TP700'")] string devicePath,
            [Description("ipAddress: new IPv4 address for the first industrial-Ethernet NetworkNode")] string ipAddress,
            [Description("subnetMask: IPv4 subnet mask, default 255.255.255.0")] string subnetMask = "255.255.255.0",
            [Description("routerAddress: optional IPv4 router address; empty leaves the current router unchanged")] string routerAddress = "",
            [Description("dryRun: validate and show before/after without writing; default true")] bool dryRun = true)
        {
            try
            {
                return Portal.SetProfinetNodeNetworkConfiguration(devicePath, ipAddress, subnetMask, routerAddress, dryRun);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error setting PROFINET NetworkNode configuration for '{devicePath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "ValidateAutomationContext"), Description("[L1][Diagnostics] Comprobación previa del proyecto actual para automatización: dispositivos, software, rutas PLC/HMI esperadas y árbol de proyectos.")]
        public static ResponseMessage ValidateAutomationContext(
            [Description("expectedPlcSoftwarePath: expected PLC software path, empty to skip")] string expectedPlcSoftwarePath = "PLC_1",
            [Description("expectedHmiSoftwarePath: expected HMI software path, empty to skip")] string expectedHmiSoftwarePath = "HMI_RT_1")
        {
            try
            {
                return Portal.ValidateAutomationContext(expectedPlcSoftwarePath, expectedHmiSoftwarePath);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error validating automation context: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "ConnectDeviceNodesToProfinetSubnet"), Description("[L1][Hardware] OPCIÓN PREFERIDA para configurar redes PROFINET. Busca el primer nodo IE/PROFINET bajo dos dispositivos, crea o reutiliza una subred en el primero, conecta el segundo y devuelve pruebas mediante lectura posterior. Requiere: Connect + OpenProject + ambos dispositivos añadidos. Ejemplo habitual: firstRootPath='PLC_1', secondRootPath='HMI_KTP700_1/HMI_KTP700_1.IE_CP_1'. Verificado para S7-1200 + KTP700 Basic PN.")]
        public static ResponseMessage ConnectDeviceNodesToProfinetSubnet(
            [Description("firstRootPath: first device/device-item root, usually PLC root, e.g. 'PLC_1'")] string firstRootPath,
            [Description("secondRootPath: second device/device-item root, e.g. 'HMI_KTP700_1/HMI_KTP700_1.IE_CP_1'")] string secondRootPath,
            [Description("subnetName: subnet name to create when the first node is not already connected, e.g. 'PN_IE_1'")] string subnetName = "PN_IE_1")
        {
            try
            {
                var report = Portal.ProbeConnectDeviceNodesToSubnet(firstRootPath, secondRootPath, subnetName);
                var success =
                    report.IndexOf("ConnectToSubnet: OK", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (report.IndexOf("already connected to subnet", StringComparison.OrdinalIgnoreCase) >= 0 &&
                     report.IndexOf("connectedSubnet=<none>", StringComparison.OrdinalIgnoreCase) < 0);

                return new ResponseMessage
                {
                    Message = success
                        ? "Device nodes connected to PROFINET subnet"
                        : "Device node PROFINET subnet connection did not complete",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = success,
                        ["firstRootPath"] = firstRootPath,
                        ["secondRootPath"] = secondRootPath,
                        ["subnetName"] = subnetName,
                        ["report"] = report
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error connecting device nodes to PROFINET subnet: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "PlanHardwareNetworkConfiguration"), Description("[L2][Hardware][Offline] Valida un plan de operación de red de hardware sin conectar a TIA Portal ni modificar un proyecto. Úsalo antes de EnsureSubnet/AttachDeviceNodeToSubnet/SetCpuCommonSettings; rechaza rutas adivinadas, tipos de subred no seguros, IP/máscara/puerta de enlace no válidos y ajustes de CPU sin exactAttributes.")]
        public static ResponseJsonReport PlanHardwareNetworkConfiguration(
            [Description("planJson: JSON with operations[]. Supported operation types: EnsureSubnet, AttachDeviceNodeToSubnet, SetCpuCommonSettings. This is offline-only and performs validation only.")] string planJson)
        {
            try
            {
                var report = HardwareNetworkPlanValidator.Validate(planJson);
                return new ResponseJsonReport
                {
                    Ok = report["ok"]?.GetValue<bool>() == true,
                    Data = report,
                    Message = report["ok"]?.GetValue<bool>() == true
                        ? "Hardware network plan is valid"
                        : "Hardware network plan has validation errors",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = report["ok"]?.GetValue<bool>() == true,
                        ["offlineOnly"] = true
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error validating hardware network plan: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "EnsureSubnet"), Description("[L2][Hardware] Garantiza la existencia de una subred Industrial Ethernet/PROFINET utilizando como anclaje un deviceItemPath real de GetProjectTree/GetDeviceItemTree. Aplica los cambios únicamente mediante TIA Openness y después devuelve pruebas mediante lectura posterior (ruta del nodo, nombre de la subred y ruta de la interfaz). No adivina rutas.")]
        public static ResponseMessage EnsureSubnet(
            [Description("anchorDeviceItemPath: real device/device-item path resolved from GetProjectTree/GetDeviceItemTree; used to create/reuse the subnet from its first PROFINET node.")] string anchorDeviceItemPath,
            [Description("subnetType: IndustrialEthernet/PROFINET/PN/IE only.")] string subnetType,
            [Description("subnetName: exact subnet name to create or read back, e.g. PN_IE_1.")] string subnetName)
        {
            try
            {
                return Portal.EnsureSubnet(anchorDeviceItemPath, subnetType, subnetName);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error ensuring subnet '{subnetName}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "AttachDeviceNodeToSubnet"), Description("[L2][Hardware] Conecta un nodo de red real de un dispositivo a una subred PROFINET existente y devuelve pruebas mediante lectura posterior. deviceItemPath debe proceder de GetProjectTree/GetDeviceItemTree; interfaceIndex selecciona un nodo Industrial Ethernet/PROFINET detectado; nunca se utilizan operaciones online ni force.")]
        public static ResponseMessage AttachDeviceNodeToSubnet(
            [Description("deviceItemPath: real device/device-item path resolved from GetProjectTree/GetDeviceItemTree.")] string deviceItemPath,
            [Description("interfaceIndex: zero-based index among discovered Industrial Ethernet/PROFINET nodes under deviceItemPath.")] int interfaceIndex,
            [Description("subnetName: existing subnet name to attach to.")] string subnetName,
            [Description("anchorDeviceItemPath: optional real device-item path used to EnsureSubnet first when subnetName is not found.")] string anchorDeviceItemPath = "")
        {
            try
            {
                return Portal.AttachDeviceNodeToSubnet(deviceItemPath, interfaceIndex, subnetName, anchorDeviceItemPath);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error attaching device node to subnet '{subnetName}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "SetCpuCommonSettings"), Description("[L2][Hardware] Establece los ajustes comunes de la CPU usando solo exactAttributes JSON, después de leer los nombres exactos de atributos desde GetDeviceItemInfo/GetDeviceItemNetworkInfo. La herramienta escribe solo esos atributos exactos, rechaza atributos ausentes/no grabables y devuelve evidencia de lectura de vuelta.")]
        public static ResponseMessage SetCpuCommonSettings(
            [Description("cpuPath: real CPU device-item path resolved from GetProjectTree/GetDeviceItemTree.")] string cpuPath,
            [Description("settingsJson: JSON object { \"exactAttributes\": { \"ExactAttributeNameFromReadback\": \"value\" } }. No aliases or guessed attribute names are accepted.")] string settingsJson)
        {
            try
            {
                return Portal.SetCpuCommonSettings(cpuPath, settingsJson);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error setting CPU common settings for '{cpuPath}': {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "ProbeHardwareHmiConnectionOwnerCandidates"), Description("[L2][Hardware] Enumera objetos candidatos a propietaria para la creación de conexiones HMI de hardware sin llamar a GetService sobre cada objeto de alto nivel.")]
        public static ResponseStringList ProbeHardwareHmiConnectionOwnerCandidates(
            [Description("plcRootPath: PLC device/device-item root, e.g. 'PLC_1'")] string plcRootPath,
            [Description("hmiRootPath: HMI device/device-item root, e.g. 'HMI_KTP700_1/HMI_KTP700_1.IE_CP_1'")] string hmiRootPath,
            [Description("deepScan: when true include ancestor/project/device-level candidates; when false only direct node/interface/device-item candidates")] bool deepScan = true)
        {
            try
            {
                var items = Portal.ProbeHardwareHmiConnectionOwnerCandidates(plcRootPath, hmiRootPath, deepScan);
                return new ResponseStringList
                {
                    Message = "Hardware HMI connection owner candidates enumerated",
                    Items = items,
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error probing hardware HMI connection owner candidates: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "ProbeHardwareHmiConnectionWhitelistedServices"), Description("[L2][Hardware] Escaneo de solo lectura de los servicios en lista blanca sobre candidatos seguros a propietarios de conexiones HMI de hardware. No crea conexiones y omite objetos de alto nivel de proyecto/composición para evitar bloqueos.")]
        public static ResponseStringList ProbeHardwareHmiConnectionWhitelistedServices(
            [Description("plcRootPath: PLC device/device-item root, e.g. 'PLC_1'")] string plcRootPath,
            [Description("hmiRootPath: HMI device/device-item root, e.g. 'HMI_KTP700_1/HMI_KTP700_1.IE_CP_1'")] string hmiRootPath,
            [Description("deepScan: when true include safe ancestors; when false only direct node/interface/device-item candidates")] bool deepScan = true)
        {
            try
            {
                var items = Portal.ProbeHardwareHmiConnectionWhitelistedServices(plcRootPath, hmiRootPath, deepScan);
                return new ResponseStringList
                {
                    Message = "Hardware HMI connection whitelisted services scanned",
                    Items = items,
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error scanning hardware HMI connection whitelisted services: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        // NOTE: Deprecated demo tools removed (GenerateStartStopBlocks / EnsureUnifiedMainScreen).

        [McpServerTool(Name = "GetDevices"), Description("[L1][Hardware] Enumera todos los dispositivos de hardware del proyecto (PLC, paneles HMI y accionamientos) con sus atributos. Requiere: Connect + OpenProject. Prefiere GetProjectTree para una vista general visual; utiliza esta herramienta cuando necesites el Name exacto del dispositivo y los valores de sus atributos para operaciones posteriores como AddDevice o SetDeviceItemAttribute.")]
        public static ResponseDevices GetDevices()
        {
            try
            {
                var list = Portal.GetDevices();

                if (list != null)
                {
                    return new ResponseDevices
                    {
                        Message = "Devices retrieved",
                        Items = list,
                        Meta = new JsonObject
                        {
                            ["timestamp"] = DateTime.Now,
                            ["success"] = true
                        }
                    };
                }
                else
                {
                    throw new McpException($"Failed retrieving devices", McpErrorCode.InternalError);
                }
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error retrieving devices: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "AddDevice"), Description("[L2][Hardware] Añade un dispositivo de hardware con un MLFB/número de pedido y una versión exactos del catálogo de hardware de TIA. Requiere: Connect + OpenProject. Utiliza primero SearchHardwareCatalog para encontrar el MLFB y la versión exactos. Para nombres de dispositivo desconocidos o aproximados, utiliza AddDeviceWithFallback o AddHardwareCatalogDeviceWithProbe.")]
        public static ResponseMessage AddDevice(
            [Description("orderNumber: MLFB/order number from the TIA hardware catalog, e.g. '6ES7211-1BE40-0XB0' or '6ES7 211-1BE40-0XB0'")] string orderNumber,
            [Description("version: catalog device version, e.g. 'V4.7', 'V3.1', or empty to let TIA try defaults")] string version,
            [Description("deviceName: name in project tree")] string deviceName)
        {
            try
            {
                var dev = Portal.AddDevice(orderNumber, version, deviceName);
                return new ResponseMessage
                {
                    Message = $"Device '{deviceName}' added",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["name"] = dev
                    }
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, $"Failed to add device '{deviceName}' ({orderNumber} {version}) [{pex.Code}]: {pex.Message}");
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error adding device: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "AddDeviceWithFallback"), Description("[L1][Hardware] OPCIÓN PREFERIDA para insertar dispositivos mediante lenguaje natural. Añade un dispositivo de hardware Siemens consultando el catálogo de TIA instalado y probando versiones alternativas. Requiere: Connect + OpenProject. Ejemplo: 'añadir CPU 1211C AC/DC/RLY' → family='S7-1200'. Familias: S7-1200, S7-1500, WinCCUnifiedPC. Para dispositivos de terceros/GSD utiliza AddGsdDeviceWithProbe.")]
        public static ResponseDeviceProbe AddDeviceWithFallback(
            [Description("preferredMlfb: preferred MLFB/order number, e.g. '6ES7211-1BE40-0XB0'; empty uses family fallback list")] string preferredMlfb,
            [Description("preferredVersion: preferred catalog version, e.g. 'V4.7'; empty probes known/default versions")] string preferredVersion,
            [Description("deviceName: name in project tree")] string deviceName,
            [Description("family: fallback hint, e.g. 'S7-1200', 'S7-1500', or 'WinCCUnifiedPC'")] string family = "S7-1500")
        {
            try
            {
                var res = Portal.AddDeviceWithFallback(preferredMlfb, preferredVersion, deviceName, family);
                if (res.DeviceName == null)
                {
                    return new ResponseDeviceProbe
                    {
                        Message = $"Failed to add device '{deviceName}' with fallback probes",
                        Ok = false,
                        DeviceName = deviceName,
                        Family = family,
                        Attempts = res.Attempts,
                        Error = res.Error,
                        Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = false }
                    };
                }

                return new ResponseDeviceProbe
                {
                    Message = $"Device '{deviceName}' added (fallback)",
                    Ok = true,
                    DeviceName = deviceName,
                    Family = family,
                    MlfbUsed = res.MlfbUsed,
                    VersionUsed = res.VersionUsed,
                    Attempts = res.Attempts,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true, ["name"] = res.DeviceName }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error adding device with fallback: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "SearchInstalledGsdDevices"), Description("[L2][Hardware] Busca en el catálogo de hardware instalado de TIA V21 y en los archivos GSDML locales dispositivos PROFINET/GSD de terceros como AFM60A, ATV320 o DL100. Úsalo antes de insertar un dispositivo no Siemens.")]
        public static ResponseGsdDeviceSearch SearchInstalledGsdDevices(
            [Description("keyword: device/vendor/order/DAP keyword, e.g. 'AFM60A', 'ATV320', 'DL100', 'SICK AFM60A'")] string keyword,
            [Description("limit: maximum candidates to return")] int limit = 50)
        {
            try
            {
                var items = Portal.SearchInstalledGsdDevices(keyword, limit);
                return new ResponseGsdDeviceSearch
                {
                    Message = $"Found {items.Count} installed GSD/catalog candidate(s) for '{keyword}'",
                    Keyword = keyword,
                    Count = items.Count,
                    Items = items,
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error searching installed GSD devices: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "SearchHardwareCatalog"), Description("[L1][Hardware] Busca en el catálogo de hardware instalado de TIA Portal entradas de catálogo Siemens o de terceros por palabra clave, MLFB/número de pedido, familia de dispositivo o descripción. Úsalo antes de añadir hardware cuando el TypeIdentifier exacto se desconoce, especialmente paneles HMI como KTP700 Basic.")]
        public static ResponseHardwareCatalogSearch SearchHardwareCatalog(
            [Description("keyword: MLFB/order number/device/family text, e.g. 'KTP700', '6AV2123', '1211C DC/DC/DC', '6ES7211-1AE40'")] string keyword,
            [Description("limit: maximum candidates to return")] int limit = 50)
        {
            try
            {
                var items = Portal.SearchHardwareCatalog(keyword, limit);
                var success = items.Count > 0;
                return new ResponseHardwareCatalogSearch
                {
                    Message = $"Found {items.Count} hardware catalog candidate(s) for '{keyword}'",
                    Keyword = keyword,
                    Count = items.Count,
                    Items = items,
                    Error = success ? null : $"No matching hardware catalog candidates for '{keyword}'",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = success
                    }
                };
            }
            catch (PortalException pex)
            {
                throw McpError.WithRecovery(pex, $"Failed searching hardware catalog for '{keyword}' [{pex.Code}]: {pex.Message}");
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error searching hardware catalog: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "AddGsdDeviceWithProbe"), Description("[L2][Hardware] Añade un dispositivo de hardware GSD/GSDML de terceros: primero busca en el catálogo de hardware de TIA instalado, clasifica los candidatos y lo inserta con el TypeIdentifier exacto del catálogo. No recurre a dispositivos Siemens que no guarden relación.")]
        public static ResponseGsdDeviceProbe AddGsdDeviceWithProbe(
            [Description("keyword: device/vendor/order/DAP keyword, e.g. 'AFM60A', 'ATV320', 'DL100'")] string keyword,
            [Description("deviceName: name in project tree, e.g. 'ENC_AFM60A_1'")] string deviceName,
            [Description("preferredDap: optional DAP/version hint, e.g. 'DAP V2.0', 'DAP 1', or empty")] string preferredDap = "")
        {
            try
            {
                var res = Portal.AddGsdDeviceWithProbe(keyword, deviceName, preferredDap);
                if (res.DeviceName == null)
                {
                    return new ResponseGsdDeviceProbe
                    {
                        Message = $"Failed to add GSD device '{deviceName}' for '{keyword}'",
                        Ok = false,
                        Keyword = keyword,
                        DeviceName = deviceName,
                        PreferredDap = preferredDap,
                        Candidates = res.Candidates,
                        Attempts = res.Attempts,
                        Error = res.Error,
                        Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = false }
                    };
                }

                return new ResponseGsdDeviceProbe
                {
                    Message = $"GSD device '{deviceName}' added",
                    Ok = true,
                    Keyword = keyword,
                    DeviceName = deviceName,
                    PreferredDap = preferredDap,
                    CandidateUsed = res.Candidate,
                    Candidates = res.Candidates,
                    Attempts = res.Attempts,
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["name"] = res.DeviceName
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error adding GSD device with probe: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        [McpServerTool(Name = "AddHardwareCatalogDeviceWithProbe"), Description("[L2][Hardware] Añade un dispositivo de hardware buscando en el catálogo de hardware de TIA instalado, clasificando los TypeIdentifier candidatos que se pueden insertar e insertando la mejor coincidencia. Utilízalo para dispositivos Siemens o paneles HMI cuando se desconozca el TypeIdentifier exacto, por ejemplo, KTP700 Basic PN.")]
        public static ResponseHardwareCatalogDeviceProbe AddHardwareCatalogDeviceWithProbe(
            [Description("keyword: MLFB/order number/device/family text, e.g. 'KTP700 Basic PN', '6AV2123-2GB03', 'S7-1211C DC/DC/DC'")] string keyword,
            [Description("deviceName: name in project tree, e.g. 'HMI_KTP700_1'")] string deviceName,
            [Description("preferredText: optional ranking hint, e.g. 'PN 17.0.0.0 landscape', '6AV2 123-2GB03-0AX0'")] string preferredText = "")
        {
            try
            {
                var res = Portal.AddHardwareCatalogDeviceWithProbe(keyword, deviceName, preferredText);
                if (res.DeviceName == null)
                {
                    return new ResponseHardwareCatalogDeviceProbe
                    {
                        Message = $"Failed to add hardware catalog device '{deviceName}' for '{keyword}'",
                        Ok = false,
                        Keyword = keyword,
                        DeviceName = deviceName,
                        PreferredText = preferredText,
                        Candidates = res.Candidates,
                        Attempts = res.Attempts,
                        Error = res.Error,
                        Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = false }
                    };
                }

                return new ResponseHardwareCatalogDeviceProbe
                {
                    Message = $"Hardware catalog device '{deviceName}' added",
                    Ok = true,
                    Keyword = keyword,
                    DeviceName = deviceName,
                    PreferredText = preferredText,
                    CandidateUsed = res.Candidate,
                    Candidates = res.Candidates,
                    Attempts = res.Attempts,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true, ["name"] = res.DeviceName }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw McpError.WithRecovery(ex, $"Unexpected error adding hardware catalog device with probe: {ex.Message}{McpHints.Recovery(ex)}");
            }
        }

        #endregion
    }
}
