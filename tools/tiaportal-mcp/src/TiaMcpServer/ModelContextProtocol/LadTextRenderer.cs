using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Decodifica una exportación de bloque SimaticML (escalera FlgNet + SCL StructuredText) a texto legible para que un
    /// modelo o una persona pueda analizar la lógica de escalera SIN analizar los cables a mano. Sin dependencias de Siemens: trabaja solo sobre
    /// la cadena XML exportada. Para cada segmento LAD reconstruye el flujo de corriente como una expresión casi booleana
    /// (serie = ' · ', paralelo = ' + '), muestra bobinas/cuadros con sus operandos y, lo más difícil de detectar,
    /// marca los contactos cuyo operando es una CONSTANTE LITERAL (p. ej. un contacto normalmente abierto
    /// cableado a FALSE desactiva permanentemente su línea).
    /// </summary>
    public static class LadTextRenderer
    {
        public static string Render(string xml)
        {
            XDocument doc;
            try { doc = XDocument.Parse(xml); }
            catch (Exception ex) { return "No se pudo analizar el XML del bloque: " + ex.Message; }

            StripNamespaces(doc);

            var sb = new StringBuilder();
            var units = doc.Descendants("SW.Blocks.CompileUnit").ToList();
            if (units.Count == 0)
            {
                return "No se encontraron segmentos LAD/SCL (el bloque puede ser un DB/UDT o un programa vacío).";
            }

            int netNo = 0;
            foreach (var unit in units)
            {
                netNo++;
                var lang = unit.Descendants("ProgrammingLanguage").FirstOrDefault()?.Value?.Trim() ?? "?";
                var title = FirstMultilingual(unit, "Title");
                var comment = FirstMultilingual(unit, "Comment");
                sb.Append($"── Segmento {netNo}");
                if (!string.IsNullOrWhiteSpace(title)) sb.Append($" · {title}");
                sb.Append($"  [{lang}]\n");
                if (!string.IsNullOrWhiteSpace(comment)) sb.Append($"   Comentario: {comment}\n");

                var flg = unit.Descendants("FlgNet").FirstOrDefault();
                if (flg != null && (lang.Equals("LAD", StringComparison.OrdinalIgnoreCase) || lang.Equals("FBD", StringComparison.OrdinalIgnoreCase)))
                {
                    sb.Append(RenderLadNetwork(flg));
                }
                else if (lang.Equals("SCL", StringComparison.OrdinalIgnoreCase) || lang.Equals("STL", StringComparison.OrdinalIgnoreCase))
                {
                    var text = SimaticMlText.RenderStructuredText(unit);
                    sb.Append(string.IsNullOrWhiteSpace(text)
                        ? "   (sin código o solo declaraciones)\n"
                        : IndentBlock(text, "   "));
                }
                else
                {
                    sb.Append("   (sin FlgNet / lenguaje no compatible)\n");
                }
                sb.Append('\n');
            }
            return sb.ToString().TrimEnd() + "\n";
        }

        // ---- Segmento LAD ----

        private sealed class Part
        {
            public string UId = "";
            public string Name = "";
            public bool Negated;                 // operando del contacto/bobina negado
            public string? Instance;             // nombre de la instancia de temporizador/contador/FB
            public Dictionary<string, string> Operands = new();  // nombre del pin -> texto del operando
        }

        private static string RenderLadNetwork(XElement flg)
        {
            var parts = new Dictionary<string, Part>();
            var accessText = new Dictionary<string, (string text, bool literal)>();

            foreach (var acc in flg.Descendants("Access"))
            {
                var uid = acc.Attribute("UId")?.Value;
                if (uid == null) continue;
                accessText[uid] = SimaticMlText.ReadAccess(acc);
            }
            foreach (var p in flg.Descendants("Part"))
            {
                var uid = p.Attribute("UId")?.Value;
                if (uid == null) continue;
                var part = new Part { UId = uid, Name = p.Attribute("Name")?.Value ?? "?" };
                part.Negated = p.Elements("Negated").Any();
                part.Instance = p.Descendants("Instance").Descendants("Component").FirstOrDefault()?.Attribute("Name")?.Value;
                parts[uid] = part;
            }

            // Cables: enlaza operandos (Access -> part.pin) y construye las aristas de flujo (srcPart.out -> dstPart.in).
            // dstKey "(uid,pin)" -> descripción del origen (RAIL o "uid:pin")
            var flowSource = new Dictionary<string, string>();
            foreach (var wire in flg.Descendants("Wires").Elements("Wire"))
            {
                var ends = wire.Elements().ToList();
                var idents = ends.Where(e => e.Name.LocalName == "IdentCon").Select(e => e.Attribute("UId")?.Value).Where(v => v != null).ToList();
                var names = ends.Where(e => e.Name.LocalName == "NameCon")
                                .Select(e => (uid: e.Attribute("UId")?.Value, pin: e.Attribute("Name")?.Value)).Where(t => t.uid != null).ToList();
                bool hasRail = ends.Any(e => e.Name.LocalName == "Powerrail");

                // Enlace de operandos: un Access (IdentCon) unido a un pin de un elemento (NameCon).
                // Un LITERAL enlazado al operando de un CONTACTO es la señal importante: un contacto normalmente abierto
                // cableado a 0/FALSE ABRE (desactiva) permanentemente su línea; NC o 1/TRUE la CIERRA permanentemente.
                // Los literales en pines de comparación/movimiento son normales, así que solo se anotan los contactos.
                if (idents.Count > 0)
                {
                    foreach (var nc in names)
                    {
                        if (parts.TryGetValue(nc.uid!, out var pt) && accessText.TryGetValue(idents[0]!, out var at))
                        {
                            var pin = nc.pin ?? "operand";
                            string text = at.text;
                            if (at.literal && IsContact(pt.Name) && pin == "operand")
                            {
                                bool truthy = at.text is "1" or "TRUE" or "True";
                                bool falsy = at.text is "0" or "FALSE" or "False";
                                // Contacto NA: deja pasar cuando el operando es verdadero; NC (Negated): deja pasar cuando el operando es falso.
                                bool alwaysOpen = (!pt.Negated && falsy) || (pt.Negated && truthy);
                                bool alwaysClosed = (!pt.Negated && truthy) || (pt.Negated && falsy);
                                text += alwaysOpen ? " ⟨siempre abierto·desactiva esta línea⟩" : alwaysClosed ? " ⟨siempre cerrado⟩" : " ⟨contacto constante⟩";
                            }
                            pt.Operands[pin] = text;
                        }
                    }
                }

                // Flujo: separa los extremos con nombre en orígenes (tipo salida) y destinos (tipo entrada)
                bool IsOut(string? pin) => pin != null && (pin.Equals("out", StringComparison.OrdinalIgnoreCase)
                    || pin.Equals("eno", StringComparison.OrdinalIgnoreCase) || pin == "Q" || pin.StartsWith("out"));
                bool IsIn(string? pin) => pin != null && (pin.Equals("in", StringComparison.OrdinalIgnoreCase)
                    || pin.Equals("en", StringComparison.OrdinalIgnoreCase) || pin.Equals("pre", StringComparison.OrdinalIgnoreCase) || pin.StartsWith("in"));

                var sources = names.Where(t => IsOut(t.pin)).ToList();
                var dests = names.Where(t => IsIn(t.pin)).ToList();
                foreach (var d in dests)
                {
                    string key = d.uid + ":" + d.pin;
                    if (hasRail && sources.Count == 0) flowSource[key] = "RAIL";
                    else if (sources.Count > 0) flowSource[key] = sources[0].uid + ":" + sources[0].pin;
                    else if (hasRail) flowSource[key] = "RAIL";
                }
            }

                // Representa cada elemento de salida: bobinas y cuadros que escriben (Move/Call/Set...). Rastrea su EN/in.
            var sb = new StringBuilder();
            var outputs = parts.Values.Where(p => IsCoil(p.Name) || IsWritingBox(p.Name)).ToList();
            if (outputs.Count == 0)
            {
                // Alternativa: solo lista los elementos + operandos para que nada quede opaco.
                foreach (var p in parts.Values)
                    sb.Append($"   · {p.Name}{FormatOperands(p)}\n");
                return sb.Length == 0 ? "   (segmento vacío)\n" : sb.ToString();
            }

            var guard = new HashSet<string>();
            foreach (var outp in outputs)
            {
                if (IsCoil(outp.Name))
                {
                    string inKey = outp.UId + ":in";
                    string expr = flowSource.TryGetValue(inKey, out var src) ? TraceChain(src, parts, flowSource, guard) : "?";
                    string coil = CoilGlyph(outp.Name);
                    string operand = outp.Operands.TryGetValue("operand", out var o) ? o : "?";
                    sb.Append($"   {operand} {coil}  ⇐  {(string.IsNullOrEmpty(expr) ? "RAIL(siempre activo)" : expr)}\n");
                }
                else // cuadro de escritura (MOVE, etc.) controlado por EN
                {
                    string enKey = outp.UId + ":en";
                    string en = flowSource.TryGetValue(enKey, out var src) ? TraceChain(src, parts, flowSource, guard) : "";
                    sb.Append($"   Cuando [{(string.IsNullOrEmpty(en) ? "RAIL(siempre activo)" : en)}]: {DescribeBox(outp)}\n");
                }
            }
            return sb.ToString();
        }

        // Rastrea hacia atrás el flujo de corriente desde un nodo de origen "uid:pin" (o RAIL) hasta una expresión serie/paralelo.
        private static string TraceChain(string node, Dictionary<string, Part> parts, Dictionary<string, string> flowSource, HashSet<string> guard)
        {
            if (node == "RAIL" || string.IsNullOrEmpty(node)) return "";
            if (!guard.Add(node)) return "…";  // protección contra ciclos
            try
            {
                var uid = node.Split(':')[0];
                if (!parts.TryGetValue(uid, out var p)) return "?";

                if (IsContact(p.Name))
                {
                    string upstream = flowSource.TryGetValue(uid + ":in", out var src) ? TraceChain(src, parts, flowSource, guard) : "";
                    string lit = (p.Negated ? "/" : "") + (p.Operands.TryGetValue("operand", out var o) ? o : "?");
                    return Series(upstream, lit);
                }
                if (IsCompare(p.Name))
                {
                    string upstream = flowSource.TryGetValue(uid + ":pre", out var src) ? TraceChain(src, parts, flowSource, guard) : "";
                    var a = p.Operands.TryGetValue("in1", out var i1) ? i1 : "?";
                    var b = p.Operands.TryGetValue("in2", out var i2) ? i2 : "?";
                    string cmp = $"({a} {CompareGlyph(p.Name)} {b})";
                    return Series(upstream, cmp);
                }
                if (p.Name == "O")  // cuadro OR: las entradas in1,in2,... son ramas en paralelo
                {
                    var branches = new List<string>();
                    foreach (var pin in p.Operands.Keys.Concat(new[] { "in1", "in2", "in3", "in4" }).Distinct())
                    {
                        if (!pin.StartsWith("in")) continue;
                        if (flowSource.TryGetValue(uid + ":" + pin, out var src))
                            branches.Add(TraceChain(src, parts, flowSource, guard));
                    }
                    branches = branches.Where(b => !string.IsNullOrEmpty(b)).Distinct().ToList();
                    return branches.Count == 0 ? "" : "(" + string.Join(" + ", branches) + ")";
                }
                // temporizadores / flancos / otros cuadros que producen corriente en Q/out
                string en = flowSource.TryGetValue(uid + ":in", out var s2) ? TraceChain(s2, parts, flowSource, guard) : "";
                string box = DescribeBoxInline(p);
                return Series(en, box);
            }
            finally { guard.Remove(node); }
        }

        private static string Series(string upstream, string term)
            => string.IsNullOrEmpty(upstream) ? term : upstream + " · " + term;

        // ---- auxiliares ----

        private static bool IsContact(string n) => n == "Contact";
        private static bool IsCoil(string n) => n == "Coil" || n == "SCoil" || n == "RCoil" || n == "SetCoil" || n == "ResetCoil";
        private static bool IsCompare(string n) => n is "Eq" or "Ne" or "Gt" or "Lt" or "Ge" or "Le";
        private static bool IsWritingBox(string n) => n == "Move" || n == "Call";
        private static string CoilGlyph(string n) => n switch
        {
            "SCoil" or "SetCoil" => "(S)",
            "RCoil" or "ResetCoil" => "(R)",
            _ => "( )"
        };
        private static string CompareGlyph(string n) => n switch
        {
            "Eq" => "==", "Ne" => "<>", "Gt" => ">", "Lt" => "<", "Ge" => ">=", "Le" => "<=", _ => "?"
        };

        private static string DescribeBox(Part p)
        {
            if (p.Name == "Move")
            {
                var src = p.Operands.TryGetValue("in", out var i) ? i : "?";
                var dst = p.Operands.TryGetValue("out1", out var o) ? o : (p.Operands.TryGetValue("out", out var o2) ? o2 : "?");
                return $"MOVE {src} → {dst}";
            }
            return DescribeBoxInline(p);
        }

        private static string DescribeBoxInline(Part p)
        {
            var name = p.Name;
            if (p.Instance != null) name += $"[{p.Instance}]";
            var ops = FormatOperands(p);
            // los temporizadores suelen producir corriente en Q; se indica
            if (p.Name is "TP" or "TON" or "TOF" or "TONR") return $"{name}{ops}.Q";
            if (p.Name is "PBox" or "NBox" or "P_TRIG" or "N_TRIG" or "Coil_P" or "Coil_N") return $"{name}{ops}(flanco)";
            return $"{name}{ops}";
        }

        private static string FormatOperands(Part p)
        {
            if (p.Operands.Count == 0) return "";
            var kv = p.Operands.Where(k => k.Key != "operand" || IsContact(p.Name) || IsCoil(p.Name))
                               .Select(k => p.Operands.Count == 1 && k.Key == "operand" ? k.Value : $"{k.Key}={k.Value}");
            var s = string.Join(", ", kv);
            return string.IsNullOrEmpty(s) ? "" : $"({s})";
        }

        // La lectura del texto de Access y la reproducción del cuerpo SCL/STL se han extraído al archivo sin dependencias SimaticMlText (la suite sin conexión puede alimentarlo con entradas reales).
        // Aquí ya no hay una copia propia: tener dos copias es justo el caldo de cultivo de defectos silenciosos como el de «una llamada a función leída como #A.B».

        private static string FirstMultilingual(XElement unit, string composition)
        {
            var mt = unit.Elements("ObjectList").Elements("MultilingualText")
                         .FirstOrDefault(m => m.Attribute("CompositionName")?.Value == composition);
            var txt = mt?.Descendants("Text").FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.Value))?.Value;
            return txt?.Trim() ?? "";
        }

        private static string IndentBlock(string text, string indent)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            return string.Join("\n", lines.Select(l => indent + l)) + "\n";
        }

        private static void StripNamespaces(XDocument doc)
        {
            foreach (var e in doc.Descendants())
            {
                e.Name = e.Name.LocalName;
                var atts = e.Attributes()
                    .Where(a => !a.IsNamespaceDeclaration)
                    .Select(a => new XAttribute(a.Name.LocalName, a.Value)).ToList();
                e.ReplaceAttributes(atts);
            }
        }
    }
}
