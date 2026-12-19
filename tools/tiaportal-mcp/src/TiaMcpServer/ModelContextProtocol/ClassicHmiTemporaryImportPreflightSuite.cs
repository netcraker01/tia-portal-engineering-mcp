using System;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Suite de comprobación previa de importación de HMI Classic/Basic en un proyecto temporal.
    /// Solo realiza comprobaciones previas a la importación y genera el plan de ejecución; no se conecta a TIA Portal, no crea proyectos ni importa archivos.
    /// </summary>
    public static class ClassicHmiTemporaryImportPreflightSuite
    {
        public static JsonObject Run(string workspaceRoot, string reportDirectory)
        {
            workspaceRoot = Path.GetFullPath(string.IsNullOrWhiteSpace(workspaceRoot) ? Directory.GetCurrentDirectory() : workspaceRoot);
            Directory.CreateDirectory(reportDirectory);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var suiteDir = Path.Combine(reportDirectory, "preflight_" + stamp);
            var packageDir = Path.Combine(suiteDir, "classic_hmi_package");
            var plcDir = Path.Combine(suiteDir, "plc_xml");
            Directory.CreateDirectory(packageDir);
            Directory.CreateDirectory(plcDir);

            File.WriteAllText(Path.Combine(plcDir, "MotorTags.xml"), BuildPlcTagTableXml(), Encoding.UTF8);
            File.WriteAllText(Path.Combine(plcDir, "DB1_MotorData.xml"), BuildMotorDbXml(), Encoding.UTF8);
            var plcManifest = PlcSymbolManifestBuilder.BuildFromXmlPath(plcDir);
            var package = ClassicHmiMinimalPackageBuilder.WriteFiles(BuildClassicHmiPackageJson(), packageDir);
            var fileValidation = ClassicHmiMinimalPackageBuilder.ValidateFiles(packageDir);
            var syncValidation = ClassicHmiMinimalPackageBuilder.ValidateFilesWithPlcSymbols(packageDir, plcManifest["symbolNames"]?.ToJsonString() ?? "[]");

            var env = BuildEnvironmentPreflight();
            var importPlan = BuildImportPlan(package);
            var gates = new JsonArray(
                Gate("tia-public-api", "PublicAPI net48 de TIA V21 disponible", env["publicApiExists"]?.GetValue<bool>() == true),
                Gate("tia-portal-exe", "Ejecutable de TIA Portal V21 disponible", env["portalExeExists"]?.GetValue<bool>() == true),
                Gate("openness-group", "El usuario actual pertenece al grupo Siemens TIA Openness", env["opennessGroupDetected"]?.GetValue<bool>() == true),
                Gate("hmi-package-files", "El paquete de archivos de HMI Classic está completo y su XML se puede analizar", fileValidation["ok"]?.GetValue<bool>() == true),
                Gate("plc-symbols", "Se puede extraer la lista de símbolos del XML del PLC", plcManifest["ok"]?.GetValue<bool>() == true),
                Gate("plc-hmi-sync", "Todos los ControllerTag de HMI existen en la lista de símbolos del PLC", syncValidation["ok"]?.GetValue<bool>() == true),
                Gate("import-order", "El orden de importación está definido: tablas de variables antes que pantallas", importPlan["ok"]?.GetValue<bool>() == true));

            var ok = gates.OfType<JsonObject>().All(x => x["ok"]?.GetValue<bool>() == true);
            var root = new JsonObject
            {
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["mode"] = "classic-hmi-temporary-import-preflight",
                ["offlineOnly"] = true,
                ["ok"] = ok,
                ["workspaceRoot"] = workspaceRoot,
                ["suiteDirectory"] = suiteDir,
                ["safetyPolicy"] = new JsonObject
                {
                    ["tia"] = "Comprobación previa de importación temporal: no se conecta a TIA Portal, no crea proyectos ni importa objetos HMI/PLC.",
                    ["write"] = "Solo escribe archivos e informes de comprobación previa en el directorio reports; no modifica el proyecto, la referencia ni el paquete de entrega.",
                    ["apply"] = "Solo cuando se superen todas las gate se permite pasar a la cadena de importación/lectura posterior/diagnóstico de compilación en un proyecto temporal; el proyecto real sigue necesitando una segunda confirmación."
                },
                ["gates"] = gates,
                ["environment"] = env,
                ["plcManifest"] = plcManifest,
                ["package"] = package,
                ["fileValidation"] = fileValidation,
                ["syncValidation"] = syncValidation,
                ["importPlan"] = importPlan,
                ["blockedReasons"] = new JsonArray(gates.OfType<JsonObject>()
                    .Where(x => x["ok"]?.GetValue<bool>() != true)
                    .Select(x => JsonValue.Create(x["title"]?.ToString() ?? x["id"]?.ToString() ?? "unknown"))
                    .ToArray())
            };

            var jsonPath = Path.Combine(reportDirectory, "classic_hmi_temporary_import_preflight_" + stamp + ".json");
            var mdPath = Path.Combine(reportDirectory, "classic_hmi_temporary_import_preflight_" + stamp + ".md");
            File.WriteAllText(jsonPath, root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), Encoding.UTF8);
            File.WriteAllText(mdPath, BuildMarkdown(root, jsonPath), Encoding.UTF8);
            root["jsonPath"] = jsonPath;
            root["markdownPath"] = mdPath;
            return root;
        }

        private static JsonObject BuildEnvironmentPreflight()
        {
            var publicApi = @"D:\app\TIA21\Portal V21\PublicAPI\V21\net48";
            var portalExe = @"D:\app\TIA21\Portal V21\Bin\Siemens.Automation.Portal.exe";
            var currentUser = "";
            var groupNames = Array.Empty<string>();
            try
            {
                var identity = WindowsIdentity.GetCurrent();
                currentUser = identity.Name;
                groupNames = identity.Groups?
                    .Select(g =>
                    {
                        try { return g.Translate(typeof(NTAccount)).Value; }
                        catch { return g.Value; }
                    })
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .ToArray() ?? Array.Empty<string>();
            }
            catch
            {
                groupNames = Array.Empty<string>();
            }

            var publicApiExists = Directory.Exists(publicApi);
            return new JsonObject
            {
                ["currentUser"] = currentUser,
                ["publicApiPath"] = publicApi,
                ["publicApiExists"] = publicApiExists,
                ["siemensEngineeringDllCount"] = publicApiExists ? Directory.GetFiles(publicApi, "Siemens.Engineering*.dll").Length : 0,
                ["portalExePath"] = portalExe,
                ["portalExeExists"] = File.Exists(portalExe),
                ["opennessGroupDetected"] = groupNames.Any(x => x.IndexOf("Siemens TIA Openness", StringComparison.OrdinalIgnoreCase) >= 0),
                ["tiaEngineerGroupDetected"] = groupNames.Any(x => x.IndexOf("Siemens TIA Engineer", StringComparison.OrdinalIgnoreCase) >= 0),
                ["matchedGroups"] = new JsonArray(groupNames
                    .Where(x => x.IndexOf("Siemens", StringComparison.OrdinalIgnoreCase) >= 0 || x.IndexOf("TIA", StringComparison.OrdinalIgnoreCase) >= 0)
                    .Select(x => JsonValue.Create(x))
                    .ToArray())
            };
        }

        private static JsonObject BuildImportPlan(JsonObject package)
        {
            var tagPath = package["tagTableXmlPath"]?.ToString() ?? "";
            var screenPath = package["screenXmlPath"]?.ToString() ?? "";
            var steps = new JsonArray(
                Step(1, "Crear un proyecto TIA V21 temporal", "CreateProject(projectDirectory, projectName)", "El proyecto solo se crea en un directorio temporal."),
                Step(2, "Añadir un HMI KTP700 Basic PN temporal", "AddHardwareCatalogDeviceWithProbe(...)", "Solo se usa hardware del proyecto temporal."),
                Step(3, "Importar primero la tabla de variables de HMI Classic", "ImportHmiTagTable(\"HMI_RT_1\", \"\", tagTableXmlPath)", tagPath),
                Step(4, "Importar después la pantalla de HMI Classic", "ImportHmiScreen(\"HMI_RT_1\", \"\", screenXmlPath)", screenPath),
                Step(5, "Leer de vuelta variables/pantallas/elementos HMI", "GetHmiTagTables/GetHmiScreens/DescribeHmiTag/DescribeHmiScreenItem", "Confirmar tag, ControllerTag, enlaces dinámicos y eventos de botones."),
                Step(6, "Compilar/diagnosticar el HMI cuando la API pública lo permita", "DescribeService/InvokeService guarded compile discovery", "Mientras la API no esté confirmada solo se permite el descubrimiento; no se permite guardar el proyecto real."),
                Step(7, "Guardar el proyecto temporal solo después de que la lectura posterior sea correcta", "SaveProject()", "Solo el proyecto temporal."));

            return new JsonObject
            {
                ["ok"] = File.Exists(tagPath) && File.Exists(screenPath),
                ["tagTableXmlPath"] = tagPath,
                ["screenXmlPath"] = screenPath,
                ["steps"] = steps,
                ["executionBlockedByDefault"] = true,
                ["recommendedCli"] = "TiaMcpServer.exe --tia-major-version 21 --project-directory <temp> --project-name <probe> --probe-ktp700-basic-hmi-import",
                ["note"] = "La comprobación previa actual solo genera el plan de ejecución; la ejecución real debe importar en un proyecto temporal la tag table y el XML de pantalla generados por esta comprobación y verificarlos leyéndolos de vuelta."
            };
        }

        private static JsonObject Gate(string id, string title, bool ok)
        {
            return new JsonObject { ["id"] = id, ["title"] = title, ["ok"] = ok };
        }

        private static JsonObject Step(int order, string title, string tool, string evidence)
        {
            return new JsonObject
            {
                ["order"] = order,
                ["title"] = title,
                ["tool"] = tool,
                ["evidence"] = evidence
            };
        }

        private static string BuildClassicHmiPackageJson()
        {
            return @"{
  ""Name"": ""Classic_Motor_TemporaryImportPreflight"",
  ""TagTable"": {
    ""Name"": ""Motor_HMI_Tags"",
    ""Tags"": [
      {""Name"":""Motor_Start"",""DataType"":""Bool"",""Length"":""1"",""Connection"":""HMI_Connection_1"",""PlcTag"":""DB1_MotorData.Motor.Start""},
      {""Name"":""Motor_Run"",""DataType"":""Bool"",""Length"":""1"",""Connection"":""HMI_Connection_1"",""PlcTag"":""DB1_MotorData.Motor.Run""},
      {""Name"":""Speed_Set"",""DataType"":""Int"",""Length"":""2"",""Connection"":""HMI_Connection_1"",""PlcTag"":""DB1_MotorData.SpeedSet""}
    ]
  },
  ""ScreenDesign"": {
    ""Screen"": {""Name"":""Motor_Main"",""Width"":640,""Height"":480},
    ""Items"": [
      {""Type"":""Text"",""Name"":""Title"",""Left"":20,""Top"":20,""Width"":260,""Height"":36,""Text"":{""zh-CN"":""电机控制""}},
      {""Type"":""Button"",""Name"":""Btn_Start"",""Left"":20,""Top"":82,""Width"":130,""Height"":46,""Text"":{""zh-CN"":""启动""},""Actions"":[
        {""Event"":""Press"",""ActionKind"":""SetBit"",""TargetTag"":""Motor_Start""},
        {""Event"":""Release"",""ActionKind"":""ResetBit"",""TargetTag"":""Motor_Start""}
      ]},
      {""Type"":""Lamp"",""Name"":""Lamp_Run"",""Left"":180,""Top"":86,""Width"":42,""Height"":42,""Tag"":""Motor_Run""},
      {""Type"":""IOField"",""Name"":""IO_Speed"",""Left"":20,""Top"":154,""Width"":140,""Height"":38,""ProcessValueTag"":""Speed_Set""}
    ]
  }
}";
        }

        private static string BuildPlcTagTableXml()
        {
            return @"<?xml version=""1.0"" encoding=""utf-8""?>
<Document><SW.Tags.PlcTagTable ID=""0""><AttributeList><Name>MotorTags</Name></AttributeList><ObjectList>
<SW.Tags.PlcTag ID=""1"" CompositionName=""Tags""><AttributeList><DataTypeName>Bool</DataTypeName><LogicalAddress>%M0.0</LogicalAddress><Name>Motor_Start</Name></AttributeList></SW.Tags.PlcTag>
<SW.Tags.PlcTag ID=""2"" CompositionName=""Tags""><AttributeList><DataTypeName>Bool</DataTypeName><LogicalAddress>%M0.2</LogicalAddress><Name>Motor_Run</Name></AttributeList></SW.Tags.PlcTag>
</ObjectList></SW.Tags.PlcTagTable></Document>";
        }

        private static string BuildMotorDbXml()
        {
            return @"<?xml version=""1.0"" encoding=""utf-8""?>
<Document><SW.Blocks.GlobalDB ID=""0""><AttributeList><Interface><Sections xmlns=""http://www.siemens.com/automation/Openness/SW/Interface/v5""><Section Name=""Static"">
<Member Name=""Motor"" Datatype=""&quot;UDT_Motor&quot;""><Member Name=""Start"" Datatype=""Bool"" /><Member Name=""Run"" Datatype=""Bool"" /></Member>
<Member Name=""SpeedSet"" Datatype=""Int"" />
</Section></Sections></Interface><Name>DB1_MotorData</Name><Number>1</Number><ProgrammingLanguage>DB</ProgrammingLanguage></AttributeList></SW.Blocks.GlobalDB></Document>";
        }

        private static string BuildMarkdown(JsonObject root, string jsonPath)
        {
            var md = new StringBuilder();
            md.AppendLine("# Comprobación previa de importación temporal de HMI Classic");
            md.AppendLine();
            md.AppendLine("Generado: " + root["timestamp"]);
            md.AppendLine("JSON: " + jsonPath);
            md.AppendLine();
            md.AppendLine("## Seguridad");
            md.AppendLine("- La comprobación previa no se conecta a TIA Portal, no crea proyectos ni importa objetos HMI/PLC.");
            md.AppendLine("- Solo escribe archivos e informes de comprobación previa en el directorio reports; no modifica el proyecto, la referencia ni el paquete de entrega.");
            md.AppendLine();
            md.AppendLine("## Resumen");
            md.AppendLine("- OK: " + root["ok"]);
            md.AppendLine("- Directorio de la suite: " + root["suiteDirectory"]);
            md.AppendLine();
            md.AppendLine("## Compuertas");
            foreach (var node in root["gates"] as JsonArray ?? new JsonArray())
            {
                if (node is not JsonObject gate) continue;
                md.AppendLine("- " + gate["title"] + ": " + (gate["ok"]?.GetValue<bool>() == true ? "SUPERADA" : "FALLIDA"));
            }
            md.AppendLine();
            md.AppendLine("## Plan de importación");
            foreach (var node in root["importPlan"]?["steps"] as JsonArray ?? new JsonArray())
            {
                if (node is not JsonObject step) continue;
                md.AppendLine("- " + step["order"] + ". " + step["title"] + " -> `" + step["tool"] + "`");
            }
            return md.ToString();
        }
    }
}
