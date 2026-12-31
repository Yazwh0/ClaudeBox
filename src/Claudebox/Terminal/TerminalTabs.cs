using System.Runtime.InteropServices;

namespace Claudebox.Terminal;

/// <summary>
/// Finds and switches to Windows Terminal's open tabs. wt.exe can focus a tab by index but can't say
/// what's open, so this reads the tabs through UI Automation, as a screen reader would. It uses the COM
/// API directly because .NET's wrapper needs a Windows-only build, which a dotnet tool can't be.
/// </summary>
internal static class TerminalTabs
{
    /// <summary>A tab, by the window it's in and its place there.</summary>
    internal sealed record Tab(nint Window, int Index, string Title, bool Selected);

    private const string WindowClass = "CASCADIA_HOSTING_WINDOW_CLASS";

    /// <summary>Every tab in every Windows Terminal window, frontmost window first.</summary>
    public static List<Tab> All()
    {
        var tabs = new List<Tab>();
        ForEach((tab, _) => { tabs.Add(tab); return false; });
        return tabs;
    }

    /// <summary>Selects a tab and brings its window to the front. False if the tab has gone.</summary>
    public static bool Switch(Tab wanted)
    {
        var found = false;
        ForEach((tab, item) =>
        {
            // The title can change between listing and switching (it has the status in), so go by place.
            if (tab.Window != wanted.Window || tab.Index != wanted.Index)
                return false;
            item.Select();
            return found = true;
        });
        return found && Activate(wanted.Window);
    }

    /// <summary>Brings a window to the front, restoring it if it's minimised.</summary>
    public static bool Activate(nint window)
    {
        if (IsIconic(window))
            ShowWindow(window, SwRestore);
        if (GetForegroundWindow() == window)
            return true;
        SetForegroundWindow(window);
        // It takes effect asynchronously.
        for (var i = 0; i < 20 && GetForegroundWindow() != window; i++)
            Thread.Sleep(10);
        return GetForegroundWindow() == window;
    }

    public static nint Foreground => GetForegroundWindow();

    /// <summary>
    /// The tab showing a session: its title is the name with an optional status icon in front and
    /// subagent count behind (see TerminalTitle). A tab whose Claude has ended comes last, as
    /// it can still be open beside the one the session was resumed in.
    /// </summary>
    internal static Tab? Find(IEnumerable<Tab> tabs, string name) => tabs
        .Where(t => TerminalTitle.IsFor(t.Title, name))
        .OrderBy(t => t.Title == TerminalTitle.Ended(name))
        .FirstOrDefault();

    /// <summary>Visits each tab until the action returns true.</summary>
    private static void ForEach(Func<Tab, ISelectionItemPattern, bool> visit)
    {
        var automation = (IUIAutomation)new CUIAutomation();
        automation.CreatePropertyCondition(ControlTypeProperty, TabItemControlType, out var isTab);
        foreach (var window in Windows())
        {
            try
            {
                automation.ElementFromHandle(window, out var root);
                root.FindAll(TreeScopeDescendants, isTab, out var items);
                items.GetLength(out var count);
                for (var i = 0; i < count; i++)
                {
                    items.GetElement(i, out var item);
                    item.GetCurrentPropertyValue(NameProperty, out var title);
                    item.GetCurrentPattern(SelectionItemPatternId, out var pattern);
                    if (pattern is not ISelectionItemPattern selection)
                        continue;
                    selection.GetCurrentIsSelected(out var selected);
                    if (visit(new Tab(window, i, title as string ?? "", selected != 0), selection))
                        return;
                }
            }
            catch (COMException)
            {
                // The window or a tab closed while we were looking.
            }
        }
    }

    private static List<nint> Windows()
    {
        var found = new List<nint>();
        var name = new char[64];
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && new string(name, 0, GetClassName(window, name, name.Length)) == WindowClass)
                found.Add(window);
            return true;
        }, 0);
        return found;
    }

    private const int SwRestore = 9;
    private const int NameProperty = 30005;
    private const int ControlTypeProperty = 30003;
    private const int TabItemControlType = 50019;
    private const int SelectionItemPatternId = 10010;
    private const int TreeScopeDescendants = 4;

    private delegate bool EnumWindowsCallback(nint window, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, nint parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, [Out] char[] name, int length);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    // COM finds methods by position, so the ones cb doesn't use are placeholders (_1, _2, ...) that
    // must stay. Everything after the last one used is left out.

    [ComImport, Guid("ff48dba4-60ef-4201-aa87-54103eef594e")]
    private class CUIAutomation;

    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void _1(); void _2(); void _3();
        void ElementFromHandle(nint window, out IElement element);
        void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12();
        void _13(); void _14(); void _15(); void _16(); void _17(); void _18(); void _19(); void _20();
        void CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object value,
            [MarshalAs(UnmanagedType.IUnknown)] out object condition);
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IElement
    {
        void _1(); void _2(); void _3();
        void FindAll(int scope, [MarshalAs(UnmanagedType.IUnknown)] object condition, out IElementArray found);
        void _5(); void _6(); void _7();
        void GetCurrentPropertyValue(int property, [MarshalAs(UnmanagedType.Struct)] out object value);
        void _9(); void _10(); void _11(); void _12(); void _13();
        void GetCurrentPattern(int pattern, [MarshalAs(UnmanagedType.IUnknown)] out object? value);
    }

    [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IElementArray
    {
        void GetLength(out int length);
        void GetElement(int index, out IElement element);
    }

    [ComImport, Guid("a8efa66a-0fda-421a-9194-38021f3578ea"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISelectionItemPattern
    {
        void Select();
        void _2(); void _3();
        void GetCurrentIsSelected(out int selected);
    }
}
