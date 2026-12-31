using System.Runtime.CompilerServices;

namespace Claudebox.Tests;

/// <summary>Keeps tests out of your own cb folder.</summary>
internal static class TestHome
{
    [ModuleInitializer]
    internal static void Set()
    {
        var home = Path.Combine(Path.GetTempPath(), "claudebox-tests", $"home-{Environment.ProcessId}");
        Directory.CreateDirectory(home);
        Environment.SetEnvironmentVariable("CLAUDEBOX_HOME", home);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Directory.Delete(home, recursive: true);
            }
            catch (IOException)
            {
                // It's in the temporary folder anyway.
            }
        };
    }
}
