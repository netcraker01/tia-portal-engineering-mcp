using System;
using System.Collections.Concurrent;
using System.IO;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// Process-local lookup for archives created by ExportProjectPackage. Only opaque,
    /// random identifiers leave this class; callers can never supply a filesystem path.
    /// </summary>
    internal static class ExportPackageStore
    {
        private sealed class Entry
        {
            public string Path = "";
            public string FileName = "";
            public DateTime CreatedUtc;
        }

        private static readonly ConcurrentDictionary<string, Entry> Entries =
            new ConcurrentDictionary<string, Entry>(StringComparer.Ordinal);

        public static string GetStorageDirectory()
        {
            var configured = Environment.GetEnvironmentVariable("TIA_MCP_EXPORT_DIRECTORY");
            var root = Path.GetFullPath(string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(Path.GetTempPath(), "TiaMcpServer_Exports")
                : configured);
            Directory.CreateDirectory(root);
            return root;
        }

        public static string Register(string path, string fileName)
        {
            var fullPath = Path.GetFullPath(path);
            var root = GetStorageDirectory().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Export package is outside the configured export directory.");

            var id = Guid.NewGuid().ToString("N");
            Entries[id] = new Entry
            {
                Path = fullPath,
                FileName = Path.GetFileName(fileName),
                CreatedUtc = DateTime.UtcNow
            };
            PurgeExpired();
            return id;
        }

        public static bool TryGet(string id, out string path, out string fileName, out long length)
        {
            path = "";
            fileName = "";
            length = 0;
            if (string.IsNullOrEmpty(id) || id.Length != 32) return false;
            for (var i = 0; i < id.Length; i++)
                if (!Uri.IsHexDigit(id[i])) return false;

            PurgeExpired();
            if (!Entries.TryGetValue(id, out var entry) || !File.Exists(entry.Path)) return false;
            path = entry.Path;
            fileName = entry.FileName;
            length = new FileInfo(entry.Path).Length;
            return true;
        }

        private static void PurgeExpired()
        {
            var cutoff = DateTime.UtcNow.AddHours(-24);
            foreach (var item in Entries)
            {
                if (item.Value.CreatedUtc < cutoff)
                {
                    Entries.TryRemove(item.Key, out _);
                    try
                    {
                        File.Delete(item.Value.Path);
                        var directory = Path.Combine(
                            Path.GetDirectoryName(item.Value.Path) ?? "",
                            Path.GetFileNameWithoutExtension(item.Value.Path));
                        if (Path.GetFileName(directory).StartsWith("TiaMcpServer_ExportPackage_", StringComparison.Ordinal))
                            Directory.Delete(directory, true);
                    }
                    catch { }
                }
            }
        }
    }
}
