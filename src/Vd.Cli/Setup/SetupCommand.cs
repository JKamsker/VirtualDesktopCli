using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Bridge;
using Vd.Cli.Tabs.Setup;

namespace Vd.Cli.Setup;

public sealed class SetupSettings : MutatingSettings
{
    /// <summary>Setup registers native hosts and extensions; it never changes desktops or windows.</summary>
    public override bool ChangesShell => false;

    [CommandArgument(0, "[BROWSER]")]
    [Description("Browsers to connect: " + BrowserSetup.Syntax + ". Default: every installed one")]
    public string[] Browsers { get; set; } = [];

    [CommandOption("--remove")]
    [Description("Disconnect instead: unregister vd from the browsers (then remove the extension in the browser)")]
    public bool Remove { get; set; }

    [CommandOption("--no-open")]
    [Description("Only print the steps; do not open the browser or use the clipboard")]
    public bool NoOpen { get; set; }

    [CommandOption("--no-wait")]
    [Description("Do not wait for the extension to connect")]
    public bool NoWait { get; set; }
}

/// <summary>
/// Connects browsers to vd for the tab commands. Registers vd as the extension's native host, then
/// asks each browser to take the extension the nicest way it allows (store prompt, Firefox's install
/// prompt, or the extensions page with the folder path in the clipboard) and waits for it to connect.
/// </summary>
public sealed class SetupCommand(BrowserSetup setup, ITabBridge bridge, ITerminal terminal, CliRuntime runtime)
    : Command<SetupSettings>
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(5);

    public sealed record BrowserStatus(
        string Browser,
        bool Installed,
        bool Registered,
        bool Connected,
        string? ExtensionVersion,
        string Route,
        bool Opened,
        string ExtensionDirectory,
        string HostManifest,
        string? NextStep);

    public sealed record Result(string Action, bool DryRun, string HostExecutable, IReadOnlyList<BrowserStatus> Browsers);

    public override int Execute(CommandContext context, SetupSettings settings, CancellationToken cancellationToken)
    {
        var targets = settings.Browsers.Length > 0
            ? settings.Browsers.Select(BrowserSetup.Parse).Distinct().ToList()
            : BrowserSetup.Targets.Where(setup.IsInstalled).ToList();

        if (targets.Count == 0)
            throw CliException.NotFound("No supported browser is installed.", $"Name one explicitly: vd setup {BrowserSetup.Syntax}.");

        foreach (var target in targets.Where(t => !setup.IsInstalled(t)))
            runtime.Warn($"{TabApps.DisplayName(target.Browser)} does not look installed; registering it anyway.");

        if (settings.Remove)
            return RemoveAll(targets, settings);

        var restarted = new HashSet<string>();
        if (!settings.DryRun)
        {
            setup.InstallHost();
            foreach (var target in targets)
                setup.Install(target);

            // A host of another vd version, or one running outside the setup copy (and so locking the
            // install), keeps running until the browser restarts it. Stopping it makes the extension
            // reconnect within a minute, and the browser then starts the new copy.
            foreach (var outdated in bridge.Connect().Where(c => !setup.IsCurrentHost(c.Info) && targets.Any(t => t.Browser == c.Info.Browser)))
            {
                setup.StopHost(outdated.Info.HostProcessId);
                restarted.Add(outdated.Info.Browser);
            }

            if (restarted.Count > 0)
                setup.RemoveOtherHosts(attempts: 10);
        }

        var connected = ConnectedVersions();
        var opened = new HashSet<string>();

        // Opening browsers and the clipboard are for a person at the keyboard, never for scripts.
        var interactive = !settings.DryRun && !settings.NoOpen && !runtime.IsJson && !runtime.Quiet;
        var canWait = interactive && !settings.NoWait && terminal.CanPrompt;

        foreach (var target in targets.Where(t => !connected.ContainsKey(t.Browser)))
        {
            if (restarted.Contains(target.Browser))
            {
                if (canWait && WaitFor(target, "reconnect to the updated helper", cancellationToken) is { } updated)
                    connected[target.Browser] = updated;
                continue;
            }

            if (!interactive)
                continue;

            if (Ask(target))
                opened.Add(target.Browser);

            if (canWait && opened.Contains(target.Browser))
            {
                runtime.Err.MarkupLine($"[bold]{TabApps.DisplayName(target.Browser)}:[/] {Markup.Escape(Instructions(target, opened: true))}");
                if (WaitFor(target, "connect", cancellationToken) is { } version)
                    connected[target.Browser] = version;
            }
        }

        var statuses = targets.Select(t => Status(t, connected, opened.Contains(t.Browser), restarted.Contains(t.Browser), settings.DryRun)).ToList();
        Render(new Result("setup", settings.DryRun, setup.HostExecutable, statuses), settings);
        return ExitCodes.Success;
    }

    private int RemoveAll(IReadOnlyList<SetupTarget> targets, SetupSettings settings)
    {
        if (!settings.DryRun)
        {
            foreach (var target in targets)
                setup.Remove(target);
        }

        var statuses = targets.Select(t => new BrowserStatus(
            t.Browser, setup.IsInstalled(t), setup.IsRegistered(t), false, null, setup.RouteFor(t).ToString(), false,
            setup.ExtensionDirectory(t.Flavor), setup.HostManifestPath(t.Flavor),
            $"Remove 'vd tabs bridge' in {t.ExtensionsPage}")).ToList();
        Render(new Result("setup.remove", settings.DryRun, setup.HostExecutable, statuses), settings);
        return ExitCodes.Success;
    }

    /// <summary>Browsers whose extension talks to a host of this vd version.</summary>
    private Dictionary<string, string> ConnectedVersions() =>
        bridge.Connect()
            .Where(c => setup.IsCurrentHost(c.Info))
            .GroupBy(c => c.Info.Browser)
            .ToDictionary(g => g.Key, g => g.First().Info.ExtensionVersion);

    /// <summary>Prepares the user's next step (browser page, clipboard); returns false when the browser cannot be found.</summary>
    private bool Ask(SetupTarget target)
    {
        if (setup.BrowserPath(target) is not { } browser)
            return false;

        switch (setup.RouteFor(target))
        {
            case InstallRoute.Store:
                setup.Launch(browser, target.StorePage!);
                break;
            case InstallRoute.Unpacked:
                // Chromium refuses its internal pages (edge://extensions) from the command line and
                // opens an empty window instead, so only the clipboard is prepared here.
                setup.CopyToClipboard(setup.ExtensionDirectory(target.Flavor));
                break;
            case InstallRoute.SignedAddOn:
                setup.Launch(browser, setup.SignedAddOn!);
                break;
            default:
                setup.CopyToClipboard(Path.Combine(setup.ExtensionDirectory(target.Flavor), "manifest.json"));
                setup.Launch(browser, target.ExtensionsPage);
                break;
        }

        return true;
    }

    private string? WaitFor(SetupTarget target, string what, CancellationToken cancellationToken)
    {
        var name = TabApps.DisplayName(target.Browser);
        var deadline = DateTime.UtcNow + WaitLimit;
        string? version = null;

        runtime.Err.Status().Start($"Waiting for {name} to {what} (Ctrl+C to stop waiting)…", _ =>
        {
            while (DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
            {
                if (ConnectedVersions().TryGetValue(target.Browser, out version))
                    return;
                cancellationToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(1));
            }
        });

        cancellationToken.ThrowIfCancellationRequested();
        runtime.Err.MarkupLine(version is null
            ? $"[yellow]{name} did not connect within {WaitLimit.TotalMinutes:0} minutes.[/] Run 'vd setup {target.Browser}' to try again."
            : $"[green]{name} connected[/] (extension {Markup.Escape(version)}).");
        return version;
    }

    private BrowserStatus Status(SetupTarget target, IReadOnlyDictionary<string, string> connected, bool opened, bool restarted, bool dryRun)
    {
        var isConnected = connected.TryGetValue(target.Browser, out var version);
        var next = isConnected ? null
            : restarted ? "Updated the helper; the extension reconnects within a minute (nothing to do)."
            : Instructions(target, opened && !dryRun);
        return new BrowserStatus(
            target.Browser,
            setup.IsInstalled(target),
            setup.IsRegistered(target),
            isConnected,
            version,
            setup.RouteFor(target).ToString(),
            opened,
            setup.ExtensionDirectory(target.Flavor),
            setup.HostManifestPath(target.Flavor),
            next);
    }

    private string Instructions(SetupTarget target, bool opened)
    {
        var name = TabApps.DisplayName(target.Browser);
        var folder = setup.ExtensionDirectory(target.Flavor);
        return setup.RouteFor(target) switch
        {
            InstallRoute.Store => opened
                ? $"Click 'Get' on the store page that opened in {name}."
                : $"Install 'vd tabs bridge' from {target.StorePage}, or restart {name} and accept the new extension.",
            InstallRoute.Unpacked => opened
                ? $"In {name}, open {target.ExtensionsPage}, turn on Developer mode, click 'Load unpacked' and paste the folder path from your clipboard ({folder})."
                : $"In {name}, open {target.ExtensionsPage}, turn on Developer mode, click 'Load unpacked' and pick {folder}.",
            InstallRoute.SignedAddOn => opened
                ? "Click 'Add' in Firefox's install prompt."
                : $"Open {setup.SignedAddOn} in Firefox and click 'Add'.",
            _ => (opened
                    ? $"In the about:debugging page that opened: click 'Load Temporary Add-on…' and paste the path from your clipboard ({Path.Combine(folder, "manifest.json")})."
                    : $"Open {target.ExtensionsPage}, click 'Load Temporary Add-on…' and pick {Path.Combine(folder, "manifest.json")}.")
                + $" Firefox forgets it on restart, so run 'vd setup firefox' again after each restart."
                + $" A release that ships a Mozilla-signed {BrowserSetup.SignedAddOnFile} ({BrowserSetup.ReleasesUrl}) installs for good.",
        };
    }

    private void Render(Result result, SetupSettings settings)
    {
        runtime.Emit(result, console =>
        {
            if (runtime.Quiet)
                return;

            if (settings.DryRun)
            {
                var verb = settings.Remove ? "disconnect" : "connect";
                console.MarkupLine($"[grey]dry run:[/] would {verb} {string.Join(", ", result.Browsers.Select(b => TabApps.DisplayName(b.Browser)))}. Current state:");
            }

            var table = new Table().Border(TableBorder.Simple)
                .AddColumn(new TableColumn("Browser").NoWrap())
                .AddColumn(new TableColumn("Native host").NoWrap())
                .AddColumn(new TableColumn("Extension").NoWrap());
            foreach (var s in result.Browsers)
            {
                table.AddRow(
                    TabApps.DisplayName(s.Browser),
                    s.Registered ? "[green]registered[/]" : "[grey]not registered[/]",
                    s.Connected ? $"[green]connected[/] {Markup.Escape(s.ExtensionVersion ?? string.Empty)}" : "[grey]not connected[/]");
            }

            console.Write(table);

            // Next steps hold long paths; as plain lines they stay copyable instead of wrapping inside a cell.
            var steps = result.Browsers.Where(s => s.NextStep is not null).ToList();
            if (steps.Count > 0)
            {
                console.MarkupLine("[bold]Next:[/]");
                foreach (var s in steps)
                    console.MarkupLine($"  [bold]{TabApps.DisplayName(s.Browser)}:[/] {Markup.Escape(s.NextStep!)}");
            }
            else if (!settings.Remove)
            {
                console.MarkupLine("[green]All set.[/] Try: vd tab list --group-by domain");
            }
        });
    }
}
