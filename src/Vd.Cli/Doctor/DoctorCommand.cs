using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Bridge;
using Vd.Cli.Tabs.Setup;

namespace Vd.Cli.Doctor;

/// <summary>
/// Checks whether vd can talk to the virtual desktop shell on this machine. Always prints the report;
/// exits 6 (unsupported) when vd cannot manage desktops here, so scripts can gate on it.
/// </summary>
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

        IReadOnlyList<WindowInfo>? windows = null;
        if (ShellCompatibility.IsSupported)
        {
            checks.Add(Probe("Desktop API", () => $"{shell.GetDesktops().Count} desktops"));
            checks.Add(Probe("Window API", () => $"{(windows = shell.GetWindows()).Count} switchable windows"));
        }

        checks.AddRange(TabChecks(windows));

        var result = new Result(checks.Where(c => !c.Informational).All(c => c.Ok), ShellCompatibility.CurrentBuild, ShellCompatibility.MinimumBuild, checks);
        var failing = checks.Where(c => !c.Ok && !c.Informational).ToList();
        var error = result.Healthy ? null : new JsonError(
            "unsupported",
            $"vd cannot manage virtual desktops here: {string.Join("; ", failing.Select(c => $"{c.Name}: {c.Detail}"))}.",
            ShellCompatibility.IsSupported ? "Restart Explorer or sign out and in again, then run 'vd doctor' again." : $"vd needs Windows 11 build {ShellCompatibility.MinimumBuild} or newer.",
            ExitCodes.Conflict);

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
        }, error);
        return error?.ExitCode ?? ExitCodes.Success;
    }

    /// <param name="windows">Open windows, to tell "not running" from "running without the extension"; null when unknown.</param>
    private IEnumerable<Check> TabChecks(IReadOnlyList<WindowInfo>? windows)
    {
        var connected = bridge.Connect();
        foreach (var target in BrowserSetup.Targets.Where(setup.IsInstalled))
        {
            var display = TabApps.DisplayName(target.Browser);
            var name = $"Tabs: {display}";
            var connection = connected.FirstOrDefault(c => c.Info.Browser == target.Browser);
            var running = windows?.Any(w => w.ProcessName.Equals(TabApps.ProcessName(target.Browser), StringComparison.OrdinalIgnoreCase));

            if (connection is not null)
                yield return new Check(name, true, $"extension {connection.Info.ExtensionVersion} connected", Informational: true);
            else if (!setup.IsRegistered(target))
                yield return new Check(name, false, $"not set up; run 'vd setup {target.Browser}'", Informational: true);
            else if (running == true)
                yield return new Check(name, false, $"{display} is running, but its extension is not connected; run 'vd setup {target.Browser}'", Informational: true);
            else if (running == false)
                yield return new Check(name, false, $"native host registered; {display} is not running", Informational: true);
            else
                yield return new Check(name, false, "native host registered; extension not loaded or browser not running", Informational: true);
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
