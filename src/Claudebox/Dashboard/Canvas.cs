using System.Text;
using Claudebox.Terminal;

namespace Claudebox.Dashboard;

internal readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb Lerp(Rgb a, Rgb b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return new((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }

    /// <summary>A colour from the config, or null for none or one that isn't valid.</summary>
    public static Rgb? Parse(string? colour)
    {
        if (colour is null)
            return null;
        try
        {
            var hex = Colours.ToHex(colour);
            return new(Convert.ToByte(hex[1..3], 16), Convert.ToByte(hex[3..5], 16), Convert.ToByte(hex[5..7], 16));
        }
        catch (ConfigException)
        {
            return null;
        }
    }
}

internal readonly record struct Cell(char Char, Rgb Fore, Rgb Back);

/// <summary>A screenful of coloured cells. Only what changed since the last one is sent to the terminal.</summary>
internal sealed class Canvas(int width, int height, Rgb back)
{
    private readonly Cell[] _cells = Enumerable.Repeat(new Cell(' ', back, back), width * height).ToArray();

    public int Width => width;
    public int Height => height;

    public Cell this[int x, int y] => _cells[y * width + x];

    /// <summary>Anything off the edge is ignored. Without a background, the cell keeps the one it has.</summary>
    public void Put(int x, int y, char c, Rgb fore, Rgb? background = null)
    {
        if (x < 0 || y < 0 || x >= width || y >= height)
            return;
        ref var cell = ref _cells[y * width + x];
        cell = new Cell(c, fore, background ?? cell.Back);
    }

    public void Text(int x, int y, string text, Rgb fore, Rgb? background = null)
    {
        for (var i = 0; i < text.Length; i++)
            Put(x + i, y, text[i], fore, background);
    }

    public void Fill(int x, int y, int w, int h, Rgb background)
    {
        for (var row = y; row < y + h; row++)
            for (var column = x; column < x + w; column++)
                Put(column, row, ' ', background, background);
    }

    /// <summary>The escape codes that turn the previous screen into this one (all of it if there's no previous one).</summary>
    public string Changes(Canvas? previous)
    {
        if (previous is not null && (previous.Width != width || previous.Height != height))
            previous = null;

        var output = new StringBuilder();
        (Rgb Fore, Rgb Back)? colours = null;
        for (var y = 0; y < height; y++)
        {
            var next = -1; // where the cursor is on this row, if it's there
            for (var x = 0; x < width; x++)
            {
                var cell = this[x, y];
                if (previous is not null && previous[x, y] == cell)
                    continue;
                if (next != x)
                    output.Append($"\e[{y + 1};{x + 1}H");
                if (colours?.Fore != cell.Fore)
                    output.Append($"\e[38;2;{cell.Fore.R};{cell.Fore.G};{cell.Fore.B}m");
                if (colours?.Back != cell.Back)
                    output.Append($"\e[48;2;{cell.Back.R};{cell.Back.G};{cell.Back.B}m");
                colours = (cell.Fore, cell.Back);
                output.Append(cell.Char);
                next = x + 1;
            }
        }
        return output.ToString();
    }

    /// <summary>
    /// Text made safe to put one character to a cell: control characters become spaces, and
    /// double-width characters and emoji (which would push the rest of the row along) become dots.
    /// </summary>
    public static string Clean(string text)
    {
        var clean = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var v = rune.Value;
            if (Rune.IsControl(rune))
                clean.Append(' ');
            else if (Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.NonSpacingMark
                     or System.Globalization.UnicodeCategory.EnclosingMark or System.Globalization.UnicodeCategory.Format)
                continue;
            else if (v > 0xFFFF || v is >= 0x1100 and <= 0x115F or >= 0x2600 and <= 0x27BF or >= 0x2B00 and <= 0x2BFF
                     or >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3 or >= 0xF900 and <= 0xFAFF
                     or >= 0xFE30 and <= 0xFE6F or >= 0xFF00 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6 or 0x231A or 0x231B)
                clean.Append('·');
            else
                clean.Append((char)v);
        }
        return clean.ToString();
    }

    /// <summary>Text split between words into lines, with an ellipsis if it needs more than there are.</summary>
    public static List<string> Wrap(string text, int width, int lines)
    {
        List<string> wrapped = [];
        text = string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        while (text.Length > 0 && wrapped.Count < lines && width > 0)
        {
            if (text.Length <= width || wrapped.Count == lines - 1)
            {
                wrapped.Add(Fit(text, width));
                break;
            }
            // A word longer than the line is split.
            var end = text.LastIndexOf(' ', width) is var space and > 0 ? space : width;
            wrapped.Add(text[..end]);
            text = text[end..].TrimStart();
        }
        return wrapped;
    }

    /// <summary>One line split between words, keeping its spaces and indent, for text where they matter.</summary>
    public static List<string> WrapLine(string line, int width)
    {
        if (width < 1 || line.Length <= width)
            return [line];
        var indent = Math.Min(line.Length - line.TrimStart().Length, width / 2);
        List<string> wrapped = [];
        while (line.Length > width)
        {
            var end = line.LastIndexOf(' ', width) is var space && space > indent ? space : width;
            wrapped.Add(line[..end]);
            line = new string(' ', indent) + line[end..].TrimStart();
        }
        wrapped.Add(line);
        return wrapped;
    }

    /// <summary>One line cut to the width wherever that falls, so nothing about it changes.</summary>
    public static IEnumerable<string> Split(string line, int width) =>
        line.Length == 0 ? [""] : line.Chunk(Math.Max(1, width)).Select(c => new string(c));

    /// <summary>Cut to fit, with an ellipsis if anything was lost; from the start keeps the end, for paths.</summary>
    public static string Fit(string text, int length, bool fromStart = false) =>
        length <= 0 ? ""
        : text.Length <= length ? text
        : fromStart ? "…" + text[^(length - 1)..]
        : text[..(length - 1)] + "…";
}
