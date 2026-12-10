using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Bridge;
using Vd.Cli.Tabs.Setup;

namespace Vd.Cli.Doctor;

/// <summary>
/// Checks whether vd can talk to the virtual desktop shell on this machine, which interface variant it uses and
/// which features this Windows build has. Always prints the report; exits 6 (unsupported) when vd cannot manage
/// desktops here, so scripts can gate on it.
/// </summary>
public sealed class DoctorCommand(IVirtualDesktopShell shell, ITabBridge bridge, BrowserSetup setup, CliRuntime runtime)
    : Command<GlobalSettings>
{
    /// <param name="Informational">Optional features (browser tabs, features of newer Windows) never make vd unhealthy.</param>
    /// <param name="Warning">Works, but deserves a look (e.g. a build newer than vd knows).</param>
    public sealed record Check(string Name, bool Ok, string Detail, bool Informational = false, bool Warning = false);

    /// <param name="Variant">The interface variant vd talks to (see docs/windows-versions.md); null when unsupported.</param>
    /// <param name="Capabilities">What this build can do; null when vd could not connect.</param>
    public sealed record Result(
        bool Healthy,
        int WindowsBuild,
        int Ubr,
        int MinimumBuild,
        string? Variant,
        ShellCapabilities? Capabilities,
        IReadOnlyList<Check> Checks);

    public override int Execute(CommandContext context, GlobalSettings settings, CancellationToken cancellationToken)
    {
        var build = ShellCompatibility.CurrentBuild;
        var ubr = ShellCompatibility.CurrentUbr;
        var expected = ShellCompatibility.CurrentVariant;
        var checks = new List<Check>
        {
            // The prediction from the build number; the "Shell interface" row says what vd actually connected to.
            new("Windows build", expected is not null, expected is null
                ? $"{build}.{ubr}: {ShellVariants.UnsupportedReason(build) ?? "not supported"}"
                : $"{build}.{ubr}, expected {expected.Releases}, variant {expected.Id} (needs {ShellCompatibility.MinimumBuild}+)"),
        };

        ShellCapabilities? capabilities = null;
        IReadOnlyList<WindowInfo>? windows = null;
        if (expected is not null)
        {
            checks.Add(Probe("Shell interface", () =>
            {
                capabilities = shell.Capabilities;
                return $"variant {capabilities.Variant} connected"
                    + (capabilities.Variant != expected.Id ? $" (not {expected.Id})" : string.Empty)
                    + $"; features: {DiagnosticLog.DescribeFeatures(capabilities)}"
                    + (capabilities.Note is { } note ? $". {note}" : string.Empty);
            }));

            if (capabilities is { UnknownBuild: true } || (capabilities is null && ShellCompatibility.IsNewerThanKnown))
            {
                var allowed = ShellCapabilities.UnknownBuildAllowed();
                checks.Add(new("Newer build", true,
                    $"build {build} is newer than {ShellVariants.NewestKnownBuild}, the newest build vd was checked against; vd reads with variant {expected.Id}, "
                    + (allowed
                        ? $"and changes things because {ShellVariants.AllowUnknownBuildVariable}=1 is set"
                        : $"but changes nothing until you set {ShellVariants.AllowUnknownBuildVariable}=1"),
                    Informational: true, Warning: true));
            }

            if (capabilities is { WindowViews: false })
            {
                checks.Add(new("Window views", true, "unverified on this build, using the public API (no pinning)",
                    Informational: true, Warning: true));
            }

            checks.Add(Probe("Desktop API", () => $"{shell.GetDesktops().Count} desktops"));
            checks.Add(Probe("Window API", () => $"{(windows = shell.GetWindows()).Count} switchable windows"));
        }

        if (capabilities is not null)
        {
            foreach (var feature in ShellCapabilities.AllFeatures)
            {
                var available = capabilities.Supports(feature);
                checks.Add(new(ShellCapabilities.Label(feature), available,
                    available ? "available" : ShellCapabilities.Requirement(feature), Informational: true));
            }
        }

        checks.AddRange(TabChecks(windows));

        var result = new Result(
            checks.Where(c => !c.Informational).All(c => c.Ok),
            build,
            ubr,
            ShellCompatibility.MinimumBuild,
            capabilities?.Variant ?? expected?.Id,
            capabilities,
            checks);
        var failing = checks.Where(c => !c.Ok && !c.Informational).ToList();
        var error = result.Healthy ? null : new JsonError(
            "unsupported",
            $"vd cannot manage virtual desktops here: {string.Join("; ", failing.Select(c => $"{c.Name}: {c.Detail}"))}.",
            Hint(expected),
            ExitCodes.Conflict);

        runtime.Emit(result, console =>
        {
            var table = new Table().Border(TableBorder.Simple).AddColumn("Check").AddColumn("Status").AddColumn("Detail");
            foreach (var check in checks)
            {
                var status = check.Warning ? "[yellow]warn[/]" : check.Ok ? "[green]ok[/]" : check.Informational ? "[grey]off[/]" : "[red]fail[/]";
                table.AddRow(check.Name, status, Markup.Escape(check.Detail));
            }

            console.Write(table);
            console.MarkupLine(result.Healthy ? "[green]vd can manage virtual desktops here.[/]" : "[red]vd cannot manage virtual desktops here.[/]");
        }, error);
        return error?.ExitCode ?? ExitCodes.Success;
    }

    private static string Hint(ShellVariant? expected)
    {
        if (expected is null)
            return $"vd supports Windows 10 1607 / Windows Server 2016 (build {ShellCompatibility.MinimumBuild}) and newer; see docs/windows-versions.md.";
        if (ShellCompatibility.IsNewerThanKnown)
            return ShellCompatibility.ReportHint;
        return "Restart Explorer or sign out and in again, then run 'vd doctor' again. If it keeps failing, report 'vd doctor --json' at https://github.com/JKamsker/VirtualDesktopCli/issues.";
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
