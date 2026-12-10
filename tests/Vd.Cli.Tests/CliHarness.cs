using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Spectre.Console.Cli;
using Spectre.Console.Testing;
using Vd.Cli.Common;
using Vd.Cli.Layouts;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Bridge;
using Vd.Cli.Tabs.Setup;
using Vd.Cli.Tabs.Terminal;

namespace Vd.Cli.Tests;

internal sealed record CliResult(int ExitCode, string Stdout, string Stderr)
{
    public JsonElement Json() => JsonDocument.Parse(Stdout).RootElement;
}

/// <summary>Runs the real command tree against <see cref="FakeShell"/> with captured stdout/stderr.</summary>
internal sealed class CliHarness
{
    public CliHarness()
    {
        Bridge = new FakeTabBridge(Shell);
        Terminal.Calls.Timeline = Shell.Calls.Timeline;
        Journal = new FakeLayoutJournal(Shell.Calls.Timeline);
        Launcher = new FakeLauncher(Shell.Calls.Timeline);
    }

    public FakeShell Shell { get; } = new();

    public FakeTabBridge Bridge { get; }

    public FakeTerminalTabs Terminal { get; } = new();

    public FakeSetupEnvironment Setup { get; } = new();

    public FakeWindowHints Hints { get; } = new();

    public FakeLayoutJournal Journal { get; }

    public FakeLauncher Launcher { get; }

    /// <summary>Waits of apply (launches) and watch advance this clock instantly; nothing sleeps.</summary>
    public FakeClock Clock { get; } = new();

    public FakeWatchAutostart Autostart { get; } = new();

    /// <summary>Its own mutex, like <see cref="Lock"/>.</summary>
    public LayoutWatchLock WatchLock { get; } = new($@"Local\vd-watch-test-{Guid.NewGuid():N}");

    /// <summary>When Windows "started"; set it after an apply to simulate a restart.</summary>
    public SystemBoot Boot { get; } = new();

    /// <summary>Its own mutex, so layout tests of other classes running in parallel never collide.</summary>
    public LayoutLock Lock { get; } = new($@"Local\vd-layout-test-{Guid.NewGuid():N}");

    /// <summary>Diagnostic logs go to a temp folder, never to the real %LOCALAPPDATA%\vd.</summary>
    public string LogDirectory { get; } = Path.Combine(Path.GetTempPath(), "vd-tests", "logs-" + Guid.NewGuid().ToString("N"));

    /// <summary>Every call to the shell, browsers, Terminal and journal, in order, prefixed with its source.</summary>
    public List<string> Timeline => Shell.Calls.Timeline;

    /// <summary>Simulates stdin/stderr being terminals. False by default, like CI.</summary>
    public bool CanPrompt { get; init; }

    /// <summary>Typed into the (stderr) prompt, when <see cref="CanPrompt"/> lets a command ask.</summary>
    public string? PromptAnswer { get; init; }

    /// <summary>Makes the app parse every example in the command tree first, so a stale example fails the run.</summary>
    public bool ValidateExamples { get; init; }

    public CliResult Run(params string[] args)
    {
        var stdout = new TestConsole().Width(200);
        var stderr = new TestConsole().Width(200);
        if (PromptAnswer is not null)
        {
            stderr.Interactive();
            stderr.Input.PushTextWithEnter(PromptAnswer);
        }
        var runtime = new CliRuntime(new FixedConsoles(stdout, stderr)) { Log = new DiagnosticLog(LogDirectory) };
        runtime.Preconfigure(args);

        var services = new ServiceCollection();
        Program.AddServices(services, runtime, new FixedTerminal(CanPrompt));
        services.AddSingleton<IVirtualDesktopShell>(Shell);
        services.AddSingleton<ITabBridge>(Bridge);
        services.AddSingleton<ITerminalTabs>(Terminal);
        services.AddSingleton<ISetupEnvironment>(Setup);
        services.AddSingleton<IWindowHints>(Hints);
        services.AddSingleton<ILayoutJournal>(Journal);
        services.AddSingleton(Boot);
        services.AddSingleton(Lock);
        services.AddSingleton<IAppLauncher>(Launcher);
        services.AddSingleton<IClock>(Clock);
        services.AddSingleton<IWatchAutostart>(Autostart);
        services.AddSingleton(WatchLock);

        var app = new CommandApp(new TypeRegistrar(services));
        app.Configure(config =>
        {
            Program.Configure(config, runtime);
            config.Settings.Console = stdout;
            if (ValidateExamples)
                config.ValidateExamples();
        });

        var exitCode = app.Run(Program.HelpArgs(args));
        return new CliResult(exitCode, stdout.Output, stderr.Output);
    }

    private sealed class FixedConsoles(IAnsiConsole stdout, IAnsiConsole stderr) : IConsoleFactory
    {
        public IAnsiConsole Create(bool stderrStream, bool noColor) => stderrStream ? stderr : stdout;
    }

    private sealed class FixedTerminal(bool canPrompt) : ITerminal
    {
        public bool CanPrompt => canPrompt;
    }
}
