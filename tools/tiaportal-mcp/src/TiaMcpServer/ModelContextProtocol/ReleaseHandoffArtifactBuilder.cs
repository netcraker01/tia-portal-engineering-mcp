using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Reconstruye los materiales de entrega de una publicación.
    /// A partir de un archivo offline_release_validation_suite_*.json existente,
    /// genera el diagnóstico, el manual y el manifiesto sin repetir todas las pruebas.
    /// </summary>
    public static class ReleaseHandoffArtifactBuilder
    {
        public static JsonObject RebuildFromSuiteJson(string offlineReleaseSuiteJsonPath, string outputDirectory)
        {
            if (string.IsNullOrWhiteSpace(offlineReleaseSuiteJsonPath))
                throw new ArgumentException("Se requiere la ruta JSON de la suite de publicación sin conexión.", nameof(offlineReleaseSuiteJsonPath));
            if (!File.Exists(offlineReleaseSuiteJsonPath))
                throw new FileNotFoundException("No se encontró el informe JSON de la suite de publicación sin conexión.", offlineReleaseSuiteJsonPath);
            if (string.IsNullOrWhiteSpace(outputDirectory))
                outputDirectory = Path.GetDirectoryName(Path.GetFullPath(offlineReleaseSuiteJsonPath)) ?? Directory.GetCurrentDirectory();

            Directory.CreateDirectory(outputDirectory);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var suiteRoot = JsonNode.Parse(File.ReadAllText(offlineReleaseSuiteJsonPath, Encoding.UTF8)) as JsonObject
                ?? throw new InvalidOperationException("La raíz JSON de la suite de publicación sin conexión debe ser un objeto.");

            var diagnostics = ReleaseDiagnosticReportBuilder.Build(suiteRoot);
            var diagJsonPath = Path.Combine(outputDirectory, "rebuilt_release_diagnostics_" + stamp + ".json");
            var diagMdPath = Path.Combine(outputDirectory, "rebuilt_release_diagnostics_" + stamp + ".md");
            WriteJsonAndMarkdown(diagnostics, diagJsonPath, diagMdPath, ReleaseDiagnosticReportBuilder.BuildMarkdown);
            diagnostics["jsonPath"] = diagJsonPath;
            diagnostics["markdownPath"] = diagMdPath;
            suiteRoot["diagnostics"] = diagnostics;
            suiteRoot["diagnosticJsonPath"] = diagJsonPath;
            suiteRoot["diagnosticMarkdownPath"] = diagMdPath;

            var runbook = ReleaseRunbookBuilder.Build(suiteRoot, diagnostics);
            var runbookJsonPath = Path.Combine(outputDirectory, "rebuilt_release_runbook_" + stamp + ".json");
            var runbookMdPath = Path.Combine(outputDirectory, "rebuilt_release_runbook_" + stamp + ".md");
            WriteJsonAndMarkdown(runbook, runbookJsonPath, runbookMdPath, ReleaseRunbookBuilder.BuildMarkdown);
            runbook["jsonPath"] = runbookJsonPath;
            runbook["markdownPath"] = runbookMdPath;
            suiteRoot["runbook"] = runbook;
            suiteRoot["runbookJsonPath"] = runbookJsonPath;
            suiteRoot["runbookMarkdownPath"] = runbookMdPath;

            var manifest = ReleaseManifestBuilder.Build(suiteRoot, diagnostics, runbook);
            var manifestJsonPath = Path.Combine(outputDirectory, "rebuilt_release_manifest_" + stamp + ".json");
            var manifestMdPath = Path.Combine(outputDirectory, "rebuilt_release_manifest_" + stamp + ".md");
            WriteJsonAndMarkdown(manifest, manifestJsonPath, manifestMdPath, ReleaseManifestBuilder.BuildMarkdown);
            manifest["jsonPath"] = manifestJsonPath;
            manifest["markdownPath"] = manifestMdPath;

            var readinessGate = manifest["releaseReadinessGate"] as JsonObject
                ?? ReleaseReadinessGateBuilder.Build(suiteRoot, diagnostics, runbook, manifest);
            var readinessGateJsonPath = Path.Combine(outputDirectory, "rebuilt_release_readiness_gate_" + stamp + ".json");
            var readinessGateMdPath = Path.Combine(outputDirectory, "rebuilt_release_readiness_gate_" + stamp + ".md");
            WriteJsonAndMarkdown(readinessGate, readinessGateJsonPath, readinessGateMdPath, ReleaseReadinessGateBuilder.BuildMarkdown);
            readinessGate["jsonPath"] = readinessGateJsonPath;
            readinessGate["markdownPath"] = readinessGateMdPath;

            return new JsonObject
            {
                ["format"] = "tia-mcp-release-handoff-artifacts-v1",
                ["timestamp"] = DateTime.Now.ToString("O"),
                ["offlineOnly"] = true,
                ["inputSuiteJsonPath"] = Path.GetFullPath(offlineReleaseSuiteJsonPath),
                ["outputDirectory"] = Path.GetFullPath(outputDirectory),
                ["diagnosticMarkdownPath"] = diagMdPath,
                ["diagnosticJsonPath"] = diagJsonPath,
                ["runbookMarkdownPath"] = runbookMdPath,
                ["runbookJsonPath"] = runbookJsonPath,
                ["manifestMarkdownPath"] = manifestMdPath,
                ["manifestJsonPath"] = manifestJsonPath,
                ["releaseReadinessGateMarkdownPath"] = readinessGateMdPath,
                ["releaseReadinessGateJsonPath"] = readinessGateJsonPath,
                ["releaseReady"] = manifest["releaseReady"]?.GetValue<bool>() == true,
                ["ok"] = true
            };
        }

        private static void WriteJsonAndMarkdown(JsonObject root, string jsonPath, string mdPath, Func<JsonObject, string, string> markdownBuilder)
        {
            File.WriteAllText(jsonPath, root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), Encoding.UTF8);
            File.WriteAllText(mdPath, markdownBuilder(root, jsonPath), Encoding.UTF8);
        }
    }
}
