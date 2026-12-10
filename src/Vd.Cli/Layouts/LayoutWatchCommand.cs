using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;

namespace Vd.Cli.Layouts;

public sealed class LayoutWatchSettings : MutatingSettings
{
    public const double MinInterval = 0.5;
    public const double MaxInterval = 60;

    [CommandArgument(0, "[FILE]")]
    [Description("Layout file (.vd.yaml, .yaml, or .json) whose window rules to keep applied")]
    public string? File { get; set; }

    [CommandOption("--interval <SECONDS>")]
    [Description("Seconds between two looks at the windows, 0.5 to 60")]
    [DefaultValue(2.0)]
    public double Interval { get; set; } = 2.0;

    [CommandOption("--existing")]
    [Description("Also place the windows that are open now, once each")]
    public bool Existing { get; set; }

    [CommandOption("--create-desktops")]
    [Description("Create a desktop the layout names when a window needs it (otherwise only noted)")]
    public bool CreateDesktops { get; set; }

    [CommandOption("--install")]
    [Description("Start this watch at every sign-in, hidden (a vd-layout-watch.cmd in your Startup folder)")]
    public bool Install { get; set; }

    [CommandOption("--uninstall")]
    [Description("Remove the sign-in autostart")]
    public bool Uninstall { get; set; }

    [CommandOption("--status")]
    [Description("Show whether the sign-in autostart is installed and whether a watch is running")]
    public bool Status { get; set; }

    /// <summary>Used by the autostart entry: start the watch as a hidden background process and return.</summary>
    [CommandOption("--background", IsHidden = true)]
    public bool Background { get; set; }

    /// <summary>Only the watch itself moves windows; installing, the status and the background start do not.</summary>
    public override bool ChangesShell => !DryRun && !Install && !Uninstall && !Status && !Background;

    public override ValidationResult Validate()
    {
        if (new[] { Install, Uninstall, Status }.Count(x => x) > 1)
            return ValidationResult.Error("Pass only one of --install, --uninstall and --status.");
        if ((Uninstall || Status) && File is not null)
            return ValidationResult.Error($"--{(Uninstall ? "uninstall" : "status")} takes no FILE: there is one autostart watch.");
        if (!Uninstall && !Status && string.IsNullOrWhiteSpace(File))
            return ValidationResult.Error("FILE is missing: which layout should vd watch? E.g. 'vd layout watch work.vd.yaml'.");
        if (double.IsNaN(Interval) || Interval < MinInterval || Interval > MaxInterval)
            return ValidationResult.Error($"--interval {Interval.ToString(CultureInfo.InvariantCulture)} is out of range: use {MinInterval.ToString(CultureInfo.InvariantCulture)} to {MaxInterval} seconds.");
        return ValidationResult.Success();
    }
}

/// <summary>
/// Keeps a layout's window rules applied to new windows until Ctrl+C (see <see cref="LayoutWatcher"/>), and manages
/// the sign-in autostart that runs it hidden.
/// </summary>
public sealed class LayoutWatchCommand(
    LayoutWatcher watcher,
    LayoutWatchLock watchLock,
    IWatchAutostart autostart,
    CliRuntime runtime)
    : Command<LayoutWatchSettings>
{
    private static readonly JsonSerializerOptions JsonLines = new(JsonEnvelope.SerializerOptions) { WriteIndented = false };

    /// <param name="Command">The command line the Startup entry runs.</param>
    /// <param name="Running">Whether a 'vd layout watch' runs in this Windows session right now.</param>
    public sealed record StatusResult(string Action, bool Installed, string StartupFile, string? Command, bool Running);

    public sealed record InstallResult(string Action, bool DryRun, string File, string StartupFile, string Command);

    public sealed record UninstallResult(string Action, bool DryRun, bool Removed, string StartupFile);

    public sealed record BackgroundResult(string Action, string File, string Command);

    public override int Execute(CommandContext context, LayoutWatchSettings settings, CancellationToken cancellationToken)
    {
        if (settings.Status)
            return Status();
        if (settings.Uninstall)
            return Uninstall(settings.DryRun);

        var file = Path.GetFullPath(settings.File!);

        // A broken file fails here, not silently at the next sign-in.
        LayoutParser.Load(file);
        var arguments = WatchArguments(file, settings);

        if (settings.Install)
            return Install(file, arguments, settings.DryRun);

        if (settings.Background)
        {
            autostart.StartHidden(arguments);
            var command = CommandLine.Join([.. autostart.Self, .. arguments]);
            runtime.Done(new BackgroundResult("layout.watch.background", file, command),
                $"Watching {Markup.Escape(Path.GetFileName(file))} in the background (no window). Stop it with Task Manager (vd.exe), or sign out.");
            return ExitCodes.Success;
        }

        return Watch(settings, file, cancellationToken);
    }

    private int Watch(LayoutWatchSettings settings, string file, CancellationToken cancellationToken)
    {
        using var held = settings.DryRun ? null : watchLock.Acquire();

        // Ctrl+C ends the watch cleanly: the loop finishes its look, writes the journal and the summary.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            if (stop.IsCancellationRequested)
                return; // a second Ctrl+C ends vd at once
            e.Cancel = true;
            stop.Cancel();
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            var options = new WatchOptions(file, TimeSpan.FromSeconds(settings.Interval), settings.Existing, settings.CreateDesktops, settings.DryRun);
            // A move that failed is logged as it happens; stopping the watch is a success either way.
            watcher.Run(options, Write, stop.Token);
            return ExitCodes.Success;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    /// <summary>A human line per event, or one JSON object per line (JSON Lines) with --json, flushed at once.</summary>
    private void Write(WatchEvent e)
    {
        if (runtime.IsJson)
        {
            var writer = runtime.Out.Profile.Out.Writer;
            writer.WriteLine(JsonSerializer.Serialize(e, JsonLines));
            writer.Flush();
            return;
        }

        if (runtime.Quiet && e.Event is not "failed")
            return;

        var time = $"[grey]{e.Time.ToLocalTime():HH:mm:ss}[/]";
        var line = e.Event switch
        {
            "failed" => $"{time} [red]{Markup.Escape(e.Text)}[/]",
            "note" => $"{time} [yellow]note:[/] {Markup.Escape(e.Text)}",
            _ => $"{time} {Markup.Escape(e.Text)}",
        };
        (e.Event is "failed" or "note" ? runtime.Err : runtime.Out).MarkupLine(line);
    }

    private int Install(string file, IReadOnlyList<string> arguments, bool dryRun)
    {
        var command = (IReadOnlyList<string>)[.. autostart.Self, .. arguments];
        var display = CommandLine.Join(command);
        var result = new InstallResult("layout.watch.install", dryRun, file, autostart.EntryPath, display);
        if (dryRun)
        {
            runtime.Done(result, $"[grey]dry run:[/] would write {Markup.Escape(autostart.EntryPath)} to run at sign-in:\n  {Markup.Escape(display)}");
            return ExitCodes.Success;
        }

        var replaced = autostart.Read() is { } old ? WatchAutostartEntry.CommandOf(old) : null;
        autostart.Write(WatchAutostartEntry.Build(command));
        runtime.Done(result, LayoutFormat.Block(
            $"Installed: from your next sign-in, vd watches {Markup.Escape(Path.GetFileName(file))} in the background.",
            [
                $"  {Markup.Escape(autostart.EntryPath)} runs: {Markup.Escape(display)}",
                .. replaced is null ? Array.Empty<string>() : [$"  [grey]It replaces: {Markup.Escape(replaced)}[/]"],
                $"  [grey]To start it now: vd layout watch {Markup.Escape(CommandLine.Quote(file))}. To remove it: vd layout watch --uninstall.[/]",
            ]));
        return ExitCodes.Success;
    }

    private int Uninstall(bool dryRun)
    {
        var installed = autostart.Read() is not null;
        if (dryRun)
        {
            runtime.Done(new UninstallResult("layout.watch.uninstall", true, installed, autostart.EntryPath), installed
                ? $"[grey]dry run:[/] would delete {Markup.Escape(autostart.EntryPath)}"
                : "[grey]dry run:[/] nothing to remove; no autostart is installed.");
            return ExitCodes.Success;
        }

        var removed = autostart.Remove();
        var running = watchLock.IsHeld()
            ? " A watch that runs now keeps running until you sign out or end it (vd.exe in Task Manager)."
            : string.Empty;
        runtime.Done(new UninstallResult("layout.watch.uninstall", false, removed, autostart.EntryPath), removed
            ? $"Removed the sign-in autostart ({Markup.Escape(autostart.EntryPath)}).{running}"
            : $"Nothing to remove: no autostart is installed.{running}");
        return ExitCodes.Success;
    }

    private int Status()
    {
        var content = autostart.Read();
        var result = new StatusResult(
            "layout.watch.status",
            content is not null,
            autostart.EntryPath,
            content is null ? null : WatchAutostartEntry.CommandOf(content) ?? "(not written by vd)",
            watchLock.IsHeld());

        runtime.Emit(result, console =>
        {
            var grid = new Grid().AddColumn(new GridColumn().NoWrap()).AddColumn();
            grid.AddRow("[grey]Autostart[/]", result.Installed ? "[green]installed[/]" : "not installed");
            grid.AddRow("[grey]Startup file[/]", Markup.Escape(result.StartupFile));
            if (result.Command is not null)
                grid.AddRow("[grey]Runs[/]", Markup.Escape(result.Command));
            grid.AddRow("[grey]Watch running[/]", result.Running ? "[green]yes[/]" : "no");
            console.Write(grid);
        });
        return ExitCodes.Success;
    }

    /// <summary>The arguments of the hidden watch: the file and the options that change what it does.</summary>
    private static IReadOnlyList<string> WatchArguments(string file, LayoutWatchSettings settings)
    {
        var arguments = new List<string> { "layout", "watch", file };
        if (settings.Install)
            arguments.Add("--background");
        if (settings.Interval != 2.0)
            arguments.AddRange(["--interval", settings.Interval.ToString(CultureInfo.InvariantCulture)]);
        if (settings.Existing)
            arguments.Add("--existing");
        if (settings.CreateDesktops)
            arguments.Add("--create-desktops");
        return arguments;
    }
}
