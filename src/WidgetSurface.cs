using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private const int DefaultWidth = 500;
        private const int MinimumWidth = 345;
        private const int MinimumHeight = 195;
        private const int StandardHeader = 71;
        private const int CompactHeader = 112;
        private const int MinimumCardWidth = 216;
        private const int CardHeight = 148;
        private const int CardGap = 12;
        private const int Inset = 16;
        private const int MeterInset = 14;
        private const int ControlSize = 36;
        private const int ControlGap = 6;
        private const int ModeInset = 3;
        private const int ModeGap = 2;
        private const int ModesWidth = 2 * ControlSize + 2 * ModeInset + ModeGap;
        private const int ToolbarGap = 10;
        private const int ToolbarWidth = ModesWidth + 5 * ControlSize + 3 * ControlGap + 2 * ToolbarGap;
        private const int CompactToolbarWidth = Inset + ToolbarWidth + 148;
        private static readonly Color Surface = Color.FromArgb(26, 32, 43);
        private static readonly Color SurfaceBottom = Color.FromArgb(13, 18, 26);
        private static readonly Color Card = Color.FromArgb(25, 32, 43);
        private static readonly Color CardTop = Color.FromArgb(37, 46, 60);
        private static readonly Color BarCard = Color.FromArgb(26, 34, 48);
        private static readonly Color BarCardTop = Color.FromArgb(36, 47, 65);
        private static readonly Color Border = Color.FromArgb(65, 77, 94);
        private static readonly Color Foreground = Color.FromArgb(237, 242, 250);
        private static readonly Color SupportingText = Color.FromArgb(216, 226, 240);
        private static readonly Color Muted = Color.FromArgb(164, 177, 195);
        private static readonly Color Track = Color.FromArgb(56, 69, 88);
        private static readonly Color Accent = Color.FromArgb(111, 223, 188);
        private static readonly Color Cyan = Color.FromArgb(90, 192, 213);
        private static readonly Color Low = Color.FromArgb(242, 186, 103);
        private static readonly Color Empty = Color.FromArgb(239, 139, 145);
        private static readonly Color ModeRail = Color.FromArgb(21, 28, 38);
        private static readonly Color ActionBorder = Color.FromArgb(83, 102, 125);
        private static readonly Color ActiveBorder = Color.FromArgb(80, 140, 132);
        private readonly Font title = WidgetFonts.Metric(22);
        private readonly Font label = WidgetFonts.BoldText(13.5f);
        private readonly Font number = WidgetFonts.Metric(18);
        private readonly Font barNumber = WidgetFonts.Metric(23);
        private readonly Font secondary = WidgetFonts.BoldText(12);
        private readonly Font compactCaption = WidgetFonts.BoldText(13);
        private readonly Font compactNumber = WidgetFonts.Metric(20);
        private readonly Font compactBarNumber = WidgetFonts.Metric(25);
        private readonly Bitmap grain = CreateGrain();
        private float dpiScale = 1;
        private float scale = 1;
        private string hoverText;
        private Uri pressedLink;
        private bool surfaceReady;
        private Size regionSize;
        private float regionScale;
        private int scrollOffset;

        private int SurfaceWidth { get { return (int)Math.Round(ClientSize.Width / scale); } }
        private int SurfaceHeight { get { return (int)Math.Round(ClientSize.Height / scale); } }
        private bool CompactToolbar { get { return SurfaceWidth < CompactToolbarWidth; } }
        private int HeaderHeight { get { return CompactToolbar ? CompactHeader : StandardHeader; } }
        private int MinimumLogicalWidth
        {
            get { return presentation.Arrangement == "two" ? MinimumCardWidth * 2 + CardGap + Inset * 2 : MinimumWidth; }
        }
        private int Columns { get { return ColumnsFor(SurfaceWidth); } }
        private int PageHeight { get { return Math.Max(0, SurfaceHeight - HeaderHeight - Inset); } }
        private int ScrollLimit { get { return Math.Max(0, ResetOverviewHeight(SurfaceWidth) + CardsHeight(Columns) - PageHeight); } }
        private bool SmallUi { get { return presentation.UiSize == "small"; } }

        private void DisposeFonts()
        {
            title.Dispose();
            label.Dispose();
            number.Dispose();
            barNumber.Dispose();
            secondary.Dispose();
            compactCaption.Dispose();
            compactNumber.Dispose();
            compactBarNumber.Dispose();
            grain.Dispose();
            foreach (var sprite in mascotSprites)
                if (sprite != null) sprite.Dispose();
        }

        private void LayoutSurface()
        {
            if (!surfaceReady)
            {
                MinimumSize = new Size(Pixels(MinimumLogicalWidth), Pixels(MinimumHeight));
                ClientSize = DefaultSurfaceSize(Screen.PrimaryScreen.WorkingArea);
                surfaceReady = true;
            }
            if (ClientSize != regionSize || scale != regionScale || Region == null)
            {
                regionSize = ClientSize;
                regionScale = scale;
                using (var shape = Rounded(new RectangleF(0, 0, regionSize.Width, regionSize.Height), Pixels(17)))
                    Region = new Region(shape);
            }
            var compact = CompactToolbar;
            var toolY = compact ? 64 : 15;
            var modesX = compact ? Inset : SurfaceWidth - Inset - ToolbarWidth;
            var refreshX = modesX + ModesWidth + ToolbarGap;
            var resetsX = refreshX + ControlSize + ToolbarGap;
            var settingsX = resetsX + ControlSize + ControlGap;
            var foldX = settingsX + ControlSize + ControlGap;
            var closeX = foldX + ControlSize + ControlGap;
            SetButtonBounds(refreshButton, refreshX, toolY);
            SetButtonBounds(resetsButton, resetsX, toolY);
            SetButtonBounds(settingsButton, settingsX, toolY);
            SetButtonBounds(foldButton, foldX, toolY);
            SetButtonBounds(closeButton, closeX, toolY);
            gaugeOptions.SetBounds(Pixels(modesX), Pixels(toolY), Pixels(modesX + ModesWidth) - Pixels(modesX),
                Pixels(toolY + ControlSize) - Pixels(toolY));
            SetGaugeBounds(ringOption, ModeInset);
            SetGaugeBounds(barOption, ModeInset + ControlSize + ModeGap);
            scrollOffset = Math.Min(scrollOffset, ScrollLimit);
        }

        private int ColumnsFor(int width)
        {
            if (presentation.Arrangement == "vertical") return 1;
            if (presentation.Arrangement == "two") return 2;
            return Math.Max(1, Math.Min(4, (width - Inset * 2 + CardGap) / (MinimumCardWidth + CardGap)));
        }

        private Size DefaultSurfaceSize(Rectangle area)
        {
            var width = presentation.Arrangement == "vertical" ? MinimumWidth : DefaultWidth;
            var availableWidth = Math.Min(width, (int)Math.Ceiling(area.Width / scale));
            var header = availableWidth < CompactToolbarWidth ? CompactHeader : StandardHeader;
            return FitSize(width, header + ResetOverviewHeight(availableWidth) + CardsHeight(ColumnsFor(availableWidth)) + Inset, area);
        }

        private Size FitSize(int width, int height, Rectangle area)
        {
            var logicalWidth = Math.Min(Math.Max(MinimumLogicalWidth, width), (int)Math.Ceiling(area.Width / scale));
            var logicalHeight = Math.Min(Math.Max(MinimumHeight, height), (int)Math.Ceiling(area.Height / scale));
            return new Size(Math.Min(area.Width, Pixels(logicalWidth)), Math.Min(area.Height, Pixels(logicalHeight)));
        }

        private void ResetWindowSize()
        {
            scrollOffset = 0;
            var area = Screen.FromRectangle(Bounds).WorkingArea;
            ApplyDisplaySize(DefaultSurfaceSize(area), area);
        }

        private void ResizeForDisplay(int width, int height)
        {
            var area = Screen.FromRectangle(Bounds).WorkingArea;
            ApplyDisplaySize(FitSize(width, height, area), area);
        }

        private void ApplyDisplaySize(Size size, Rectangle area)
        {
            MinimumSize = new Size(Pixels(MinimumLogicalWidth), Pixels(MinimumHeight));
            ClientSize = size;
            Location = InWorkArea(Location, area);
            LayoutSurface();
            Invalidate();
            SavePosition();
        }

        // In the SD skin the character keeps a card-sized slot whenever there are two or more columns,
        // so it stays visible even when the cards fill every column.
        private bool HasMascotSlot(int columns)
        {
            return SdSkin && (columns >= 2 || rows.Count % columns != 0);
        }

        private int CardsHeight(int columns)
        {
            var slots = rows.Count + (HasMascotSlot(columns) ? 1 : 0);
            var bands = Math.Max(1, (slots + columns - 1) / columns);
            return bands * (CardHeight + CardGap) - CardGap;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!surfaceReady || WindowState == FormWindowState.Minimized) return;
            LayoutSurface();
            Invalidate();
        }

        private void SetGaugeBounds(GaugeOption option, int offset)
        {
            option.UiScale = scale;
            option.SetBounds(Pixels(offset), Pixels(ModeInset), Pixels(offset + ControlSize) - Pixels(offset),
                Pixels(ControlSize - ModeInset) - Pixels(ModeInset));
        }

        private void PaintGaugeRail(object sender, PaintEventArgs e)
        {
            var panel = (Control)sender;
            var bounds = new RectangleF(.5f, .5f, panel.ClientSize.Width - 1, panel.ClientSize.Height - 1);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shell = Rounded(bounds, panel.ClientSize.Height * .24f))
            using (var fill = new SolidBrush(widgetColors.Rail))
            using (var rim = new Pen(widgetColors.Frame))
            {
                e.Graphics.FillPath(fill, shell);
                e.Graphics.DrawPath(rim, shell);
            }
        }

        private void SetButtonBounds(HeaderAction button, int x, int y)
        {
            button.UiScale = scale;
            button.SetBounds(Pixels(x), Pixels(y), Pixels(x + ControlSize) - Pixels(x), Pixels(y + ControlSize) - Pixels(y));
        }

        private int Pixels(int units)
        {
            return (int)Math.Round(units * scale);
        }

        protected override void WndProc(ref Message message)
        {
            if (HandleTrayMessage(ref message)) return;
            const int dpiChanged = 0x02E0;
            if (message.Msg == dpiChanged && message.LParam != IntPtr.Zero && surfaceReady)
            {
                var rect = (NativeRect)Marshal.PtrToStructure(message.LParam, typeof(NativeRect));
                var dpi = message.WParam.ToInt64() & 0xffff;
                if (dpi > 0) dpiScale = dpi / 96f;
                scale = dpiScale * UiScaleMultiplier;
                var suggested = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
                MinimumSize = new Size(Pixels(MinimumLogicalWidth), Pixels(MinimumHeight));
                var area = Screen.FromRectangle(suggested).WorkingArea;
                ClientSize = new Size(Math.Min(suggested.Width, area.Width), Math.Min(suggested.Height, area.Height));
                Location = InWorkArea(suggested.Location, area);
                LayoutSurface();
                Invalidate();
                message.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref message);
            if (message.Msg == 0x0232 && surfaceReady && !closing) SavePosition();
            if (message.Msg == 0x0084 && message.Result.ToInt64() == 1 && surfaceReady && !clickThrough &&
                WindowState == FormWindowState.Normal)
                message.Result = new IntPtr(ResizeHit(message.LParam));
        }

        private int ResizeHit(IntPtr coordinates)
        {
            var point = coordinates.ToInt64();
            var position = PointToClient(new Point((short)(point & 0xffff), (short)((point >> 16) & 0xffff)));
            var edge = Pixels(7);
            var left = position.X < edge;
            var right = position.X >= ClientSize.Width - edge;
            var top = position.Y < edge;
            var bottom = position.Y >= ClientSize.Height - edge;
            if (position.X >= ClientSize.Width - Pixels(15) && position.Y >= ClientSize.Height - Pixels(15)) return 17;
            if (top) return left ? 13 : right ? 14 : 12;
            if (bottom) return left ? 16 : right ? 17 : 15;
            return left ? 10 : right ? 11 : 1;
        }

        private Point InWorkArea(Point location, Rectangle area)
        {
            return new Point(
                Math.Max(area.Left, Math.Min(location.X, area.Right - Width)),
                Math.Max(area.Top, Math.Min(location.Y, area.Bottom - Height)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.Clear(widgetColors.Window);
            g.ScaleTransform(scale, scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            targets.Clear();
            mascotBadgeTarget = null;
            var now = DateTimeOffset.Now;
            var canvas = new RectangleF(.5f, .5f, ClientSize.Width / scale - 1, ClientSize.Height / scale - 1);
            using (var edge = Rounded(canvas, 17))
            using (var frame = new Pen(widgetColors.Frame))
            {
                var body = RectangleF.FromLTRB(canvas.Left, 60, canvas.Right, canvas.Bottom);
                if (body.Height > 0)
                {
                    var previous = g.Save();
                    g.SetClip(edge, CombineMode.Intersect);
                    using (var wash = new LinearGradientBrush(body, widgetColors.Window, widgetColors.WindowBottom, LinearGradientMode.Vertical))
                        g.FillRectangle(wash, body);
                    g.Restore(previous);
                }
                g.DrawPath(frame, edge);
            }
            DrawTitle(g);
            var mascotTileVisible = PageHeight > 0 && DrawContent(g, now);
            if (SdSkin && !mascotTileVisible) DrawMascotBadge(g, now);
            using (var grip = new Pen(Color.FromArgb(105, Muted)))
                for (var i = 8; i <= 16; i += 4)
                    g.DrawLine(grip, SurfaceWidth - i, SurfaceHeight - 4, SurfaceWidth - 4, SurfaceHeight - i);
        }

        private void DrawTitle(Graphics g)
        {
            using (var mark = new Pen(Accent, 1.5f) { StartCap = LineCap.Round,
                EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLines(mark, new[] { new PointF(19, 32), new PointF(24, 27), new PointF(28, 29), new PointF(34, 22) });
            }
            var rightEdge = CompactToolbar ? SurfaceWidth - Inset : gaugeOptions.Left / scale;
            DrawText(g, Program.HeaderName, title, Foreground, 43, 13, Math.Max(1, (int)rightEdge - 51));
            if (SdSkin && !CompactToolbar && rightEdge >= 182)
                using (var glint = new Pen(Color.FromArgb(206, 183, 250), 1.1f)) DrawMascotGlint(g, glint, rightEdge - 17, 26, 4);
            var interval = refreshMinutes == 0 ? "수동 갱신" : "자동 · " + refreshMinutes + "분";
            DrawText(g, interval, SmallUi ? compactCaption : secondary, SupportingText, 19, 43, 115);
        }

        private bool DrawContent(Graphics g, DateTimeOffset now)
        {
            var header = HeaderHeight;
            var page = PageHeight;
            var columns = Columns;
            var width = (SurfaceWidth - Inset * 2 - (columns - 1) * CardGap) / columns;
            var clip = g.Save();
            g.SetClip(new RectangleF(Inset - 1, header, SurfaceWidth - Inset * 2 + 2, page), CombineMode.Intersect);
            var topOfContent = header - scrollOffset;
            DrawResetOverview(g, topOfContent, now);
            var topOfCards = topOfContent + ResetOverviewHeight(SurfaceWidth);
            for (var i = 0; i < rows.Count; i++)
            {
                var y = topOfCards + i / columns * (CardHeight + CardGap);
                if (y + CardHeight > header && y < header + page)
                    DrawCard(g, rows[i], Inset + i % columns * (width + CardGap), y, width, now);
            }
            var mascotY = topOfCards + rows.Count / columns * (CardHeight + CardGap);
            var mascotTileVisible = HasMascotSlot(columns) && mascotY >= header && mascotY + CardHeight <= header + page;
            if (mascotTileVisible)
                DrawMascotTile(g, new RectangleF(Inset + (columns - 1) * (width + CardGap) + .5f, mascotY + .5f,
                    width - 1, CardHeight - 1), now);
            g.Restore(clip);
            var limit = ScrollLimit;
            if (limit > 0)
            {
                var thumb = Math.Max(14, (float)page * page / (page + limit));
                var top = header + (page - thumb) * scrollOffset / limit;
                using (var brush = new SolidBrush(Color.FromArgb(125, Muted)))
                    g.FillRectangle(brush, SurfaceWidth - 8, top, 3, thumb);
            }
            return mascotTileVisible;
        }

        private void DrawCard(Graphics g, DisplayRow item, int x, int y, int width, DateTimeOffset now)
        {
            var name = item.DisplayName ?? (item.Row.Label == "Gemini" ? "Gemini CLI" : item.Row.Label);
            var displayName = SmallUi && name == "Claude CLI · Pro" ? "Claude Pro" :
                SmallUi && name == "Gemini 데스크톱" ? "Gemini 앱" : name;
            var accent = ProviderColor(item.DefaultName ?? name);
            var tile = new RectangleF(x + .5f, y + .5f, width - 1, CardHeight - 1);
            var contentWidth = width - MeterInset * 2;
            var columnWidth = (contentWidth - CardGap) / 2;
            var bars = gaugeMode == GaugeMode.Bar;
            using (var shape = Rounded(tile, 13))
            using (var fill = new LinearGradientBrush(tile, bars ? widgetColors.BarPanelTop : widgetColors.PanelTop,
                bars ? widgetColors.BarPanel : widgetColors.Panel, LinearGradientMode.Vertical))
            using (var outline = new Pen(widgetColors.Frame))
            {
                g.FillPath(fill, shape);
                if (!bars && !SmallUi)
                    using (var texture = new TextureBrush(grain, WrapMode.Tile)) g.FillPath(texture, shape);
                g.DrawPath(outline, shape);
            }
            var saved = item.Snapshot;
            var historical = IsLastKnown(saved, item.Detail, now.ToUnixTimeSeconds());
            var status = saved == null ? item.Status : (historical ? "최근 " : "확인 ") + item.Status;
            int statusWidth;
            using (var format = StringFormat.GenericTypographic)
                statusWidth = Math.Min(84, 1 + (int)Math.Ceiling(g.MeasureString(status, secondary, int.MaxValue, format).Width));
            var statusX = x + width - 10 - statusWidth;
            DrawProviderGlyph(g, GlyphFor(item, name), accent, x + 18.5f, y + 19.5f);
            DrawText(g, displayName, label, Foreground, x + 30, y + 10, statusX - x - 34);
            DrawText(g, status, secondary, historical ? Low : SupportingText, statusX, y + 13, statusWidth);
            if (saved != null || item.Detail != null)
            {
                var checkedText = saved == null ? "" : "마지막 확인 " + DateTimeOffset.FromUnixTimeSeconds(saved.Checked)
                    .ToLocalTime().ToString("M월 d일 HH:mm:ss", Korean);
                var details = item.Detail == null ? checkedText : saved == null ? item.Detail :
                    item.Detail + Environment.NewLine + checkedText;
                targets.Add(new HoverTarget(new RectangleF(x + 10, y, width - 20, 39), details));
            }
            var firstCaption = item.FirstCaption == null ? "5시간 남음" : item.FirstCaption + " 남음";
            var secondCaption = item.SecondCaption == null ? "주간 남음" : item.SecondCaption + " 남음";
            var first = item.Row.FiveHours;
            var second = item.Row.Week;
            var other = item.Row.Other;
            var otherCaption = "기타 한도";
            var onlyOneCustom = item.Custom && (string.IsNullOrEmpty(item.FirstCaption) || string.IsNullOrEmpty(item.SecondCaption));
            if (onlyOneCustom)
            {
                var useFirst = !string.IsNullOrEmpty(item.FirstCaption);
                other = useFirst ? first : second;
                otherCaption = useFirst ? firstCaption : secondCaption;
                first = second = null;
            }
            var single = onlyOneCustom || other != null && first == null && second == null;
            if (bars)
            {
                using (var divider = new Pen(Color.FromArgb(112, widgetColors.Track)))
                    g.DrawLine(divider, x + MeterInset, y + 34, x + width - MeterInset, y + 34);
                DrawWindow(g, item, single ? other : first,
                    new RectangleF(x + MeterInset, y + 39, contentWidth, 48), now, single ? otherCaption : firstCaption);
                if (!single)
                    DrawWindow(g, item, second, new RectangleF(x + MeterInset, y + 91, contentWidth, 48), now, secondCaption);
                return;
            }
            if (single)
            {
                DrawWindow(g, item, other,
                    new RectangleF(x + (width - columnWidth) / 2, y + 38, columnWidth, 107), now, otherCaption);
                return;
            }
            using (var divider = new Pen(Color.FromArgb(112, widgetColors.Track)))
            {
                g.DrawLine(divider, x + MeterInset, y + 34, x + width - MeterInset, y + 34);
                g.DrawLine(divider, x + width / 2f, y + 52, x + width / 2f, y + 127);
            }
            DrawWindow(g, item, first,
                new RectangleF(x + MeterInset, y + 38, columnWidth, 107), now, firstCaption);
            DrawWindow(g, item, second,
                new RectangleF(x + MeterInset + columnWidth + CardGap, y + 38, columnWidth, 107), now, secondCaption);
        }

        private static Color ProviderColor(string name)
        {
            if (name.IndexOf("Ultra", StringComparison.OrdinalIgnoreCase) >= 0) return Color.FromArgb(182, 167, 232);
            if (name.StartsWith("Claude", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(226, 170, 138);
            if (name.StartsWith("Gemini", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(142, 180, 235);
            return Accent;
        }

        private static Bitmap CreateGrain()
        {
            const int side = 64;
            var tile = new Bitmap(side, side, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var noise = new Random(2603);
            for (var y = 0; y < side; y++)
                for (var x = 0; x < side; x++)
                {
                    var value = noise.Next(-5, 6);
                    var tone = value > 0 ? 255 : 0;
                    tile.SetPixel(x, y, Color.FromArgb(Math.Abs(value), tone, tone, tone));
                }
            return tile;
        }

        private void DrawWindow(Graphics g, DisplayRow row, QuotaWindow quota, RectangleF area, DateTimeOffset now,
            string caption)
        {
            var reset = quota != null && quota.Reset.HasValue ?
                (DateTimeOffset?)DateTimeOffset.FromUnixTimeSeconds(quota.Reset.Value) : null;
            var expired = reset.HasValue && reset.Value <= now;
            var percent = quota == null ? null : quota.Percent;
            var amount = quota == null ? null : quota.Amount;
            var value = expired ? "갱신 필요" : percent.HasValue
                ? percent.Value.ToString("0.#", CultureInfo.InvariantCulture) + "%"
                : amount.HasValue ? amount.Value.ToString("0.##", CultureInfo.InvariantCulture) : "—";
            var color = expired ? Low : !percent.HasValue && !amount.HasValue ? SupportingText :
                percent == 0 ? Empty : percent.HasValue && percent < 20 ? Low : Foreground;
            var progress = expired ? null : percent;
            var bars = gaugeMode == GaugeMode.Bar;
            var remaining = quota == null ? "정보 없음" : expired ? "초기화 시각 지남" : !reset.HasValue ? "초기화 미제공" :
                (bars ? "초기화 " : "") + (quota.Approximate ? "약 " : "") + Remaining(reset.Value, now, bars);
            var captionFont = SmallUi ? compactCaption : secondary;
            if (bars)
            {
                DrawAligned(g, caption, captionFont, SupportingText, new RectangleF(area.X, area.Y + 2, area.Width - 79, 19),
                    StringAlignment.Near);
                DrawFittedText(g, value, expired || value.Length > 6 ? label : SmallUi ? compactBarNumber : barNumber,
                    progress >= 20 ? Accent : color, new RectangleF(area.Right - 80, area.Y - 2, 80, 24),
                    alignment: StringAlignment.Far);
                DrawMeterBar(g, new RectangleF(area.X, area.Y + 23, area.Width, SmallUi ? 8 : 7), progress, quota != null);
                DrawAligned(g, remaining, captionFont, SupportingText,
                    new RectangleF(area.X, area.Y + 32, area.Width, 19), StringAlignment.Near);
            }
            else
            {
                var ring = new RectangleF(area.X + (area.Width - 62) / 2f, area.Y + 5, 62, 62);
                DrawGauge(g, ring, progress, quota != null, SmallUi ? 6.5f : 5.5f);
                DrawFittedText(g, value, expired || value.Length > 6 ? captionFont :
                    SmallUi && value.Length <= 5 ? compactNumber : number, color, ring, 6);
                DrawAligned(g, caption, captionFont, Foreground, new RectangleF(area.X - 4, area.Y + 71, area.Width + 8, 18));
                DrawFittedText(g, remaining, captionFont, SupportingText,
                    new RectangleF(area.X - 4, area.Y + 89, area.Width + 8, 18));
            }
            if (quota == null) return;
            var checkedAt = DateTimeOffset.FromUnixTimeSeconds(row.Snapshot.Checked).ToLocalTime();
            targets.Add(new HoverTarget(area,
                (reset.HasValue ? "초기화 " + (quota.Approximate ? "약 " : "") +
                    reset.Value.ToLocalTime().ToString("M월 d일 (ddd) HH:mm:ss", Korean) : "초기화 시각 미제공") +
                Environment.NewLine + "마지막 확인 " + checkedAt.ToString("M월 d일 HH:mm", Korean)));
        }

        private void DrawGauge(Graphics g, RectangleF ring, double? percent, bool hasQuota, float stroke)
        {
            using (var recessed = new Pen(widgetColors.GaugeWell, stroke + 2.5f))
            using (var track = new Pen(hasQuota ? widgetColors.Track : widgetColors.MissingTrack, stroke))
            {
                g.DrawEllipse(recessed, ring);
                g.DrawEllipse(track, ring);
            }
            if (!percent.HasValue || percent <= 0) return;
            var angle = (float)(Math.Min(100, percent.Value) * 3.6);
            using (var gradient = MeterGradient(ring, percent.Value, 48))
            using (var bloom = new Pen(Color.FromArgb(35, MeterColor(percent.Value)), stroke + 3) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var value = new Pen(gradient, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (angle >= 360)
                {
                    g.DrawEllipse(bloom, ring);
                    g.DrawEllipse(value, ring);
                }
                else
                {
                    g.DrawArc(bloom, ring, -90, angle);
                    g.DrawArc(value, ring, -90, angle);
                }
            }
        }

        private void DrawMeterBar(Graphics g, RectangleF track, double? percent, bool hasQuota)
        {
            using (var border = Rounded(RectangleF.Inflate(track, 0, 1), 4))
            using (var rim = new SolidBrush(widgetColors.GaugeWell)) g.FillPath(rim, border);
            using (var path = Rounded(track, 3.5f))
            using (var baseColor = new SolidBrush(hasQuota ? widgetColors.Track : widgetColors.MissingTrack)) g.FillPath(baseColor, path);
            if (hasQuota)
                using (var tick = new Pen(Color.FromArgb(30, Foreground)))
                    for (var step = 1; step <= 3; step++)
                    {
                        var x = track.Left + track.Width * step / 4;
                        g.DrawLine(tick, x, track.Top + 1, x, track.Bottom - 1);
                    }
            if (!percent.HasValue || percent <= 0) return;
            var visible = track;
            visible.Width = Math.Max(2, track.Width * (float)Math.Min(100, percent.Value) / 100);
            using (var fill = Rounded(visible, 3.5f))
            using (var gradient = MeterGradient(visible, percent.Value, 0)) g.FillPath(gradient, fill);
        }

        private static Color MeterColor(double percent)
        {
            return percent >= 20 ? Accent : Low;
        }

        private LinearGradientBrush MeterGradient(RectangleF bounds, double percent, float angle)
        {
            return new LinearGradientBrush(bounds, percent >= 20 ? widgetColors.GaugeStart : Color.FromArgb(218, 136, 69),
                MeterColor(percent), angle);
        }

        private static void DrawAligned(Graphics g, string text, Font font, Color color, RectangleF bounds,
            StringAlignment alignment = StringAlignment.Center)
        {
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat
            {
                Alignment = alignment,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap,
                Trimming = StringTrimming.EllipsisCharacter
            })
                g.DrawString(text, font, brush, bounds, format);
        }

        private static void DrawFittedText(Graphics g, string text, Font font, Color color, RectangleF bounds,
            float inset = 0, StringAlignment alignment = StringAlignment.Center)
        {
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment = alignment,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap
            })
            {
                var width = g.MeasureString(text, font, new SizeF(1024, bounds.Height), format).Width;
                var maxWidth = bounds.Width - 2 * inset;
                if (width <= maxWidth)
                {
                    g.DrawString(text, font, brush, bounds, format);
                    return;
                }
                using (var fitted = new Font(font.FontFamily, font.Size * maxWidth / width, font.Style, GraphicsUnit.Pixel))
                    g.DrawString(text, fitted, brush, bounds, format);
            }
        }

        private static string Remaining(DateTimeOffset reset, DateTimeOffset now, bool includeDate)
        {
            var left = reset - now;
            if (left.TotalMinutes > 1439)
                return reset.ToLocalTime().ToString(includeDate ? "M'/'d (ddd) HH:mm" : "ddd HH:mm", Korean);
            var minutes = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
            if (minutes < 60) return minutes + "분 뒤";
            return minutes % 60 == 0 ? minutes / 60 + "시간 뒤" :
                minutes / 60 + "시간 " + minutes % 60 + "분 뒤";
        }

        private static void DrawText(Graphics g, string text, Font font, Color color, int x, int y, int width)
        {
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat(StringFormat.GenericTypographic)
            {
                FormatFlags = StringFormatFlags.NoWrap,
                Trimming = StringTrimming.EllipsisCharacter
            })
                g.DrawString(text, font, brush, new RectangleF(x, y, width, font.Size + 10), format);
        }

        private static GraphicsPath Rounded(RectangleF bounds, float radius)
        {
            var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            var shape = new GraphicsPath();
            shape.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            shape.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            shape.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            shape.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            shape.CloseFigure();
            return shape;
        }

        private void ShowContextMenu()
        {
            menu.Show(this, new Point(settingsButton.Right, settingsButton.Bottom + Pixels(4)), ToolStripDropDownDirection.BelowLeft);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var target = TargetAt(e.Location);
            Cursor = target != null && target.Link != null ? Cursors.Hand : Cursors.Default;
            var text = target == null ? null : target.Text;
            if (hoverText == text) return;
            hoverText = text;
            tip.SetToolTip(this, text);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            pressedLink = null;
            if (e.Button != MouseButtons.Left) return;
            var target = TargetAt(e.Location);
            if (target != null) pressedLink = target.Link;
            if (e.Y >= Pixels(CompactToolbar ? 49 : 60)) return;
            ReleaseCapture();
            SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var link = pressedLink;
            pressedLink = null;
            if (e.Button != MouseButtons.Left || link == null) return;
            var target = TargetAt(e.Location);
            if (target != null && link.Equals(target.Link) && !TryOpenResetLink(link))
                MessageBox.Show(this, "기본 브라우저에서 링크를 열지 못했습니다.", "리셋 트래커",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private HoverTarget TargetAt(Point point)
        {
            var x = point.X / scale;
            var y = point.Y / scale;
            if (y < HeaderHeight)
                return mascotBadgeTarget != null && mascotBadgeTarget.Area.Contains(x, y) ? mascotBadgeTarget : null;
            return y >= HeaderHeight + PageHeight ? null : targets.FirstOrDefault(target => target.Area.Contains(x, y));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.F5) RefreshWidget();
            if (e.KeyCode == Keys.Apps || (e.Shift && e.KeyCode == Keys.F10)) ShowContextMenu();
            if (e.KeyCode == Keys.PageUp) ScrollCards(-PageHeight);
            if (e.KeyCode == Keys.PageDown) ScrollCards(PageHeight);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollCards(-e.Delta * 48 / 120);
        }

        private void ScrollCards(int change)
        {
            var offset = Math.Max(0, Math.Min(ScrollLimit, scrollOffset + change));
            if (offset == scrollOffset) return;
            scrollOffset = offset;
            pressedLink = null;
            Cursor = Cursors.Default;
            hoverText = null;
            tip.SetToolTip(this, null);
            Invalidate();
        }
        private enum GaugeMode { Ring, Bar }
        private enum HeaderGlyph { Refresh, Resets, Settings, Fold, Close }

        private sealed class GaugeOption : RadioButton
        {
            private readonly GaugeMode mode;
            private bool hovered;
            internal float UiScale = 1;
            internal SurfaceColors Colors = SurfaceColors.Basic;

            internal GaugeOption(GaugeMode mode, string name)
            {
                this.mode = mode;
                Text = name;
                AccessibleName = name + " 게이지";
                Cursor = Cursors.Hand;
                Appearance = Appearance.Button;
                FlatStyle = FlatStyle.Flat;
                UseVisualStyleBackColor = false;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnCheckedChanged(EventArgs e)
            {
                base.OnCheckedChanged(e);
                Invalidate();
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                hovered = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                hovered = false;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Colors.Rail);
                g.ScaleTransform(UiScale, UiScale);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var rect = new RectangleF(.5f, .5f, Width / UiScale - 1, Height / UiScale - 1);
                var color = Checked ? Accent : hovered ? Foreground : SupportingText;
                using (var shape = Rounded(rect, 6))
                using (var fill = new SolidBrush(Checked ? Colors.SelectedGauge : hovered ? Colors.Track : Colors.PanelTop))
                using (var outline = new Pen(Focused && ShowFocusCues ? Accent : Checked ? Colors.Active : Colors.Action))
                using (var icon = new Pen(color, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.FillPath(fill, shape);
                    g.DrawPath(outline, shape);
                    var x = Width / UiScale / 2;
                    var y = Height / UiScale / 2;
                    if (mode == GaugeMode.Ring) g.DrawEllipse(icon, x - 7.5f, y - 7.5f, 15, 15);
                    else
                    {
                        g.DrawLine(icon, x - 8, y - 5, x + 8, y - 5);
                        g.DrawLine(icon, x - 8, y, x + 3, y);
                        g.DrawLine(icon, x - 8, y + 5, x + 6, y + 5);
                    }
                }
            }
        }

        private sealed class HeaderAction : Button
        {
            private readonly HeaderGlyph glyph;
            private bool hovered;
            internal bool Busy;
            internal float UiScale = 1;
            internal SurfaceColors Colors = SurfaceColors.Basic;

            internal HeaderAction(HeaderGlyph glyph, string action)
            {
                this.glyph = glyph;
                AccessibleName = action;
                Text = action;
                Cursor = Cursors.Hand;
                FlatStyle = FlatStyle.Flat;
                UseVisualStyleBackColor = false;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                hovered = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                hovered = false;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Colors.Window);
                g.ScaleTransform(UiScale, UiScale);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var width = Width / UiScale;
                var height = Height / UiScale;
                var rect = new RectangleF(.5f, .5f, width - 1, height - 1);
                var refresh = glyph == HeaderGlyph.Refresh;
                var background = refresh ? (hovered && !Busy ? Colors.RefreshHover : Colors.Refresh) :
                    hovered && glyph == HeaderGlyph.Close ? Color.FromArgb(90, 50, 63) : hovered ? Colors.Track : Colors.PanelTop;
                var color = refresh ? Accent : Foreground;
                using (var shape = Rounded(rect, 8))
                using (var fill = new SolidBrush(background))
                using (var border = new Pen(Focused && ShowFocusCues ? Accent : refresh ? Colors.Active : Colors.Action))
                {
                    g.FillPath(fill, shape);
                    g.DrawPath(border, shape);
                }
                var x = width / 2;
                var y = height / 2;
                using (var pen = new Pen(color, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                using (var brush = new SolidBrush(color))
                {
                    if (refresh && Busy)
                    {
                        g.DrawEllipse(pen, x - 7.5f, y - 7.5f, 15, 15);
                        g.DrawLines(pen, new[] { new PointF(x, y - 4), new PointF(x, y), new PointF(x + 3, y + 2) });
                    }
                    else if (refresh)
                    {
                        g.DrawArc(pen, x - 8, y - 8, 16, 16, 42, 285);
                        g.DrawLines(pen, new[] { new PointF(x + 7, y - 9), new PointF(x + 7, y - 4.5f),
                            new PointF(x + 2.5f, y - 4.5f) });
                    }
                    else if (glyph == HeaderGlyph.Resets)
                    {
                        g.DrawEllipse(pen, x - 8, y - 8, 16, 16);
                        g.DrawLines(pen, new[] { new PointF(x, y - 4.5f), new PointF(x, y), new PointF(x + 3.5f, y + 2) });
                    }
                    else if (glyph == HeaderGlyph.Settings)
                    {
                        for (var i = -1; i <= 1; i++)
                        {
                            var line = y + i * 5.5f;
                            g.DrawLine(pen, x - 8, line, x + 8, line);
                            g.FillEllipse(brush, x + i * 3.5f - 2, line - 2, 4, 4);
                        }
                    }
                    else if (glyph == HeaderGlyph.Fold)
                    {
                        g.DrawLines(pen, new[] { new PointF(x - 5.5f, y - 2.5f), new PointF(x, y + 3),
                            new PointF(x + 5.5f, y - 2.5f) });
                        g.DrawLine(pen, x - 8, y + 7, x + 8, y + 7);
                    }
                    else
                    {
                        g.DrawLine(pen, x - 6.5f, y - 6.5f, x + 6.5f, y + 6.5f);
                        g.DrawLine(pen, x + 6.5f, y - 6.5f, x - 6.5f, y + 6.5f);
                    }
                }
            }

        }

        private sealed class WidgetMenuColors : ProfessionalColorTable
        {
            private readonly SurfaceColors colors;
            internal WidgetMenuColors(SurfaceColors colors) { this.colors = colors; }

            public override Color ToolStripDropDownBackground { get { return colors.Panel; } }
            public override Color ImageMarginGradientBegin { get { return colors.Panel; } }
            public override Color ImageMarginGradientMiddle { get { return colors.Panel; } }
            public override Color ImageMarginGradientEnd { get { return colors.Panel; } }
            public override Color MenuBorder { get { return colors.Frame; } }
            public override Color MenuItemBorder { get { return colors.Frame; } }
            public override Color MenuItemSelected { get { return colors.Track; } }
            public override Color MenuItemSelectedGradientBegin { get { return colors.Track; } }
            public override Color MenuItemSelectedGradientEnd { get { return colors.Track; } }
            public override Color SeparatorDark { get { return colors.Frame; } }
            public override Color SeparatorLight { get { return colors.Frame; } }
        }

        private sealed class WidgetMenuRenderer : ToolStripProfessionalRenderer
        {
            internal WidgetMenuRenderer(SurfaceColors colors = null) : base(new WidgetMenuColors(colors ?? SurfaceColors.Basic)) { }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? Foreground : Muted;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = Muted;
                base.OnRenderArrow(e);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { internal int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    }
}
