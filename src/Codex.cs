using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace UsageWidget
{
    internal static class Codex
    {
        internal const string ProfileVariable = "CODEX_HOME";
        internal const string ProfileArguments = "-c cli_auth_credentials_store=file -c forced_login_method=chatgpt ";

        internal static QuotaResult Query(CancellationToken stop, string profile = null)
        {
            var result = new QuotaResult();
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(25));
                try
                {
                    stop.ThrowIfCancellationRequested();
                    var exe = Locate();
                    if (exe == null) throw new FileNotFoundException("Codex 실행 파일을 찾을 수 없습니다.");
                    Directory.CreateDirectory(Storage.DirectoryPath);
                    var command = (profile == null ? "" : ProfileArguments) + "app-server --stdio";
                    using (var server = new OwnedProcess(exe, command, Storage.DirectoryPath,
                        profile == null ? null : ProfileVariable, profile))
                    using (timeout.Token.Register(server.Stop))
                    {
                        server.Input.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"clientInfo\":{\"name\":\"personal_usage_widget\",\"version\":\"1.0.0\"}}}");
                        Reply(server, 1, timeout.Token);
                        server.Input.WriteLine("{\"jsonrpc\":\"2.0\",\"method\":\"initialized\"}");
                        server.Input.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"account/rateLimits/read\"}");
                        result.Snapshot = Quotas.Codex(Reply(server, 2, timeout.Token), Storage.Now, true);
                    }
                    if (result.Snapshot != null) return result;
                    result.Status = "계정에서 한도 값을 받지 못했습니다.";
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is Win32Exception || ex is InvalidOperationException ||
                        ex is OperationCanceledException || ex is UnauthorizedAccessException)) throw;
                    if (stop.IsCancellationRequested) return result;
                    result.Status = timeout.IsCancellationRequested ? "Codex 응답 시간 초과" : ex.Message;
                }
            }
            if (profile == null && !stop.IsCancellationRequested) result.Snapshot = RecentHistory(stop);
            return result;
        }

        private static object Reply(OwnedProcess server, int id, CancellationToken token)
        {
            var serializer = Json.Serializer();
            string line;
            while ((line = server.Output.ReadLine()) != null)
            {
                token.ThrowIfCancellationRequested();
                if (!line.StartsWith("{", StringComparison.Ordinal)) continue;
                object message;
                try { message = serializer.DeserializeObject(line); }
                catch (ArgumentException) { continue; }
                catch (InvalidOperationException) { continue; }
                if (Json.Number(Json.Get(message, "id")) != id) continue;
                var error = Json.Get(message, "error");
                if (error != null)
                {
                    var description = Json.Get(error, "message") as string ?? "";
                    if (description.IndexOf("auth", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        description.IndexOf("login", StringComparison.OrdinalIgnoreCase) >= 0)
                        throw new IOException("Codex 로그인 상태를 확인해 주세요.");
                    throw new IOException("Codex가 한도 조회를 완료하지 못했습니다.");
                }
                return Json.Get(message, "result");
            }
            token.ThrowIfCancellationRequested();
            throw new IOException("Codex가 조회 응답 전에 종료됐습니다.");
        }

        internal static string Locate()
        {
            var npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm",
                "node_modules", "@openai", "codex", "node_modules", "@openai", "codex-win32-x64",
                "vendor", "x86_64-pc-windows-msvc", "bin", "codex.exe");
            if (File.Exists(npm)) return npm;
            foreach (var location in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                var path = location.Trim().Trim('"');
                if (!Path.IsPathRooted(path) || !Directory.Exists(path)) continue;
                var candidate = Path.Combine(path, "codex.exe");
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        private static Snapshot RecentHistory(CancellationToken stop)
        {
            var codexHome = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (string.IsNullOrWhiteSpace(codexHome))
                codexHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            var sessions = Path.Combine(codexHome, "sessions");
            var serializer = Json.Serializer();
            Snapshot newest = null;
            for (var day = 0; day < 8 && !stop.IsCancellationRequested; day++)
            {
                var date = DateTime.Today.AddDays(-day);
                var dir = Path.Combine(sessions, date.ToString("yyyy", CultureInfo.InvariantCulture),
                    date.ToString("MM", CultureInfo.InvariantCulture), date.ToString("dd", CultureInfo.InvariantCulture));
                if (!Directory.Exists(dir)) continue;
                try
                {
                    foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*.jsonl").OrderByDescending(f => f.LastWriteTimeUtc).Take(5))
                    {
                        if (stop.IsCancellationRequested) break;
                        var record = ReadHistory(file.FullName, serializer);
                        if (record != null && (newest == null || record.Checked > newest.Checked)) newest = record;
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (newest != null) break;
            }
            return newest;
        }

        private static Snapshot ReadHistory(string path, System.Web.Script.Serialization.JavaScriptSerializer serializer)
        {
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    file.Seek(Math.Max(0, file.Length - 786432), SeekOrigin.Begin);
                    using (var reader = new StreamReader(file, Storage.Utf8))
                    {
                        var lines = new List<string>();
                        string line;
                        while ((line = reader.ReadLine()) != null)
                            if (line.IndexOf("\"rate_limits\"", StringComparison.Ordinal) >= 0) lines.Add(line);
                        for (var i = lines.Count - 1; i >= 0; i--)
                        {
                            object entry;
                            try { entry = serializer.DeserializeObject(lines[i]); }
                            catch (ArgumentException) { continue; }
                            catch (InvalidOperationException) { continue; }
                            var limits = Json.Get(Json.Get(entry, "payload"), "rate_limits");
                            var time = Json.Time(Json.Get(entry, "timestamp"));
                            if (!time.HasValue || limits == null) continue;
                            var snapshot = Quotas.Codex(limits, time.Value, false);
                            if (snapshot != null) return snapshot;
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }
    }
}
