using System.Runtime.InteropServices;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Bridge;
using Vd.Cli.Tabs.Terminal;

namespace Vd.Cli.Tests;

/// <summary>Error mapping and small pieces of state that commands rely on.</summary>
public sealed class RobustnessTests : IDisposable
{
    private readonly string _hintsFile = Path.Combine(Path.GetTempPath(), "vd-tests", $"hints-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_hintsFile);

    [Theory]
    [InlineData(typeof(UnauthorizedAccessException), "conflict")] // E_ACCESSDENIED: an elevated window
    [InlineData(typeof(ArgumentException), "shell_error")] // E_INVALIDARG
    [InlineData(typeof(NotImplementedException), "shell_error")] // E_NOTIMPL
    [InlineData(typeof(COMException), "shell_error")]
    [InlineData(typeof(SEHException), "shell_error")]
    public void Shell_call_failures_of_every_com_flavor_are_classified_not_internal(Type exception, string kind)
    {
        var thrown = (Exception)Activator.CreateInstance(exception)!;

        var shell = Assert.Throws<CliException>(() => ComVirtualDesktopShell.Call<int>(() => throw thrown));
        var terminal = Assert.Throws<CliException>(() => UiaTerminalTabs.Ui<int>("read the Terminal tab", () => throw thrown));

        Assert.Equal(kind, shell.Kind);
        Assert.Equal(kind, terminal.Kind);
        if (kind == "conflict")
            Assert.Contains("elevated", shell.Hint);
    }

    [Fact]
    public void Active_terminal_ids_carry_their_window_handle()
    {
        var query = TabSelector.Parse("terminal:0x1A2B:active");

        Assert.Equal(TabQueryKind.Id, query.Kind);
        Assert.Equal((nint)0x1A2B, query.Handle);
        Assert.Equal(0, TabSelector.Parse("terminal:0x1A2B:2").Handle);
        Assert.Equal(ExitCodes.Usage, Assert.Throws<CliException>(() => TabSelector.Parse("terminal:nope:active")).ExitCode);
    }

    [Fact]
    public void Window_hints_keep_recent_pairs_even_when_their_ids_are_low()
    {
        var hints = new FileWindowHints(_hintsFile);
        hints.Remember("edge", Enumerable.Range(1000, FileWindowHints.Capacity).ToDictionary(id => id, id => (nint)id));

        // The browser restarted and numbers its windows from the start again.
        hints.Remember("edge", new Dictionary<int, nint> { [5] = 0x5005 });

        var reloaded = new FileWindowHints(_hintsFile).Get("edge");
        Assert.Equal(FileWindowHints.Capacity, reloaded.Count);
        Assert.Equal((nint)0x5005, reloaded[5]);
        Assert.False(reloaded.ContainsKey(1000));
    }

    [Fact]
    public void Window_hints_from_an_older_vd_are_started_over()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_hintsFile)!);
        File.WriteAllText(_hintsFile, """{"edge":{"7":4660}}""");

        Assert.Empty(new FileWindowHints(_hintsFile).Get("edge"));
    }

    [Fact]
    public void A_refused_pipe_only_means_elevation_when_vd_runs_elevated()
    {
        var refused = CliException.Browser("The browser extension did not answer 'info'.", null, new UnauthorizedAccessException());

        Assert.True(PipeTabBridge.IsBlockedByElevation(refused, elevated: true));
        Assert.False(PipeTabBridge.IsBlockedByElevation(refused, elevated: false));
        Assert.False(PipeTabBridge.IsBlockedByElevation(CliException.Browser("timeout", null, new TimeoutException()), elevated: true));
    }

    [Fact]
    public void Window_hints_tolerate_null_entries()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_hintsFile)!);
        File.WriteAllText(_hintsFile, """{"edge":null,"chrome":{"3":null,"4":{"Handle":4660,"Seen":1}}}""");

        var hints = new FileWindowHints(_hintsFile);
        Assert.Empty(hints.Get("edge"));
        Assert.Equal((nint)4660, hints.Get("chrome")[4]);

        hints.Remember("edge", new Dictionary<int, nint> { [1] = 0x5001 });
        var reloaded = new FileWindowHints(_hintsFile);
        Assert.Equal((nint)0x5001, reloaded.Get("edge")[1]);
        Assert.Equal((nint)4660, reloaded.Get("chrome")[4]);
    }

    [Fact]
    public void A_hints_file_that_could_not_be_read_is_not_overwritten()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_hintsFile)!);
        new FileWindowHints(_hintsFile).Remember("chrome", new Dictionary<int, nint> { [4] = 0x4004 });
        var before = File.ReadAllText(_hintsFile);

        var hints = new FileWindowHints(_hintsFile);
        using (new FileStream(_hintsFile, FileMode.Open, FileAccess.Read, FileShare.None)) // another vd holds it
        {
            Assert.Empty(hints.Get("edge"));
        }

        hints.Remember("edge", new Dictionary<int, nint> { [1] = 0x5001 });

        Assert.Equal(before, File.ReadAllText(_hintsFile)); // Chrome's pairs survive
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(_hintsFile)!, Path.GetFileName(_hintsFile) + ".*.tmp"));
    }
}
