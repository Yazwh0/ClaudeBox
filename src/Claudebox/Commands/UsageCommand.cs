using System.Text;
using Claudebox.Live;

namespace Claudebox.Commands;

/// <summary>`cb statusline`: passes what Claude tells a status line on to yours, keeping what cb wants from it.</summary>
internal static class UsageCommand
{
    public static int Handle()
    {
        try
        {
            using var copy = new MemoryStream();
            using (var input = Console.OpenStandardInput())
                input.CopyTo(copy);
            using (var output = Console.OpenStandardOutput())
                output.Write(copy.GetBuffer(), 0, (int)copy.Length);
            if (Environment.GetEnvironmentVariable("CLAUDEBOX_ID") is { Length: > 0 } id)
                Usage.Save(id, Encoding.UTF8.GetString(copy.GetBuffer(), 0, (int)copy.Length));
        }
        catch (Exception e)
        {
            Log.Write($"statusline failed: {e.Message}");
        }
        return 0;
    }
}
