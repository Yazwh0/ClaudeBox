namespace Claudebox.Dashboard;

internal enum Key { None, Up, Down, Left, Right, Home, End, PageUp, PageDown, Delete, Enter, Escape, Tab, BackTab, Backspace, CtrlC }

internal enum MouseAction { Move, Press, Drag, Release, WheelUp, WheelDown }

internal abstract record InputEvent;

/// <summary>A key: a special one, or None and the character typed.</summary>
/// <remarks>Pasted ones are only for typing with: they shouldn't set anything off.</remarks>
internal sealed record KeyInput(Key Key, char Char = '\0', bool Pasted = false) : InputEvent;

/// <summary>The mouse, in cells from the top left (0, 0).</summary>
internal sealed record MouseInput(MouseAction Action, int X, int Y) : InputEvent;

internal sealed record FocusInput(bool Focused) : InputEvent;

/// <summary>
/// Turns what a terminal sends into keys and mouse events. Console.ReadKey drops the mouse,
/// so the dashboard asks the terminal for escape codes instead (see TerminalScreen).
/// </summary>
internal sealed class InputParser
{
    private string _pending = "";
    private bool _pasting;

    public List<InputEvent> Parse(string text)
    {
        var events = new List<InputEvent>();
        text = _pending + text;
        _pending = "";
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c != '\e')
            {
                i++;
                if (_pasting)
                {
                    // Windows ends lines with either or both.
                    if (c == '\r' || c == '\n' && (i < 2 || text[i - 2] != '\r'))
                        events.Add(new KeyInput(Key.None, '\n', Pasted: true));
                    else if (c == '\t' || !char.IsControl(c))
                        events.Add(new KeyInput(Key.None, c == '\t' ? ' ' : c, Pasted: true));
                }
                else if (Plain(c) is { } key)
                    events.Add(key);
                continue;
            }

            // An escape with nothing after it is the Esc key: codes arrive in one piece.
            if (i + 1 >= text.Length || text[i + 1] is not ('[' or 'O'))
            {
                events.Add(new KeyInput(Key.Escape));
                i++;
                continue;
            }

            var end = i + 2;
            while (end < text.Length && text[end] is >= ' ' and < '@')
                end++;
            if (end >= text.Length)
            {
                // A long run of codes can be split between reads.
                _pending = text[i..];
                break;
            }
            var parameters = text[(i + 2)..end];
            if (text[end] == '~' && parameters is "200" or "201")
                _pasting = parameters == "200";
            else if (Code(parameters, text[end]) is { } code)
                events.Add(code);
            i = end + 1;
        }
        return events;
    }

    private static KeyInput? Plain(char c) => c switch
    {
        '\r' or '\n' => new(Key.Enter),
        '\t' => new(Key.Tab),
        '\b' or '\x7f' => new(Key.Backspace),
        '\x03' => new(Key.CtrlC),
        < ' ' => null,
        _ => new(Key.None, c),
    };

    private static InputEvent? Code(string parameters, char final)
    {
        if (parameters.StartsWith('<') && final is 'M' or 'm')
            return Mouse(parameters[1..], pressed: final == 'M');

        return final switch
        {
            'A' => new KeyInput(Key.Up),
            'B' => new KeyInput(Key.Down),
            'C' => new KeyInput(Key.Right),
            'D' => new KeyInput(Key.Left),
            'H' => new KeyInput(Key.Home),
            'F' => new KeyInput(Key.End),
            'Z' => new KeyInput(Key.BackTab),
            'I' => new FocusInput(true),
            'O' => new FocusInput(false),
            '~' => parameters.Split(';')[0] switch
            {
                "1" => new KeyInput(Key.Home),
                "3" => new KeyInput(Key.Delete),
                "4" => new KeyInput(Key.End),
                "5" => new KeyInput(Key.PageUp),
                "6" => new KeyInput(Key.PageDown),
                _ => null,
            },
            _ => null,
        };
    }

    /// <summary>SGR mouse codes: button (plus 32 for moving, 64 for the wheel), column and row from 1.</summary>
    private static MouseInput? Mouse(string parameters, bool pressed)
    {
        var parts = parameters.Split(';');
        if (parts.Length != 3 || !int.TryParse(parts[0], out var button)
            || !int.TryParse(parts[1], out var x) || !int.TryParse(parts[2], out var y))
            return null;

        MouseAction? action = (button & 64) != 0 ? (button & 3) switch { 0 => MouseAction.WheelUp, 1 => MouseAction.WheelDown, _ => null }
            : (button & 32) != 0 ? (button & 3) == 0 ? MouseAction.Drag : MouseAction.Move
            : (button & 3) == 0 ? pressed ? MouseAction.Press : MouseAction.Release
            : null;
        return action is { } a ? new MouseInput(a, x - 1, y - 1) : null;
    }
}
