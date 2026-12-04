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
            internal Color ConnectorColor = ActionBorder;

            internal TrayIconGuide(TrayMeter[] example)
            {
                this.example = example;
                BackColor = Card;
                TabStop = false;
                AccessibleRole = AccessibleRole.Graphic;
                AccessibleName = "알림 영역 아이콘 예시";
                AccessibleDescription = "막대는 왼쪽부터 " +
                    string.Join(", ", example.Select(meter => string.Join(" ", ServiceLines(meter.Name)))) + " 순서입니다.";
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g = e.Graphics;
                g.ScaleTransform(ClientSize.Width / (float)LogicalWidth, ClientSize.Height / (float)LogicalHeight);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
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
