using System;
using System.Collections.Generic;
using System.Linq;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private const int MaximumCardNameLength = 30;
        private List<DisplayRow> allCards = new List<DisplayRow>();

        private sealed class CardChoice
        {
            internal readonly string Key, DefaultName, Name;
            internal readonly bool Hidden;

            internal CardChoice(string key, string defaultName, string name, bool hidden)
            {
                Key = key;
                DefaultName = defaultName;
                Name = name;
                Hidden = hidden;
            }

            public override string ToString()
            {
                var text = Name == DefaultName ? Name : Name + "  (기본 " + DefaultName + ")";
                return Hidden ? text + "  · 숨김" : text;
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
            allCards = list.Select((item, index) => new { item, index, place = order.IndexOf(item.Key) })
                .OrderBy(entry => entry.place < 0 ? int.MaxValue : entry.place)
                .ThenBy(entry => entry.index)
                .Select(entry => entry.item).ToList();
            return allCards.Where(item => !IsCardHidden(item.Key)).ToList();
        }

        private bool IsCardHidden(string key)
        {
            return key != null && presentation.HiddenCards.Contains(key);
        }

        private bool SetCardHidden(string key, bool hidden)
        {
            if (IsCardHidden(key) == hidden) return true;
            var previous = presentation.HiddenCards;
            presentation.HiddenCards = hidden ? previous.Concat(new[] { key }).ToList() :
                previous.Where(entry => entry != key).ToList();
            if (!SavePresentation())
            {
                presentation.HiddenCards = previous;
                return false;
            }
            RebuildRows();
            Invalidate();
            return true;
        }

        private List<CardChoice> CardChoices()
        {
            var seen = new HashSet<string>();
            return allCards.Where(item => seen.Add(item.Key))
                .Select(item => new CardChoice(item.Key, item.DefaultName, CustomCardName(item.Key) ?? item.DefaultName,
                    IsCardHidden(item.Key)))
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
