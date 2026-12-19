using System;
using System.Collections.Generic;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.OfflineChecks
{
    /// <summary>
    /// Diagnóstico de parámetros: comprueba que los errores sean informativos y que
    /// las llamadas válidas no se bloqueen indebidamente.
    /// </summary>
    internal static class ArgDiagnosticsTests
    {
        public static void Run()
        {
            var known = new List<string> { "softwarePath", "tableName", "address", "modifyValue", "trigger" };
            var required = new List<string> { "softwarePath", "tableName", "address", "modifyValue" };
            var types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["softwarePath"] = "string", ["tableName"] = "string", ["address"] = "string",
                ["modifyValue"] = "string", ["trigger"] = "string",
            };

            // Una llamada correcta no debe generar diagnóstico.
            T.Eq("llamada correcta sin diagnóstico", "",
                ArgDiagnostics.Check("SetWatchTableModifyValue", known, required,
                    new List<string> { "softwarePath", "tableName", "address", "modifyValue" }, types));
            T.Eq("llamada correcta con parámetro opcional sin diagnóstico", "",
                ArgDiagnostics.Check("SetWatchTableModifyValue", known, required,
                    new List<string> { "softwarePath", "tableName", "address", "modifyValue", "trigger" }, types));

            // Parámetro obligatorio ausente: indicar nombre, firma y ausencia de ejecución.
            var miss = ArgDiagnostics.Check("SetWatchTableModifyValue", known, required,
                new List<string> { "softwarePath", "address", "modifyValue" }, types);
            T.Check("se indica el parámetro ausente", miss.Contains("tableName"), miss);
            T.Check("se indica que el parámetro es obligatorio", miss.Contains("missing required"), miss);
            T.Check("se muestra la firma", miss.Contains("Expected signature"), miss);
            T.Check("se indica que no se ejecutó nada", miss.Contains("nothing was executed"), miss);

            // Un nombre incorrecto debe señalarse como ignorado y sugerir una corrección.
            var typo = ArgDiagnostics.Check("SetWatchTableModifyValue", known, required,
                new List<string> { "softwarePath", "tabelName", "address", "modifyValue" }, types);
            T.Check("se indica que el error se ignora silenciosamente", typo.Contains("SILENTLY IGNORED"), typo);
            T.Check("se sugiere una corrección del nombre", typo.Contains("Did you mean") && typo.Contains("tabelName -> tableName"), typo);

            // Si no se puede leer el esquema, no bloquear la llamada.
            T.Eq("esquema ilegible no bloquea", "",
                ArgDiagnostics.Check("Whatever", new List<string>(), new List<string>(),
                    new List<string> { "anyOldThing" }, null));
            T.Eq("known nulo no bloquea", "",
                ArgDiagnostics.Check("Whatever", null, null, new List<string> { "x" }, null));

            // La coincidencia no distingue mayúsculas de minúsculas.
            T.Eq("coincidencia sin distinguir mayúsculas no genera diagnóstico", "",
                ArgDiagnostics.Check("T", known, required,
                    new List<string> { "SOFTWAREPATH", "tablename", "Address", "modifyvalue" }, types));

            // Firma: obligatorios sin ?, opcionales con ? y tipos explícitos.
            var sig = ArgDiagnostics.RenderSignature("SetWatchTableModifyValue", known, required, types);
            T.Check("firma marca obligatorios sin '?'", sig.Contains("softwarePath: string"), sig);
            T.Check("firma marca opcionales con '?'", sig.Contains("trigger?: string"), sig);

            // Sugerir correcciones solo para nombres suficientemente próximos.
            T.Eq("error cercano recibe una sugerencia", "tableName",
                ArgDiagnostics.NearestName("tabelName", known) ?? "<null>");
            T.Eq("nombre lejano no recibe sugerencia", "<null>",
                ArgDiagnostics.NearestName("completelyDifferentThing", known) ?? "<null>");
            T.Eq("candidato vacío no recibe sugerencia", "<null>",
                ArgDiagnostics.NearestName("", known) ?? "<null>");

            // Casos básicos de distancia de Levenshtein.
            T.Eq("distancia entre cadenas idénticas", 0, ArgDiagnostics.Distance("abc", "abc"));
            T.Eq("distancia por inserción", 1, ArgDiagnostics.Distance("abc", "abcd"));
            T.Eq("distancia por eliminación", 1, ArgDiagnostics.Distance("abcd", "abc"));
            T.Eq("distancia por sustitución", 1, ArgDiagnostics.Distance("abc", "abd"));
            T.Eq("distancia entre cadena vacía y no vacía", 3, ArgDiagnostics.Distance("", "abc"));
            T.Eq("distancia clásica kitten/sitting", 3, ArgDiagnostics.Distance("kitten", "sitting"));

            // Si faltan parámetros y hay nombres incorrectos, comunicar ambos problemas.
            var both = ArgDiagnostics.Check("T", known, required,
                new List<string> { "softwarePath", "adress", "modifyValue" }, types);
            T.Check("se indican ambos problemas (ausente)", both.Contains("tableName"), both);
            T.Check("se indican ambos problemas (desconocido)", both.Contains("adress"), both);
        }
    }
}
