using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

namespace UsageWidget
{
    public sealed class CustomSubscription
    {
        internal const string Manual = "manual";
        internal const string FileJson = "file";
        internal const string HttpsJson = "https";
        internal const string WebPage = "web-page";
        private const int MaximumJsonBytes = 1024 * 1024;

        public string Id { get; set; }
        public string Name { get; set; }
        public string Source { get; set; }
        public string Location { get; set; }
        public string ProtectedToken { get; set; }
        public int PercentFormat { get; set; }
        public CustomQuota First { get; set; }
        public CustomQuota Second { get; set; }
        public Snapshot LastSnapshot { get; set; }

        internal bool ServiceAccount { get { return ServiceAccounts.IsSeparateAccount(Source); } }
        internal bool WebAccount { get { return Source == WebPage; } }
        internal bool Automatic { get { return ServiceAccount || WebAccount || Source == FileJson || Source == HttpsJson; } }

        private static string SettingsPath
        {
            get { return Path.Combine(Storage.DirectoryPath, "custom-subscriptions.json"); }
        }

        internal static List<CustomSubscription> Load()
        {
            try
            {
                var entries = Json.Serializer().Deserialize<List<CustomSubscription>>(
                    File.ReadAllText(SettingsPath, Storage.Utf8));
                var ids = new HashSet<string>(StringComparer.Ordinal);
                return entries == null ? new List<CustomSubscription>() : entries.Where(entry =>
                {
                    Guid id;
                    return entry != null && Guid.TryParseExact(entry.Id, "N", out id) && ids.Add(entry.Id) &&
                        !string.IsNullOrWhiteSpace(entry.Name) && entry.First != null && entry.Second != null &&
                        (entry.Automatic || entry.Source == Manual);
                }).ToList();
            }
            catch (FileNotFoundException) { return new List<CustomSubscription>(); }
            catch (DirectoryNotFoundException) { return new List<CustomSubscription>(); }
        }

        internal static void Save(List<CustomSubscription> entries)
        {
            Storage.Write(SettingsPath, Json.Serializer().Serialize(entries));
        }

        internal bool SameAutomaticSource(CustomSubscription old)
        {
            return old != null && Automatic && Source == old.Source && Location == old.Location &&
                ProtectedToken == old.ProtectedToken && PercentFormat == old.PercentFormat &&
                First.HasSameFields(old.First) && Second.HasSameFields(old.Second);
        }

        internal static bool UsageAddress(string input, out Uri address)
        {
            return Uri.TryCreate(input, UriKind.Absolute, out address) && address.Scheme == Uri.UriSchemeHttps &&
                address.Host.Length > 0 && address.UserInfo.Length == 0 && address.Fragment.Length == 0;
        }

        internal static string ProtectToken(string value)
        {
            return string.IsNullOrEmpty(value) ? null : Convert.ToBase64String(ProtectedData.Protect(
                Storage.Utf8.GetBytes(value), null, DataProtectionScope.CurrentUser));
        }

        internal string ReadToken()
        {
            return string.IsNullOrEmpty(ProtectedToken) ? "" : Storage.Utf8.GetString(ProtectedData.Unprotect(
                Convert.FromBase64String(ProtectedToken), null, DataProtectionScope.CurrentUser));
        }

        internal Snapshot CreateSnapshot(QuotaWindow first, QuotaWindow second, long time)
        {
            if (first == null && second == null) return null;
            return new Snapshot
            {
                Source = Source == Manual ? "custom-manual" : WebAccount ? "web-dashboard" : "custom-json",
                Checked = time,
                Rows = new List<QuotaRow> { new QuotaRow { Label = Name, FiveHours = first, Week = second } }
            };
        }

        internal QuotaResult Query(CancellationToken stop)
        {
            try
            {
                stop.ThrowIfCancellationRequested();
                if (ServiceAccount) return ServiceAccounts.Query(this, stop);
                string text;
                if (Source == FileJson)
                {
                    using (var input = new FileStream(Location, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete))
                        text = ReadJson(input, stop);
                }
                else
                {
                    Uri address;
                    if (!UsageAddress(Location, out address)) return Failure("HTTPS 조회 주소를 확인해 주세요.");
                    text = DownloadJson(address, stop);
                }
                var payload = Json.Serializer().DeserializeObject(text);
                var snapshot = CreateSnapshot(First.Read(payload, PercentFormat), Second.Read(payload, PercentFormat), Storage.Now);
                return snapshot == null ? Failure("JSON에서 설정한 잔여율을 찾지 못했습니다.") :
                    new QuotaResult { Snapshot = snapshot };
            }
            catch (OperationCanceledException)
            {
                return stop.IsCancellationRequested ? new QuotaResult() : Failure("사용량 서버 응답 시간 초과");
            }
            catch (WebException ex)
            {
                if (stop.IsCancellationRequested) return new QuotaResult();
                using (var response = ex.Response as HttpWebResponse)
                    return Failure(response == null ? "HTTPS 사용량을 읽지 못했습니다." :
                        "사용량 서버 응답 " + (int)response.StatusCode);
            }
            catch (CryptographicException) { return Failure("저장된 토큰을 읽지 못했습니다. 토큰을 다시 입력해 주세요."); }
            catch (FormatException) { return Failure("저장된 토큰을 읽지 못했습니다. 토큰을 다시 입력해 주세요."); }
            catch (UnauthorizedAccessException) { return Failure("JSON 파일을 읽을 권한이 없습니다."); }
            catch (InvalidDataException) { return Failure("JSON 응답이 1MB를 초과했습니다."); }
            catch (IOException) { return Failure("사용량 JSON 파일을 읽지 못했습니다."); }
            catch (ArgumentException) { return Failure("JSON 내용이나 조회 설정을 확인해 주세요."); }
            catch (InvalidOperationException) { return Failure("JSON 내용이나 조회 설정을 확인해 주세요."); }
        }

        private string DownloadJson(Uri address, CancellationToken stop)
        {
            var request = (HttpWebRequest)WebRequest.Create(address);
            request.Method = "GET";
            request.Accept = "application/json";
            request.AllowAutoRedirect = false;
            request.Timeout = 8000;
            request.ReadWriteTimeout = 8000;
            var bearer = ReadToken();
            if (bearer.Length > 0) request.Headers[HttpRequestHeader.Authorization] = "Bearer " + bearer;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop))
            using (deadline.Token.Register(request.Abort))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(8));
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    if ((int)response.StatusCode < 200 || (int)response.StatusCode >= 300)
                        throw new WebException("Usage endpoint did not return success.");
                    if (response.ContentLength > MaximumJsonBytes) throw new InvalidDataException();
                    using (var input = response.GetResponseStream())
                        return ReadJson(input, deadline.Token);
                }
            }
        }

        private static string ReadJson(Stream input, CancellationToken stop)
        {
            using (var buffer = new MemoryStream())
            {
                var chunk = new byte[8192];
                int count;
                while ((count = input.Read(chunk, 0, chunk.Length)) != 0)
                {
                    stop.ThrowIfCancellationRequested();
                    if (buffer.Length + count > MaximumJsonBytes) throw new InvalidDataException();
                    buffer.Write(chunk, 0, count);
                }
                return Storage.Utf8.GetString(buffer.ToArray()).TrimStart('\uFEFF');
            }
        }

        private static QuotaResult Failure(string detail)
        {
            return new QuotaResult { Status = detail };
        }
    }

    public sealed class CustomQuota
    {
        public string Name { get; set; }
        public string PercentPath { get; set; }
        public string ResetPath { get; set; }
        public string WebValueSelector { get; set; }
        public string WebResetSelector { get; set; }
        public bool WebShowsUsed { get; set; }

        internal bool HasSameFields(CustomQuota old)
        {
            return old != null && PercentPath == old.PercentPath && ResetPath == old.ResetPath;
        }

        internal QuotaWindow Read(object payload, int format)
        {
            var value = At(payload, PercentPath);
            var text = value as string;
            var percentSign = text != null && text.TrimEnd().EndsWith("%", StringComparison.Ordinal);
            var amount = Json.Number(percentSign ? text.TrimEnd().TrimEnd('%') : value);
            if (!amount.HasValue) return null;
            var percent = amount.Value;
            if (!percentSign && (format == 1 || format == 3)) percent *= 100;
            if (percent < 0 || percent > 100) return null;
            if (format >= 2) percent = 100 - percent;
            var reset = At(payload, ResetPath);
            var numericReset = Json.Number(reset);
            if (numericReset >= 1000000000000 && numericReset <= 253402300799999)
                reset = numericReset.Value / 1000;
            return new QuotaWindow { Percent = percent, Reset = Json.Time(reset) };
        }

        private static object At(object current, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            if (path.StartsWith("$.", StringComparison.Ordinal)) path = path.Substring(2);
            foreach (var part in path.Split('.'))
            {
                var map = Json.Object(current);
                if (map != null) current = Json.Get(map, part);
                else
                {
                    var items = Json.Items(current);
                    int index;
                    if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out index) ||
                        index < 0 || index >= items.Length) return null;
                    current = items[index];
                }
                if (current == null) return null;
            }
            return current;
        }
    }
}
