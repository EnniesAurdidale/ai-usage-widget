using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private const int MascotLowPercent = 20;
        private const double BatteryAnimationSeconds = .55;
        private const int MascotCelebrationSeconds = 24;
        private readonly System.Windows.Forms.Timer mascotTimer = new System.Windows.Forms.Timer();
        private Dictionary<Tuple<string, string, string, int>, MascotQuota> mascotWindows =
            new Dictionary<Tuple<string, string, string, int>, MascotQuota>();
        private MascotQuota mascotLowest;
        private string mascotResetLabel;
        private double? batteryFrom;
        private DateTimeOffset batteryStart, mascotCelebrationUntil;

        private static readonly MascotAccountChoice[] BuiltInMascotAccounts =
        {
            new MascotAccountChoice("auto", "자동 · 전체 최저 잔여율"),
            new MascotAccountChoice("Codex", "Codex"),
            new MascotAccountChoice("Claude CLI · Pro", "Claude Code Pro"),
            new MascotAccountChoice("Claude Ultra", "Claude Code Ultra"),
            new MascotAccountChoice("Gemini CLI", "Gemini CLI"),
            new MascotAccountChoice(Quotas.AntigravitySharedLabel, "Gemini 외부 모델 · Claude·GPT")
        };

        private enum MascotMood { Relaxed, Focused, Reset }

        private sealed class MascotAccountChoice
        {
            internal readonly string Key, Label;

            internal MascotAccountChoice(string key, string label)
            {
                Key = key;
                Label = label;
            }

            public override string ToString() { return Label; }
        }

        private IEnumerable<MascotAccountChoice> MascotAccountChoices()
        {
            foreach (var choice in BuiltInMascotAccounts) yield return choice;
            var hasDesktop = presentation.MascotAccount == "Gemini 데스크톱" || rows.Any(row => row.MeterSource == "Gemini 데스크톱");
            if (hasDesktop)
                yield return new MascotAccountChoice("Gemini 데스크톱", "Gemini 데스크톱");
            var usedLabels = BuiltInMascotAccounts.Select(choice => choice.Label).Concat(subscriptions.Select(entry => entry.Name));
            if (hasDesktop) usedLabels = usedLabels.Concat(new[] { "Gemini 데스크톱" });
            var duplicates = new HashSet<string>(usedLabels.GroupBy(label => label, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1).Select(group => group.Key), StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < subscriptions.Count; i++)
            {
                var entry = subscriptions[i];
                var name = duplicates.Contains(entry.Name) ? entry.Name + " · 추가 계정 " + (i + 1) : entry.Name;
                yield return new MascotAccountChoice("subscription:" + entry.Id, name);
            }
        }

        private sealed class MascotQuota
        {
            internal readonly string Label;
            internal readonly double Remaining;
            internal readonly long Checked;
            internal readonly long? Reset;

            internal MascotQuota(string label, double remaining, long checkedAt, long? reset)
            {
                Label = label;
                Remaining = remaining;
                Checked = checkedAt;
                Reset = reset;
            }
        }

        private void UpdateMascotUsage(DateTimeOffset now)
        {
            var current = new Dictionary<Tuple<string, string, string, int>, MascotQuota>();
            var seconds = now.ToUnixTimeSeconds();
            var oldLevel = mascotLowest == null ? (double?)null : mascotLowest.Remaining;
            var displayedLevel = MascotBattery(now);
            var account = presentation.MascotAccount;
            mascotLowest = null;
            foreach (var item in rows)
            {
                if (item.Snapshot == null) continue;
                var accountKey = !item.Custom && IsAntigravityShared(item.Row) ? Quotas.AntigravitySharedLabel : item.MeterSource;
                var followsAccount = account == "auto" || account == accountKey;
                var windows = new[] { item.Row.FiveHours, item.Row.Week, item.Row.Other };
                var captions = new[] { item.FirstCaption ?? "5시간", item.SecondCaption ?? "주간", "기타 한도" };
                var observed = item.Snapshot.Source != "custom-manual";
                var fresh = observed && !IsLastKnown(item.Snapshot, item.Detail, seconds);
                for (var i = 0; i < windows.Length; i++)
                {
                    var window = windows[i];
                    if (window == null || !window.Percent.HasValue || double.IsNaN(window.Percent.Value)) continue;
                    var key = Tuple.Create(item.MeterSource, item.Row.Label, item.Snapshot.Account, i);
                    var percent = Math.Max(0, Math.Min(100, window.Percent.Value));
                    var quota = new MascotQuota((item.DisplayName ?? item.Row.Label) + " · " + captions[i], percent,
                        item.Snapshot.Checked, window.Reset);
                    MascotQuota previous;
                    mascotWindows.TryGetValue(key, out previous);
                    if (observed)
                        current[key] = previous != null && (!fresh || quota.Checked <= previous.Checked ||
                            quota.Reset == previous.Reset && quota.Reset <= quota.Checked) ? previous : quota;
                    if (followsAccount && fresh && previous != null && ConfirmedMascotReset(previous, quota))
                    {
                        mascotResetLabel = quota.Label;
                        mascotCelebrationUntil = now.AddSeconds(MascotCelebrationSeconds);
                    }
                    if (followsAccount && (!quota.Reset.HasValue || quota.Reset > seconds) &&
                        (mascotLowest == null || quota.Remaining < mascotLowest.Remaining)) mascotLowest = quota;
                }
            }
            mascotWindows = current;
            var newLevel = mascotLowest == null ? (double?)null : mascotLowest.Remaining;
            if (oldLevel != newLevel)
            {
                batteryFrom = displayedLevel ?? newLevel;
                batteryStart = now;
            }
            ScheduleMascotAnimation(now);
        }

        private static bool ConfirmedMascotReset(MascotQuota previous, MascotQuota current)
        {
            if (current.Checked <= previous.Checked || !previous.Reset.HasValue || previous.Reset <= previous.Checked ||
                current.Reset <= current.Checked || current.Remaining <= previous.Remaining) return false;
            if (current.Checked >= previous.Reset) return true;
            return current.Reset.HasValue && current.Reset != previous.Reset && current.Remaining >= 99.5 &&
                current.Remaining - previous.Remaining >= 5;
        }

        private MascotMood CurrentMascotMood(DateTimeOffset now)
        {
            if (now < mascotCelebrationUntil) return MascotMood.Reset;
            return mascotLowest != null && mascotLowest.Remaining < MascotLowPercent ? MascotMood.Focused : MascotMood.Relaxed;
        }

        private double? MascotBattery(DateTimeOffset now)
        {
            if (mascotLowest == null) return null;
            var target = mascotLowest.Remaining;
            if (!batteryFrom.HasValue || batteryFrom.Value == target) return target;
            var progress = Math.Max(0, Math.Min(1, (now - batteryStart).TotalSeconds / BatteryAnimationSeconds));
            return target + (batteryFrom.Value - target) * (1 - progress) * (1 - progress);
        }

        private string MascotHint(DateTimeOffset now)
        {
            string info;
            if (mascotLowest != null)
                info = "최저 잔여율 · " + mascotLowest.Label + " " + mascotLowest.Remaining.ToString("0.#", CultureInfo.InvariantCulture) + "%";
            else if (presentation.MascotAccount == "auto") info = "표시할 잔여율 정보가 없습니다.";
            else
            {
                var selected = MascotAccountChoices().FirstOrDefault(choice => choice.Key == presentation.MascotAccount);
                info = selected == null ? "선택한 계정의 연결을 확인해 주세요." : selected.Label + " · 잔여율 정보 없음";
            }
            return now < mascotCelebrationUntil ? info + Environment.NewLine + "한도 초기화 확인 · " + mascotResetLabel : info;
        }

        private void UpdateMascotAnimation()
        {
            if (Visible && WindowState != System.Windows.Forms.FormWindowState.Minimized) Invalidate();
            ScheduleMascotAnimation(DateTimeOffset.UtcNow);
        }

        private void ScheduleMascotAnimation(DateTimeOffset now)
        {
            mascotTimer.Stop();
            if (!SdSkin || !Visible || WindowState == System.Windows.Forms.FormWindowState.Minimized) return;
            var animating = mascotLowest != null && batteryFrom != mascotLowest.Remaining &&
                now < batteryStart.AddSeconds(BatteryAnimationSeconds);
            if (!animating && now >= mascotCelebrationUntil) return;
            mascotTimer.Interval = animating ? 33 : Math.Max(1, (int)Math.Ceiling((mascotCelebrationUntil - now).TotalMilliseconds));
            mascotTimer.Start();
        }
    }
}
