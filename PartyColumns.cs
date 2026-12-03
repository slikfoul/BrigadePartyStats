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
    private const float ColumnGap = 28f;
    private const float TeammateBrightness = 0.66f;
    private readonly RectTransform background;
    private readonly Vector2 stockBackgroundSize;
    private readonly RectTransform nextPrompt;
    private readonly Vector2 stockNextPromptPosition;
    private readonly PlayerStatEntry[] rows;
    private readonly TMP_Text template;
    private readonly List<Column> columns = new();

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
        template = rows[0].valueText;
    }

    internal void Show(IReadOnlyList<PartyMember> roster)
    {
        // The stock frame is mirrored and anchored at its left edge, so increasing its width
        // makes room on the right while preserving the existing labels and local values.
        float step = template.rectTransform.rect.width + ColumnGap;
        while (columns.Count < roster.Count)
            columns.Add(CreateColumn(columns.Count, step));

        Resize(step * (roster.Count - 1));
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
                SetText(column.Values[rowIndex], value);
            }
        }
    }

    internal void Hide()
    {
        Resize(0);
        foreach (var column in columns)
            column.SetActive(false);
    }

    private void Resize(float extraWidth)
    {
        var offset = new Vector2(extraWidth, 0);
        if (background != null)
            background.sizeDelta = stockBackgroundSize + offset;
        if (nextPrompt != null)
            nextPrompt.anchoredPosition = stockNextPromptPosition + offset;
    }

    private Column CreateColumn(int index, float step)
    {
        float brightness = index == 0 ? 1f : TeammateBrightness;
        var header = CloneText(template, "Party Player Name", index * step, 57, brightness);
        header.fontStyle = FontStyles.Normal;
        header.richText = false;
        header.enableAutoSizing = true;
        header.fontSizeMin = 23;
        header.fontSizeMax = 37;
        header.overflowMode = TextOverflowModes.Ellipsis;

        var values = index == 0
            ? Array.Empty<TMP_Text>()
            : rows.Select(row => CloneText(row.valueText, "Party Stat Value", index * step, 0, brightness)).ToArray();
        return new Column(header, values);
    }

    private static TMP_Text CloneText(TMP_Text source, string name, float x, float y, float brightness)
    {
        var clone = Object.Instantiate(source.gameObject, source.transform.parent, false).GetComponent<TMP_Text>();
        clone.gameObject.name = name;
        clone.raycastTarget = false;
        clone.enableWordWrapping = false;
        clone.rectTransform.anchoredPosition = source.rectTransform.anchoredPosition + new Vector2(x, y);
        var color = source.color;
        clone.color = new Color(color.r * brightness, color.g * brightness, color.b * brightness, color.a);
        return clone;
    }

    private static void SetText(TMP_Text text, string value)
    {
        if (text.text != value)
            text.text = value;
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
