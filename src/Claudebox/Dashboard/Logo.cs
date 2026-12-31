namespace Claudebox.Dashboard;

/// <summary>The name in chunky pixels, two to a cell, with a gradient, a drop shadow and a passing shine.</summary>
internal static class Logo
{
    private const string Text = "CLAUDEBOX";
    private const int LetterWidth = 7, LetterHeight = 10;
    public const int Width = 9 * (LetterWidth + 1); // the last gap is for the shadow
    public const int Rows = LetterHeight / 2 + 1;

    private static readonly Dictionary<char, string[]> Letters = new()
    {
        ['C'] = [".#####.", "#######", "##...##", "##.....", "##.....", "##.....", "##.....", "##...##", "#######", ".#####."],
        ['L'] = ["##.....", "##.....", "##.....", "##.....", "##.....", "##.....", "##.....", "##.....", "#######", "#######"],
        ['A'] = [".#####.", "#######", "##...##", "##...##", "#######", "#######", "##...##", "##...##", "##...##", "##...##"],
        ['U'] = ["##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "#######", ".#####."],
        ['D'] = ["######.", "#######", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "#######", "######."],
        ['E'] = ["#######", "#######", "##.....", "##.....", "#####..", "#####..", "##.....", "##.....", "#######", "#######"],
        ['B'] = ["######.", "#######", "##...##", "##...##", "######.", "######.", "##...##", "##...##", "#######", "######."],
        ['O'] = [".#####.", "#######", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "#######", ".#####."],
        ['X'] = ["##...##", "##...##", "###.###", ".#####.", "..###..", "..###..", ".#####.", "###.###", "##...##", "##...##"],
    };

    private static bool IsSet(int x, int y) =>
        x >= 0 && y >= 0 && y < LetterHeight && x / (LetterWidth + 1) < Text.Length && x % (LetterWidth + 1) < LetterWidth
        && Letters[Text[x / (LetterWidth + 1)]][y][x % (LetterWidth + 1)] == '#';

    public static void Draw(Canvas canvas, int left, int top, int frame)
    {
        for (var row = 0; row < Rows; row++)
        {
            for (var x = 0; x < Width; x++)
            {
                var upper = Pixel(x, row * 2, frame);
                var lower = Pixel(x, row * 2 + 1, frame);
                if (upper is null && lower is null)
                    continue;
                canvas.Put(left + x, top + row, '▀', upper ?? Theme.Back, lower ?? Theme.Back);
            }
        }
    }

    private static Rgb? Pixel(int x, int y, int frame)
    {
        if (!IsSet(x, y))
            return IsSet(x - 1, y - 1) ? Theme.Shadow : null;

        var colour = Theme.Ramp(y / (double)(LetterHeight - 1));
        // A slanted band of light crosses every few seconds.
        var distance = Math.Abs(x + y - (frame * 3 % 260 - 10));
        return distance < 6 ? Rgb.Lerp(new(255, 255, 255), colour, distance / 6.0) : colour;
    }
}
