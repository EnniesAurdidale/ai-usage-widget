using System;
using System.Collections.Generic;
using System.Linq;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private const int MaximumCardNameLength = 30;

        private sealed class CardChoice
        {
            internal readonly string Key, DefaultName, Name;

            internal CardChoice(string key, string defaultName, string name)
            {
                Key = key;
                DefaultName = defaultName;
                Name = name;
            }

            public override string ToString()
            {
                return Name == DefaultName ? Name : Name + "  (기본 " + DefaultName + ")";
            }
        }

        private static string DefaultCardName(DisplayRow item)
        {
            return item.DisplayName ?? (item.Row.Label == "Gemini" ? "Gemini CLI" : item.Row.Label);
        }

        private static string CardKey(DisplayRow item)
        {
            return item.Custom ? item.MeterSource : DefaultCardName(item);
        }

        private string CustomCardName(string key)
        {
            string name;
            return key != null && presentation.CardNames.TryGetValue(key, out name) &&
                !string.IsNullOrWhiteSpace(name) ? name : null;
        }

        // Applies the user's names and order; cards the user has not placed keep their built-in order after the placed ones.
        private List<DisplayRow> ApplyCardLayout(List<DisplayRow> list)
        {
            foreach (var item in list)
            {
                item.DefaultName = DefaultCardName(item);
                item.Key = CardKey(item);
                item.DisplayName = CustomCardName(item.Key) ?? item.DisplayName;
            }
            var order = presentation.CardOrder;
            return list.Select((item, index) => new { item, index, place = order.IndexOf(item.Key) })
                .OrderBy(entry => entry.place < 0 ? int.MaxValue : entry.place)
                .ThenBy(entry => entry.index)
                .Select(entry => entry.item).ToList();
        }

        private List<CardChoice> CardChoices()
        {
            var seen = new HashSet<string>();
            return rows.Where(item => seen.Add(item.Key))
                .Select(item => new CardChoice(item.Key, item.DefaultName, CustomCardName(item.Key) ?? item.DefaultName))
                .ToList();
        }

        private bool SetCardOrder(IList<string> visibleOrder)
        {
            var previous = presentation.CardOrder;
            var hidden = previous.Where(key => !visibleOrder.Contains(key));
            presentation.CardOrder = visibleOrder.Concat(hidden).ToList();
            if (!SavePresentation())
            {
                presentation.CardOrder = previous;
                return false;
            }
            RebuildRows();
            Invalidate();
            return true;
        }

        private bool ResetCardOrder()
        {
            var previous = presentation.CardOrder;
            presentation.CardOrder = new List<string>();
            if (!SavePresentation())
            {
                presentation.CardOrder = previous;
                return false;
            }
            RebuildRows();
            Invalidate();
            return true;
        }

        private bool SetCardName(string key, string name)
        {
            name = (name ?? "").Trim();
            if (name.Length > MaximumCardNameLength) name = name.Substring(0, MaximumCardNameLength);
            var previous = new Dictionary<string, string>(presentation.CardNames);
            if (name.Length == 0) presentation.CardNames.Remove(key);
            else presentation.CardNames[key] = name;
            if (!SavePresentation())
            {
                presentation.CardNames = previous;
                return false;
            }
            RebuildRows();
            Invalidate();
            return true;
        }

        private string TrayName(string key, string fallback)
        {
            return CustomCardName(key) ?? fallback;
        }
    }
}
