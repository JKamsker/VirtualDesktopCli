using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Bridge;
using Vd.Cli.Tabs.Setup;

namespace Vd.Cli.Doctor;

/// <summary>Checks whether vd can talk to the virtual desktop shell on this machine. Always exits 0.</summary>
public sealed class DoctorCommand(IVirtualDesktopShell shell, ITabBridge bridge, BrowserSetup setup, CliRuntime runtime)
    : Command<GlobalSettings>
{
    /// <param name="Informational">Optional features (browser tabs) never make vd unhealthy.</param>
    public sealed record Check(string Name, bool Ok, string Detail, bool Informational = false);

    public sealed record Result(bool Healthy, int WindowsBuild, int MinimumBuild, IReadOnlyList<Check> Checks);

    public override int Execute(CommandContext context, GlobalSettings settings, CancellationToken cancellationToken)
    {
        var checks = new List<Check>
        {
            new("Windows build", ShellCompatibility.IsSupported,
                $"{ShellCompatibility.CurrentBuild} (needs {ShellCompatibility.MinimumBuild}+)"),
        };

        if (ShellCompatibility.IsSupported)
        {
            checks.Add(Probe("Desktop API", () => $"{shell.GetDesktops().Count} desktops"));
            checks.Add(Probe("Window API", () => $"{shell.GetWindows().Count} switchable windows"));
        }

        checks.AddRange(TabChecks());

        var result = new Result(checks.Where(c => !c.Informational).All(c => c.Ok), ShellCompatibility.CurrentBuild, ShellCompatibility.MinimumBuild, checks);
        runtime.Emit(result, console =>
        {
            var table = new Table().Border(TableBorder.Simple).AddColumn("Check").AddColumn("Status").AddColumn("Detail");
            foreach (var check in checks)
            {
                var status = check.Ok ? "[green]ok[/]" : check.Informational ? "[grey]off[/]" : "[red]fail[/]";
                table.AddRow(check.Name, status, Markup.Escape(check.Detail));
            }

            console.Write(table);
            console.MarkupLine(result.Healthy ? "[green]vd can manage virtual desktops here.[/]" : "[red]vd cannot manage virtual desktops here.[/]");
        });
        return ExitCodes.Success;
    }

    private IEnumerable<Check> TabChecks()
    {
        var connected = bridge.Connect();
        foreach (var target in BrowserSetup.Targets.Where(setup.IsInstalled))
        {
            var name = $"Tabs: {TabApps.DisplayName(target.Browser)}";
            var connection = connected.FirstOrDefault(c => c.Info.Browser == target.Browser);
            if (connection is not null)
                yield return new Check(name, true, $"extension {connection.Info.ExtensionVersion} connected", Informational: true);
            else if (setup.IsRegistered(target))
                yield return new Check(name, false, "native host registered; extension not loaded or browser not running", Informational: true);
            else
                yield return new Check(name, false, $"not set up; run 'vd setup {target.Browser}'", Informational: true);
        }
    }

    private static Check Probe(string name, Func<string> probe)
    {
        try
        {
            return new Check(name, true, probe());
        }
        catch (CliException ex)
        {
            return new Check(name, false, ex.Message);
        }
    }
}
