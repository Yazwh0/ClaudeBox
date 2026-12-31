using System.Runtime.InteropServices;

namespace Claudebox.Live;

/// <summary>
/// Types into the box you write prompts in. It's the only way to give a running Claude one, so it's
/// careful: it looks at the box first in case you're part way through something, and again before
/// pressing Enter.
/// </summary>
internal static class PromptBox
{
    /// <summary>What's in the box, and whether that's only a suggestion of Claude's.</summary>
    internal readonly record struct Contents(string Text, bool CursorAtStart)
    {
        /// <summary>The cursor stays at the start of a suggestion, which goes when you type.</summary>
        public bool IsFree => Text.Length == 0 || CursorAtStart;
    }

    /// <summary>
    /// The box is between two lines right across the screen, starting with ❯. It's the last one, as
    /// prompts you've already sent start the same. Null if there isn't one, such as while Claude is asking something.
    /// </summary>
    internal static Contents? Parse(IReadOnlyList<string> rows, int cursorX, int cursorY)
    {
        for (var top = rows.Count - 2; top > 0; top--)
        {
            if (!rows[top].StartsWith('❯') || !IsLine(rows[top - 1]))
                continue;
            var end = top + 1;
            while (end < rows.Count && !IsLine(rows[end]))
                end++;
            if (end == rows.Count)
                return null;
            var text = string.Join('\n', rows.Skip(top).Take(end - top).Select(r => r.Length > 2 ? r[2..].TrimEnd() : "")).Trim();
            return new Contents(text, cursorY == top && cursorX <= 2);
        }
        return null;

        static bool IsLine(string row) => row.StartsWith("──", StringComparison.Ordinal);
    }

    /// <summary>Whether the box has the prompt and nothing else. A long one scrolls, or shows as [Pasted text].</summary>
    internal static bool Has(Contents box, string prompt)
    {
        var (shown, sent) = (Squash(box.Text), Squash(prompt));
        return shown.Length > 0 && sent.Contains(shown, StringComparison.Ordinal)
            || shown.StartsWith("[Pastedtext#", StringComparison.Ordinal) && shown.IndexOf(']') == shown.Length - 1;

        static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
    }

    public static Contents? Read()
    {
        var screen = CreateFile("CONOUT$", ReadWrite, ShareReadWrite, 0, OpenExisting, 0, 0);
        try
        {
            if (!GetConsoleScreenBufferInfo(screen, out var info))
                return null;
            List<string> rows = [];
            var row = new char[info.Size.X];
            for (var y = info.Window.Top; y <= info.Window.Bottom; y++)
            {
                ReadConsoleOutputCharacter(screen, row, (uint)row.Length, new Coord { X = 0, Y = y }, out var read);
                rows.Add(new string(row, 0, (int)read));
            }
            return Parse(rows, info.Cursor.X, info.Cursor.Y - info.Window.Top);
        }
        finally
        {
            CloseHandle(screen);
        }
    }

    /// <summary>Puts a prompt in the box and sends it. False if it isn't certain that it went in as it should, when it's left there.</summary>
    public static bool Send(string prompt)
    {
        // As a paste, so new lines don't send it early.
        Type($"\e[200~{prompt}\e[201~");
        for (var i = 0; i < 20; i++)
        {
            Thread.Sleep(150);
            if (Read() is { } box && Has(box, prompt))
            {
                Type("\r");
                return true;
            }
        }
        return false;
    }

    private static void Type(string text)
    {
        var input = CreateFile("CONIN$", ReadWrite, ShareReadWrite, 0, OpenExisting, 0, 0);
        try
        {
            var keys = text.Select(c => new KeyRecord { Type = KeyEvent, Down = 1, Repeat = 1, Char = c }).ToArray();
            // All at once if it'll fit, so nothing you type lands in the middle.
            for (var from = 0; from < keys.Length;)
            {
                if (!WriteConsoleInput(input, keys[from..], (uint)(keys.Length - from), out var written) || written == 0)
                    throw new IOException($"Couldn't type into the console (error {Marshal.GetLastPInvokeError()}).");
                from += (int)written;
            }
        }
        finally
        {
            CloseHandle(input);
        }
    }

    private const uint ReadWrite = 0xC0000000, ShareReadWrite = 3, OpenExisting = 3;
    private const ushort KeyEvent = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Coord { public short X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public short Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenInfo { public Coord Size, Cursor; public ushort Attributes; public Rect Window; public Coord Maximum; }

    [StructLayout(LayoutKind.Explicit, Size = 20, CharSet = CharSet.Unicode)]
    private struct KeyRecord
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(4)] public int Down;
        [FieldOffset(8)] public ushort Repeat;
        [FieldOffset(14)] public char Char;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
    private static extern nint CreateFile(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll")]
    private static extern bool GetConsoleScreenBufferInfo(nint screen, out ScreenInfo info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "ReadConsoleOutputCharacterW")]
    private static extern bool ReadConsoleOutputCharacter(nint screen, [Out] char[] text, uint length, Coord from, out uint read);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "WriteConsoleInputW")]
    private static extern bool WriteConsoleInput(nint input, KeyRecord[] keys, uint length, out uint written);
}
