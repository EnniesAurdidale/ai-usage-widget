using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private ResetTrackerWindow resetTracker;
        private readonly ResetFeedState[] resetFeeds = PublicResetFeed.Sources.Select(feed => new ResetFeedState(feed)).ToArray();

        private void ShowResetTracker()
        {
            if (resetTracker != null)
            {
                resetTracker.WindowState = FormWindowState.Normal;
                resetTracker.Activate();
                return;
            }
            if (!Visible || WindowState == FormWindowState.Minimized) ShowFromTray();
            resetTracker = new ResetTrackerWindow(this);
            resetTracker.FormClosed += (_, __) => resetTracker = null;
            resetTracker.Show(this);
            RefreshPublicResets();
            resetTracker.UpdateFooter();
        }

        private void LoadPublicResetCaches()
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var feed in resetFeeds) feed.LoadCache(now);
        }

        private void RefreshPublicResets()
        {
            if (closing) return;
            var now = DateTimeOffset.UtcNow;
            var due = resetFeeds.Where(feed => feed.CanCheck(now)).ToArray();
            foreach (var feed in due) RefreshPublicResetFeed(feed);
            if (due.Length > 0) Invalidate();
        }

        private async void RefreshPublicResetFeed(ResetFeedState feed)
        {
            feed.Loading = true;
            var token = lifetime.Token;
            var retrySeconds = PublicResetFeed.RefreshSeconds;
            var hasHistory = feed.Events != null && feed.Events.Length > 0;
            var events = await Task.Run(() => feed.Source.Download(token, hasHistory, out retrySeconds));
            if (closing) return;
            feed.Complete(events, retrySeconds, DateTimeOffset.UtcNow);
            Invalidate();
            if (resetTracker == null) return;
            if (events != null) resetTracker.LoadPublicEvents(true);
            else resetTracker.UpdateFooter();
        }

        private sealed class ResetFeedState
        {
            internal readonly PublicResetFeed Source;
            internal PublicResetEvent[] Events;
            internal DateTimeOffset LastSuccess, NextCheck;
            internal bool Loading, Failed;

            internal ResetFeedState(PublicResetFeed source) { Source = source; }

            internal PublicResetEvent Latest(bool banked)
            {
                return Events == null ? null : Events.FirstOrDefault(item => item.Banked == banked);
            }

            internal void LoadCache(DateTimeOffset now)
            {
                Events = Source.LoadCache(out LastSuccess);
                if (Events == null) return;
                if (LastSuccess > now) LastSuccess = now;
                NextCheck = LastSuccess.AddSeconds(PublicResetFeed.RefreshSeconds);
            }

            internal bool CanCheck(DateTimeOffset now) { return !Loading && now >= NextCheck; }

            internal void Complete(PublicResetEvent[] events, int retrySeconds, DateTimeOffset now)
            {
                Loading = false;
                NextCheck = now.AddSeconds(retrySeconds);
                Failed = events == null;
                if (Failed) return;
                Events = events;
                LastSuccess = now;
            }
        }

        private static string ResetLocalDate(DateTimeOffset value, bool includeDay = false)
        {
            var local = value.ToLocalTime();
            var format = includeDay ? "M'/'d (ddd) HH:mm" : "M'/'d HH:mm";
            return local.ToString(local.Year == DateTime.Now.Year ? format : "yyyy'/'" + format, Korean);
        }

        private static string PublicResetCaption(PublicResetEvent item, DateTimeOffset now)
        {
            if (item.Status == PublicResetStatus.AwaitingReview) return item.Banked ? "초기화권 · 검토 전" : "공지 검토 전";
            if (item.Banked) return "초기화권 지급";
            if (item.Status == PublicResetStatus.Observed) return "리셋 확인";
            if (item.Status == PublicResetStatus.Confirmed) return "리셋 완료 확인";
            if (item.EffectiveAt.HasValue) return item.EffectiveAt > now ? "리셋 예정" : "적용 여부 미확인";
            return "리셋 공지";
        }

        private static string PublicResetMeaning(PublicResetEvent item)
        {
            if (item.Banked) return "대상 계정에서 직접 적용하는 초기화 혜택입니다.";
            if (item.Status == PublicResetStatus.Observed) return "출처가 일부 계정의 사용 한도가 돌아온 것을 확인했습니다.";
            return "서비스가 공지 대상 계정의 사용 한도를 초기화하는 소식입니다.";
        }

        private static bool TryOpenResetLink(Uri link)
        {
            try
            {
                using (Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true })) { }
                return true;
            }
            catch (Win32Exception) { return false; }
        }

        private sealed class ResetTrackerWindow : Form
        {
            private readonly Widget widget;
            private readonly Font heading = WidgetFonts.BoldText(15, GraphicsUnit.Point);
            private readonly Button refresh = NewButton("새로고침");
            private readonly Label status = new Label { AutoSize = true, ForeColor = SupportingText, Margin = new Padding(0, 9, 8, 0) };
            private readonly TableLayoutPanel feedHealth = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, BackColor = Card,
                Margin = new Padding(0, 8, 0, 0), Padding = new Padding(9, 4, 9, 4)
            };
            private readonly Label[] feedLabels;
            private readonly ComboBox filter = NewFilter("서비스 필터");
            private readonly ComboBox eventFilter = NewFilter("리셋 유형 필터");
            private readonly DataGridView announcements = NewGrid("최신 리셋 이벤트");

            internal ResetTrackerWindow(Widget widget)
            {
                this.widget = widget;
                Text = "글로벌 리셋 트래커";
                Icon = widget.Icon;
                Font = WidgetFonts.Dialog;
                BackColor = Surface;
                ForeColor = Foreground;
                StartPosition = FormStartPosition.CenterParent;
                AutoScaleDimensions = new SizeF(96, 96);
                AutoScaleMode = AutoScaleMode.Dpi;
                ClientSize = new Size(860, 408);
                MinimumSize = new Size(700, 355);
                ShowInTaskbar = false;
                MaximizeBox = false;
                KeyPreview = true;

                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, Padding = new Padding(18, 13, 18, 10) };
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var title = new Label { Text = Text, Font = heading, AutoSize = true, Margin = new Padding(0, 0, 0, 10) };
                layout.Controls.Add(title, 0, 0);

                var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
                eventFilter.Items.AddRange(new object[] { "글로벌 리셋", "초기화권 지급" });
                eventFilter.SelectedIndex = 0;
                filter.Items.Add("모든 서비스");
                foreach (var feed in widget.resetFeeds) filter.Items.Add(feed.Source.Name);
                filter.SelectedIndex = 0;
                filter.SelectedIndexChanged += (_, __) => LoadPublicEvents();
                eventFilter.SelectedIndexChanged += (_, __) => LoadPublicEvents();
                filters.Controls.AddRange(new Control[] { eventFilter, filter });
                layout.Controls.Add(filters, 0, 1);

                AddColumns(announcements, new[] { "서비스", "유형", "적용 대상", "공지 시각", "적용 / 관측", "초기화권 만료" },
                    new float[] { 13, 19, 23, 15, 16, 16 });
                var link = new DataGridViewLinkColumn
                {
                    HeaderText = "원문", FillWeight = 7, LinkColor = Accent, ActiveLinkColor = Foreground,
                    VisitedLinkColor = Accent, TrackVisitedState = false, SortMode = DataGridViewColumnSortMode.NotSortable
                };
                announcements.Columns.Add(link);
                announcements.CellContentClick += (_, e) =>
                {
                    if (e.RowIndex >= 0 && e.ColumnIndex == link.Index)
                        OpenLink(((PublicResetEvent)announcements.Rows[e.RowIndex].Tag).Original);
                };
                announcements.Margin = new Padding(0, 6, 0, 0);
                layout.Controls.Add(announcements, 0, 2);
                feedLabels = AddFeedIndicators();
                layout.Controls.Add(feedHealth, 0, 3);

                var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 0) };
                footer.Controls.AddRange(new Control[] { refresh, status });
                refresh.Click += (_, __) => RefreshCurrentPage();
                layout.Controls.Add(footer, 0, 4);
                Controls.Add(layout);
                LoadPublicEvents();
            }

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (disposing) heading.Dispose();
            }

            protected override bool ProcessCmdKey(ref Message message, Keys keyData)
            {
                if (keyData == Keys.Escape) { Close(); return true; }
                if (keyData == Keys.F5) { RefreshCurrentPage(); return true; }
                return base.ProcessCmdKey(ref message, keyData);
            }

            private void RefreshCurrentPage()
            {
                widget.RefreshPublicResets();
                UpdateFooter();
            }

            internal void Tick()
            {
                if (!Visible || WindowState == FormWindowState.Minimized) return;
                var now = DateTimeOffset.UtcNow;
                foreach (DataGridViewRow row in announcements.Rows)
                {
                    var caption = PublicResetCaption((PublicResetEvent)row.Tag, now);
                    if (!Equals(row.Cells[1].Value, caption)) row.Cells[1].Value = caption;
                }
                UpdateFooter();
            }

            internal void LoadPublicEvents(bool preservePosition = false)
            {
                var now = DateTimeOffset.UtcNow;
                var banked = eventFilter.SelectedIndex == 1;
                var first = preservePosition ? announcements.FirstDisplayedScrollingRowIndex : -1;
                announcements.Rows.Clear();
                announcements.Columns[4].Visible = !banked;
                announcements.Columns[5].Visible = banked;
                var records = widget.resetFeeds.Where((feed, index) => filter.SelectedIndex < 1 || filter.SelectedIndex == index + 1)
                    .Select(feed => new { feed.Source.Name, Item = feed.Latest(banked) }).Where(record => record.Item != null)
                    .OrderByDescending(record => record.Item.AnnouncedAt);
                foreach (var record in records)
                {
                    var item = record.Item;
                    var applied = item.EffectiveAt.HasValue ? ResetLocalDate(item.EffectiveAt.Value) :
                        item.ObservedAt.HasValue ? "관측 " + ResetLocalDate(item.ObservedAt.Value) : "—";
                    var index = announcements.Rows.Add(record.Name, PublicResetCaption(item, now), item.Scope, ResetLocalDate(item.AnnouncedAt),
                        applied, item.ExpiresAt.HasValue ? ResetLocalDate(item.ExpiresAt.Value) : "—", "열기");
                    var row = announcements.Rows[index];
                    row.Tag = item;
                    row.Cells[1].Style.ForeColor = item.Banked || item.Status == PublicResetStatus.AwaitingReview ? Low : Accent;
                    row.Cells[1].ToolTipText = PublicResetMeaning(item);
                    row.Cells[2].ToolTipText = item.Scope;
                    row.Cells[3].ToolTipText = "공지 " + ResetLocalDate(item.AnnouncedAt, true);
                    var evidence = new List<string>();
                    if (item.EffectiveAt.HasValue) evidence.Add("공지에 표시된 적용 시각 " + ResetLocalDate(item.EffectiveAt.Value, true));
                    if (item.ObservedAt.HasValue) evidence.Add("출처의 관측 시각 " + ResetLocalDate(item.ObservedAt.Value, true));
                    row.Cells[4].ToolTipText = string.Join(Environment.NewLine, evidence);
                    if (item.ExpiresAt.HasValue) row.Cells[5].ToolTipText = "초기화권 만료 " + ResetLocalDate(item.ExpiresAt.Value, true);
                    row.Cells[6].ToolTipText = item.Original.AbsoluteUri;
                }
                if (first >= 0 && announcements.Rows.Count != 0 && Visible)
                    announcements.FirstDisplayedScrollingRowIndex = Math.Min(first, announcements.Rows.Count - 1);
                UpdateFooter();
            }

            internal void UpdateFooter()
            {
                var now = DateTimeOffset.UtcNow;
                var banked = eventFilter.SelectedIndex == 1;
                refresh.Enabled = widget.resetFeeds.Any(feed => feed.CanCheck(now));
                for (var i = 0; i < widget.resetFeeds.Length; i++)
                {
                    var feed = widget.resetFeeds[i];
                    var lastSuccess = feed.LastSuccess == DateTimeOffset.MinValue ? "" : ResetLocalDate(feed.LastSuccess, true);
                    string text;
                    if (feed.Loading)
                        text = lastSuccess.Length == 0 ? "확인 중…" : "확인 중 · 마지막 성공 " + lastSuccess;
                    else if (feed.Failed)
                        text = lastSuccess.Length == 0 ? "조회 실패 · 이전 공지 없음" : "조회 실패 · 마지막 성공 " + lastSuccess;
                    else if (lastSuccess.Length != 0)
                        text = (feed.Latest(banked) == null ? "해당 공지 없음 · 확인 " : "확인 ") + lastSuccess;
                    else text = "확인 대기";
                    feedLabels[i].ForeColor = feed.Failed && !feed.Loading ? Low : SupportingText;
                    feedLabels[i].Text = text;
                }
                status.Text = "현지 시각 · 출처 자료에서 공지 항목을 선별해 표시합니다.";
            }

            private Label[] AddFeedIndicators()
            {
                feedHealth.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                feedHealth.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                feedHealth.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                feedHealth.RowCount = widget.resetFeeds.Length;
                var indicators = new Label[widget.resetFeeds.Length];
                for (var i = 0; i < indicators.Length; i++)
                {
                    var feed = widget.resetFeeds[i].Source;
                    feedHealth.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    var credit = FeedLink("출처 " + feed.Attribution + (feed.HasAttributionLicense ? "  CC BY 4.0" : ""));
                    credit.Links.Add(3, feed.Attribution.Length, feed.Website);
                    if (feed.HasAttributionLicense)
                        credit.Links.Add(5 + feed.Attribution.Length, "CC BY 4.0".Length, new Uri(PublicResetFeed.AttributionLicense));
                    feedHealth.Controls.Add(credit, 0, i);
                    var indicator = new Label { AutoSize = true, ForeColor = SupportingText, Margin = new Padding(10, 3, 10, 3) };
                    feedHealth.Controls.Add(indicator, 1, i);
                    indicators[i] = indicator;
                    var official = FeedLink("공식 공지");
                    official.AccessibleName = feed.Name + " 공식 공지 계정";
                    official.Links.Add(0, official.Text.Length, feed.OfficialAccount);
                    feedHealth.Controls.Add(official, 2, i);
                }
                return indicators;
            }

            private LinkLabel FeedLink(string text)
            {
                var link = new LinkLabel
                {
                    Text = text, AutoSize = true, LinkColor = Accent, ActiveLinkColor = Foreground,
                    VisitedLinkColor = Accent, Margin = new Padding(0, 3, 8, 3)
                };
                link.Links.Clear();
                link.LinkClicked += (_, e) => OpenLink((Uri)e.Link.LinkData);
                return link;
            }

            private void OpenLink(Uri link)
            {
                if (!TryOpenResetLink(link)) status.Text = "기본 브라우저에서 링크를 열지 못했습니다.";
            }

            private static Button NewButton(string caption)
            {
                var button = new Button
                {
                    Text = caption, AutoSize = true, MinimumSize = new Size(84, 32), FlatStyle = FlatStyle.Flat,
                    Padding = new Padding(9, 0, 9, 0), Margin = new Padding(0, 0, 8, 4), UseVisualStyleBackColor = false,
                    BackColor = CardTop, ForeColor = Foreground
                };
                button.FlatAppearance.BorderColor = ActionBorder;
                button.FlatAppearance.MouseOverBackColor = Track;
                return button;
            }

            private static ComboBox NewFilter(string name)
            {
                return new ComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = 146,
                    BackColor = CardTop, ForeColor = Foreground, AccessibleName = name, Margin = new Padding(0, 0, 8, 2)
                };
            }

            private static DataGridView NewGrid(string name)
            {
                return new DataGridView
                {
                    AccessibleName = name, Dock = DockStyle.Fill, BackgroundColor = Card, BorderStyle = BorderStyle.FixedSingle,
                    EnableHeadersVisualStyles = false, GridColor = Track, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                    AllowUserToResizeRows = false, ReadOnly = true, MultiSelect = false, RowHeadersVisible = false,
                    AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                    ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                    RowTemplate = { Height = 34 },
                    ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = CardTop, ForeColor = Foreground, Padding = new Padding(5, 5, 5, 5) },
                    DefaultCellStyle = new DataGridViewCellStyle
                    {
                        BackColor = Card, ForeColor = Foreground, SelectionBackColor = Track,
                        SelectionForeColor = Foreground, Padding = new Padding(5, 0, 5, 0)
                    },
                    AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle { BackColor = Surface }
                };
            }

            private static void AddColumns(DataGridView grid, string[] headings, float[] weights)
            {
                for (var i = 0; i < headings.Length; i++)
                    grid.Columns.Add(new DataGridViewTextBoxColumn
                    {
                        HeaderText = headings[i], FillWeight = weights[i], SortMode = DataGridViewColumnSortMode.NotSortable
                    });
            }
        }
    }
}
