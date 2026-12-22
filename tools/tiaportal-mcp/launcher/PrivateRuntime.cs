using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace TiaMcpLauncher
{
    internal sealed class PrivateRuntime
    {
        // El listener MCP queda local. Los clientes remotos deben usar el túnel SSH
        // autenticado en lugar de exponer la clave o las operaciones TIA en la LAN.
        internal const string Prefix = "http://127.0.0.1:8765/";
        internal string ApiKey { get; private set; }
        internal string DirectoryPath { get; private set; }
        internal string ExecutablePath { get { return Path.Combine(DirectoryPath, "TiaMcpServer.exe"); } }
        internal string SettingsPath { get { return Path.Combine(DirectoryPath, "appsettings.json"); } }

        internal static PrivateRuntime Create(Selection selection)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrEmpty(local)) throw new InvalidOperationException("Local application data is unavailable.");
            // Refuse to place credentials under a path redirected through a junction or symlink.
            for (var parent = new DirectoryInfo(local); parent != null; parent = parent.Parent)
                if ((parent.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Local application data contains a reparse point: " + parent.FullName);

            var user = WindowsIdentity.GetCurrent().User;
            if (user == null) throw new InvalidOperationException("Cannot determine the current Windows user.");
            var acl = new DirectorySecurity();
            acl.SetOwner(user);
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            string path = Path.Combine(local, "TiaMcpTray-" + RandomHex(16));
            if (Directory.Exists(path) || File.Exists(path)) throw new IOException("Private runtime path already exists.");
            Directory.CreateDirectory(path, acl);
            var runtime = new PrivateRuntime { DirectoryPath = path };
            try
            {
                var actual = Directory.GetAccessControl(path);
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                    !actual.AreAccessRulesProtected ||
                    !user.Equals(actual.GetOwner(typeof(SecurityIdentifier))))
                    throw new UnauthorizedAccessException("Private runtime ownership or permissions are unsafe.");
                foreach (FileSystemAccessRule rule in actual.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                    if (rule.AccessControlType == AccessControlType.Allow && !user.Equals(rule.IdentityReference))
                        throw new UnauthorizedAccessException("Private runtime is accessible by another identity.");
                string source = Path.GetDirectoryName(selection.EnginePath);
                foreach (string file in Directory.GetFiles(source))
                {
                    string name = Path.GetFileName(file);
                    string ext = Path.GetExtension(file);
                    if (ext.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
                        ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("TiaMcpServer.exe.config", StringComparison.OrdinalIgnoreCase))
                        File.Copy(file, Path.Combine(path, name), false);
                }
                // Do not put the key on the command line: the server logs its arguments.
                runtime.ApiKey = LoadOrCreateKey(local, user, acl);
                string settings = "{\n  \"mcp\": { \"transport\": \"http\", \"httpPrefix\": \"" +
                    Prefix + "\", \"httpApiKey\": \"" + runtime.ApiKey + "\" },\n  \"logging\": 1\n}\n";
                File.WriteAllText(runtime.SettingsPath, settings, new UTF8Encoding(false));
                if (File.ReadAllText(runtime.SettingsPath) != settings || !File.Exists(runtime.ExecutablePath))
                    throw new IOException("Private runtime configuration could not be verified.");
                return runtime;
            }
            catch
            {
                runtime.Cleanup();
                throw;
            }
        }

        private static string LoadOrCreateKey(string local, SecurityIdentifier user, DirectorySecurity acl)
        {
            using (var mutex = new Mutex(false, "Local\\TiaMcpTray-Key-" + user.Value))
            {
                bool acquired = false;
                try
                {
                    try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(15)); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) throw new IOException("Timed out waiting for the API key store.");
                    string path = Path.Combine(local, "TiaMcpTray");
                    if (File.Exists(path)) throw new IOException("API key store is not a directory.");
                    if (!Directory.Exists(path)) Directory.CreateDirectory(path, acl);
                    var security = Directory.GetAccessControl(path);
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                        !security.AreAccessRulesProtected ||
                        !user.Equals(security.GetOwner(typeof(SecurityIdentifier))))
                        throw new UnauthorizedAccessException("API key store ownership or permissions are unsafe.");
                    foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                        if (rule.AccessControlType == AccessControlType.Allow && !user.Equals(rule.IdentityReference))
                            throw new UnauthorizedAccessException("API key store is accessible by another identity.");

                    string keyPath = Path.Combine(path, "api-key.txt");
                    if (!File.Exists(keyPath))
                    {
                        using (var stream = new FileStream(keyPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                            writer.Write(RandomHex(32));
                    }
                    var keySecurity = File.GetAccessControl(keyPath);
                    if ((File.GetAttributes(keyPath) & FileAttributes.ReparsePoint) != 0 ||
                        !user.Equals(keySecurity.GetOwner(typeof(SecurityIdentifier))))
                        throw new UnauthorizedAccessException("API key file ownership or permissions are unsafe.");
                    foreach (FileSystemAccessRule rule in keySecurity.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                        if (rule.AccessControlType == AccessControlType.Allow && !user.Equals(rule.IdentityReference))
                            throw new UnauthorizedAccessException("API key file is accessible by another identity.");
                    string key = File.ReadAllText(keyPath);
                    if (key.Length != 64 || !System.Text.RegularExpressions.Regex.IsMatch(key, @"\A[0-9a-f]{64}\z"))
                        throw new IOException("API key file is invalid; it was not replaced.");
                    return key;
                }
                finally { if (acquired) mutex.ReleaseMutex(); }
            }
        }

        private static string RandomHex(int bytes)
        {
            byte[] data = new byte[bytes];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(data);
            return BitConverter.ToString(data).Replace("-", "").ToLowerInvariant();
        }

        internal void Cleanup()
        {
            try { if (Directory.Exists(DirectoryPath)) Directory.Delete(DirectoryPath, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
