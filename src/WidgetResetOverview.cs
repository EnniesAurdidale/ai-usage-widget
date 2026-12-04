using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private const int ResetOverviewWide = 456;
        private const int ResetOverviewHeader = 34;
        private const int ResetOverviewRow = 54;
        private static readonly Uri ResetDataLicense = new Uri(PublicResetFeed.AttributionLicense);

        private static int ResetOverviewHeight(int width)
        {
            var columns = ResetOverviewColumns(width);
            var rows = (PublicResetFeed.Sources.Length + columns - 1) / columns;
            return ResetOverviewHeader + rows * ResetOverviewRow + 5 + CardGap;
        }

        private static int ResetOverviewColumns(int width) { return width >= ResetOverviewWide ? 2 : 1; }

        private void DrawResetOverview(Graphics g, int y, DateTimeOffset now)
        {
            var bounds = new Rectangle(Inset, y, SurfaceWidth - 2 * Inset, ResetOverviewHeight(SurfaceWidth) - CardGap);
            if (bounds.Bottom <= HeaderHeight || bounds.Top >= HeaderHeight + PageHeight) return;

            var rect = new RectangleF(bounds.Left + .5f, bounds.Top + .5f, bounds.Width - 1, bounds.Height - 1);
            using (var shape = Rounded(rect, 13))
            using (var fill = new LinearGradientBrush(rect, widgetColors.BarPanelTop, widgetColors.Panel, LinearGradientMode.Vertical))
            using (var outline = new Pen(widgetColors.Frame))
            {
                g.FillPath(fill, shape);
                g.DrawPath(outline, shape);
            }

            DrawAligned(g, "글로벌 리셋", label, Foreground, new RectangleF(bounds.Left + 12, bounds.Top + 6,
                bounds.Width - 94, 22), StringAlignment.Near);
            var license = new RectangleF(bounds.Right - 76, bounds.Top + 6, 64, 22);
            DrawAligned(g, "CC BY 4.0", secondary, Cyan, license, StringAlignment.Far);
            targets.Add(new HoverTarget(license, "Codex, Claude, Grok 공지 데이터 라이선스 · 표시용으로 선별 및 시각 변환", ResetDataLicense));

            var columns = ResetOverviewColumns(SurfaceWidth);
            var left = bounds.Left + 12;
            var right = bounds.Right - 12;
            var top = bounds.Top + ResetOverviewHeader;
            const int columnGap = 22;
            var columnWidth = (right - left - (columns - 1) * columnGap) / columns;
            using (var divider = new Pen(Color.FromArgb(105, widgetColors.Track)))
            {
                g.DrawLine(divider, left, top - 3, right, top - 3);
                if (columns == 2)
                {
                    var center = left + columnWidth + columnGap / 2;
                    g.DrawLine(divider, center, top + 2, center, bounds.Bottom - 9);
                }
                for (var i = 0; i < resetFeeds.Length; i++)
                {
                    var x = left + i % columns * (columnWidth + columnGap);
                    var rowY = top + i / columns * ResetOverviewRow;
                    DrawResetOverviewEntry(g, resetFeeds[i], x, rowY, columnWidth, now);
                    if (i + columns < resetFeeds.Length)
                        g.DrawLine(divider, x, rowY + ResetOverviewRow - 3, x + columnWidth, rowY + ResetOverviewRow - 3);
                }
            }
        }

        private void DrawResetOverviewEntry(Graphics g, ResetFeedState feed, int left, int y, int width, DateTimeOffset now)
        {
            var item = feed.Latest(false);
            var labelWidth = width * 46 / 100;
            var right = left + labelWidth;
            var rightWidth = width - labelWidth;
            var name = new RectangleF(left, y, labelWidth, 17);
            var attribution = new RectangleF(right, y, rightWidth, 17);
            DrawAligned(g, feed.Source.Name, label, Foreground, name, StringAlignment.Near);
            DrawFittedText(g, feed.Source.Attribution, secondary, Cyan, attribution, 2, StringAlignment.Far);
            targets.Add(new HoverTarget(attribution, "데이터 출처 " + feed.Source.Attribution, feed.Source.Website));

            var recentlyConfirmed = item != null && (item.Status == PublicResetStatus.Observed && item.ObservedAt.HasValue ||
                item.Status == PublicResetStatus.Confirmed && item.EffectiveAt.HasValue);
            var recentLabel = feed.Failed && item != null ? "이전 공지" : recentlyConfirmed ? "최근 리셋 확인" :
                item != null && item.Status == PublicResetStatus.AwaitingReview ? "검토 전 공지" : "최근 공지";
            var recentValue = OverviewRecentTime(feed, item, recentlyConfirmed);
            var recentColor = feed.Failed || item != null && item.Status == PublicResetStatus.AwaitingReview ? Low : Foreground;
            DrawFittedText(g, recentLabel, secondary, SupportingText, new RectangleF(left, y + 17, labelWidth, 16), 1, StringAlignment.Near);
            DrawFittedText(g, recentValue, secondary, recentColor, new RectangleF(right, y + 17, rightWidth, 16), 1, StringAlignment.Far);

            var nextValue = OverviewNextTime(feed, item, now);
            var nextColor = feed.Failed ? Low : ScheduledResetAt(item) > now ? Accent : SupportingText;
            DrawAligned(g, "다음 일정", secondary, SupportingText, new RectangleF(left, y + 33, labelWidth, 16), StringAlignment.Near);
            DrawFittedText(g, nextValue, secondary, nextColor, new RectangleF(right, y + 33, rightWidth, 16), 1, StringAlignment.Far);
            var details = PublicOverviewDetails(feed, item, recentValue, nextValue, now);
            var original = item == null ? null : item.Original;
            targets.Add(new HoverTarget(name, details, original));
            targets.Add(new HoverTarget(new RectangleF(left, y + 17, width, 32), details, original));
        }

        private static string OverviewRecentTime(ResetFeedState feed, PublicResetEvent item, bool confirmed)
        {
            if (item != null)
                return ResetLocalDate(!feed.Failed && confirmed ? item.ObservedAt ?? item.EffectiveAt.Value : item.AnnouncedAt);
            if (feed.Failed) return "불러오기 실패";
            if (feed.Loading) return "불러오는 중";
            return feed.Events == null ? "조회 대기" : "공개 공지 없음";
        }

        private static DateTimeOffset? ScheduledResetAt(PublicResetEvent item)
        {
            return item != null && item.Status == PublicResetStatus.Announced ? item.EffectiveAt : null;
        }

        private static string OverviewNextTime(ResetFeedState feed, PublicResetEvent item, DateTimeOffset now)
        {
            if (feed.Failed) return "확인 불가";
            var planned = ScheduledResetAt(item);
            if (planned.HasValue)
            {
                if (planned <= now) return "적용 여부 미확인";
                if (planned <= now.AddMinutes(1439))
                    return ResetLocalDate(planned.Value) + " · " + Remaining(planned.Value, now, false);
                return ResetLocalDate(planned.Value);
            }
            if (feed.Loading) return "확인 중";
            return feed.Events == null ? "확인 전" : "확인된 일정 없음";
        }

        private static string PublicOverviewDetails(ResetFeedState feed, PublicResetEvent item, string recent, string next, DateTimeOffset now)
        {
            var lines = new List<string> { feed.Source.Name };
            if (item != null)
            {
                lines.Add(PublicResetCaption(item, now) + " · " + item.Scope);
                lines.Add(PublicResetMeaning(item));
                lines.Add("공지 " + ResetLocalDate(item.AnnouncedAt, true));
                if (item.EffectiveAt.HasValue) lines.Add("공지에 명시된 적용 시각 " + ResetLocalDate(item.EffectiveAt.Value, true));
                if (item.ObservedAt.HasValue) lines.Add("한도 복구 확인 " + ResetLocalDate(item.ObservedAt.Value, true));
            }
            else lines.Add("최근 공지 · " + recent);
            lines.Add("다음 일정 · " + next);
            if (feed.Failed && item != null) lines.Add("조회 실패 · 마지막 성공 " + ResetLocalDate(feed.LastSuccess, true));
            return string.Join(Environment.NewLine, lines);
        }
    }
}
