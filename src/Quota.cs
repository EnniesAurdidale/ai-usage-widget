using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace UsageWidget
{
    public sealed class QuotaWindow
    {
        public double? Percent { get; set; }
        public double? Amount { get; set; }
        public long? Reset { get; set; }
        public bool Approximate { get; set; }
    }

    public sealed class QuotaRow
    {
        public string Label { get; set; }
        public QuotaWindow FiveHours { get; set; }
        public QuotaWindow Week { get; set; }
        public QuotaWindow Other { get; set; }
    }

    public sealed class Snapshot
    {
        public long Checked { get; set; }
        public string Source { get; set; }
        public string Account { get; set; }
        public string Observation { get; set; }
        public List<QuotaRow> Rows { get; set; }
    }

    internal sealed class QuotaResult
    {
        internal Snapshot Snapshot;
        internal string Status;
    }

    internal static class Json
    {
        internal static JavaScriptSerializer Serializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024, RecursionLimit = 50 };
        }

        internal static Dictionary<string, object> Object(object value)
        {
            return value as Dictionary<string, object>;
        }

        internal static object Get(object value, string key)
        {
            object field;
            var map = Object(value);
            return map != null && map.TryGetValue(key, out field) ? field : null;
        }

        internal static object[] Items(object value)
        {
            return value as object[] ?? new object[0];
        }

        internal static double? Number(object value)
        {
            double parsed;
            if (value == null || value is bool ||
                !double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ||
                double.IsInfinity(parsed) || double.IsNaN(parsed))
                return null;
            return parsed;
        }

        internal static long? Time(object value)
        {
            var number = Number(value);
            DateTimeOffset timestamp;
            if (number.HasValue && number.Value >= 0 && number.Value <= 253402300799L)
                return (long)number.Value;
            if (DateTimeOffset.TryParse(value as string, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out timestamp))
                return timestamp.ToUnixTimeSeconds();
            return null;
        }
    }

    internal static class Quotas
    {
        internal const string AntigravitySharedLabel = "AGY Claude·GPT";
        internal static readonly string[] AntigravitySharedGroupNames =
            { "Claude and GPT models", "Claude & GPT models", "Claude 및 GPT 모델" };

        internal static Snapshot Codex(object result, long time, bool live)
        {
            var preferred = Json.Get(Json.Get(result, "rateLimitsByLimitId"), "codex");
            var limits = live ? preferred ?? Json.Get(result, "rateLimits") : result;
            var row = new QuotaRow { Label = "Codex" };
            foreach (var name in new[] { "primary", "secondary" })
            {
                var item = Json.Get(limits, name);
                var duration = Json.Number(Json.Get(item, live ? "windowDurationMins" : "window_minutes"));
                var window = FromUsed(item, live ? "usedPercent" : "used_percent",
                    live ? "resetsAt" : "resets_at");
                if (duration == 300) row.FiveHours = window;
                else if (duration == 10080) row.Week = window;
            }
            return SnapshotFor(live ? "live" : "history", time, new[] { row });
        }

        internal static Snapshot Claude(object payload, long time)
        {
            var limits = Json.Get(payload, "rate_limits");
            return SnapshotFor("status", time, new[] { new QuotaRow
            {
                Label = "Claude CLI",
                FiveHours = FromUsed(Json.Get(limits, "five_hour"), "used_percentage", "resets_at", true),
                Week = FromUsed(Json.Get(limits, "seven_day"), "used_percentage", "resets_at", true)
            } });
        }

        internal static Snapshot ClaudeUsageCache(object config)
        {
            var cached = Json.Get(config, "cachedUsageUtilization");
            var account = Json.Get(Json.Get(config, "oauthAccount"), "accountUuid") as string;
            var cachedAccount = Json.Get(cached, "accountUuid") as string;
            if (string.IsNullOrEmpty(account) || !string.Equals(account, cachedAccount, StringComparison.Ordinal))
                return null;
            var timestamp = Json.Number(Json.Get(cached, "fetchedAtMs"));
            if (!timestamp.HasValue || timestamp.Value <= 0 || timestamp.Value / 1000 > Storage.Now + 300)
                return null;
            var limits = Json.Get(cached, "utilization");
            return SnapshotFor("claude-usage", (long)(timestamp.Value / 1000), new[] { new QuotaRow
            {
                Label = "Claude CLI",
                FiveHours = FromUsed(Json.Get(limits, "five_hour"), "utilization", "resets_at", true),
                Week = FromUsed(Json.Get(limits, "seven_day"), "utilization", "resets_at", true)
            } });
        }

        internal static Snapshot ClaudeDirect(object payload, long time, string account, bool ultra)
        {
            var snapshot = SnapshotFor("claude-direct", time, new[] { new QuotaRow
            {
                Label = ultra ? "Claude Ultra" : "Claude CLI · Pro",
                FiveHours = FromUsed(Json.Get(payload, "five_hour"), "utilization", "resets_at", true),
                Week = FromUsed(Json.Get(payload, "seven_day"), "utilization", "resets_at", true)
            } });
            if (snapshot != null) snapshot.Account = account;
            return snapshot;
        }

        internal static Snapshot GeminiDirect(object payload, long time)
        {
            var usage = Json.Get(payload, "usage");
            if (!string.Equals(Json.Get(payload, "status") as string, "SUCCESS", StringComparison.OrdinalIgnoreCase) ||
                Json.Number(Json.Get(payload, "num_turns")) != 0 ||
                Json.Number(Json.Get(usage, "input_tokens")) != 0 ||
                Json.Number(Json.Get(usage, "output_tokens")) != 0 ||
                Json.Number(Json.Get(usage, "cache_read_input_tokens")).GetValueOrDefault() != 0 ||
                Json.Number(Json.Get(usage, "cache_creation_input_tokens")).GetValueOrDefault() != 0)
                return null;

            var rows = new List<QuotaRow>();
            var groups = Json.Items(Json.Get(Json.Get(Json.Get(payload, "command"), "data"), "groups"));
            foreach (var group in groups)
            {
                var name = Json.Get(group, "name") as string ?? "";
                var shared = AntigravitySharedGroupNames.Contains(name, StringComparer.OrdinalIgnoreCase);
                if (!shared && !GeminiGroup.IsMatch(name)) continue;
                var row = new QuotaRow
                {
                    Label = shared ? AntigravitySharedLabel :
                        string.Equals(name, "Gemini Models", StringComparison.OrdinalIgnoreCase) ? "Gemini CLI" : name
                };
                foreach (var item in Json.Items(Json.Get(group, "buckets")))
                {
                    var ratio = Json.Number(Json.Get(item, "remaining_fraction"));
                    if (!ratio.HasValue || ratio < 0 || ratio > 1 ||
                        object.Equals(Json.Get(item, "disabled"), true)) continue;
                    var reset = Json.Time(Json.Get(item, "reset_time"));
                    var window = new QuotaWindow { Percent = ratio.Value * 100, Reset = reset > 0 ? reset : null };
                    var period = (Json.Get(item, "window") as string ?? "").ToLowerInvariant();
                    var id = (Json.Get(item, "id") as string ?? "").ToLowerInvariant();
                    if (Weekly.IsMatch(period) || period.Length == 0 && Weekly.IsMatch(id))
                        row.Week = MoreLimited(row.Week, window, time);
                    else if (FiveHours.IsMatch(period) || period.Length == 0 && FiveHours.IsMatch(id))
                        row.FiveHours = MoreLimited(row.FiveHours, window, time);
                }
                rows.Add(row);
            }
            return SnapshotFor("agy-direct", time, rows);
        }

        internal static Snapshot Gemini(object payload, long time)
        {
            var quotas = Json.Object(Json.Get(payload, "quota"));
            if (quotas == null) return null;
            var rows = new Dictionary<string, QuotaRow>();
            foreach (var bucket in quotas.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var id = bucket.Key.ToLowerInvariant();
                if (!id.StartsWith("gemini", StringComparison.Ordinal) ||
                    !SafeGeminiId.IsMatch(id) || object.Equals(Json.Get(bucket.Value, "disabled"), true))
                    continue;
                var fraction = Json.Number(Json.Get(bucket.Value, "remaining_fraction"));
                var amount = Json.Number(Json.Get(bucket.Value, "remaining_amount"));
                var reset = Json.Time(Json.Get(bucket.Value, "reset_time"));
                var seconds = Json.Number(Json.Get(bucket.Value, "reset_in_seconds"));
                if (!reset.HasValue && seconds.HasValue && seconds.Value >= 0 && seconds.Value <= 31536000)
                    reset = time + (long)seconds.Value;
                if ((!fraction.HasValue && !amount.HasValue) || !reset.HasValue) continue;
                var window = new QuotaWindow
                {
                    Percent = fraction.HasValue ? (double?)Clamp(fraction.Value * 100) : null,
                    Amount = !fraction.HasValue ? amount : null,
                    Reset = reset
                };
                var words = Regex.Split(id, "[._-]+");
                var group = words.Contains("flash") ? "Gemini Flash" :
                    words.Contains("pro") ? "Gemini Pro" : "Gemini";
                var duration = Json.Number(Json.Get(bucket.Value, "window_duration_mins"));
                var week = duration == 10080 || Weekly.IsMatch(id);
                var five = duration == 300 || FiveHours.IsMatch(id);
                QuotaRow row;
                if (!rows.TryGetValue(group, out row))
                    rows.Add(group, row = new QuotaRow { Label = group });
                if (week) row.Week = MoreLimited(row.Week, window, time);
                else if (five) row.FiveHours = MoreLimited(row.FiveHours, window, time);
                else row.Other = MoreLimited(row.Other, window, time);
            }
            return SnapshotFor("status", time, new[] { "Gemini Pro", "Gemini Flash", "Gemini" }
                .Where(rows.ContainsKey).Select(key => rows[key]));
        }

        private static readonly Regex SafeGeminiId = new Regex(
            @"^gemini(?:$|[._-][a-z0-9._-]{1,80}$)", RegexOptions.CultureInvariant);
        private static readonly Regex GeminiGroup = new Regex(
            @"^Gemini(?: [a-z0-9 .-]{1,28})?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Weekly = new Regex(
            @"(?:^|[._-])(?:weekly|week|7d|(?:7|seven)[._-]?days?)(?:$|[._-])", RegexOptions.CultureInvariant);
        private static readonly Regex FiveHours = new Regex(
            @"(?:^|[._-])(?:5h|(?:5|five)[._-]?(?:hours?|hrs?))(?:$|[._-])", RegexOptions.CultureInvariant);

        private static QuotaWindow MoreLimited(QuotaWindow first, QuotaWindow second, long checkedAt)
        {
            if (first == null) return second;
            var firstExpired = first.Reset <= checkedAt;
            var secondExpired = second.Reset <= checkedAt;
            if (firstExpired != secondExpired) return firstExpired ? second : first;
            if (firstExpired) return first.Reset >= second.Reset ? first : second;
            if (first.Percent.HasValue && second.Percent.HasValue)
                return first.Percent.Value <= second.Percent.Value ? first : second;
            if (first.Percent.HasValue || second.Percent.HasValue)
                return first.Percent.HasValue ? first : second;
            return first.Amount.GetValueOrDefault() <= second.Amount.GetValueOrDefault() ? first : second;
        }

        private static QuotaWindow FromUsed(object value, string usedName, string resetName, bool optionalReset = false)
        {
            var used = Json.Number(Json.Get(value, usedName));
            var reset = Json.Time(Json.Get(value, resetName));
            if (!used.HasValue || (!optionalReset && !(reset > 0))) return null;
            return new QuotaWindow { Percent = Clamp(100 - used.Value), Reset = reset > 0 ? reset : null };
        }

        private static double Clamp(double p)
        {
            return Math.Max(0, Math.Min(100, p));
        }

        private static Snapshot SnapshotFor(string source, long timestamp, IEnumerable<QuotaRow> rows)
        {
            var found = rows.Where(row => row.FiveHours != null || row.Week != null || row.Other != null).ToList();
            return found.Count == 0 ? null : new Snapshot { Checked = timestamp, Source = source, Rows = found };
        }
    }

    internal static class Storage
    {
        internal const string InstanceName = @"Local\UsageWidget.Personal.v1";
        internal static readonly string DirectoryPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PersonalUsageWidget");
        internal static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        internal static long Now { get { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); } }

        internal static string SnapshotPath(string provider)
        {
            return Path.Combine(DirectoryPath, provider + ".json");
        }

        internal static Snapshot Load(string provider)
        {
            try
            {
                var result = Json.Serializer().Deserialize<Snapshot>(File.ReadAllText(SnapshotPath(provider), Utf8));
                return result != null && result.Checked >= 0 && result.Checked <= 253402300799L &&
                    result.Rows != null && result.Rows.Count > 0 ? result : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        internal static void Save(string provider, Snapshot snapshot, bool skipUnchanged)
        {
            if (snapshot == null) return;
            using (var mutex = new Mutex(false, InstanceName + "." + provider))
            {
                bool acquired;
                try { acquired = mutex.WaitOne(800); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) return;
                try
                {
                    var old = Load(provider);
                    var serializer = Json.Serializer();
                    var sameAccount = old != null && old.Account == snapshot.Account;
                    if (sameAccount && old.Checked > snapshot.Checked) return;
                    if (skipUnchanged && sameAccount && snapshot.Observation != null &&
                        old.Observation == snapshot.Observation) return;
                    if (skipUnchanged && sameAccount &&
                        serializer.Serialize(old.Rows) == serializer.Serialize(snapshot.Rows)) return;
                    Write(SnapshotPath(provider), serializer.Serialize(snapshot));
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        internal static void Write(string path, string data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, data, Utf8);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { File.Delete(temporary); }
        }
    }
}
