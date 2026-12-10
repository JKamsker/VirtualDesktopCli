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
    [Description("Show whether the sign-in autostart is installed, whether a watch is running, and its log")]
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
        if (Background && DryRun)
            return ValidationResult.Error("--background starts a real watch that moves windows, so it does not go with --dry-run. To see what it would do, run 'vd layout watch FILE --dry-run' in a terminal.");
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
    IClock clock,
    CliRuntime runtime)
    : Command<LayoutWatchSettings>
{
    /// <summary>How long <c>--background</c> waits for the started watch to take the watch lock (or to fail).</summary>
    public static readonly TimeSpan BackgroundStart = TimeSpan.FromSeconds(5);

    public static readonly TimeSpan BackgroundPoll = TimeSpan.FromMilliseconds(250);

    private static readonly JsonSerializerOptions JsonLines = new(JsonEnvelope.SerializerOptions) { WriteIndented = false };

    private readonly WatchLog _log = new(runtime.Log.Directory, clock);

    /// <param name="Command">The command line the Startup entry runs.</param>
    /// <param name="Running">Whether a 'vd layout watch' runs in this Windows session right now (it holds the watch lock).</param>
    /// <param name="Log">The watch log written last (a running watch writes today's), or null when there is none.</param>
    public sealed record StatusResult(string Action, bool Installed, string StartupFile, string? Command, bool Running, string? Log);

    public sealed record InstallResult(string Action, bool DryRun, string File, string StartupFile, string Command);

    public sealed record UninstallResult(string Action, bool DryRun, bool Removed, string StartupFile);

    /// <param name="Confirmed">The started watch holds the watch lock; false when it was still starting after <see cref="BackgroundStart"/>.</param>
    public sealed record BackgroundResult(string Action, string File, string Command, string Log, bool Confirmed);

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
            return Background(file, arguments, cancellationToken);

        return Watch(settings, file, cancellationToken);
    }

    /// <summary>
    /// Starts the hidden watch and reports only what it saw: the watch took the lock (it runs), the process ended
    /// (it failed; its log says why), or neither within <see cref="BackgroundStart"/> (still starting, a warning).
    /// </summary>
    private int Background(string file, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var log = _log.CurrentPath;
        if (watchLock.IsHeld())
        {
            throw CliException.Conflict(
                $"A 'vd layout watch' is running in this Windows session already, so no second one was started for {Path.GetFileName(file)}.",
                $"See it with 'vd layout watch --status' (its log: {log}). To watch another file, end it first (vd.exe in Task Manager).");
        }

        var command = CommandLine.Join([.. autostart.Self, .. arguments]);
        runtime.Trace($"watch: starting {command}");
        using var child = autostart.StartHidden(arguments);

        var deadline = clock.Now + BackgroundStart;
        while (!watchLock.IsHeld())
        {
            if (child.HasExited)
            {
                throw CliException.Conflict(
                    $"The background watch of {Path.GetFileName(file)} ended right after it started (exit code {child.ExitCode}), so nothing is watching.",
                    $"Its log says why: {log}. Or run 'vd layout watch {CommandLine.Quote(file)}' in a terminal to see it fail.");
            }

            if (clock.Now >= deadline || !clock.Wait(BackgroundPoll, cancellationToken))
            {
                runtime.Warn($"The background watch has not confirmed within {BackgroundStart.TotalSeconds:0}s that it runs. Check 'vd layout watch --status' in a moment, and its log {log}.");
                runtime.Done(new BackgroundResult("layout.watch.background", file, command, log, false),
                    $"Started a background watch of {Markup.Escape(Path.GetFileName(file))} (no window); it is still starting. Log: {Markup.Escape(log)}");
                return ExitCodes.Success;
            }
        }

        runtime.Done(new BackgroundResult("layout.watch.background", file, command, log, true),
            $"Watching {Markup.Escape(Path.GetFileName(file))} in the background (no window). Log: {Markup.Escape(log)}. Stop it with Task Manager (vd.exe), or sign out.");
        return ExitCodes.Success;
    }

    private int Watch(LayoutWatchSettings settings, string file, CancellationToken cancellationToken)
    {
        // A real watch logs every event to a file too; the hidden one of the autostart has nowhere else to say anything.
        var log = settings.DryRun ? null : _log;
        IDisposable? held;
        try
        {
            held = settings.DryRun ? null : watchLock.Acquire();
        }
        catch (CliException ex)
        {
            log?.Write("error", $"Did not start watching {file}: {ex.Message}");
            throw;
        }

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
            log?.Write("start", $"vd {CliVersion.Current} watching {file} (process {Environment.ProcessId})");
            var options = new WatchOptions(file, TimeSpan.FromSeconds(settings.Interval), settings.Existing, settings.CreateDesktops, settings.DryRun);

            // A move that failed is logged as it happens; stopping the watch is a success. Giving up is not.
            var summary = watcher.Run(options, e =>
            {
                log?.Write(e);
                Write(e);
            }, stop.Token);
            if (summary.Error is { } error)
                throw error;
            return ExitCodes.Success;
        }
        catch (Exception ex) when (log is not null)
        {
            log.Write("error", ex is CliException ? ex.Message : ex.ToString());
            throw;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
            held?.Dispose();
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
            watchLock.IsHeld(),
            _log.Latest());

        runtime.Emit(result, console =>
        {
            var grid = new Grid().AddColumn(new GridColumn().NoWrap()).AddColumn();
            grid.AddRow("[grey]Autostart[/]", result.Installed ? "[green]installed[/]" : "not installed");
            grid.AddRow("[grey]Startup file[/]", Markup.Escape(result.StartupFile));
            if (result.Command is not null)
                grid.AddRow("[grey]Runs[/]", Markup.Escape(result.Command));
            grid.AddRow("[grey]Watch running[/]", result.Running ? "[green]yes[/]" : "no");
            grid.AddRow("[grey]Log[/]", result.Log is null ? "none yet" : Markup.Escape(result.Log));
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
