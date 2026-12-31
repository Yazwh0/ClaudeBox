using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;

namespace Claudebox.Dashboard;

/// <summary>
/// The terminal while the dashboard has it: the alternate screen, no cursor, and raw input with the
/// mouse reported. Disposing puts everything back.
/// </summary>
internal sealed class TerminalScreen : IDisposable
{
    private readonly nint _input = GetStdHandle(StdInput);
    private readonly nint _output = GetStdHandle(StdOutput);
    private readonly uint _inputMode;
    private readonly uint _outputMode;
    private readonly Encoding _encoding;
    private readonly Stream _stream;
    private readonly BlockingCollection<InputEvent> _events = [];

    public TerminalScreen()
    {
        if (!GetConsoleMode(_input, out _inputMode) || !GetConsoleMode(_output, out _outputMode))
            throw new IOException("The dashboard needs a terminal: its input and output can't be redirected.");

        _encoding = Console.OutputEncoding;
        Console.OutputEncoding = new UTF8Encoding(false);
        _stream = Console.OpenStandardOutput();
        SetConsoleMode(_output, _outputMode | VirtualTerminalProcessing);
        // Extended flags without quick edit, or the mouse would select text. No processed input, so Ctrl+C is a key.
        SetConsoleMode(_input, ExtendedFlags | VirtualTerminalInput);
        // Alternate screen, no cursor, no wrapping, then mouse movement, SGR coordinates and focus.
        Write("\e[?1049h\e[?25l\e[?7l\e[?1003h\e[?1006h\e[?1004h");
        new Thread(ReadInput) { IsBackground = true, Name = "input" }.Start();
    }

    /// <summary>The next event, or null if there isn't one in time.</summary>
    public InputEvent? Read(int milliseconds) => _events.TryTake(out var next, milliseconds) ? next : null;

    /// <summary>True over Remote Desktop, where every change on screen has to be sent.</summary>
    public static bool IsRemote => GetSystemMetrics(RemoteSession) != 0;

    public void Write(string text)
    {
        _stream.Write(Encoding.UTF8.GetBytes(text));
        _stream.Flush();
    }

    /// <summary>Sends a frame for the terminal to show all at once.</summary>
    public void Show(string changes)
    {
        if (changes.Length > 0)
            Write($"\e[?2026h{changes}\e[?2026l");
    }

    public void Dispose()
    {
        Write("\e[?1004l\e[?1006l\e[?1003l\e[?7h\e[0m\e[?25h\e[?1049l");
        SetConsoleMode(_input, _inputMode);
        SetConsoleMode(_output, _outputMode);
        FlushConsoleInputBuffer(_input);
        Console.OutputEncoding = _encoding;
    }

    private void ReadInput()
    {
        var parser = new InputParser();
        var buffer = new char[1024];
        while (ReadConsole(_input, buffer, buffer.Length, out var read, 0) && read > 0)
            foreach (var next in parser.Parse(new string(buffer, 0, read)))
                _events.Add(next);
    }

    private const int StdInput = -10;
    private const int StdOutput = -11;
    private const uint VirtualTerminalProcessing = 0x4;
    private const uint ExtendedFlags = 0x80;
    private const uint VirtualTerminalInput = 0x200;

    private const int RemoteSession = 0x1000;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("kernel32.dll")]
    private static extern nint GetStdHandle(int handle);

    [DllImport("kernel32.dll")]
    private static extern bool GetConsoleMode(nint handle, out uint mode);

    [DllImport("kernel32.dll")]
    private static extern bool SetConsoleMode(nint handle, uint mode);

    [DllImport("kernel32.dll")]
    private static extern bool FlushConsoleInputBuffer(nint handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "ReadConsoleW")]
    private static extern bool ReadConsole(nint handle, [Out] char[] buffer, int length, out int read, nint control);
}
