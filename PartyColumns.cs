using System.Globalization;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BrigadePartyStats;

internal sealed class PartyMember
{
    internal PartyMember(string name, IReadOnlyDictionary<StatType, string> values)
    {
        Name = name;
        Values = values;
    }

    internal string Name { get; }
    internal IReadOnlyDictionary<StatType, string> Values { get; }
}

internal sealed class PartyColumns
{
    private const float ColumnWidth = 192f;
    private const float ColumnStep = ColumnWidth + 42f;
    private const float MaxLeftShift = 205f;
    private const float LabelGap = 30f;
    private const float TeammateBrightness = 0.66f;
    private static readonly NumberFormatInfo CommaDecimal = new() { NumberDecimalSeparator = "," };
    private readonly RectTransform background;
    private readonly Vector2 stockBackgroundSize;
    private readonly RectTransform nextPrompt;
    private readonly Vector2 stockNextPromptPosition;
    private readonly PlayerStatEntry[] rows;
    private readonly ValueLayout[] stockValues;
    private readonly TMP_Text[] labels;
    private readonly List<Column> columns = new();
    private bool layoutActive;
    private float leftShift;

    internal PartyColumns(StatPanel_Player panel)
    {
        var root = panel.transform.parent;
        background = root.Find("Background")?.TryCast<RectTransform>();
        if (background == null)
            throw new InvalidOperationException("The game stats background is missing.");
        stockBackgroundSize = background.sizeDelta;
        nextPrompt = root.GetComponent<StatPanelsNavigator>()?.nextPrompt?.transform.TryCast<RectTransform>();
        if (nextPrompt != null)
            stockNextPromptPosition = nextPrompt.anchoredPosition;

        rows = panel.entries.Where(row => row != null && row.valueText != null).ToArray();
        stockValues = rows.Select(row => new ValueLayout(row.valueText)).ToArray();
        labels = rows.Select(row => row.GetComponentsInChildren<TMP_Text>(true)
            .FirstOrDefault(text => text != row.valueText)).ToArray();
    }

    internal void Show(IReadOnlyList<PartyMember> roster)
    {
        if (!layoutActive)
        {
            leftShift = GetLeftShift();
            layoutActive = true;
            for (int i = 0; i < rows.Length; i++)
            {
                var value = rows[i].valueText;
                value.rectTransform.anchoredPosition = stockValues[i].Position - new Vector2(leftShift, 0);
                FitValue(value, stockValues[i].FontSize);
            }
            for (int i = 0; i < columns.Count; i++)
                PositionColumn(columns[i], i);
        }

        while (columns.Count < roster.Count)
            columns.Add(CreateColumn(columns.Count));

        Resize(ColumnStep * (roster.Count - 1) - leftShift);
        for (int i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            bool active = i < roster.Count;
            column.SetActive(active);
            if (!active) continue;

            SetText(column.Header, roster[i].Name);
            for (int rowIndex = 0; rowIndex < column.Values.Length; rowIndex++)
            {
                string value = roster[i].Values.TryGetValue(rows[rowIndex].GetStat(), out string display) ? display : "—";
                SetValue(column.Values[rowIndex], value);
            }
        }
    }

    internal void Hide()
    {
        Resize(0);
        if (layoutActive)
        {
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i] != null && rows[i].valueText != null)
                    stockValues[i].Restore(rows[i].valueText);
            }
            layoutActive = false;
        }
        foreach (var column in columns)
            column.SetActive(false);
    }

    private float GetLeftShift()
    {
        float shift = MaxLeftShift;
        for (int i = 0; i < rows.Length; i++)
        {
            var label = labels[i];
            if (label == null || string.IsNullOrEmpty(label.text)) continue;

            label.ForceMeshUpdate(true);
            var value = rows[i].valueText.rectTransform;
            var labelRight = label.rectTransform.TransformPoint(new Vector3(label.textBounds.max.x, 0, 0));
            float leftEdge = value.rect.xMax - ColumnWidth;
            shift = Mathf.Min(shift, leftEdge - value.InverseTransformPoint(labelRight).x - LabelGap);
        }
        return Mathf.Max(0, shift);
    }

    private void Resize(float extraWidth)
    {
        var offset = new Vector2(extraWidth, 0);
        if (background != null)
            background.sizeDelta = stockBackgroundSize + offset;
        if (nextPrompt != null)
            nextPrompt.anchoredPosition = stockNextPromptPosition + offset;
    }

    private Column CreateColumn(int index)
    {
        float brightness = index == 0 ? 1f : TeammateBrightness;
        var header = CloneText(rows[0].valueText, "Party Player Name", brightness);
        header.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, ColumnWidth);
        header.fontStyle = FontStyles.Normal;
        header.richText = false;
        header.enableAutoSizing = true;
        header.fontSizeMin = 23;
        header.fontSizeMax = 37;
        header.overflowMode = TextOverflowModes.Ellipsis;

        var values = index == 0
            ? Array.Empty<TMP_Text>()
            : rows.Select(row => CloneText(row.valueText, "Party Stat Value", brightness)).ToArray();
        for (int i = 0; i < values.Length; i++)
            FitValue(values[i], stockValues[i].FontSize);

        var column = new Column(header, values);
        PositionColumn(column, index);
        return column;
    }

    private void PositionColumn(Column column, int index)
    {
        float x = index * ColumnStep - leftShift;
        column.Header.rectTransform.anchoredPosition = stockValues[0].Position + new Vector2(x, 57);
        for (int i = 0; i < column.Values.Length; i++)
            column.Values[i].rectTransform.anchoredPosition = stockValues[i].Position + new Vector2(x, 0);
    }

    private static void FitValue(TMP_Text value, float fontSize)
    {
        value.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, ColumnWidth);
        value.enableWordWrapping = false;
        value.fontSizeMin = fontSize * 0.5f;
        value.fontSizeMax = fontSize;
        value.enableAutoSizing = true;
        value.overflowMode = TextOverflowModes.Ellipsis;
    }

    private static TMP_Text CloneText(TMP_Text source, string name, float brightness)
    {
        var clone = Object.Instantiate(source.gameObject, source.transform.parent, false).GetComponent<TMP_Text>();
        clone.gameObject.name = name;
        clone.raycastTarget = false;
        clone.enableWordWrapping = false;
        var color = source.color;
        clone.color = new Color(color.r * brightness, color.g * brightness, color.b * brightness, color.a);
        return clone;
    }

    private static void SetText(TMP_Text text, string value)
    {
        if (text.text != value)
            text.text = value;
    }

    internal static void SetValue(TMP_Text text, string value) => SetText(text, RoundValue(value));

    private static string RoundValue(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;

        var number = value.AsSpan();
        bool percent = number[^1] == '%';
        if (percent) number = number[..^1];

        char sign = value[0];
        if (sign is '+' or '-' or '−') number = number[1..];

        int separator = number.IndexOfAny('.', ',');
        if (separator <= 0) return value;
        var format = number[separator] == ',' ? CommaDecimal : NumberFormatInfo.InvariantInfo;
        if (!decimal.TryParse(number, NumberStyles.AllowDecimalPoint, format, out decimal amount))
            return value;

        decimal rounded = decimal.Round(amount, 0, MidpointRounding.AwayFromZero);
        string prefix = sign == '+' || (rounded != 0 && sign is '-' or '−') ? sign.ToString() : "";
        string suffix = percent ? "%" : "";
        return prefix + rounded.ToString(NumberFormatInfo.InvariantInfo) + suffix;
    }

    private readonly struct ValueLayout
    {
        private readonly Vector2 size;
        private readonly float fontMin;
        private readonly float fontMax;
        private readonly bool autoSize;
        private readonly bool wordWrap;
        private readonly TextOverflowModes overflow;

        internal ValueLayout(TMP_Text value)
        {
            Position = value.rectTransform.anchoredPosition;
            size = value.rectTransform.sizeDelta;
            FontSize = value.fontSize;
            fontMin = value.fontSizeMin;
            fontMax = value.fontSizeMax;
            autoSize = value.enableAutoSizing;
            wordWrap = value.enableWordWrapping;
            overflow = value.overflowMode;
        }

        internal Vector2 Position { get; }
        internal float FontSize { get; }

        internal void Restore(TMP_Text value)
        {
            value.rectTransform.anchoredPosition = Position;
            value.rectTransform.sizeDelta = size;
            value.enableAutoSizing = autoSize;
            value.fontSize = FontSize;
            value.fontSizeMin = fontMin;
            value.fontSizeMax = fontMax;
            value.enableWordWrapping = wordWrap;
            value.overflowMode = overflow;
        }
    }

    private sealed class Column
    {
        internal Column(TMP_Text header, TMP_Text[] values)
        {
            Header = header;
            Values = values;
        }

        internal TMP_Text Header { get; }
        internal TMP_Text[] Values { get; }

        internal void SetActive(bool active)
        {
            if (Header != null && Header.gameObject.activeSelf != active)
                Header.gameObject.SetActive(active);
            foreach (var value in Values)
            {
                if (value != null && value.gameObject.activeSelf != active)
                    value.gameObject.SetActive(active);
            }
        }
    }
}
