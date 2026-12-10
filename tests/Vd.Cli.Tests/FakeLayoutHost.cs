using Vd.Cli.Common;
using Vd.Cli.Layouts;

namespace Vd.Cli.Tests;

/// <summary>
/// Starts nothing: records what a layout would start (on the shared timeline as "launcher: start …") and lets a
/// test make the program's window show up, as the real one would a moment later.
/// </summary>
internal sealed class FakeLauncher(List<string> timeline) : IAppLauncher
{
    public Dictionary<string, string> Programs { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["code"] = @"C:\Tools\VS Code\bin\code.cmd",
        ["notepad"] = @"C:\Windows\notepad.exe",
    };

    public Dictionary<string, string> Browsers { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["edge"] = @"C:\Edge\msedge.exe",
        ["chrome"] = @"C:\Chrome\chrome.exe",
    };

    public string? Default { get; set; } = "edge";

    public CallLog Calls { get; } = new("launcher", timeline);

    public List<LaunchCommand> Started { get; } = [];

    /// <summary>Runs right after a start, e.g. to add the program's window to the fake shell.</summary>
    public Action<LaunchCommand>? OnStart { get; set; }

    public string? FindProgram(string program, string baseDirectory) =>
        Path.IsPathRooted(program) ? program : Programs.GetValueOrDefault(program);

    public string? DefaultBrowser() => Default;

    public string? FindBrowser(string browser) => Browsers.GetValueOrDefault(browser);

    public void Start(LaunchCommand command)
    {
        Started.Add(command);
        Calls.Add($"start {command.Display}");
        OnStart?.Invoke(command);
    }
}

/// <summary>
/// Time that only moves when someone waits: every wait advances <see cref="Now"/> by its delay at once. A test drives
/// the world from <see cref="OnWait"/> and ends a watch by returning false there, as Ctrl+C would.
/// </summary>
internal sealed class FakeClock : IClock
{
    public DateTimeOffset Now { get; private set; } = DateTimeOffset.Now;

    public List<TimeSpan> Waits { get; } = [];

    /// <summary>Called with the 1-based number of each wait, after time moved on; false stops the waiting.</summary>
    public Func<int, bool>? OnWait { get; set; }

    public bool Wait(TimeSpan delay, CancellationToken cancellationToken)
    {
        Waits.Add(delay);
        Now += delay;
        if (cancellationToken.IsCancellationRequested || Waits.Count > 10_000)
            return false;
        return OnWait?.Invoke(Waits.Count) ?? true;
    }
}

/// <summary>The Startup entry in memory; hidden starts are recorded.</summary>
internal sealed class FakeWatchAutostart : IWatchAutostart
{
    public string EntryPath => @"C:\Users\someone\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\vd-layout-watch.cmd";

    public string? Content { get; set; }

    public IReadOnlyList<string> Self { get; } = [@"C:\Users\someone\.dotnet\tools\vd.exe"];

    public List<IReadOnlyList<string>> Hidden { get; } = [];

    public string? Read() => Content;

    public void Write(string content) => Content = content;

    public bool Remove()
    {
        var had = Content is not null;
        Content = null;
        return had;
    }

    /// <summary>What the started vd does: hold the watch lock (as a running watch does), exit, or nothing (still starting).</summary>
    public Func<IReadOnlyList<string>, FakeBackgroundProcess>? OnStartHidden { get; set; }

    public IBackgroundProcess StartHidden(IReadOnlyList<string> arguments)
    {
        Hidden.Add(arguments);
        return OnStartHidden?.Invoke(arguments) ?? new FakeBackgroundProcess();
    }
}

internal sealed class FakeBackgroundProcess : IBackgroundProcess
{
    public bool HasExited { get; set; }

    public int ExitCode { get; set; }

    public void Dispose()
    {
    }
}
