using System.Runtime.InteropServices;
using Vd.Cli.Common;
using Vd.Cli.Desktops;
using Vd.Cli.Shell;
using Vd.Cli.Windows;

namespace Vd.Cli.Layouts;

/// <param name="Interval">How long to wait between two looks at the windows.</param>
/// <param name="Existing">Also place the windows that are open at the start, once each.</param>
/// <param name="CreateDesktops">Create a desktop a rule names when a window needs it; otherwise only note it.</param>
public sealed record WatchOptions(string File, TimeSpan Interval, bool Existing, bool CreateDesktops, bool DryRun);

/// <summary>One line of the watch log (one JSON object per line with --json).</summary>
/// <param name="Event">started, window.move, desktop.create, failed, note, reloaded or stopped.</param>
/// <param name="Text">The human line.</param>
public sealed record WatchEvent(
    string Event,
    DateTimeOffset Time,
    string Text,
    bool DryRun,
    string? Window = null,
    string? Process = null,
    string? Title = null,
    string? Desktop = null,
    string? Rule = null,
    int? Line = null,
    string? Journal = null,
    int? Moved = null,
    int? Failed = null);

/// <summary>How a watch session ended.</summary>
/// <param name="Error">Set when the watch gave up: the shell (or the journal) failed <see cref="LayoutWatcher.MaxFailures"/> looks in a row.</param>
public sealed record WatchSummary(int Moved, int Failed, int Created, string? Journal, CliException? Error = null);

/// <summary>
/// Keeps a layout's window rules applied to windows that appear while it runs. It looks at the windows every
/// interval (never in a busy loop) and moves a new window to its rule's desktop once: the first time it matches a
/// rule, within <see cref="Pending"/> of appearing, and only if it is still on the desktop it appeared on. Windows that
/// were open at the start (unless <see cref="WatchOptions.Existing"/>), windows already placed once, and windows the user
/// moved are never touched, so the watcher never fights the user. Every move is journaled, so
/// <c>layout rollback</c> can undo a session.
/// </summary>
public sealed class LayoutWatcher(
    IVirtualDesktopShell shell,
    ILayoutJournal journal,
    LayoutLock layoutLock,
    SystemBoot boot,
    IClock clock,
    CliRuntime runtime)
{
    /// <summary>A new window is placed when it matches a rule within this time; titles often settle a moment after a window opens.</summary>
    public static readonly TimeSpan Pending = TimeSpan.FromMinutes(1);

    /// <summary>Looks that fail in a row before the watch gives up; with <see cref="MaxBackoff"/> that is about three minutes.</summary>
    public const int MaxFailures = 10;

    /// <summary>The wait after the first failed look; it doubles with every further one, up to <see cref="MaxBackoff"/>.</summary>
    public static readonly TimeSpan FirstBackoff = TimeSpan.FromSeconds(2);

    public static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Watches until <paramref name="cancellationToken"/> stops it. A look that fails (Explorer restarted, the shell
    /// is busy, the journal could not be written) does not end the watch: it is reported as a <c>failed</c> event,
    /// the shell connection is dropped so the next look connects anew, and the next look waits longer
    /// (<see cref="FirstBackoff"/> doubling up to <see cref="MaxBackoff"/>). After <see cref="MaxFailures"/> failed
    /// looks in a row the watch stops, and <see cref="WatchSummary.Error"/> says why.
    /// </summary>
    public WatchSummary Run(WatchOptions options, Action<WatchEvent> emit, CancellationToken cancellationToken)
    {
        var session = new Session(options, emit, clock);
        session.Load(LayoutParser.Load(options.File), reloaded: false);
        session.Emit("started", options.DryRun
            ? $"dry run: watching {Path.GetFileName(options.File)} every {Seconds(options.Interval)}; moves nothing. Ctrl+C stops."
            : $"Watching {Path.GetFileName(options.File)} every {Seconds(options.Interval)} for new windows. Ctrl+C stops.");

        // The windows open at the start are left alone; taken with the first look that reaches the shell.
        var baseline = !options.Existing;
        var failures = 0;
        CliException? gaveUp = null;
        var delay = options.Interval;
        do
        {
            Reload(session);
            try
            {
                if (baseline)
                {
                    foreach (var window in shell.GetWindows())
                        session.Track(window).Done = true;
                    baseline = false;
                }

                Look(session);
                if (failures > 0)
                    session.Emit("note", $"The virtual desktop shell answers again after {Count(failures, "failed look")}; watching on.");
                failures = 0;
                delay = options.Interval;
            }
            catch (Exception ex) when (IsLookFailure(ex))
            {
                failures++;
                var error = ex as CliException ?? CliException.Shell($"Virtual desktop shell call failed. (HRESULT 0x{ex.HResult:X8})", null, ex);
                runtime.Trace($"watch: look {failures} failed: {ex}");

                // Explorer restarted, most likely: the old connection never works again, so the next look connects anew.
                shell.Reconnect();
                if (failures >= MaxFailures)
                {
                    gaveUp = new CliException(error.Kind, error.ExitCode,
                        $"vd layout watch stopped: {failures} looks at the windows failed in a row. The last error: {error.Message}",
                        $"Check 'vd doctor', then start the watch again ('vd layout watch {CommandLine.Quote(options.File)}', or sign in again for the autostart).",
                        error);
                    session.Emit("failed", $"Giving up after {Count(failures, "failed look")} in a row: {error.Message}");
                    break;
                }

                delay = Backoff(failures, options.Interval);
                session.Emit("failed", $"could not look at the windows ({failures} of {MaxFailures} in a row before giving up): {error.Message} Trying again in {Seconds(delay)}.");
            }
        }
        while (clock.Wait(delay, cancellationToken));

        var summary = new WatchSummary(session.Moved, session.Failed, session.Created, session.Record?.Id, gaveUp);
        var undo = summary.Journal is { } id ? $" Undo with 'vd layout rollback {id}'." : string.Empty;
        session.Emit("stopped", options.DryRun
            ? $"Stopped watching {Path.GetFileName(options.File)}: would have moved {Count(session.Moved, "window")}."
            : $"Stopped watching {Path.GetFileName(options.File)}: moved {Count(session.Moved, "window")}"
                + (session.Failed > 0 ? $", {session.Failed} failed" : string.Empty) + $".{undo}",
            new WatchEvent("stopped", clock.Now, string.Empty, options.DryRun, Journal: summary.Journal, Moved: summary.Moved, Failed: summary.Failed));
        return summary;
    }

    /// <summary>
    /// What a look can run into while Windows is fine otherwise: classified errors (the shell, the journal), and the
    /// COM and IO failures the shell normally maps to them. Anything else is a bug and ends the watch.
    /// </summary>
    private static bool IsLookFailure(Exception ex) =>
        ex is CliException or ExternalException or IOException or UnauthorizedAccessException or InvalidCastException;

    /// <summary>2s, 4s, 8s, 16s, then 30s; never shorter than the interval.</summary>
    public static TimeSpan Backoff(int failures, TimeSpan interval)
    {
        var seconds = Math.Min(MaxBackoff.TotalSeconds, FirstBackoff.TotalSeconds * Math.Pow(2, Math.Min(failures - 1, 10)));
        return TimeSpan.FromSeconds(Math.Max(seconds, interval.TotalSeconds));
    }

    /// <summary>A file edited while vd watches takes effect on the next look; a broken edit keeps the old rules.</summary>
    private static void Reload(Session session)
    {
        DateTime written;
        try
        {
            written = File.GetLastWriteTimeUtc(session.Options.File);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (written == session.Written)
            return;

        try
        {
            session.Load(LayoutParser.Load(session.Options.File), reloaded: true);
        }
        catch (CliException ex)
        {
            // Reported for every edit that fails, even with the same mistake as before: the user saved again and
            // expects to hear whether it worked.
            session.Written = written;
            session.Emit("note", $"{ex.Message} vd keeps the rules it had.");
        }
    }

    private void Look(Session session)
    {
        var windows = shell.GetWindows();
        var desktops = shell.GetDesktops();
        var origin = desktops.FirstOrDefault(d => d.IsCurrent)?.Id;
        session.Forget(windows);

        var moved = false;
        foreach (var window in windows)
        {
            var tracked = session.Track(window);
            if (tracked.Done)
                continue;

            // Too late, or moved by the user (or another program): never touched again.
            if (clock.Now - tracked.FirstSeen > Pending || window.DesktopId != tracked.FirstDesktop)
            {
                tracked.Done = true;
                continue;
            }

            var rules = session.Rules.Where(r => WindowSelector.Matches(r.Query, window)).ToList();

            // Pinned: on every desktop already, so a rule cannot move it; said once, if a rule wants it.
            if (window.IsOnAllDesktops)
            {
                tracked.Done = true;
                if (rules.Count > 0)
                    session.WindowNote($"{Describe(window)} is pinned to all desktops, so rule '{rules[0].Rule.Match}' (line {rules[0].Rule.Line}) leaves it where it is.");
                continue;
            }

            if (rules.Count == 0)
                continue; // not yet: its title may still change

            tracked.Done = true;
            if (rules.Select(r => r.Desktop).Distinct().Count() > 1)
            {
                session.WindowNote($"{Describe(window)} matches rules of two desktops ({string.Join(" and ", rules.DistinctBy(r => r.Desktop).Select(r => $"'{r.Rule.Match}' (line {r.Rule.Line}, {r.Desktop.Name})"))}); left where it is.");
                continue;
            }

            var rule = rules[0];
            var target = Target(session, rule.Desktop, desktops);
            if (target is null && !session.Options.CreateDesktops)
            {
                session.WindowNote($"Desktop '{rule.Desktop.Name}' (line {rule.Desktop.Line}) does not exist, so {Describe(window)} stays where it is. Pass --create-desktops to create it.");
                continue;
            }

            if (target?.Id == window.DesktopId)
                continue;

            if (session.Options.DryRun)
            {
                session.Moved++;
                session.Emit("window.move", $"dry run: would move {Describe(window)} → {rule.Desktop.Name} (rule '{rule.Rule.Match}', line {rule.Rule.Line})",
                    Event("window.move", session, window, rule));
                continue;
            }

            // An apply or rollback is running: try again on the next look rather than plan against its half-made changes.
            using var held = layoutLock.TryAcquire();
            if (held is null)
            {
                tracked.Done = false;
                runtime.Trace($"watch: another layout command is running; {window.HandleHex} waits for the next look");
                continue;
            }

            target ??= Create(session, rule.Desktop);
            if (target is null)
                continue;
            desktops = shell.GetDesktops();

            moved |= Move(session, window, target, rule);
        }

        // Moving the window in front can take Windows along to its desktop; the user stays where they were.
        if (moved && origin is { } back && shell.GetDesktops().Any(d => d.Id == back))
            shell.ReturnTo(back);
    }

    private static DesktopInfo? Target(Session session, LayoutDesktop entry, IReadOnlyList<DesktopInfo> desktops)
    {
        if (session.CreatedDesktops.TryGetValue(entry, out var id) && desktops.FirstOrDefault(d => d.Id == id) is { } made)
            return made;

        // By its name, as 'layout apply' leaves it; 'from:' only for a desktop that has not been named yet.
        var named = desktops.Where(d => d.Name?.Equals(entry.Name, StringComparison.OrdinalIgnoreCase) == true).ToList();
        if (named.Count == 1)
            return named[0];
        if (named.Count > 1)
        {
            session.Note($"Desktops {string.Join(" and ", named.Select(d => d.Number))} are both called '{entry.Name}'; windows for it stay where they are.");
            return null;
        }

        if (entry.From is { } from)
        {
            try
            {
                return DesktopSelector.Resolve(from, desktops);
            }
            catch (CliException)
            {
            }
        }

        return null;
    }

    private DesktopInfo? Create(Session session, LayoutDesktop entry)
    {
        var record = session.Journal(journal, boot, clock);
        var step = new LayoutJournalStep { Kind = "desktop.create", Text = $"create desktop '{entry.Name}'", NewName = entry.Name };
        record.Steps.Add(step);
        record.Planned = record.Steps.Count;
        journal.Save(record);
        try
        {
            var desktop = shell.CreateDesktop(entry.Name);
            step.DesktopId = desktop.Id;
            step.Status = LayoutJournalStep.DoneStatus;
            session.CreatedDesktops[entry] = desktop.Id;
            session.Created++;
            session.Emit("desktop.create", $"created desktop {desktop.Number} '{entry.Name}'",
                new WatchEvent("desktop.create", clock.Now, string.Empty, false, Desktop: entry.Name, Line: entry.Line, Journal: record.Id));
            return desktop;
        }
        catch (CliException ex)
        {
            step.Status = LayoutJournalStep.FailedStatus;
            step.Error = ex.Message;
            session.Failed++;
            session.Emit("failed", $"could not create desktop '{entry.Name}': {ex.Message}",
                new WatchEvent("failed", clock.Now, string.Empty, false, Desktop: entry.Name, Line: entry.Line, Journal: record.Id));
            return null;
        }
        finally
        {
            journal.Save(record);
        }
    }

    private bool Move(Session session, WindowInfo window, DesktopInfo target, WatchRule rule)
    {
        var record = session.Journal(journal, boot, clock);
        var step = new LayoutJournalStep
        {
            Kind = "window.move",
            Text = $"move window {window.HandleHex} {window.ProcessName} '{WindowFormat.Truncate(window.Title, 40)}' → {rule.Desktop.Name}",
            Window = window.Handle,
            Process = window.ProcessName,
            ProcessId = window.ProcessId,
            Title = window.Title,
            FromDesktopId = window.DesktopId,
            ToDesktopId = target.Id,
        };
        record.Steps.Add(step);
        record.Planned = record.Steps.Count;

        // Recorded before it happens, like every apply step.
        journal.Save(record);
        var details = Event("window.move", session, window, rule) with { Journal = record.Id };
        try
        {
            runtime.Trace($"watch: {step.Text}");
            shell.MoveWindow(window.Handle, target.Id);
            step.Status = LayoutJournalStep.DoneStatus;
            session.Moved++;
            session.Emit("window.move", $"moved {Describe(window)} → {rule.Desktop.Name} (rule '{rule.Rule.Match}', line {rule.Rule.Line})", details);
            return true;
        }
        catch (CliException ex)
        {
            step.Status = LayoutJournalStep.FailedStatus;
            step.Error = ex.Message;
            session.Failed++;
            session.Emit("failed", $"could not move {Describe(window)} → {rule.Desktop.Name}: {ex.Message}", details with { Event = "failed" });
            return false;
        }
        finally
        {
            journal.Save(record);
        }
    }

    private WatchEvent Event(string name, Session session, WindowInfo window, WatchRule rule) => new(
        name, clock.Now, string.Empty, session.Options.DryRun, window.HandleHex, window.ProcessName, window.Title, rule.Desktop.Name, rule.Rule.Match, rule.Rule.Line);

    private static string Describe(WindowInfo w) => $"{w.HandleHex} {w.ProcessName} '{WindowFormat.Truncate(w.Title, 40)}'";

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    private static string Seconds(TimeSpan interval) => $"{interval.TotalSeconds:0.#}s";

    /// <summary>A window rule of the layout, parsed once.</summary>
    private sealed record WatchRule(LayoutDesktop Desktop, LayoutRule Rule, WindowQuery Query);

    /// <summary>When a window was first seen, and where; <see cref="Done"/> once it was placed or let go.</summary>
    private sealed class Tracked(DateTimeOffset firstSeen, Guid? firstDesktop)
    {
        public DateTimeOffset FirstSeen { get; } = firstSeen;
        public Guid? FirstDesktop { get; } = firstDesktop;
        public bool Done { get; set; }
    }

    private sealed class Session(WatchOptions options, Action<WatchEvent> emit, IClock clock)
    {
        private readonly Dictionary<(nint Handle, int ProcessId), Tracked> _windows = [];
        private readonly HashSet<string> _notes = [];

        public WatchOptions Options { get; } = options;
        public List<WatchRule> Rules { get; private set; } = [];
        public DateTime Written { get; set; }
        public Dictionary<LayoutDesktop, Guid> CreatedDesktops { get; private set; } = [];
        public LayoutJournalRecord? Record { get; private set; }
        public int Moved { get; set; }
        public int Failed { get; set; }
        public int Created { get; set; }

        public void Load(LayoutFile file, bool reloaded)
        {
            try
            {
                Written = File.GetLastWriteTimeUtc(Options.File);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            var rules = new List<WatchRule>();
            foreach (var desktop in file.Desktops)
            {
                foreach (var rule in desktop.AllWindowRules)
                {
                    var query = WindowSelector.Parse(rule.Match);
                    if (query.Kind == WindowQueryKind.Active)
                        Note($"'{rule.Match}' (line {rule.Line}) names whichever window is in front; watch ignores it.");
                    else
                        rules.Add(new WatchRule(desktop, rule, query));
                }
            }

            // A reloaded file has new entries; desktops created for the old ones stay known by name.
            Rules = rules;
            CreatedDesktops = CreatedDesktops
                .Select(c => (Entry: file.Desktops.FirstOrDefault(d => d.Name.Equals(c.Key.Name, StringComparison.OrdinalIgnoreCase)), c.Value))
                .Where(c => c.Entry is not null)
                .DistinctBy(c => c.Entry)
                .ToDictionary(c => c.Entry!, c => c.Value);

            if (reloaded)
                Emit("reloaded", $"reloaded {Path.GetFileName(Options.File)}: {Count(rules.Count, "window rule")}");
            if (rules.Count == 0)
                Note($"{Path.GetFileName(Options.File)} has no window rules, so watch has nothing to place.");
            if (file.Desktops.Any(d => d.Tabs.Count > 0))
                Note("Tab rules are not watched: watch places new windows only. Run 'vd layout apply' for tabs.");
            if (file.Desktops.Any(d => d.Launch.Count > 0))
                Note("Watch never starts programs ('launch:'); the 'window:' of each program entry does place its new windows.");
            if (file.Options.Others is not null)
                Note("'options.others' is ignored by watch: it would send every new window away.");
            if (file.Terminal.Count > 0 || file.Options.Order)
                Note("Terminal titles and 'options.order' are left to 'vd layout apply'.");
        }

        public Tracked Track(WindowInfo window)
        {
            var key = (window.Handle, window.ProcessId);
            if (!_windows.TryGetValue(key, out var tracked))
                _windows[key] = tracked = new Tracked(clock.Now, window.DesktopId);
            return tracked;
        }

        /// <summary>Closed windows are forgotten: Windows reuses handles, and a new window under an old handle is new.</summary>
        public void Forget(IReadOnlyList<WindowInfo> windows)
        {
            var open = windows.Select(w => (w.Handle, w.ProcessId)).ToHashSet();
            foreach (var key in _windows.Keys.Where(k => !open.Contains(k)).ToList())
                _windows.Remove(key);
        }

        /// <summary>
        /// The session's journal, created with the first change. It is read back before every change: a rollback may
        /// have undone it meanwhile, and then the next change starts a new journal instead of overwriting that one.
        /// </summary>
        public LayoutJournalRecord Journal(ILayoutJournal journal, SystemBoot boot, IClock clock)
        {
            if (Record is not null)
            {
                var stored = journal.List().FirstOrDefault(r => r.Id == Record.Id);
                if (stored is { Open: true })
                    return Record = stored;
            }

            var now = clock.Now;
            Record = new LayoutJournalRecord
            {
                Id = journal.NewId(now),
                Time = now,
                File = Path.GetFullPath(Options.File),
                BootTime = boot.Time,
                Source = LayoutJournalRecord.WatchSource,
            };
            return Record;
        }

        /// <summary>A note about the layout, said once per session (the file's rules are few, so this set stays small).</summary>
        public void Note(string message)
        {
            if (_notes.Add(message))
                Emit("note", message);
        }

        /// <summary>
        /// A note about one window. Nothing is kept: the window is done once it is noted, so it is never noted twice,
        /// and a long watch with thousands of windows coming and going holds no message per window.
        /// </summary>
        public void WindowNote(string message) => Emit("note", message);

        public void Emit(string name, string text, WatchEvent? details = null) =>
            emit((details ?? new WatchEvent(name, clock.Now, string.Empty, Options.DryRun)) with { Event = name, Text = text, Time = clock.Now, DryRun = Options.DryRun });
    }
}
