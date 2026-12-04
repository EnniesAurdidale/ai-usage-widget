using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace UsageWidget
{
    public sealed class PanelResult
    {
        public Snapshot ClaudeUltra { get; set; }
        public Snapshot GeminiDesktop { get; set; }
        public Snapshot AntigravityShared { get; set; }
    }

    internal static class OpenPanels
    {
        private static readonly string[] ClaudePlans = { "플랜 사용량 한도 Ultra", "플랜 사용량 한도 Claude Ultra",
            "Plan usage limits Ultra", "Plan usage limits Claude Ultra" };
        private static readonly string[] ClaudeSession = { "현재 세션", "현재 사용 세션", "Current session", "5-hour limit", "5시간 한도" };
        private static readonly string[] ClaudeWeek = { "모든 모델", "All models", "Current week (all models)" };
        private static readonly string[] GeminiModelGroup = { "Gemini Models", "Gemini models", "Gemini 모델" };
        private static readonly string[] GeminiSession = { "5h limit", "Five Hour Limit Remaining", "5시간 한도" };
        private static readonly string[] GeminiWeek = { "Weekly limit", "Weekly Limit Remaining", "주간 한도" };
        private static readonly string[] AddressBars = { "Address and search bar", "주소 및 검색 표시줄", "Search with Google or enter address",
            "Search or enter address", "주소 표시줄" };
        private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
        private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
        private static readonly string[] KoreanDays = { "일","월","화","수","목","금","토" };
        private static readonly string[] EnglishDays = { "Sun","Mon","Tue","Wed","Thu","Fri","Sat" };
        private static readonly Regex Percent = new Regex(@"(?<!\d)(\d{1,3}(?:[.,]\d+)?)\s*(?:%|$)",
            RegexOptions.CultureInvariant);
        private static readonly Regex Duration = new Regex(@"(\d{1,3})\s*(days?|d|hours?|hrs?|h|minutes?|mins?|m|seconds?|secs?|s|시간|일|분|초)(?=\W|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static PanelResult Query(CancellationToken stop, bool waitForDesktop = false)
        {
            try
            {
                stop.ThrowIfCancellationRequested();
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(waitForDesktop ? 24 : 8));
                    var command = waitForDesktop ? "--read-open-panels --wait-for-antigravity" : "--read-open-panels";
                    using (var child = new OwnedProcess(Application.ExecutablePath, command,
                        Path.GetDirectoryName(Application.ExecutablePath)))
                    using (deadline.Token.Register(child.Stop))
                    {
                        var line = child.Output.ReadLine();
                        return !string.IsNullOrWhiteSpace(line) ?
                            Json.Serializer().Deserialize<PanelResult>(line) : null;
                    }
                }
            }
            catch (OperationCanceledException) { return null; }
            catch (IOException) { return null; }
            catch (Win32Exception) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        internal static int ReadWorker(bool waitForDesktop)
        {
            var result = new PanelResult();
            var timer = Stopwatch.StartNew();
            do
            {
                ReadOpenWindows(result);
                if (!waitForDesktop || result.GeminiDesktop != null || result.AntigravityShared != null ||
                    timer.Elapsed.TotalSeconds >= 18) break;
                Thread.Sleep(650);
            } while (true);
            using (var output = new StreamWriter(Console.OpenStandardOutput(), Storage.Utf8))
                output.WriteLine(Json.Serializer().Serialize(result));
            return 0;
        }

        private static void ReadOpenWindows(PanelResult result)
        {
            var now = DateTimeOffset.Now;
            foreach (var window in Windows())
            {
                try
                {
                    var root = AutomationElement.FromHandle(window.Handle);
                    if (root == null) continue;
                    if (window.App == "antigravity")
                    {
                        if (result.GeminiDesktop == null)
                            result.GeminiDesktop = ReadAntigravityGroup(root, GeminiModelGroup, "Gemini 데스크톱", now);
                        if (result.AntigravityShared == null)
                            result.AntigravityShared = ReadAntigravityGroup(root, Quotas.AntigravitySharedGroupNames,
                                Quotas.AntigravitySharedLabel, now);
                    }
                    else if (result.ClaudeUltra == null &&
                        (window.App == "claude" || (window.App == "browser" && IsClaudeUsagePage(root))))
                    {
                        var heading = root.FindFirst(TreeScope.Descendants, Named(ClaudePlans));
                        var scope = heading == null ? null : TreeWalker.ControlViewWalker.GetParent(heading);
                        for (var i = 0; scope != null && i < 4 && result.ClaudeUltra == null; i++)
                        {
                            result.ClaudeUltra = ClaudeRows(ControlNames(scope, 170), now);
                            scope = TreeWalker.ControlViewWalker.GetParent(scope);
                        }
                    }
                }
                catch (ElementNotAvailableException) { }
                catch (COMException) { }
                catch (InvalidOperationException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static Snapshot ReadAntigravityGroup(AutomationElement root, string[] names, string label, DateTimeOffset now)
        {
            var group = root.FindFirst(TreeScope.Descendants, Named(names));
            if (group != null && group.Current.ControlType == ControlType.Text)
                group = TreeWalker.ControlViewWalker.GetParent(group);
            return group == null ? null : AntigravityRows(ControlNames(group, 85), label, now);
        }

        private static bool IsClaudeUsagePage(AutomationElement root)
        {
            var address = root.FindFirst(TreeScope.Descendants, new AndCondition(
                Named(AddressBars), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)));
            object pattern;
            if (address == null || !address.TryGetCurrentPattern(ValuePattern.Pattern, out pattern)) return false;
            var url = ((ValuePattern)pattern).Current.Value ?? "";
            if (url.StartsWith("claude.ai/", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
            Uri page;
            return Uri.TryCreate(url, UriKind.Absolute, out page) && page.Scheme == "https" &&
                page.Host == "claude.ai" && page.AbsolutePath.TrimEnd('/') == "/settings/usage";
        }

        private static Condition Named(string[] names)
        {
            var choices = names.Select(s => (Condition)new PropertyCondition(AutomationElement.NameProperty, s,
                PropertyConditionFlags.IgnoreCase)).ToArray();
            return choices.Length == 1 ? choices[0] : new OrCondition(choices);
        }

        private static List<string> ControlNames(AutomationElement parent, int max)
        {
            var result = new List<string>();
            if (parent == null) return result;
            var types = new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ProgressBar));
            foreach (AutomationElement element in parent.FindAll(TreeScope.Descendants, types))
            {
                if (result.Count == max) break;
                var name = (element.Current.Name ?? "").Trim();
                if (name.Length == 0 || name.Length > 120 || name.IndexOf('@') >= 0) continue;
                if (element.Current.ControlType == ControlType.ProgressBar)
                {
                    object range;
                    if (element.TryGetCurrentPattern(RangeValuePattern.Pattern, out range))
                    {
                        var value = ((RangeValuePattern)range).Current;
                        if (value.Maximum > value.Minimum)
                            result.Add(((value.Value - value.Minimum) * 100 / (value.Maximum - value.Minimum))
                                .ToString("0.##", CultureInfo.InvariantCulture) + "%");
                    }
                }
                else result.Add(name);
            }
            return result;
        }

        internal static Snapshot ClaudeRows(List<string> names, DateTimeOffset now)
        {
            if (!names.Any(n => Contains(ClaudePlans, n))) return null;
            return Build("Claude Ultra", "claude-panel",
                ParseWindow(names, ClaudeSession, true, now), ParseWindow(names, ClaudeWeek, true, now), now);
        }

        internal static Snapshot AntigravityRows(List<string> names, string label, DateTimeOffset now)
        {
            return Build(label, "antigravity-panel",
                ParseWindow(names, GeminiSession, false, now), ParseWindow(names, GeminiWeek, false, now), now);
        }

        private static Snapshot Build(string label, string source, PanelWindow five, PanelWindow week, DateTimeOffset now)
        {
            if (five == null && week == null) return null;
            string fingerprint;
            using (var sha = SHA256.Create())
                fingerprint = Convert.ToBase64String(sha.ComputeHash(Storage.Utf8.GetBytes(
                    (five == null ? "" : five.Stamp) + "|" + (week == null ? "" : week.Stamp))));
            return new Snapshot
            {
                Source = source, Checked = now.ToUnixTimeSeconds(), Observation = fingerprint,
                Rows = new List<QuotaRow>
                {
                    new QuotaRow { Label = label, FiveHours = five == null ? null : five.Window,
                        Week = week == null ? null : week.Window }
                }
            };
        }

        private static PanelWindow ParseWindow(List<string> names, string[] headings, bool used, DateTimeOffset now)
        {
            var start = names.FindIndex(n => Contains(headings, n));
            if (start < 0) return null;
            double? percent = null;
            long? reset = null;
            var resetLabel = "";
            for (var i = start + 1; i < Math.Min(names.Count, start + 8); i++)
            {
                var name = names[i];
                if (Contains(ClaudeSession, name) || Contains(ClaudeWeek, name) ||
                    Contains(GeminiSession, name) || Contains(GeminiWeek, name) ||
                    Contains(GeminiModelGroup, name) || Contains(Quotas.AntigravitySharedGroupNames, name) ||
                    Contains(new[] { "Fable", "Sonnet", "Opus", "제한 초기화", "사용 크레딧", "Limit resets", "Usage credits" }, name))
                    break;
                if (!reset.HasValue && (name.IndexOf("reset", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.Contains("초기화")))
                {
                    reset = ParseReset(name, now);
                    if (reset.HasValue) resetLabel = name;
                }
                if (!percent.HasValue &&
                    (name.IndexOf('%') >= 0 || (i + 1 < names.Count && names[i + 1].StartsWith("%", StringComparison.Ordinal))))
                {
                    var match = Percent.Match(name);
                    double value;
                    if (match.Success && double.TryParse(match.Groups[1].Value.Replace(',', '.'),
                        NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) &&
                        value >= 0 && value <= 100)
                        percent = used ? 100 - value : value;
                }
                if (percent.HasValue && reset.HasValue) break;
            }
            if (!percent.HasValue) return null;
            return new PanelWindow
            {
                Window = new QuotaWindow { Percent = percent, Reset = reset, Approximate = reset.HasValue },
                Stamp = percent.Value.ToString(CultureInfo.InvariantCulture) + " " + resetLabel
            };
        }

        internal static long? ParseReset(string text, DateTimeOffset now, int maxDays = 8)
        {
            if (text.IndexOf("resets in ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.Contains("후 초기화") || text.Contains("후에 초기화"))
            {
                var seconds = 0;
                foreach (Match match in Duration.Matches(text))
                {
                    var quantity = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                    var unit = match.Groups[2].Value.ToLowerInvariant();
                    seconds += quantity * (unit[0] == 'd' || unit == "일" ? 86400 :
                        unit[0] == 'h' || unit == "시간" ? 3600 : unit[0] == 'm' || unit == "분" ? 60 : 1);
                }
                return seconds > 0 && seconds <= maxDays * 86400 ? (now.AddSeconds(seconds).ToUnixTimeSeconds()) : (long?)null;
            }

            var value = Regex.Replace(text, @"(?:^\s*resets?(?:\s+on|\s+at)?\s*|\s+at\s+|에\s*초기화.*$|\s*초기화.*$)",
                " ", RegexOptions.IgnoreCase).Trim();
            var day = Regex.Match(value, @"^\(([일월화수목금토])\)\s*(.+)$");
            var englishDay = Regex.Match(value, @"^(Sun|Mon|Tue|Wed|Thu|Fri|Sat)(?:day|sday|nesday|rsday|urday)?[ ,]+(.+)$",
                RegexOptions.IgnoreCase);
            DateTime parsed;
            if (day.Success && DateTime.TryParse(day.Groups[2].Value, Korean, DateTimeStyles.NoCurrentDateDefault, out parsed))
                return NextWeekday(Array.IndexOf(KoreanDays, day.Groups[1].Value), parsed.TimeOfDay, now);
            if (englishDay.Success && DateTime.TryParse(englishDay.Groups[2].Value, English, DateTimeStyles.NoCurrentDateDefault, out parsed))
                return NextWeekday(Array.FindIndex(EnglishDays, n => Equal(n, englishDay.Groups[1].Value)), parsed.TimeOfDay, now);
            value = Regex.Replace(value, @"\s*\((?:Asia/Seoul|[일월화수목금토])\)\s*", " ");
            DateTimeOffset absolute;
            if (!DateTimeOffset.TryParse(value, Korean, DateTimeStyles.AssumeLocal, out absolute) &&
                !DateTimeOffset.TryParse(value, English, DateTimeStyles.AssumeLocal, out absolute)) return null;
            if (absolute < now && absolute.AddYears(1) <= now.AddDays(maxDays)) absolute = absolute.AddYears(1);
            return absolute >= now.AddMinutes(-2) && absolute <= now.AddDays(maxDays) ? absolute.ToUnixTimeSeconds() : (long?)null;
        }

        private static long NextWeekday(int day, TimeSpan time, DateTimeOffset now)
        {
            var offset = (day - (int)now.DayOfWeek + 7) % 7;
            var target = new DateTimeOffset(now.Date.AddDays(offset).Add(time), now.Offset);
            if (target < now.AddMinutes(-1)) target = target.AddDays(7);
            return target.ToUnixTimeSeconds();
        }

        private static bool Equal(string left, string right)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }

        private static bool Contains(string[] choices, string value)
        {
            return choices.Any(n => Equal(n, value));
        }

        private sealed class PanelWindow
        {
            internal QuotaWindow Window;
            internal string Stamp;
        }

        private sealed class Window
        {
            internal IntPtr Handle;
            internal string App;
        }

        private static List<Window> Windows()
        {
            var list = new List<Window>();
            var names = new Dictionary<uint, string>();
            foreach (var process in Process.GetProcesses())
                using (process)
                {
                    var name = process.ProcessName.ToLowerInvariant();
                    if (name == "antigravity" || name == "antigravity ide" || name == "antigravity-app")
                        names[(uint)process.Id] = "antigravity";
                    else if (name == "claude") names[(uint)process.Id] = "claude";
                    else if (name == "chrome" || name == "msedge" || name == "firefox" || name == "brave")
                        names[(uint)process.Id] = "browser";
                }
            EnumWindows((handle, data) =>
            {
                uint pid;
                GetWindowThreadProcessId(handle, out pid);
                string name;
                if (names.TryGetValue(pid, out name) && IsWindowVisible(handle) && !IsIconic(handle))
                    list.Add(new Window { Handle = handle, App = name });
                return true;
            }, IntPtr.Zero);
            return list;
        }

        private delegate bool EnumWindow(IntPtr handle, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindow callback, IntPtr data);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    }
}
