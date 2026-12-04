using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private static readonly RectangleF MascotFullCrop = new RectangleF(.148f, .012f, .73f, .954f);
        private static readonly RectangleF MascotFaceCrop = new RectangleF(.30f, .284f, .42f, .30f);
        private SurfaceColors widgetColors = SurfaceColors.Basic;
        private readonly Bitmap[] mascotSprites = new Bitmap[3];
        private HoverTarget mascotBadgeTarget;

        private bool SdSkin { get { return presentation.Skin == "sd"; } }

        private void ApplySkin()
        {
            widgetColors = SdSkin ? SurfaceColors.Sd : SurfaceColors.Basic;
            BackColor = widgetColors.Window;
            gaugeOptions.BackColor = widgetColors.Window;
            ringOption.Colors = barOption.Colors = widgetColors;
            foreach (var button in new[] { refreshButton, resetsButton, settingsButton, foldButton, closeButton })
                button.Colors = widgetColors;
            ScheduleMascotAnimation(DateTimeOffset.UtcNow);
            Invalidate(true);
        }

        private void DrawMascotTile(Graphics g, RectangleF bounds, DateTimeOffset now)
        {
            using (var edge = Rounded(bounds, 13))
            using (var fill = new LinearGradientBrush(bounds, Color.FromArgb(56, 43, 86), Color.FromArgb(27, 19, 48), 90f))
            using (var frame = new Pen(widgetColors.Frame))
            {
                g.FillPath(fill, edge);
                var state = g.Save();
                g.SetClip(edge, CombineMode.Intersect);
                var glowBounds = new RectangleF(bounds.Left + bounds.Width * .11f, bounds.Bottom - 47, bounds.Width * .78f, 53);
                using (var disc = new GraphicsPath())
                {
                    disc.AddEllipse(glowBounds);
                    using (var glow = new PathGradientBrush(disc))
                    {
                        glow.CenterColor = Color.FromArgb(108, 182, 140, 255);
                        glow.SurroundColors = new[] { Color.FromArgb(0, 120, 83, 196) };
                        g.FillEllipse(glow, glowBounds);
                    }
                }
                using (var glint = new Pen(Color.FromArgb(190, 206, 183, 250), 1.1f))
                {
                    DrawMascotGlint(g, glint, bounds.Left + bounds.Width * .18f, bounds.Top + 37, 4);
                    DrawMascotGlint(g, glint, bounds.Right - bounds.Width * .17f, bounds.Top + 27, 5);
                    DrawMascotGlint(g, glint, bounds.Right - bounds.Width * .12f, bounds.Top + 58, 2.5f);
                }
                var character = RectangleF.FromLTRB(bounds.Left + bounds.Width * .26f, bounds.Top + 5, bounds.Right - 7, bounds.Bottom - 6);
                DrawMascotArtwork(g, character, MascotFullCrop, CurrentMascotMood(now));
                var battery = new RectangleF(bounds.Left + bounds.Width * .13f, bounds.Bottom - 75, 33, 54);
                DrawMascotBattery(g, battery, MascotBattery(now));
                var exact = mascotLowest == null ? "—" : mascotLowest.Remaining.ToString("0.#", CultureInfo.InvariantCulture) + "%";
                DrawFittedText(g, exact, secondary, SupportingText, new RectangleF(battery.X - 5, battery.Bottom + 1, battery.Width + 10, 15));
                g.Restore(state);
                g.DrawPath(frame, edge);
            }
            targets.Add(new HoverTarget(bounds, MascotHint(now)));
        }

        private void DrawMascotBadge(Graphics g, DateTimeOffset now)
        {
            var badge = new RectangleF(111, 38.5f, 23, 23);
            using (var fill = new SolidBrush(widgetColors.PanelTop)) g.FillEllipse(fill, badge);
            using (var shape = new GraphicsPath())
            {
                shape.AddEllipse(badge);
                var state = g.Save();
                g.SetClip(shape, CombineMode.Intersect);
                DrawMascotArtwork(g, RectangleF.Inflate(badge, 1, 1), MascotFaceCrop, CurrentMascotMood(now));
                g.Restore(state);
            }
            using (var frame = new Pen(widgetColors.Frame)) g.DrawEllipse(frame, badge);
            DrawMascotBattery(g, new RectangleF(badge.Right + 3, badge.Top + 2, 9, 19), MascotBattery(now));
            mascotBadgeTarget = new HoverTarget(new RectangleF(badge.X, badge.Y, badge.Width + 12, badge.Height), MascotHint(now));
        }

        private static void DrawMascotGlint(Graphics g, Pen pen, float x, float y, float length)
        {
            g.DrawLine(pen, x - length, y, x + length, y);
            g.DrawLine(pen, x, y - length, x, y + length);
        }

        private void DrawMascotArtwork(Graphics g, RectangleF bounds, RectangleF crop, MascotMood mood)
        {
            var index = (int)mood;
            if (mascotSprites[index] == null)
                using (var resource = typeof(Widget).Assembly.GetManifestResourceStream("UsageWidget.Mascot." +
                    mood.ToString().ToLowerInvariant() + ".png"))
                using (var source = new Bitmap(resource)) mascotSprites[index] = new Bitmap(source);

            var sprite = mascotSprites[index];
            var sourceWidth = crop.Width * sprite.Width;
            var sourceHeight = crop.Height * sprite.Height;
            var fit = Math.Min(bounds.Width / sourceWidth, bounds.Height / sourceHeight);
            var width = sourceWidth * fit;
            var height = sourceHeight * fit;
            var dest = new RectangleF(bounds.X + (bounds.Width - width) / 2, bounds.Y + (bounds.Height - height) / 2, width, height);
            var state = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var sourceRect = new RectangleF(crop.X * sprite.Width, crop.Y * sprite.Height, sourceWidth, sourceHeight);
            g.DrawImage(sprite, dest, sourceRect, GraphicsUnit.Pixel);
            g.Restore(state);
        }

        private static void DrawMascotBattery(Graphics g, RectangleF bounds, double? percent)
        {
            var saved = g.Save();
            g.TranslateTransform(bounds.Left, bounds.Top);
            g.ScaleTransform(bounds.Width / 32f, bounds.Height / 50f);
            var cell = new RectangleF(3, 11, 26, 31);
            using (var shell = Rounded(new RectangleF(1, 6, 30, 43), 7))
            using (var rim = new Pen(Color.FromArgb(198, 176, 228), 1.35f))
            using (var metal = new LinearGradientBrush(new RectangleF(1, 6, 30, 43), Color.FromArgb(153, 131, 187),
                Color.FromArgb(56, 46, 79), LinearGradientMode.Horizontal))
            using (var interior = Rounded(cell, 4))
            using (var inner = new SolidBrush(Color.FromArgb(26, 28, 50)))
            {
                g.FillPath(metal, shell);
                g.FillPath(inner, interior);
                if (percent > 0)
                {
                    var fillHeight = cell.Height * (float)percent.Value / 100;
                    var top = cell.Bottom - fillHeight;
                    var clipped = g.Save();
                    g.SetClip(interior, CombineMode.Intersect);
                    var color = percent < MascotLowPercent ? Low : Accent;
                    using (var charge = new LinearGradientBrush(cell, color, Color.FromArgb(255, color.R / 2, color.G / 2, color.B / 2),
                        LinearGradientMode.Vertical))
                    using (var shine = new Pen(Color.FromArgb(210, Foreground), 1.1f))
                    {
                        g.FillRectangle(charge, cell.Left, top, cell.Width, fillHeight);
                        g.DrawLine(shine, cell.Left, top, cell.Right, top);
                    }
                    g.Restore(clipped);
                }
                using (var bolt = new SolidBrush(Color.FromArgb(185, Foreground)))
                    g.FillPolygon(bolt, new[] { new PointF(18, 17), new PointF(9, 28), new PointF(15, 28),
                        new PointF(13, 36), new PointF(23, 24), new PointF(17, 24) });
                g.DrawPath(rim, shell);
            }
            using (var terminal = new SolidBrush(Color.FromArgb(176, 153, 213))) g.FillEllipse(terminal, 8, 1, 16, 8);
            g.Restore(saved);
        }

        private sealed class SurfaceColors
        {
            internal Color Window, WindowBottom, Panel, PanelTop, BarPanel, BarPanelTop, Frame, Track, GaugeStart,
                GaugeWell, MissingTrack, Rail, Action, Active, SelectedGauge, Refresh, RefreshHover,
                OptionsSidebar, OptionsSelected, OptionsSelectedFrame;

            internal static readonly SurfaceColors Basic = new SurfaceColors
            {
                Window = Surface, WindowBottom = SurfaceBottom, Panel = Card, PanelTop = CardTop,
                BarPanel = BarCard, BarPanelTop = BarCardTop, Frame = Border, Track = Widget.Track, GaugeStart = Cyan,
                GaugeWell = Color.FromArgb(16, 22, 31), MissingTrack = Color.FromArgb(45, 55, 68),
                Rail = ModeRail, Action = ActionBorder, Active = ActiveBorder, SelectedGauge = Color.FromArgb(35, 73, 69),
                Refresh = Color.FromArgb(33, 65, 64), RefreshHover = Color.FromArgb(44, 88, 80),
                OptionsSidebar = Color.FromArgb(20, 26, 36), OptionsSelected = Color.FromArgb(35, 65, 65),
                OptionsSelectedFrame = Color.FromArgb(72, 121, 117)
            };

            internal static readonly SurfaceColors Sd = new SurfaceColors
            {
                Window = Color.FromArgb(28, 23, 47), WindowBottom = Color.FromArgb(15, 13, 29),
                Panel = Color.FromArgb(28, 24, 48), PanelTop = Color.FromArgb(49, 40, 76),
                BarPanel = Color.FromArgb(29, 24, 51), BarPanelTop = Color.FromArgb(52, 42, 80),
                Frame = Color.FromArgb(149, 120, 186), Track = Color.FromArgb(76, 65, 111), GaugeStart = Color.FromArgb(165, 221, 249),
                GaugeWell = Color.FromArgb(22, 17, 39), MissingTrack = Color.FromArgb(57, 49, 83),
                Rail = Color.FromArgb(24, 19, 43), Action = Color.FromArgb(119, 94, 158), Active = Color.FromArgb(95, 178, 162),
                SelectedGauge = Color.FromArgb(38, 75, 72), Refresh = Color.FromArgb(37, 67, 65), RefreshHover = Color.FromArgb(51, 91, 85),
                OptionsSidebar = Color.FromArgb(23, 18, 42), OptionsSelected = Color.FromArgb(56, 42, 87),
                OptionsSelectedFrame = Color.FromArgb(145, 116, 190)
            };
        }
    }
}
