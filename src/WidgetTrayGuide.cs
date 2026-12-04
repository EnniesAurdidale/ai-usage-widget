using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private sealed class TrayIconGuide : Control
        {
            internal const int LogicalWidth = 358;
            internal const int LogicalHeight = 154;
            private const int LineHeight = 15;
            private readonly TrayMeter[] example;
            private bool characterMode;
            internal Color ConnectorColor = ActionBorder;

            internal TrayIconGuide(TrayMeter[] example)
            {
                this.example = example;
                BackColor = Card;
                TabStop = false;
                AccessibleRole = AccessibleRole.Graphic;
                SetCharacterMode(false);
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }

            internal void SetCharacterMode(bool enabled)
            {
                characterMode = enabled;
                AccessibleName = enabled ? "SD 캐릭터 표정 예시" : "알림 영역 막대 아이콘 예시";
                AccessibleDescription = enabled ? "기준 계정의 잔여율로 여유와 집중을 구분합니다. 한도 초기화가 확인되면 미소를 짓습니다." :
                    "막대는 왼쪽부터 " + string.Join(", ", example.Select(meter => string.Join(" ", ServiceLines(meter.Name)))) + " 순서입니다.";
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g = e.Graphics;
                g.ScaleTransform(ClientSize.Width / (float)LogicalWidth, ClientSize.Height / (float)LogicalHeight);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                if (characterMode)
                {
                    DrawCharacterExamples(g);
                    return;
                }
                const int iconSize = 72;
                var enlarged = new RectangleF((LogicalWidth - iconSize) / 2f, 4, iconSize, iconSize);
                DrawTrayGraphic(g, new RectangleF(8, 12, 16, 16), example);
                DrawTrayGraphic(g, enlarged, example);

                using (var caption = WidgetFonts.BoldText(12))
                using (var service = WidgetFonts.BoldText(13))
                using (var connector = new Pen(ConnectorColor, 1.2f) { LineJoin = LineJoin.Round })
                {
                    DrawAligned(g, "알림 영역 예시", caption, SupportingText, new RectangleF(30, 10, 98, 20), StringAlignment.Near);
                    var width = LogicalWidth / (float)example.Length;
                    for (var i = 0; i < example.Length; i++)
                    {
                        var start = enlarged.Left + enlarged.Width * TrayBarCenter(i, example.Length) / TrayGraphicSize;
                        var center = width * (i + .5f);
                        g.DrawLines(connector, new[] { new PointF(start, 78), new PointF(start, 84),
                            new PointF(center, 101), new PointF(center, 105) });
                        using (var dot = new SolidBrush(TrayBarColor(example[i])))
                            g.FillEllipse(dot, center - 2, 104, 4, 4);
                        var lines = ServiceLines(example[i].Name);
                        for (var row = 0; row < lines.Length; row++)
                            DrawFittedText(g, lines[row], row == 2 ? caption : service, row == 2 ? SupportingText : Foreground,
                                new RectangleF(width * i, 109 + LineHeight * row, width, LineHeight), 2);
                    }
                }
            }

            private static void DrawCharacterExamples(Graphics g)
            {
                var moods = new[] { MascotMood.Relaxed, MascotMood.Focused, MascotMood.Reset };
                var titles = new[] { "여유", "집중", "리셋" };
                var labels = new[] { MascotLowPercent + "% 이상", MascotLowPercent + "% 미만", "초기화 확인" };
                var width = LogicalWidth / (float)moods.Length;
                const int iconSize = 64;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                using (var title = WidgetFonts.BoldText(15))
                using (var caption = WidgetFonts.BoldText(12))
                    for (var i = 0; i < moods.Length; i++)
                    {
                        using (var art = MakeTrayCharacterBitmap(iconSize, TrayFace.Ahead, moods[i]))
                            g.DrawImage(art, new RectangleF(width * i + (width - iconSize) / 2, 13, iconSize, iconSize));
                        DrawAligned(g, titles[i], title, Foreground, new RectangleF(width * i, 86, width, 26));
                        DrawAligned(g, labels[i], caption, SupportingText, new RectangleF(width * i, 112, width, 20));
                    }
            }

            private static string[] ServiceLines(string name)
            {
                const string claudeCode = "Claude Code";
                if (name.StartsWith(claudeCode + " ", StringComparison.Ordinal))
                    return new[] { claudeCode, name.Substring(claudeCode.Length + 1) };
                if (name == "Gemini 외부 모델") return new[] { "Gemini", "외부 모델", "(Claude·GPT)" };
                return new[] { name };
            }
        }
    }
}
