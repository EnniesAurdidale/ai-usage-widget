using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace UsageWidget
{
    // Small original glyphs that hint at each model family; they are drawn in code, not copied logos.
    internal sealed partial class Widget
    {
        private enum ProviderGlyph { Dot, Claude, Gemini, Gpt, Antigravity }

        private static ProviderGlyph GlyphFor(DisplayRow item, string name)
        {
            var key = item.Custom ? name : item.DefaultName ?? name;
            if (key == Quotas.AntigravitySharedLabel) return ProviderGlyph.Antigravity;
            if (Mentions(key, "claude")) return ProviderGlyph.Claude;
            if (Mentions(key, "gemini")) return ProviderGlyph.Gemini;
            if (Mentions(key, "codex") || Mentions(key, "gpt") || Mentions(key, "openai")) return ProviderGlyph.Gpt;
            if (Mentions(key, "antigravity")) return ProviderGlyph.Antigravity;
            return ProviderGlyph.Dot;
        }

        private static bool Mentions(string text, string word)
        {
            return text != null && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void DrawProviderGlyph(Graphics g, ProviderGlyph glyph, Color color, float cx, float cy)
        {
            const float r = 6.5f;
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(cx, cy);
            switch (glyph)
            {
                case ProviderGlyph.Claude:
                    // Radial burst: twelve rounded rays of alternating length.
                    using (var pen = new Pen(color, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        for (var i = 0; i < 12; i++)
                        {
                            var angle = Math.PI * 2 * i / 12 - Math.PI / 2;
                            var outer = i % 2 == 0 ? r : r * .72f;
                            var dx = (float)Math.Cos(angle);
                            var dy = (float)Math.Sin(angle);
                            g.DrawLine(pen, dx * 1.6f, dy * 1.6f, dx * outer, dy * outer);
                        }
                    break;
                case ProviderGlyph.Gemini:
                    // Four-point sparkle with concave sides.
                    using (var path = new GraphicsPath())
                    {
                        var points = new[] { new PointF(0, -r - .5f), new PointF(r, 0), new PointF(0, r + .5f), new PointF(-r, 0) };
                        for (var i = 0; i < 4; i++)
                        {
                            var from = points[i];
                            var to = points[(i + 1) % 4];
                            path.AddBezier(from, new PointF(from.X * .3f + to.X * .08f, from.Y * .3f + to.Y * .08f),
                                new PointF(to.X * .3f + from.X * .08f, to.Y * .3f + from.Y * .08f), to);
                        }
                        path.CloseFigure();
                        var bounds = new RectangleF(-r, -r - .5f, r * 2, r * 2 + 1);
                        using (var fill = new LinearGradientBrush(bounds, color, Blend(color, Color.FromArgb(196, 160, 240), .55f), 45f))
                            g.FillPath(fill, path);
                    }
                    break;
                case ProviderGlyph.Gpt:
                    // Interlaced rosette: three rounded loops turned 60 degrees apart.
                    using (var pen = new Pen(color, 1.35f))
                        for (var i = 0; i < 3; i++)
                        {
                            var turn = g.Save();
                            g.RotateTransform(60 * i);
                            using (var loop = Rounded(new RectangleF(-r + .4f, -2.6f, (r - .4f) * 2, 5.2f), 2.6f))
                                g.DrawPath(pen, loop);
                            g.Restore(turn);
                        }
                    break;
                case ProviderGlyph.Antigravity:
                    // Rising arch.
                    using (var pen = new Pen(color, 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    using (var path = new GraphicsPath())
                    {
                        path.AddBezier(-r + .6f, r - .8f, -r * .45f, -r * .2f, -r * .25f, -r + .8f, 0, -r + .8f);
                        path.AddBezier(0, -r + .8f, r * .25f, -r + .8f, r * .45f, -r * .2f, r - .6f, r - .8f);
                        g.DrawPath(pen, path);
                    }
                    break;
                default:
                    using (var dot = new SolidBrush(color)) g.FillEllipse(dot, -3.5f, -3.5f, 7, 7);
                    break;
            }
            g.Restore(state);
        }

        private static Color Blend(Color from, Color to, float amount)
        {
            return Color.FromArgb(
                (int)Math.Round(from.R + (to.R - from.R) * amount),
                (int)Math.Round(from.G + (to.G - from.G) * amount),
                (int)Math.Round(from.B + (to.B - from.B) * amount));
        }
    }
}
