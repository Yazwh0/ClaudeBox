using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Claudebox.Live;

/// <summary>
/// Shows Windows notifications. It uses a notification area icon, there only while one is showing, as
/// the newer kind needs an installed app. Windows sends clicks to a window, so it has a hidden one with
/// a thread to run it.
/// </summary>
internal sealed class Notifier : IDisposable
{
    private readonly BlockingCollection<(string Title, string Text, Action Clicked)?> _requests = [];
    private readonly WindowProcedure _procedure; // kept, or it'd be collected while Windows still calls it
    private Action? _clicked;
    private bool _showing;

    public Notifier()
    {
        _procedure = OnMessage;
        new Thread(Loop) { IsBackground = true, Name = "notifications" }.Start();
    }

    public void Show(string title, string text, Action clicked) => _requests.Add((title, text, clicked));

    /// <summary>Takes the notification away, for when it no longer applies.</summary>
    public void Clear() => _requests.Add(null);

    public void Dispose()
    {
        _requests.CompleteAdding();
        _finished.Wait(TimeSpan.FromSeconds(1));
    }

    private readonly ManualResetEventSlim _finished = new();

    private void Loop()
    {
        try
        {
            var name = $"cb-{Environment.ProcessId}";
            var windowClass = new WindowClass { Procedure = Marshal.GetFunctionPointerForDelegate(_procedure), Name = name };
            RegisterClass(ref windowClass);
            var window = CreateWindowEx(0, name, "", 0, 0, 0, 0, 0, 0, 0, 0, 0);
            while (!_requests.IsCompleted)
            {
                if (_requests.TryTake(out var request, 100))
                {
                    Remove(window);
                    if (request is { } show)
                        Add(window, show.Title, show.Text, show.Clicked);
                }
                while (PeekMessage(out var message, 0, 0, 0, 1))
                    DispatchMessage(ref message);
                if (!_showing)
                    Remove(window);
            }
            Remove(window);
        }
        catch (Exception e)
        {
            // Notifications are an extra: the session has to carry on without them.
            Log.Write($"notifications stopped: {e}");
        }
        finally
        {
            _finished.Set();
        }
    }

    private bool _added;

    private void Add(nint window, string title, string text, Action clicked)
    {
        var data = Data(window);
        data.Flags = MessageFlag | IconFlag | TipFlag | InfoFlag;
        data.Message = Callback;
        data.Icon = LoadIcon(0, ApplicationIcon);
        data.Tip = "ClaudeBox";
        data.Title = Cut(title, 63);
        data.Info = Cut(text, 255) is { Length: > 0 } info ? info : " "; // none at all shows nothing
        _added = _showing = NotifyIcon(AddIcon, ref data);
        _clicked = clicked;
    }

    private void Remove(nint window)
    {
        if (!_added)
            return;
        var data = Data(window);
        NotifyIcon(DeleteIcon, ref data);
        (_added, _showing, _clicked) = (false, false, null);
    }

    private static NotifyData Data(nint window)
    {
        var data = new NotifyData { Window = window, Id = 1, Tip = "", Info = "", Title = "" };
        data.Size = (uint)Marshal.SizeOf<NotifyData>();
        return data;
    }

    private nint OnMessage(nint window, uint message, nint w, nint l)
    {
        if (message == Callback)
        {
            switch ((int)l & 0xffff)
            {
                case BalloonClicked or LeftButtonUp:
                    var clicked = _clicked;
                    _showing = false;
                    try
                    {
                        clicked?.Invoke();
                    }
                    catch (Exception e)
                    {
                        Log.Write($"notification click failed: {e}");
                    }
                    break;
                case BalloonGone:
                    _showing = false;
                    break;
            }
        }
        return DefWindowProc(window, message, w, l);
    }

    internal static string Cut(string text, int length)
    {
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= length ? text : text[..(length - 1)] + "…";
    }

    private const uint AddIcon = 0, DeleteIcon = 2;
    private const uint MessageFlag = 0x1, IconFlag = 0x2, TipFlag = 0x4, InfoFlag = 0x10;
    private const uint Callback = 0x8001;
    private const int BalloonGone = 0x404, BalloonClicked = 0x405, LeftButtonUp = 0x202;
    private const nint ApplicationIcon = 32512;

    private delegate nint WindowProcedure(nint window, uint message, nint w, nint l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? Menu;
        public string Name;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nint W, L;
        public uint Time;
        public int X, Y;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterClassW")]
    private static extern ushort RegisterClass(ref WindowClass windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")]
    private static extern nint CreateWindowEx(uint extended, string name, string title, uint style, int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern nint DefWindowProc(nint window, uint message, nint w, nint l);

    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static extern bool PeekMessage(out Message message, nint window, uint first, uint last, uint remove);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern nint DispatchMessage(ref Message message);

    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern nint LoadIcon(nint instance, nint name);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    private static extern bool NotifyIcon(uint action, ref NotifyData data);
}
