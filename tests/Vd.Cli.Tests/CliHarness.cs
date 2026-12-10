using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Spectre.Console.Cli;
using Spectre.Console.Testing;
using Vd.Cli.Common;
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
    }

    public FakeShell Shell { get; } = new();

    public FakeTabBridge Bridge { get; }

    public FakeTerminalTabs Terminal { get; } = new();

    public FakeSetupEnvironment Setup { get; } = new();

    public FakeWindowHints Hints { get; } = new();

    /// <summary>Simulates stdin/stderr being terminals. False by default, like CI.</summary>
    public bool CanPrompt { get; init; }

    /// <summary>Makes the app parse every example in the command tree first, so a stale example fails the run.</summary>
    public bool ValidateExamples { get; init; }

    public CliResult Run(params string[] args)
    {
        var stdout = new TestConsole().Width(200);
        var stderr = new TestConsole().Width(200);
        var runtime = new CliRuntime(new FixedConsoles(stdout, stderr));
        runtime.Preconfigure(args);

        var services = new ServiceCollection();
        Program.AddServices(services, runtime, new FixedTerminal(CanPrompt));
        services.AddSingleton<IVirtualDesktopShell>(Shell);
        services.AddSingleton<ITabBridge>(Bridge);
        services.AddSingleton<ITerminalTabs>(Terminal);
        services.AddSingleton<ISetupEnvironment>(Setup);
        services.AddSingleton<IWindowHints>(Hints);

        var app = new CommandApp(new TypeRegistrar(services));
        app.Configure(config =>
        {
            Program.Configure(config, runtime);
            config.Settings.Console = stdout;
            if (ValidateExamples)
                config.ValidateExamples();
        });

        var exitCode = app.Run(args);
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
