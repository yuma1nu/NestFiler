using System.Diagnostics;
using System.Globalization;

namespace FilerApp.Services;

// Opt-in diagnostics: no paths, queries or filenames from the user's session.
internal static class StartupTrace
{
#if DEBUG
    internal static bool Enabled { get; } = Environment.GetEnvironmentVariable("FILERAPP_STARTUP_TRACE") == "1";
#else
    internal static bool Enabled => false;
#endif
    private static readonly Stopwatch clock = Stopwatch.StartNew();
    private static readonly List<string> events = [];
    private static readonly SemaphoreSlim writer = new(1, 1);
    private static double processOffset;
    private static bool started;

    [Conditional("DEBUG")]
    internal static void Mark(string phase)
    {
        if (!Enabled) return;
        if (!started)
        {
            processOffset = (DateTime.UtcNow - Process.GetCurrentProcess().StartTime.ToUniversalTime()).TotalMilliseconds;
            clock.Restart(); started = true;
        }
        events.Add((processOffset + clock.Elapsed.TotalMilliseconds).ToString("F1", CultureInfo.InvariantCulture) + "\t" + phase);
    }

    internal static async Task SaveAsync()
    {
        if (!Enabled) return;
        var snapshot = events.ToArray();
        await writer.WaitAsync();
        try
        {
            await Task.Run(() => File.WriteAllLines(Path.Combine(AppLog.DataDirectory, "startup.tsv"), snapshot));
        }
        finally { writer.Release(); }
    }
}
