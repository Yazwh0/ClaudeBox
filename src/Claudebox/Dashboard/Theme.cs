using Claudebox.Registry;

namespace Claudebox.Dashboard;

internal static class Theme
{
    public static readonly Rgb Back = new(9, 8, 16);
    public static readonly Rgb Shadow = new(48, 22, 74);
    public static readonly Rgb Text = new(205, 208, 224);
    public static readonly Rgb Bright = new(255, 255, 255);
    public static readonly Rgb Dim = new(112, 112, 142);
    public static readonly Rgb Faint = new(58, 56, 84);
    public static readonly Rgb Cyan = new(84, 224, 255);
    public static readonly Rgb Violet = new(150, 92, 255);
    public static readonly Rgb Magenta = new(255, 72, 184);
    public static readonly Rgb Error = new(255, 92, 92);
    public static readonly Rgb Good = new(96, 232, 150);
    public static readonly Rgb Hot = new(255, 176, 48);

    /// <summary>The house gradient: cyan through violet to magenta.</summary>
    public static Rgb Ramp(double t) => t < 0.5 ? Rgb.Lerp(Cyan, Violet, t * 2) : Rgb.Lerp(Violet, Magenta, t * 2 - 1);

    public static Rgb Status(string status) => status switch
    {
        SessionStatus.Attention or SessionStatus.Asking => Hot,
        SessionStatus.Failed => Error,
        SessionStatus.Busy or SessionStatus.Command or SessionStatus.Editing or SessionStatus.Compacting => Good,
        SessionStatus.Waiting or SessionStatus.Running => Cyan,
        SessionStatus.Idle => new(110, 150, 190),
        SessionStatus.Interrupted => new(190, 140, 90),
        _ => Dim,
    };
}
