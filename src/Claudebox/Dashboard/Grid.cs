namespace Claudebox.Dashboard;

internal enum Column { Name, Work, Status, For, Context, Background, Expires, About, Issue, Branch, Pr, Folder }

/// <summary>Where a column goes: how far from the left of the grid, and how wide.</summary>
internal readonly record struct Slot(Column Column, int X, int Width);

/// <summary>Works out the session list's columns.</summary>
internal static class Grid
{
    public const int MinWidth = 4, MaxWidth = 200;

    /// <summary>
    /// Each column is as wide as you've made it, or else as wide as what's in it. Spare room goes
    /// between them; if there's too little, the widest of name, about, branch and folder give way first,
    /// and then columns are left off the right.
    /// </summary>
    public static List<Slot> Place(IReadOnlyList<(Column Column, int Content)> columns, IReadOnlyDictionary<Column, int> chosen, int room)
    {
        var widths = columns.Select(c => chosen.TryGetValue(c.Column, out var w) ? Math.Clamp(w, MinWidth, MaxWidth) : Math.Max(MinWidth, c.Content)).ToArray();
        var gaps = columns.Count - 1;

        for (var over = widths.Sum() + gaps * 2 - room; over > 0; over--)
        {
            var widest = -1;
            for (var i = 0; i < widths.Length; i++)
                if (Least(columns[i].Column) is { } least && !chosen.ContainsKey(columns[i].Column) && widths[i] > least
                    && (widest < 0 || widths[i] > widths[widest]))
                    widest = i;
            if (widest < 0)
                break;
            widths[widest]--;
        }

        var gap = gaps == 0 ? 2 : Math.Clamp((room - widths.Sum()) / gaps, 2, 5);
        List<Slot> slots = [];
        var x = 0;
        for (var i = 0; i < widths.Length; i++)
        {
            var width = Math.Min(widths[i], room - x);
            if (width < MinWidth)
                break;
            slots.Add(new Slot(columns[i].Column, x, width));
            x += widths[i] + gap;
        }
        return slots;
    }

    /// <summary>How narrow a column can be squeezed, for the ones that can.</summary>
    private static int? Least(Column column) => column switch
    {
        Column.Name => 12,
        Column.About => 10,
        Column.Branch => 8,
        Column.Folder => 10,
        _ => null,
    };
}
