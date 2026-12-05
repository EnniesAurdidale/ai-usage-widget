using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

namespace UsageWidget
{
    public sealed class LiveBindings
    {
        public string UltraAccount { get; set; }
        public string AgyExecutable { get; set; }
        public string AgySha256 { get; set; }

        internal static LiveBindings Load()
        {
            try
            {
                return Json.Serializer().Deserialize<LiveBindings>(File.ReadAllText(
                    Path.Combine(Storage.DirectoryPath, "live-providers.json"), Storage.Utf8)) ?? new LiveBindings();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new LiveBindings();
        }
    }

    internal static class ClaudeLive
    {
        private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        private static readonly Dictionary<string, long> NextTry = new Dictionary<string, long>();
        private static readonly object RetryLock = new object();

        private const string UsageUrl = "https://api.anthropic.com/api/oauth/usage";
        internal const string ProfileVariable = "CLAUDE_CONFIG_DIR";

        internal static string CacheKey(string profile, bool ultra)
        {
            return ultra ? "claude-ultra-live" : "live-" + ClaudeProfile.SnapshotKey(profile);
        }

        internal static QuotaResult Query(string proProfile, string expectedPro, string expectedUltra, bool ultra,
            CancellationToken stop)
        {
            var profile = ultra ? Path.Combine(Home, ".claude") : proProfile;
            var expected = ultra ? expectedUltra : expectedPro;
            if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(profile))
                return Failure(ultra ? "Ultra 계정 연결을 확인해 주세요." : "Pro 프로필을 확인해 주세요.");
            var settingsPath = ultra ? Path.Combine(Home, ".claude.json") : Path.Combine(profile, ".claude.json");
            return QueryProfile(profile, settingsPath, expected, ultra ? "ultra" : "pro", stop);
        }

        internal static QuotaResult QueryLinked(string profile, CancellationToken stop)
        {
            var settings = Path.Combine(profile, ".claude.json");
            var cache = new ClaudeUsageCache();
            cache.Read(profile);
            return cache.Account == null ? Failure("Claude 구독 계정의 로그인을 확인해 주세요.") :
                QueryProfile(profile, settings, cache.Account, null, stop);
        }

        private static QuotaResult QueryProfile(string profile, string settingsPath, string expected,
            string requiredPlan, CancellationToken stop)
        {
            try
            {
                stop.ThrowIfCancellationRequested();
                if (ReadFingerprint(settingsPath) != expected) return Failure("선택한 Claude 계정이 변경됐습니다.");
                var credentials = ReadJsonFile(Path.Combine(profile, ".credentials.json"));
                var oauth = Json.Get(credentials, "claudeAiOauth");
                var plan = Json.Get(oauth, "subscriptionType") as string;
                var tier = Json.Get(oauth, "rateLimitTier") as string;
                var ultra = plan == "ultra" || plan == "max" && tier == "default_claude_max_20x";
                var expectedPlan = requiredPlan == null ? !string.IsNullOrEmpty(plan) : requiredPlan == "ultra" ? ultra : plan == "pro";
                if (!expectedPlan) return Failure(requiredPlan == "ultra" ? "Ultra 프로필을 확인해 주세요." :
                    requiredPlan == "pro" ? "Pro 프로필을 확인해 주세요." : "Claude 구독 계정으로 로그인해 주세요.");
                var expires = Json.Number(Json.Get(oauth, "expiresAt"));
                var key = Json.Get(oauth, "accessToken") as string;
                if (!expires.HasValue || expires <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() ||
                    string.IsNullOrWhiteSpace(key) || !Regex.IsMatch(key, @"^[A-Za-z0-9._~-]+$"))
                    return Failure("Claude 로그인 만료. 기존 세션에서 로그인 상태를 확인해 주세요.");

                lock (RetryLock)
                {
                    long until;
                    if (NextTry.TryGetValue(expected, out until) && until > Storage.Now)
                        return Failure("Claude 조회 한도에 도달했습니다. " +
                            DateTimeOffset.FromUnixTimeSeconds(until).ToLocalTime().ToString("HH:mm") + " 이후 다시 조회합니다.");
                }

                string output;
                var curl = Path.Combine(Environment.SystemDirectory, "curl.exe");
                var args = "--disable --silent --show-error --proto =https --max-redirs 0 --connect-timeout 6 " +
                    "--max-time 12 --request GET --user-agent UsageWidgetQuotaCheck/1.0 " +
                    "--header \"anthropic-beta: oauth-2025-04-20\" --header \"Accept: application/json\" " +
                    "--write-out \"\\nWIDGET_HTTP:%{http_code}\\nWIDGET_RETRY:%header{retry-after}\\n\" " +
                    "--config - " + UsageUrl;
                Directory.CreateDirectory(Storage.DirectoryPath);
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(16));
                    using (var process = new OwnedProcess(curl, args, Storage.DirectoryPath))
                    using (deadline.Token.Register(process.Stop))
                    {
                        process.Input.WriteLine("header = \"Authorization: Bearer " + key + "\"");
                        process.Input.Close();
                        output = process.Output.ReadToEnd();
                    }
                    stop.ThrowIfCancellationRequested();
                    if (deadline.IsCancellationRequested) return Failure("Claude 사용량 조회가 시간 초과됐습니다.");
                }
                const string statusMarker = "\nWIDGET_HTTP:";
                const string retryMarker = "\nWIDGET_RETRY:";
                var statusOffset = output.LastIndexOf(statusMarker, StringComparison.Ordinal);
                if (statusOffset < 0 || output.Length < statusOffset + statusMarker.Length + 3)
                    return Failure("Claude 사용량 서버에 연결하지 못했습니다.");
                var status = output.Substring(statusOffset + statusMarker.Length, 3);
                if (status == "429")
                {
                    var retryOffset = output.IndexOf(retryMarker, statusOffset, StringComparison.Ordinal);
                    var retry = retryOffset < 0 ? null : output.Substring(retryOffset + retryMarker.Length).Trim();
                    lock (RetryLock) NextTry[expected] = RetryTime(retry);
                    return Failure("Claude 사용량 조회가 일시적으로 제한됐습니다.");
                }
                if (status == "401" || status == "403") return Failure("Claude 인증을 확인해 주세요.");
                if (status != "200") return Failure("Claude 서버에서 한도 응답을 받지 못했습니다. (" + status + ")");
                var payload = Json.Serializer().DeserializeObject(output.Substring(0, statusOffset));
                if (ReadFingerprint(settingsPath) != expected) return Failure("조회 중 Claude 계정이 변경됐습니다.");
                var snapshot = Quotas.ClaudeDirect(payload, Storage.Now, expected, ultra);
                return snapshot == null ? Failure("Claude 서버에서 한도 값이 오지 않았습니다.") :
                    new QuotaResult { Snapshot = snapshot };
            }
            catch (OperationCanceledException) { return new QuotaResult(); }
            catch (IOException) { return Failure("Claude 로그인 파일을 확인해 주세요."); }
            catch (UnauthorizedAccessException) { return Failure("Claude 로그인 파일에 접근할 수 없습니다."); }
            catch (Win32Exception) { return Failure("Windows의 HTTPS 조회 프로세스를 시작할 수 없습니다."); }
            catch (ArgumentException) { return Failure("Claude 한도 응답 또는 프로필을 확인해 주세요."); }
            catch (InvalidOperationException) { return Failure("Claude 한도 응답을 확인해 주세요."); }
        }

        internal static string ReadFingerprint(string path)
        {
            return ClaudeProfile.AccountFingerprint(ReadJsonFile(path));
        }

        private static object ReadJsonFile(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(file, Storage.Utf8))
                return Json.Serializer().DeserializeObject(reader.ReadToEnd());
        }

        private static long RetryTime(string header)
        {
            long seconds;
            DateTimeOffset reset;
            if (long.TryParse(header, NumberStyles.None, CultureInfo.InvariantCulture, out seconds))
                return Storage.Now + Math.Min(86400, Math.Max(1, seconds));
            if (DateTimeOffset.TryParse(header, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out reset))
                return Math.Min(Storage.Now + 86400, Math.Max(Storage.Now + 1, reset.ToUnixTimeSeconds()));
            return Storage.Now + 300;
        }

        private static QuotaResult Failure(string message)
        {
            return new QuotaResult { Status = message };
        }
    }

    internal sealed class AntigravityLive
    {
        private string checkedPath, checkedHash;
        private long checkedSize;
        private DateTime checkedCreated, checkedWrite;

        internal QuotaResult Query(LiveBindings bindings, CancellationToken stop)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(25));
                try
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    var executable = Locate(bindings);
                    if (executable == null) return Failure("Antigravity CLI를 설치해 주세요.");
                    deadline.Token.ThrowIfCancellationRequested();
                    Directory.CreateDirectory(Storage.DirectoryPath);
                    var snapshot = ReadUsage(executable, "usage --json", deadline.Token);
                    if (snapshot == null && string.Equals(executable, bindings.AgyExecutable, StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(bindings.AgySha256) && Matches(new FileInfo(executable), bindings.AgySha256))
                        snapshot = ReadUsage(executable, "-p /usage --output-format json", deadline.Token);
                    return snapshot == null ? Failure("Antigravity 한도 응답을 받지 못했습니다. 로그인 상태를 확인해 주세요.") :
                        new QuotaResult { Snapshot = snapshot };
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is Win32Exception || ex is InvalidOperationException ||
                        ex is ArgumentException || ex is OperationCanceledException || ex is UnauthorizedAccessException)) throw;
                    if (stop.IsCancellationRequested) return new QuotaResult();
                    return Failure(deadline.IsCancellationRequested ? "Antigravity 응답 시간 초과" :
                        "Antigravity 한도를 읽지 못했습니다. CLI 로그인 상태를 확인해 주세요.");
                }
            }
        }

        internal static string Locate(LiveBindings bindings)
        {
            if (!string.IsNullOrWhiteSpace(bindings.AgyExecutable) && Path.IsPathRooted(bindings.AgyExecutable) &&
                File.Exists(bindings.AgyExecutable)) return bindings.AgyExecutable;
            return ServiceAccounts.FindExecutable("agy.exe", Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe"));
        }

        private static Snapshot ReadUsage(string executable, string args, CancellationToken token)
        {
            // agy's background updater launches `agy --version` in a new console, which Windows Terminal
            // tries to host and then reports as an error when the job ends; skip it for these quiet reads.
            using (var process = new OwnedProcess(executable, args, Storage.DirectoryPath,
                "AGY_CLI_DISABLE_AUTO_UPDATE", "true"))
            using (token.Register(process.Stop))
            {
                process.Input.Close();
                var text = process.Output.ReadToEnd();
                token.ThrowIfCancellationRequested();
                var first = text.IndexOf('{');
                if (first < 0) return null;
                try
                {
                    var payload = Json.Serializer().DeserializeObject(text.Substring(first));
                    return Quotas.GeminiDirect(payload, Storage.Now);
                }
                catch (ArgumentException) { return null; }
                catch (InvalidOperationException) { return null; }
            }
        }

        private bool Matches(FileInfo file, string expected)
        {
            if (!string.Equals(checkedPath, file.FullName, StringComparison.OrdinalIgnoreCase) ||
                checkedSize != file.Length || checkedCreated != file.CreationTimeUtc || checkedWrite != file.LastWriteTimeUtc)
            {
                using (var input = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var sha = SHA256.Create())
                    checkedHash = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                checkedPath = file.FullName;
                checkedSize = file.Length;
                checkedCreated = file.CreationTimeUtc;
                checkedWrite = file.LastWriteTimeUtc;
            }
            return string.Equals(checkedHash, expected, StringComparison.OrdinalIgnoreCase);
        }

        private static QuotaResult Failure(string message)
        {
            return new QuotaResult { Status = message };
        }
    }
}
