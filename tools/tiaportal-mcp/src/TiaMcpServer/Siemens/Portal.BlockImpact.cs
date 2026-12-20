using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Siemens.Engineering;
using Siemens.Engineering.SW.Blocks;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.Siemens
{
    // Parcial: análisis de impacto de bloques (la herramienta de «visión de conjunto»).
    // Responde a dos preguntas que Openness no puede contestar directamente porque NO tiene
    // API de índice de llamadas inversas:
    //   1. ¿Cuál es la interfaz de este bloque (pines Input/Output/Static/Constant/Return)?
    //   2. ¿Qué otros bloques LO LLAMAN (el radio de impacto si se cambia)?
    // Ambas se basan en el mismo enfoque Exportar->SimaticML->análisis XML ya probado
    // en Portal.CausalTrace.cs (Openness no puede exportar con TIA EN LÍNEA, y
    // los bloques con IsConsistent=false deben compilarse primero). Solo lectura sobre el proyecto.
    public partial class Portal
    {
        public ResponseJsonReport AnalyzeBlockImpact(string softwarePath, string blockName, string blockScope = "")
        {
            return _sta.Run(() =>
            {
            ValidateBlockName(blockName, "AnalyzeBlockImpact");
            var data = new JsonObject
            {
                ["softwarePath"] = softwarePath,
                ["blockName"] = blockName,
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["readOnly"] = true
            };
            var warnings = new JsonArray();

            if (IsProjectNull())
                return new ResponseJsonReport { Ok = false, Message = "No project open. Attach first.", Data = data };
            if (string.IsNullOrWhiteSpace(blockName))
                return new ResponseJsonReport { Ok = false, Message = "blockName es obligatorio.", Data = data };

            var target = GetBlockRcw(softwarePath, blockName);
            if (target == null)
                return new ResponseJsonReport { Ok = false, Message = $"No se encontró el bloque '{blockName}' en '{softwarePath}'.", Data = data };

            string targetName = target.Name;
            int targetNumber = SafeGetNumber(target);
            string targetPath = GetBlockPath(target);
            string targetType = target.GetType().Name;

            data["target"] = new JsonObject
            {
                ["name"] = targetName,
                ["number"] = targetNumber,
                ["path"] = targetPath,
                ["type"] = targetType,
                ["isConsistent"] = target.IsConsistent
            };

            // ---- interfaz (pines) a partir de la propia exportación del bloque de destino ----
            var iface = ParseInterface(target, warnings);
            if (iface != null) data["interface"] = iface;

            // ---- llamadores: se examinan todos los bloques de código dentro del alcance ----
            List<PlcBlock> blocks;
            try { blocks = GetBlockRcwList(softwarePath, blockScope ?? ""); }
            catch (Exception ex) { return new ResponseJsonReport { Ok = false, Message = $"GetBlocks falló: {ex.Message}", Data = data }; }

            var codeBlocks = blocks.Where(b => !(b is DataBlock)).ToList();
            data["scannedBlockCount"] = codeBlocks.Count;

            var callers = new JsonArray();
            int analyzedOk = 0;

            var tmpDir = Path.Combine(Path.GetTempPath(), "tia_impact_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmpDir);
            try
            {
                foreach (var block in codeBlocks)
                {
                    if (block.Name.Equals(targetName, StringComparison.OrdinalIgnoreCase)) continue; // omitir el propio bloque
                    if (!block.IsConsistent) { warnings.Add($"Se omitió el bloque incoherente '{block.Name}' (compile primero)."); continue; }
                    string xmlPath = Path.Combine(tmpDir, block.Name + ".xml");
                    try { block.Export(new FileInfo(xmlPath), ExportOptions.None); }
                    catch (Exception ex) { warnings.Add($"Error al exportar '{block.Name}': {ex.Message}"); continue; }
                    XDocument doc;
                    try { doc = XDocument.Load(xmlPath); }
                    catch (Exception ex) { warnings.Add($"Error al analizar '{block.Name}': {ex.Message}"); continue; }

                    if (BlockCalls(doc, targetName))
                    {
                        callers.Add(new JsonObject
                        {
                            ["block"] = block.Name,
                            ["blockPath"] = GetBlockPath(block),
                            ["type"] = block.GetType().Name
                        });
                    }
                    analyzedOk++;
                }
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }

            data["callers"] = callers;
            data["callerCount"] = callers.Count;
            data["analyzedBlockCount"] = analyzedOk;
            if (warnings.Count > 0) data["warnings"] = warnings;

            string summary;
            if (codeBlocks.Count > 0 && analyzedOk == 0)
            {
                bool onlineMode = warnings.Any(w => w!.ToString().IndexOf("online mode", StringComparison.OrdinalIgnoreCase) >= 0);
                summary = onlineMode
                    ? "NO CONCLUYENTE: no se pudo exportar ningún bloque porque TIA está conectado EN LÍNEA (Openness no puede exportar bloques en modo en línea). Pase a modo fuera de línea en TIA (En línea ▸ Ir a fuera de línea): el proyecto sigue abierto; después reintente."
                    : $"NO CONCLUYENTE: no se pudo exportar o analizar ninguno de los {codeBlocks.Count} bloque(s) de código (consulte las advertencias); no se realizó ningún análisis de llamadores.";
            }
            else
            {
                summary = $"El bloque '{targetName}' (#{targetNumber}, {targetType}) es llamado por {callers.Count} bloque(s). ";
                summary += callers.Count == 0
                    ? "No se encontraron llamadores dentro del proyecto: puede que solo lo llamen HMI/Startup o que no se use. Cambiar su interfaz supone poco riesgo para otros bloques."
                    : "Consulte 'callers' para ver la lista. Cambiar la interfaz de este bloque (pines/número) afectará a estos llamadores; revíselos antes de editar.";
                if (iface == null) summary += " No se pudo extraer la interfaz (el bloque puede ser incoherente o estar protegido con know-how).";
            }

            return new ResponseJsonReport
            {
                Ok = true,
                Message = summary,
                Data = data,
                Warnings = warnings.Count > 0 ? warnings.Select(w => w!.ToString()).ToArray() : null,
                Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
            };
            });
        }

        private static int SafeGetNumber(PlcBlock block)
        {
            try { return block.Number; }
            catch { return 0; }
        }

        // Analiza <Interface><Sections><Section Name="..."><Member Name=".." Datatype=".."/></Section></Sections>
        // del SimaticML exportado del bloque. Independiente del espacio de nombres y de la versión (LocalName).
        private JsonObject? ParseInterface(PlcBlock block, JsonArray warnings)
        {
            var tmpDir = Path.Combine(Path.GetTempPath(), "tia_iface_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string xmlPath = Path.Combine(tmpDir, block.Name + ".xml");
                try { block.Export(new FileInfo(xmlPath), ExportOptions.None); }
                catch (Exception ex) { warnings.Add($"Error al exportar la interfaz de '{block.Name}': {ex.Message}"); return null; }
                XDocument doc;
                try { doc = XDocument.Load(xmlPath); }
                catch (Exception ex) { warnings.Add($"Error al analizar la interfaz de '{block.Name}': {ex.Message}"); return null; }

                var iface = new JsonObject();
                var sections = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Interface")?
                                  .Descendants().FirstOrDefault(e => e.Name.LocalName == "Sections");
                if (sections == null) return iface;
                foreach (var sec in sections.Elements().Where(e => e.Name.LocalName == "Section"))
                {
                    string secName = sec.Attribute("Name")?.Value ?? "Unknown";
                    var members = new JsonArray();
                    foreach (var m in sec.Elements().Where(e => e.Name.LocalName == "Member"))
                    {
                        string mName = m.Attribute("Name")?.Value ?? "";
                        if (mName.Length == 0) continue;
                        var mo = new JsonObject { ["name"] = mName };
                        string mType = m.Attribute("Datatype")?.Value ?? m.Attribute("DataType")?.Value ?? "";
                        if (mType.Length > 0) mo["datatype"] = mType;
                        members.Add(mo);
                    }
                    iface[secName] = members;
                }
                return iface;
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        // Detecta si el SimaticML exportado de un bloque contiene un <Call> cuyo nombre de
        // bloque llamado coincide con targetName. Cubre las formas <CalledBlock><Component Name="X"/> y
        // <CallStructure>; tolera el estilo de DB de instancia ("X.DB" -> "X").
        private static bool BlockCalls(XDocument doc, string targetName)
        {
            var calls = doc.Descendants()
                .Where(e => e.Name.LocalName == "Call" || e.Name.LocalName == "CallStructure")
                .ToList();
            foreach (var call in calls)
            {
                foreach (var comp in call.Descendants().Where(e => e.Name.LocalName == "Component"))
                {
                    string name = comp.Attribute("Name")?.Value ?? "";
                    if (name.Length == 0) continue;
                    string baseName = name.Contains(".") ? name.Substring(name.LastIndexOf('.') + 1) : name;
                    if (baseName.Equals(targetName, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            // Alternativa: un Component con nombre exactamente igual al destino situado directamente bajo Call/CalledBlock/CallStructure
            return doc.Descendants().Any(e =>
                e.Name.LocalName == "Component" &&
                (e.Attribute("Name")?.Value ?? "").Equals(targetName, StringComparison.OrdinalIgnoreCase) &&
                e.Parent != null && (e.Parent.Name.LocalName == "CalledBlock" ||
                                     e.Parent.Name.LocalName == "CallStructure" ||
                                     e.Parent.Name.LocalName == "Call"));
        }
    }
}
