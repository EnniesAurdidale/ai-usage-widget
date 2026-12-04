using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;

namespace UsageWidget
{
    internal static class WidgetFonts
    {
        private static readonly HashSet<string> Available = GetAvailableFonts();
        private static readonly string TextFamily = Available.Contains("Noto Sans KR") ? "Noto Sans KR" : "Malgun Gothic";
        private static readonly string NumberFamily = Available.Contains("Segoe UI Variable Text") ?
            "Segoe UI Variable Text" : "Segoe UI";
        internal static readonly Font Dialog = BoldText(10f, GraphicsUnit.Point);

        internal static Font BoldText(float size, GraphicsUnit unit = GraphicsUnit.Pixel)
        {
            return new Font(TextFamily, size, FontStyle.Bold, unit);
        }

        internal static Font Metric(float size)
        {
            return new Font(NumberFamily, size, FontStyle.Bold, GraphicsUnit.Pixel);
        }

        private static HashSet<string> GetAvailableFonts()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var installed = new InstalledFontCollection())
                foreach (var family in installed.Families)
                    using (family) names.Add(family.Name);
            return names;
        }
    }
}
