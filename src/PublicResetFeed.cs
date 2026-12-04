using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;

namespace UsageWidget
{
    internal enum PublicResetStatus { Announced, AwaitingReview, Observed, Confirmed }

    internal sealed class PublicResetEvent
    {
        internal string Scope;
        internal bool Banked;
        internal PublicResetStatus Status;
        internal DateTimeOffset AnnouncedAt;
        internal DateTimeOffset? EffectiveAt, ObservedAt, ExpiresAt;
        internal Uri Original;
    }

    internal sealed class PublicResetFeed
    {
        internal const int RefreshSeconds = 600;
        internal const string AttributionLicense = "https://creativecommons.org/licenses/by/4.0/";
        private const int MaximumBytes = 2 * 1024 * 1024;

        internal static readonly PublicResetFeed[] Sources =
        {
            new PublicResetFeed("codex", "Codex", "codex-reset.com", "https://codex-reset.com/",
                "https://codex-reset.com/api/timeline", "https://x.com/thsottiaux", true, CodexEvents, CodexEvent),
            new PublicResetFeed("claude", "Claude", "Claude Resets", "https://claude-resets.com/",
                "https://claude-resets.com/api/resets", "https://x.com/ClaudeDevs", true, ClaudeEvents, ClaudeEvent),
            new PublicResetFeed("antigravity", "Antigravity", "AGY Resets", "https://agyresets.com/",
                "https://agyresets.com/api/v1/resets", "https://x.com/_mohansolo", false, AntigravityEvents, AntigravityEvent),
            new PublicResetFeed("grok", "Grok Bot", "DidReset", "https://didreset.com/",
                "https://didreset.com/api/timeline?provider=grok&limit=75", "https://x.com/bot", true, GrokEvents, GrokEvent)
        };

        internal readonly string Name, Attribution;
        internal readonly Uri Website, OfficialAccount;
        internal readonly bool HasAttributionLicense;
        private readonly string key;
        private readonly Uri address;
        private readonly Func<object, object[]> readEvents;
        private readonly Func<object, PublicResetEvent> readEvent;

        private PublicResetFeed(string key, string name, string attribution, string website, string address,
            string officialAccount, bool hasAttributionLicense, Func<object, object[]> readEvents,
            Func<object, PublicResetEvent> readEvent)
        {
            this.key = key;
            Name = name;
            Attribution = attribution;
            Website = new Uri(website);
            this.address = new Uri(address);
            OfficialAccount = new Uri(officialAccount);
            HasAttributionLicense = hasAttributionLicense;
            this.readEvents = readEvents;
            this.readEvent = readEvent;
        }

        private string CachePath
        {
            get { return Path.Combine(Storage.DirectoryPath, "public-resets-" + key + ".json"); }
        }

        internal PublicResetEvent[] LoadCache(out DateTimeOffset downloadedAt)
        {
            downloadedAt = DateTimeOffset.MinValue;
            try
            {
                using (var file = File.OpenRead(CachePath))
                {
                    if (file.Length > MaximumBytes) return null;
                    var events = Parse(ReadJson(file, CancellationToken.None));
                    if (events != null) downloadedAt = File.GetLastWriteTimeUtc(CachePath);
                    return events;
                }
            }
            catch (InvalidDataException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        internal PublicResetEvent[] Download(CancellationToken stop, bool keepNonEmptyHistory, out int retrySeconds)
        {
            retrySeconds = RefreshSeconds;
            if (stop.IsCancellationRequested) return null;
            var request = (HttpWebRequest)WebRequest.Create(address);
            request.Accept = "application/json";
            request.UserAgent = "AI-Usage-Widget";
            request.AllowAutoRedirect = false;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.Timeout = 8000;
            request.ReadWriteTimeout = 8000;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop))
            using (deadline.Token.Register(request.Abort))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                try
                {
                    string json;
                    using (var response = (HttpWebResponse)request.GetResponse())
                    using (var stream = response.GetResponseStream())
                    {
                        if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > MaximumBytes) return null;
                        json = ReadJson(stream, deadline.Token);
                    }
                    var events = Parse(json);
                    if (events == null || keepNonEmptyHistory && events.Length == 0 || stop.IsCancellationRequested)
                        return null;
                    try { Storage.Write(CachePath, json); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    return events;
                }
                catch (WebException error)
                {
                    using (var response = error.Response as HttpWebResponse)
                        if (response != null)
                            retrySeconds = RetrySeconds(response.Headers["Retry-After"], DateTimeOffset.UtcNow);
                    return null;
                }
                catch (InvalidDataException) { return null; }
                catch (IOException) { return null; }
                catch (OperationCanceledException) { return null; }
            }
        }

        private static int RetrySeconds(string header, DateTimeOffset now)
        {
            int seconds;
            DateTimeOffset date;
            var delay = int.TryParse(header, NumberStyles.None, CultureInfo.InvariantCulture, out seconds) ? seconds :
                DateTimeOffset.TryParse(header, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out date) ?
                    (date - now).TotalSeconds : 0;
            return (int)Math.Min(int.MaxValue, Math.Max(RefreshSeconds, Math.Ceiling(delay)));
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
                    if (buffer.Length + count > MaximumBytes) throw new InvalidDataException();
                    buffer.Write(chunk, 0, count);
                }
                return Storage.Utf8.GetString(buffer.ToArray()).TrimStart('\uFEFF');
            }
        }

        internal PublicResetEvent[] Parse(string json)
        {
            try
            {
                var items = readEvents(Json.Serializer().DeserializeObject(json));
                if (items == null) return null;
                var events = items.Select(readEvent).Where(item => item != null).OrderByDescending(item => item.AnnouncedAt)
                    .GroupBy(item => new { item.Original, item.Banked }).Select(group => group.First()).ToArray();
                return events.Length == 0 && items.Length != 0 ? null : events;
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        private static object[] CodexEvents(object data) { return Json.Get(data, "events") as object[]; }
        private static object[] ClaudeEvents(object data) { return Json.Get(Json.Get(Json.Get(data, "providers"), "claude"), "events") as object[]; }
        private static object[] AntigravityEvents(object data) { return Json.Get(data, "data") as object[]; }
        private static object[] GrokEvents(object data)
        {
            return Equals(Json.Get(data, "provider"), "grok") ? Json.Get(data, "events") as object[] : null;
        }

        private static PublicResetEvent CodexEvent(object item)
        {
            var group = Json.Get(item, "group") as string;
            var banked = group == "credits" && Equals(Json.Get(item, "banked_grant"), true);
            if ((!banked && group != "reset") || Equals(Json.Get(item, "preview"), true)) return null;
            var entry = CreateEvent(item, "announced_at", Json.Get(item, "url"), banked);
            if (entry == null) return null;
            entry.Scope = Plan(Json.Get(item, "scope") as string);
            entry.EffectiveAt = Timestamp(Json.Get(item, "effective_at"));
            if (banked)
            {
                if (Equals(Json.Get(item, "banked_state"), "available")) entry.Status = PublicResetStatus.Confirmed;
            }
            else if (Equals(Json.Get(item, "observation_result"), "reset_observed"))
            {
                entry.Status = PublicResetStatus.Observed;
                entry.ObservedAt = Timestamp(Json.Get(item, "observed_at"));
            }
            else if (Equals(Json.Get(item, "reset_verification_status"), "confirmed"))
                entry.Status = PublicResetStatus.Confirmed;
            return entry;
        }

        private static PublicResetEvent ClaudeEvent(object item)
        {
            if (!Equals(Json.Get(item, "kind"), "reset")) return null;
            var entry = CreateEvent(item, "date", Json.Get(item, "url"), Equals(Json.Get(item, "resetType"), "banked"));
            if (entry == null) return null;
            entry.Scope = Plan(Json.Get(item, "scope") as string);
            if (entry.Banked) entry.ExpiresAt = Timestamp(Json.Get(item, "usableUntil"));
            if (!Equals(Json.Get(item, "verification"), "curated")) entry.Status = PublicResetStatus.AwaitingReview;
            return entry;
        }

        private static PublicResetEvent AntigravityEvent(object item)
        {
            var entry = CreateEvent(item, "announced_at", Json.Get(Json.Get(item, "source"), "url"), false);
            if (entry == null) return null;
            var plans = string.Join(" · ", Json.Items(Json.Get(item, "plans")).OfType<string>().Select(Plan));
            var models = string.Join(" · ", Json.Items(Json.Get(item, "models")).OfType<string>()
                .Where(value => value != "unspecified").Select(Model));
            entry.Scope = (plans.Length == 0 ? Plan(null) : plans) + (models.Length == 0 ? "" : " · " + models);
            return entry;
        }

        private static PublicResetEvent GrokEvent(object item)
        {
            if (!Equals(Json.Get(item, "provider"), "grok")) return null;
            var kind = Json.Get(item, "kind") as string;
            if (kind != "banked" && kind != "reset") return null;
            var entry = CreateEvent(item, "announcedAt", Json.Get(item, "sourceUrl"), kind == "banked");
            if (entry == null) return null;
            entry.Scope = Plan(Json.Get(item, "scope") as string);
            entry.EffectiveAt = Timestamp(Json.Get(item, "effectiveAt"));
            if (!Equals(Json.Get(item, "verified"), true)) entry.Status = PublicResetStatus.AwaitingReview;
            return entry;
        }

        private static PublicResetEvent CreateEvent(object item, string dateField, object link, bool banked)
        {
            var announced = Timestamp(Json.Get(item, dateField));
            var original = PostUrl(link as string);
            return !announced.HasValue || original == null ? null : new PublicResetEvent
            {
                AnnouncedAt = announced.Value, Original = original, Banked = banked
            };
        }

        private static DateTimeOffset? Timestamp(object value)
        {
            var unix = Json.Time(value);
            return unix >= 0 ? (DateTimeOffset?)DateTimeOffset.FromUnixTimeSeconds(unix.Value) : null;
        }

        private static Uri PostUrl(string value)
        {
            Uri address;
            if (!Uri.TryCreate(value, UriKind.Absolute, out address) || address.Scheme != Uri.UriSchemeHttps ||
                address.UserInfo.Length != 0 || !address.IsDefaultPort ||
                address.Host != "x.com" && address.Host != "twitter.com") return null;
            var parts = address.AbsolutePath.Split('/');
            long postId;
            return parts.Length == 4 && parts[2] == "status" &&
                long.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out postId) && postId > 0 ?
                new Uri("https://" + address.Host + address.AbsolutePath) : null;
        }

        private static string Plan(string value)
        {
            if (value != null && value.StartsWith("plan:", StringComparison.OrdinalIgnoreCase)) value = value.Substring(5);
            switch ((value ?? "").Trim().ToLowerInvariant())
            {
                case "all":
                case "global": return "전체 사용자";
                case "paid":
                case "paid plans": return "유료 사용자";
                case "affected":
                case "affected users": return "영향을 받은 사용자";
                case "unknown":
                case "unspecified":
                case "": return "대상 미표기";
                default: return value.Trim();
            }
        }

        private static string Model(string value)
        {
            switch (value.ToLowerInvariant())
            {
                case "all": return "전체 모델";
                case "gemini": return "Gemini";
                case "argon": return "Argon";
                default: return value;
            }
        }
    }
}
