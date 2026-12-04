using System;
using System.IO;
using System.Security.Cryptography;

namespace UsageWidget
{
    internal static class ClaudeProfile
    {
        private static string SettingPath
        {
            get { return Path.Combine(Storage.DirectoryPath, "claude-profile.json"); }
        }

        internal static string Active
        {
            get { return Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"); }
        }

        internal static string Selected
        {
            get
            {
                try
                {
                    var value = Json.Serializer().Deserialize<string>(File.ReadAllText(SettingPath, Storage.Utf8));
                    if (!string.IsNullOrWhiteSpace(value) && Path.IsPathRooted(value)) return value;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                return Active;
            }
        }

        internal static void Select(string directory)
        {
            Storage.Write(SettingPath, Json.Serializer().Serialize(Path.GetFullPath(directory)));
        }

        internal static string SnapshotKey(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) return "claude";
            var path = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            using (var hash = SHA256.Create())
            {
                var id = hash.ComputeHash(Storage.Utf8.GetBytes(path.ToUpperInvariant()));
                return "claude-" + BitConverter.ToString(id, 0, 8).Replace("-", "").ToLowerInvariant();
            }
        }

        internal static string AccountFingerprint(object config)
        {
            var account = Json.Get(Json.Get(config, "oauthAccount"), "accountUuid") as string;
            if (string.IsNullOrWhiteSpace(account)) return null;
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Storage.Utf8.GetBytes(account)), 0, 16).Replace("-", "");
        }
    }

    internal sealed class ClaudeUsageCache
    {
        private string lastPath;
        private DateTime lastWrite;
        private long lastSize;
        private Snapshot latest;
        internal string Account { get; private set; }

        internal Snapshot Read(string configHome)
        {
            if (string.IsNullOrWhiteSpace(configHome))
                configHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            try
            {
                var file = new FileInfo(Path.Combine(configHome, ".claude.json"));
                if (!file.Exists || file.Length > 2 * 1024 * 1024)
                {
                    lastPath = null;
                    Account = null;
                    return null;
                }
                if (string.Equals(file.FullName, lastPath, StringComparison.OrdinalIgnoreCase) &&
                    file.Length == lastSize && file.LastWriteTimeUtc == lastWrite) return latest;
                using (var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream, Storage.Utf8))
                {
                    var config = Json.Serializer().DeserializeObject(reader.ReadToEnd());
                    Account = ClaudeProfile.AccountFingerprint(config);
                    latest = Quotas.ClaudeUsageCache(config);
                }
                lastSize = file.Length;
                lastWrite = file.LastWriteTimeUtc;
                lastPath = file.FullName;
                return latest;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            lastPath = null;
            Account = null;
            return null;
        }
    }
}
