namespace Claudebox.Dashboard;

/// <summary>
/// The banner: a name in chunky pixels, two to a cell, with a gradient, a drop shadow and a passing
/// shine. The name is ClaudeBox or one of its many cousins, changing every ten minutes.
/// </summary>
internal static class Logo
{
    private const int LetterHeight = 10;
    public const int Rows = LetterHeight / 2 + 1; // the last is for the shadow

    private static readonly TimeSpan ChangeEvery = TimeSpan.FromMinutes(10);

    /// <summary>In the order they come round. Letters and hyphens only, and only the ones that fit the window are used.</summary>
    internal static readonly string[] Names =
    [
        "CLAUDEBOX", "EL-CLAUDO", "CLAUDETTE", "JEAN-CLAUDE", "CLAUDZILLA", "GASTON", "CLAUDIA", "CLOUSEAU", "CLAUDIUS",
        "MARIE-CLAUDE", "MCCLAUDE", "THIERRY", "CLAUDOSAURUS", "CLAUDINE", "CLAWED", "LE-CLAUDE", "MARCEL", "CLAUDIATOR",
        "MONET", "CLAUDIO", "SANTA-CLAUDE", "CLAUDOVIC", "JACQUES", "VON-CLAUDE", "CLAUDEAU", "DEBUSSY", "CLOD",
        "CLAUDIMIR", "BAPTISTE", "SIR-CLAUDE", "CLAUDELLA", "JEAN-PIERRE", "OBI-WAN-CLAUDE", "CLAWDIA", "FRANCOIS", "CLAUDENSTEIN",
        "O-CLAUDE", "GUSTAVE", "DON-CLAUDIO", "CLAUDE-NINE", "ODETTE", "CLAUDARELLA",
    ];

    /// <summary>The name for now, from those that fit, or null if none do. It goes by the clock, so it's the same in every dashboard.</summary>
    public static string? Name(DateTimeOffset now, int room)
    {
        var fit = Names.Where(n => Width(n) <= room).ToList();
        return fit.Count == 0 ? null : fit[(int)(now.UtcTicks / ChangeEvery.Ticks % fit.Count)];
    }

    /// <summary>Each letter has a gap after it, and the last one's is for the shadow.</summary>
    public static int Width(string name) => name.Sum(c => Letters[c][0].Length + 1);

    public static void Draw(Canvas canvas, string name, int left, int top, int frame)
    {
        var pixels = Enumerable.Range(0, LetterHeight).Select(y => string.Concat(name.Select(c => Letters[c][y] + "."))).ToArray();
        for (var row = 0; row < Rows; row++)
        {
            for (var x = 0; x < pixels[0].Length; x++)
            {
                var upper = Pixel(x, row * 2);
                var lower = Pixel(x, row * 2 + 1);
                if (upper is null && lower is null)
                    continue;
                canvas.Put(left + x, top + row, '▀', upper ?? Theme.Back, lower ?? Theme.Back);
            }
        }

        bool IsSet(int x, int y) => x >= 0 && y is >= 0 and < LetterHeight && pixels[y][x] == '#';

        Rgb? Pixel(int x, int y)
        {
            if (!IsSet(x, y))
                return IsSet(x - 1, y - 1) ? Theme.Shadow : null;

            var colour = Theme.Ramp(y / (double)(LetterHeight - 1));
            // A slanted band of light crosses every few seconds.
            var distance = Math.Abs(x + y - (frame * 3 % 260 - 10));
            return distance < 6 ? Rgb.Lerp(new(255, 255, 255), colour, distance / 6.0) : colour;
        }
    }

    internal static readonly Dictionary<char, string[]> Letters = new()
    {
        ['A'] = [".#####.", "#######", "##...##", "##...##", "#######", "#######", "##...##", "##...##", "##...##", "##...##"],
        ['B'] = ["######.", "#######", "##...##", "##...##", "######.", "######.", "##...##", "##...##", "#######", "######."],
        ['C'] = [".#####.", "#######", "##...##", "##.....", "##.....", "##.....", "##.....", "##...##", "#######", ".#####."],
        ['D'] = ["######.", "#######", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "#######", "######."],
        ['E'] = ["#######", "#######", "##.....", "##.....", "#####..", "#####..", "##.....", "##.....", "#######", "#######"],
        ['F'] = ["#######", "#######", "##.....", "##.....", "#####..", "#####..", "##.....", "##.....", "##.....", "##....."],
        ['G'] = [".#####.", "#######", "##...##", "##.....", "##.....", "##.####", "##.####", "##...##", "#######", ".#####."],
        ['H'] = ["##...##", "##...##", "##...##", "##...##", "#######", "#######", "##...##", "##...##", "##...##", "##...##"],
        ['I'] = ["######", "######", "..##..", "..##..", "..##..", "..##..", "..##..", "..##..", "######", "######"],
        ['J'] = [".....##", ".....##", ".....##", ".....##", ".....##", ".....##", "##...##", "##...##", "#######", ".#####."],
        ['K'] = ["##...##", "##..###", "##.###.", "#####..", "####...", "####...", "#####..", "##.###.", "##..###", "##...##"],
        ['L'] = ["##.....", "##.....", "##.....", "##.....", "##.....", "##.....", "##.....", "##.....", "#######", "#######"],
        ['M'] = ["##.....##", "###...###", "####.####", "#########", "##.###.##", "##..#..##", "##.....##", "##.....##", "##.....##", "##.....##"],
        ['N'] = ["##...##", "###..##", "####.##", "#######", "##.####", "##..###", "##...##", "##...##", "##...##", "##...##"],
        ['O'] = [".#####.", "#######", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "#######", ".#####."],
        ['P'] = ["######.", "#######", "##...##", "##...##", "#######", "######.", "##.....", "##.....", "##.....", "##....."],
        ['Q'] = [".#####.", "#######", "##...##", "##...##", "##...##", "##...##", "##.#.##", "##..###", "#######", ".###.##"],
        ['R'] = ["######.", "#######", "##...##", "##...##", "#######", "######.", "##.##..", "##..##.", "##...##", "##...##"],
        ['S'] = [".#####.", "#######", "##...##", "##.....", "######.", ".######", ".....##", "##...##", "#######", ".#####."],
        ['T'] = ["########", "########", "...##...", "...##...", "...##...", "...##...", "...##...", "...##...", "...##...", "...##..."],
        ['U'] = ["##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "#######", ".#####."],
        ['V'] = ["##...##", "##...##", "##...##", "##...##", "##...##", "##...##", ".##.##.", ".##.##.", "..###..", "...#..."],
        ['W'] = ["##.....##", "##.....##", "##.....##", "##.....##", "##..#..##", "##.###.##", "#########", "####.####", "###...###", "##.....##"],
        ['X'] = ["##...##", "##...##", "###.###", ".#####.", "..###..", "..###..", ".#####.", "###.###", "##...##", "##...##"],
        ['Y'] = ["##....##", "##....##", ".##..##.", ".##..##.", "..####..", "...##...", "...##...", "...##...", "...##...", "...##..."],
        ['Z'] = ["#######", "#######", ".....##", "....##.", "...##..", "..##...", ".##....", "##.....", "#######", "#######"],
        ['-'] = [".....", ".....", ".....", ".....", "#####", "#####", ".....", ".....", ".....", "....."],
    };
}
