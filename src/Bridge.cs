using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageWidget
{
    public sealed class BridgeState
    {
        public bool HadStatusLine { get; set; }
        public object Original { get; set; }
        public string Command { get; set; }
    }

    internal static class Bridge
    {
        internal static bool Supported(string provider)
        {
            return provider == "claude" || provider == "gemini";
        }

        private static string Settings(string provider, bool useDefaultClaude = false)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (provider == "gemini")
                return Path.Combine(home, ".gemini", "antigravity-cli", "settings.json");
            var claudeHome = useDefaultClaude ? null : ClaudeProfile.Selected;
            return Path.Combine(string.IsNullOrWhiteSpace(claudeHome) ?
                Path.Combine(home, ".claude") : claudeHome, "settings.json");
        }

        private static string StateFile(string provider, bool useDefaultClaude = false)
        {
            var name = provider == "claude" ?
                ClaudeProfile.SnapshotKey(useDefaultClaude ? null : ClaudeProfile.Selected) : provider;
            return Path.Combine(Storage.DirectoryPath, "statusline-" + name + ".json");
        }

        private static BridgeState State(string provider, bool useDefaultClaude = false)
        {
            var path = StateFile(provider, useDefaultClaude);
            return File.Exists(path) ? Json.Serializer().Deserialize<BridgeState>(File.ReadAllText(path, Storage.Utf8)) : null;
        }

        internal static bool Connected(string provider)
        {
            try
            {
                var state = State(provider);
                if (state == null || !File.Exists(Settings(provider))) return false;
                var settings = Json.Serializer().DeserializeObject(File.ReadAllText(Settings(provider), Storage.Utf8));
                return state.Command == Json.Get(Json.Get(settings, "statusLine"), "command") as string &&
                    state.Command == Command(provider, Json.Get(state.Original, "command") as string);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        internal static void Configure(string provider, bool enable, bool useDefaultClaude = false)
        {
            var settingsPath = Settings(provider, useDefaultClaude);
            var serializer = Json.Serializer();
            var text = File.Exists(settingsPath) ? File.ReadAllText(settingsPath, Storage.Utf8) : null;
            var settings = text == null
                ? new System.Collections.Generic.Dictionary<string, object>()
                : Json.Object(serializer.DeserializeObject(text));
            if (settings == null) throw new InvalidOperationException("CLI 설정 파일을 JSON 객체로 읽을 수 없습니다.");

            object current;
            var hadStatusLine = settings.TryGetValue("statusLine", out current);
            var currentCommand = Json.Get(current, "command") as string;
            var state = State(provider, useDefaultClaude);
            var installed = state != null && state.Command == currentCommand;
            if (!enable)
            {
                if (!installed) return;
                if (state.HadStatusLine) settings["statusLine"] = state.Original;
                else settings.Remove("statusLine");
                WriteSettings(settingsPath, text, serializer.Serialize(settings));
                File.Delete(StateFile(provider, useDefaultClaude));
                return;
            }

            if (!installed)
                state = new BridgeState { HadStatusLine = hadStatusLine, Original = current };
            var originalCommand = Json.Get(state.Original, "command") as string;
            if (originalCommand != null && originalCommand.IndexOf("--capture " + provider, StringComparison.Ordinal) >= 0)
                throw new InvalidOperationException("이전 위젯 연결을 먼저 해제해 주세요.");
            state.Command = Command(provider, originalCommand);
            if (provider == "gemini") InstallGeminiReceiver();
            if (installed && state.Command == currentCommand) return;

            var original = Json.Object(state.Original);
            var replacement = original == null ? new System.Collections.Generic.Dictionary<string, object>() :
                new System.Collections.Generic.Dictionary<string, object>(original);
            replacement["type"] = "command";
            replacement["command"] = state.Command;
            if (provider == "gemini")
            {
                replacement["enabled"] = true;
                if (string.IsNullOrWhiteSpace(originalCommand)) replacement["stack_with_default"] = true;
            }
            settings["statusLine"] = replacement;
            Storage.Write(StateFile(provider, useDefaultClaude), serializer.Serialize(state));
            WriteSettings(settingsPath, text, serializer.Serialize(settings));
        }

        private static void WriteSettings(string path, string previous, string json)
        {
            var current = File.Exists(path) ? File.ReadAllText(path, Storage.Utf8) : null;
            if (current != previous) throw new IOException("CLI 설정이 다른 프로그램에서 갱신됐습니다. 다시 연결해 주세요.");
            Storage.Write(path, Indent(json));
        }

        private static string Indent(string json)
        {
            var output = new StringBuilder();
            bool quoted = false, escaped = false;
            int depth = 0;
            foreach (var c in json)
            {
                if (quoted)
                {
                    output.Append(c);
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') quoted = false;
                    continue;
                }
                switch (c)
                {
                    case '{': case '[': output.Append(c).AppendLine().Append(' ', ++depth * 2); break;
                    case '}': case ']': output.AppendLine().Append(' ', --depth * 2).Append(c); break;
                    case ',': output.Append(c).AppendLine().Append(' ', depth * 2); break;
                    case ':': output.Append(": "); break;
                    case '"': quoted = true; output.Append(c); break;
                    default: output.Append(c); break;
                }
            }
            return output.AppendLine().ToString();
        }

        private static string Command(string provider, string original)
        {
            var exe = Application.ExecutablePath;
            string invocation;
            if (provider == "gemini")
            {
                var receiver = GeminiReceiverPath;
                var capture = " --capture gemini" + (string.IsNullOrEmpty(original)
                    ? "" : " " + Convert.ToBase64String(Storage.Utf8.GetBytes(original)));
                if (System.Text.RegularExpressions.Regex.IsMatch(receiver, @"^[a-zA-Z]:[a-zA-Z0-9_.\\-]+$"))
                    return receiver + capture;
                var script = "[Console]::InputEncoding = [Text.Encoding]::UTF8; " +
                    "$OutputEncoding = [Text.UTF8Encoding]::new($false); " +
                    "[Console]::In.ReadToEnd() | & '" + receiver.Replace("'", "''") + "'" + capture +
                    "; exit $LASTEXITCODE";
                return "powershell.exe -NoProfile -NonInteractive -EncodedCommand " +
                    Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            }
            else if (GitBash() != null) invocation = "'" + exe.Replace('\\', '/').Replace("'", "'\"'\"'") + "'";
            else invocation = "& '" + exe.Replace('\\', '/').Replace("'", "''") + "'";
            if (!string.IsNullOrEmpty(original))
                original = " " + Convert.ToBase64String(Storage.Utf8.GetBytes(original));
            return invocation + " --capture " + provider + (original ?? "");
        }

        private static string GeminiReceiverPath
        {
            get { return Path.Combine(Storage.DirectoryPath, "GeminiStatusLine.exe"); }
        }

        private static void InstallGeminiReceiver()
        {
            Directory.CreateDirectory(Storage.DirectoryPath);
            var target = GeminiReceiverPath;
            var source = new FileInfo(Application.ExecutablePath);
            var installed = new FileInfo(target);
            if (installed.Exists && installed.Length == source.Length &&
                installed.LastWriteTimeUtc == source.LastWriteTimeUtc) return;
            var staged = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(source.FullName, staged);
                if (File.Exists(target)) File.Replace(staged, target, null);
                else File.Move(staged, target);
            }
            finally { File.Delete(staged); }
        }

        private static string GitBash()
        {
            var configured = Environment.GetEnvironmentVariable("CLAUDE_CODE_GIT_BASH_PATH");
            if (File.Exists(configured)) return configured;
            foreach (var directory in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            {
                var bash = Path.Combine(directory, "Git", "bin", "bash.exe");
                if (File.Exists(bash)) return bash;
            }
            foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                var folder = entry.Trim().Trim('"');
                if (!Path.IsPathRooted(folder)) continue;
                var git = Path.Combine(folder, "git.exe");
                if (!File.Exists(git)) continue;
                var bin = Path.Combine(folder, "bash.exe");
                if (File.Exists(bin)) return bin;
                var parent = Path.GetDirectoryName(folder);
                if (!string.IsNullOrWhiteSpace(parent))
                {
                    bin = Path.Combine(parent, "bin", "bash.exe");
                    if (File.Exists(bin)) return bin;
                }
            }
            return null;
        }

        internal static int Capture(string provider, string previous)
        {
            Mutex handle;
            var active = Mutex.TryOpenExisting(Storage.InstanceName, out handle);
            if (handle != null) handle.Dispose();
            if (active && provider == "claude" &&
                ClaudeProfile.SnapshotKey(ClaudeProfile.Active) != ClaudeProfile.SnapshotKey(ClaudeProfile.Selected))
                active = false;
            if (!active && string.IsNullOrEmpty(previous)) return 0;

            string input;
            using (var reader = new StreamReader(Console.OpenStandardInput(), Storage.Utf8))
                input = reader.ReadToEnd();
            if (active && input.Length <= 2 * 1024 * 1024)
            {
                try
                {
                    var payload = Json.Serializer().DeserializeObject(input);
                    var snapshot = provider == "claude" ? Quotas.Claude(payload, Storage.Now) : Quotas.Gemini(payload, Storage.Now);
                    var key = provider;
                    if (provider == "claude" && snapshot != null)
                    {
                        var profile = ClaudeProfile.Active;
                        var cache = new ClaudeUsageCache();
                        cache.Read(profile);
                        snapshot.Account = cache.Account;
                        if (snapshot.Account == null) snapshot = null;
                        key = ClaudeProfile.SnapshotKey(profile);
                    }
                    Storage.Save(key, snapshot, true);
                    if (provider == "gemini")
                    {
                        var diagnostic = Storage.SnapshotPath("gemini-feed");
                        if (snapshot != null) File.Delete(diagnostic);
                        else
                        {
                            var quota = Json.Object(Json.Get(payload, "quota"));
                            var keys = new System.Collections.Generic.List<string>();
                            if (quota != null)
                                foreach (var item in quota)
                                    if (System.Text.RegularExpressions.Regex.IsMatch(item.Key, @"^[a-zA-Z0-9_.-]{1,80}$"))
                                        keys.Add(item.Key);
                            Storage.Write(diagnostic, Json.Serializer().Serialize(new { Checked = Storage.Now, BucketIds = keys }));
                        }
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            return string.IsNullOrEmpty(previous) ? 0 : RunOriginal(provider,
                Storage.Utf8.GetString(Convert.FromBase64String(previous)), input);
        }

        private static int RunOriginal(string provider, string command, string input)
        {
            var bash = provider == "claude" ? GitBash() : null;
            var system = Environment.SystemDirectory;
            string exe, args;
            if (provider == "gemini")
            {
                exe = Path.Combine(system, "cmd.exe");
                args = "/d /s /c \"" + command + "\"";
            }
            else if (bash != null)
            {
                exe = bash;
                args = "-c " + QuoteArgument(command);
            }
            else
            {
                exe = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
                args = "-NoProfile -NonInteractive -EncodedCommand " +
                    Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
            }
            using (var process = Process.Start(new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            }))
            {
                var stdout = process.StandardOutput.BaseStream.CopyToAsync(Console.OpenStandardOutput());
                var stderr = process.StandardError.BaseStream.CopyToAsync(Console.OpenStandardError());
                var bytes = Storage.Utf8.GetBytes(input);
                try { process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length); }
                catch (IOException) { }
                finally { process.StandardInput.Close(); }
                Task.WaitAll(stdout, stderr);
                process.WaitForExit();
                return process.ExitCode;
            }
        }

        private static string QuoteArgument(string argument)
        {
            var output = new StringBuilder("\"");
            var slashes = 0;
            foreach (var c in argument)
            {
                if (c == '\\') { slashes++; continue; }
                output.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
                slashes = 0;
            }
            return output.Append('\\', slashes * 2).Append('"').ToString();
        }
    }
}
