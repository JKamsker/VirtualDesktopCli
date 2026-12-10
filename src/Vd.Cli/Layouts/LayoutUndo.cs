using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Terminal;
using Vd.Cli.Windows;

namespace Vd.Cli.Layouts;

/// <summary>JSON shape of one undo action.</summary>
/// <param name="Step">1-based number of the journal step (the change number of the apply).</param>
/// <param name="Outcome">
/// undone, would-undo (dry run), in-place (nothing to undo), skipped (can never be undone: the item is gone or was
/// changed since), blocked (not now: a later rollback of the same journal tries again) or failed.
/// </param>
public sealed record UndoView(int Step, string Kind, string Text, string Outcome, string? Reason);

/// <summary>
/// Inverts a journal in reverse order: windows back to their desktops, tabs back into their browser windows,
/// Terminal titles back, desktop order and names back, and desktops the layout created removed if empty.
/// Every undo first checks the live state: steps that never happened, were undone already, or whose item is no
/// longer the one the apply moved (a reused handle or tab id) or was moved again since, are left alone.
/// </summary>
public sealed class LayoutUndo(IVirtualDesktopShell shell, TabCatalog catalog, ITerminalTabs terminal, TabMover mover, SystemBoot boot, CliRuntime runtime)
{
    public const string Undone = "undone";
    public const string WouldUndo = "would-undo";
    public const string InPlace = "in-place";
    public const string Skipped = "skipped";
    public const string Blocked = "blocked";
    public const string Failed = "failed";

    /// <param name="force">Also take back items that were moved again after the apply.</param>
    /// <param name="save">
    /// Called after a step is newly marked undone in <paramref name="record"/> (never in a dry run), so the journal
    /// remembers it even if vd stops halfway, and a retry does not undo it again.
    /// </param>
    public IReadOnlyList<UndoView> Run(LayoutJournalRecord record, bool dryRun, bool force = false, Action<LayoutJournalRecord>? save = null)
    {
        var views = new List<UndoView>();
        var state = new State(dryRun, force, record.Id, boot.IsBeforeBoot(record.Time));
        var origin = shell.CurrentDesktopId();
        try
        {
            for (var i = record.Steps.Count - 1; i >= 0; i--)
            {
                var step = record.Steps[i];
                if (Settled(step) is { } settled)
                {
                    views.Add(new UndoView(i + 1, step.Kind, step.Text, settled.Outcome, settled.Reason));
                    continue;
                }

                var undoneWindows = step.UndoneWindows?.Count ?? 0;
                var results = Undo(step, state).ToList();
                foreach (var (text, outcome, reason) in results)
                    views.Add(new UndoView(i + 1, step.Kind, text, outcome, reason));

                if (dryRun)
                    continue;
                if (results.All(r => r.Outcome is Undone or InPlace))
                    step.Rollback = LayoutJournalStep.UndoneRollback;
                if (step.Rollback is not null || (step.UndoneWindows?.Count ?? 0) != undoneWindows)
                    save?.Invoke(record);
            }
        }
        finally
        {
            if (!dryRun && shell.GetDesktops().Any(d => d.Id == origin))
                shell.ReturnTo(origin);
        }

        return views;
    }

    /// <summary>A step an earlier rollback finished, or one given up with --abandon: left alone.</summary>
    private static (string Outcome, string Reason)? Settled(LayoutJournalStep step) => step.Rollback switch
    {
        null => null,
        LayoutJournalStep.AbandonedRollback => (Skipped, "Abandoned with 'vd layout rollback --abandon'."),
        _ => (InPlace, "Undone by an earlier rollback."),
    };

    private IEnumerable<(string Text, string Outcome, string? Reason)> Undo(LayoutJournalStep step, State state) => step.Kind switch
    {
        "window.move" => [UndoWindow(step, state)],
        "tab.move" when step.Mode == nameof(TabMoveKind.WholeWindow) => [UndoWindow(step, state)],
        "tab.move" => UndoTabs(step, state),
        "terminal.rename" => [UndoTitle(step, state)],
        "desktop.move" => [UndoPosition(step, state)],
        "desktop.rename" => [UndoName(step, state)],
        "desktop.create" => [UndoCreate(step, state)],
        "app.launch" => UndoLaunch(step, state),
        _ => [(step.Text, Skipped, $"vd does not know how to undo '{step.Kind}'.")],
    };

    /// <summary>
    /// A launched program's window (or page) goes back where it appeared, like any moved window, so a desktop the
    /// layout created can empty out. The program itself keeps running: rollback never closes anything.
    /// </summary>
    private IEnumerable<(string Text, string Outcome, string? Reason)> UndoLaunch(LayoutJournalStep step, State state)
    {
        if (step.Mode is nameof(TabMoveKind.NewWindow) or nameof(TabMoveKind.ExistingWindow))
        {
            foreach (var result in UndoTabs(step, state))
                yield return result;
        }
        else if (step.Window is not null && step.FromDesktopId is not null)
        {
            yield return UndoWindow(step, state);
        }

        yield return step.Launched == true
            ? ($"leave {step.Command} running", InPlace, "vd never closes programs a layout started.")
            : (step.Text, InPlace, "Nothing was started.");
    }

    private (string, string, string?) UndoWindow(LayoutJournalStep step, State state)
    {
        if (step.Window is not { } raw || step.FromDesktopId is not { } from)
            return (step.Text, Skipped, "Nothing was recorded for this change.");

        var handle = (nint)raw;
        var desktops = shell.GetDesktops();
        var text = $"move window 0x{raw:X} {step.Process} '{Short(step.Title)}' back to desktop {Label(desktops, from)}";

        var window = shell.DescribeWindow(handle);
        if (window is null)
            return (text, Skipped, "The window was closed.");
        if (!SameWindow(step, window))
            return (text, Skipped, $"It is no longer the same window: the handle belongs to {window.ProcessName} '{Short(window.Title)}' now.");
        if (window.IsOnAllDesktops)
            return (text, Skipped, "The window is shown on all desktops now.");

        var now = state.DesktopOf(window);
        if (now == from)
            return (text, InPlace, null);
        if (desktops.All(d => d.Id != from))
            return (text, Skipped, "Its desktop was removed.");
        if (!state.Force && step.ToDesktopId is { } to && now is { } current && current != to)
            return (text, Skipped, $"It was moved since the apply (it is on desktop {Label(desktops, current)} now). Pass --force to move it back anyway.");

        return Act(state, text, () => shell.MoveWindow(handle, from), () => state.Moved[handle] = from);
    }

    /// <summary>
    /// A handle is reused once its window closes, most often after a restart. The process must match, and so
    /// must the process id or, for journals without one, the title.
    /// </summary>
    private static bool SameWindow(LayoutJournalStep step, WindowInfo window)
    {
        if (step.Process is not null && !window.ProcessName.Equals(step.Process, StringComparison.OrdinalIgnoreCase))
            return false;
        if (step.ProcessId is { } pid)
            return window.ProcessId == pid;
        return step.Title is null || window.Title == step.Title;
    }

    private IEnumerable<(string, string, string?)> UndoTabs(LayoutJournalStep step, State state)
    {
        if (step.App is not { } app || step.Tabs is not { Count: > 0 } recorded)
        {
            yield return (step.Text, Skipped, "Nothing was recorded for this change.");
            yield break;
        }

        foreach (var group in recorded.GroupBy(t => t.WindowId))
        {
            if (step.UndoneWindows?.Contains(group.Key) == true)
            {
                yield return ($"move tabs {string.Join(",", group.Select(t => $"{app}:{t.TabId}"))} back into their {TabApps.DisplayName(app)} window",
                    InPlace, "Undone by an earlier rollback.");
                continue;
            }

            var result = UndoTabGroup(step, state, app, group);

            // Remembered per browser window, so a retry of a partly undone step does not take back these tabs again.
            if (!state.DryRun && result.Item2 is Undone or InPlace)
                (step.UndoneWindows ??= []).Add(group.Key);
            yield return result;
        }
    }

    private (string, string, string?) UndoTabGroup(LayoutJournalStep step, State state, string app, IGrouping<int, LayoutJournalTab> group)
    {
        var byId = group.ToDictionary(t => t.TabId);
        var idText = string.Join(",", group.Select(t => $"{app}:{t.TabId}"));

        // Tabs move one by one, so read the browsers fresh for every group.
        var snapshot = catalog.Load(app);
        var session = snapshot.Browsers
            .Where(s => s.Tabs.Windows.Any(w => w.Tabs.Any(t => byId.ContainsKey(t.Id))))
            .OrderByDescending(s => s.Tabs.Windows.Any(w => w.Id == group.Key))
            .FirstOrDefault();
        var text = $"move tabs {idText} back into their {TabApps.DisplayName(app)} window";
        if (session is null)
        {
            return snapshot.Unconnected.Contains(app)
                ? (text, Blocked, $"{TabApps.DisplayName(app)} is not connected. Run 'vd setup {app}', then 'vd layout rollback {state.JournalId}'.")
                : (text, Skipped, "The tabs were closed.");
        }

        // The same browser session (its vd host still runs, no restart since) keeps its tab ids. After a browser
        // restart the ids start over, so a tab only counts as the one vd moved if it still shows that page.
        var sameSession = !state.Rebooted && step.Session is { } host && session.Connection.Info.HostProcessId == host;
        var withId = snapshot.Tabs.Where(t => t.Connection == session.Connection && t.TabId is { } id && byId.ContainsKey(id)).ToList();
        var found = withId.Where(t => sameSession || SamePage(byId[t.TabId!.Value], t)).ToList();
        var notes = new List<string>();
        if (withId.Count > found.Count)
            notes.Add($"{Count(withId.Count - found.Count)} no longer the same (the browser restarted, and the ids belong to other pages now)");
        if (byId.Count > withId.Count)
            notes.Add($"{Count(byId.Count - withId.Count)} closed");

        if (found.Count == 0)
        {
            return (text, Skipped, withId.Count > 0
                ? "They are no longer the same tabs: the browser restarted, and these ids belong to other pages now."
                : "The tabs were closed.");
        }

        var away = found.Where(t => t.BrowserWindowId != group.Key && !state.TabsBack.Contains((app, t.TabId!.Value))).ToList();

        // Only take back what is still where the apply put it; a tab the user (or a later apply) moved on stays.
        var movedOn = state.Force || step.ToWindowId is not { } target ? [] : away.Where(t => t.BrowserWindowId != target).ToList();
        if (movedOn.Count > 0)
        {
            away = away.Except(movedOn).ToList();
            notes.Add($"{Count(movedOn.Count)} moved since the apply and stay (--force takes them back too)");
        }

        var note = notes.Count > 0 ? string.Join("; ", notes) + "." : null;
        if (away.Count == 0)
        {
            return movedOn.Count > 0
                ? (text, Skipped, $"They were moved since the apply. Pass --force to move them back anyway.")
                : (text, InPlace, note);
        }

        if (session.Tabs.Windows.Any(w => w.Id == group.Key))
        {
            return Act(state, text,
                () => session.Connection.Move(away.Select(t => t.TabId!.Value).ToList(), group.Key),
                () => state.Leave(away, snapshot),
                note);
        }

        // Tabs from the same closed window that an earlier undo already gathered in a new one join it.
        var key = (app, group.Key);
        if (state.Replacements.TryGetValue(key, out var replacement) && (replacement < 0 || session.Tabs.Windows.Any(w => w.Id == replacement)))
        {
            text = $"move tabs {idText} into the window that replaces their closed one";
            return Act(state, text,
                () => session.Connection.Move(away.Select(t => t.TabId!.Value).ToList(), replacement),
                () => state.Leave(away, snapshot),
                note);
        }

        // Their window closed when its last tab left: put them together in a new one on their old desktop.
        var desktops = shell.GetDesktops();
        var desktop = group.First().DesktopId is { } desktopId ? desktops.FirstOrDefault(d => d.Id == desktopId) : null;
        text = $"move tabs {idText} into a new {TabApps.DisplayName(app)} window on desktop {(desktop is null ? "?" : Label(desktops, desktop.Id))} (their window was closed)";
        if (desktop is null)
        {
            return (text, Skipped, "Their window was closed and its desktop is gone.");
        }

        var newWindow = new TabMoveStep(TabMoveKind.NewWindow, app, away, null, session, null);
        return Act(state, text,
            () =>
            {
                mover.Execute(newWindow, desktop);
                if (BrowserWindowOf(app, session, away[0].TabId!.Value) is { } created)
                    state.Replacements[key] = created;
            },
            () =>
            {
                state.Leave(away, snapshot);
                if (state.DryRun)
                    state.Replacements[key] = -1;
            },
            note);
    }

    private static bool SamePage(LayoutJournalTab recorded, TabInfo live) =>
        (recorded.Url is not null && recorded.Url == live.Url) || recorded.Title == live.Title;

    private static string Count(int tabs) => tabs == 1 ? "1 tab" : $"{tabs} tabs";

    /// <summary>The browser window a tab is in now. Connections are new objects on every load, so match by pipe.</summary>
    private int? BrowserWindowOf(string app, BrowserSession session, int tabId) => catalog.Load(app).Tabs
        .FirstOrDefault(t => t.TabId == tabId && t.Connection is { } c
            && (ReferenceEquals(c, session.Connection) || c.Info.Pipe == session.Connection.Info.Pipe))
        ?.BrowserWindowId;

    private (string, string, string?) UndoTitle(LayoutJournalStep step, State state)
    {
        if (step.Window is not { } raw || step.TabIndex is not { } index || step.OldTitle is null)
            return (step.Text, Skipped, "Nothing was recorded for this change.");

        var handle = (nint)raw;
        var text = $"rename tab {index + 1} of Terminal window 0x{raw:X} back to '{Short(step.OldTitle)}'";
        var window = shell.DescribeWindow(handle);
        if (window is null)
            return (text, Skipped, "The window was closed.");
        if (!SameWindow(step, window))
            return (text, Skipped, $"It is no longer the same window: the handle belongs to {window.ProcessName} '{Short(window.Title)}' now.");
        // Where the window will be by then: a window move undone just before brings it back (in a dry run, only on paper).
        var current = shell.CurrentDesktopId();
        if (!window.IsOnAllDesktops && state.DesktopOf(window) is { } desktop && desktop != current)
        {
            var desktops = shell.GetDesktops();
            return (text, Blocked,
                $"{TabInfo.PartialReason}, and it is on desktop {Label(desktops, desktop)}. Switch there, then run 'vd layout rollback {state.JournalId}'.");
        }

        // A dry run that only moved the window back on paper cannot read its tabs yet; the real run checks them then.
        if (state.DryRun && !window.IsOnAllDesktops && window.DesktopId != current)
            return Act(state, text, () => { }, () => { }, "vd checks the tab's title once the window is back on this desktop.");

        var tabs = terminal.GetTabs(handle);
        if (tabs.Count == 0)
            return (text, Skipped, TerminalReach.HiddenTabRow().Message);

        // The tab may have moved along the row since the apply: find the one that still carries vd's title.
        var at = index < tabs.Count && tabs[index].Title == step.NewTitle ? index : FindTitle(tabs, step.NewTitle);
        if (at is { } found and >= 0)
            return Act(state, text, () => terminal.Rename(handle, found, step.OldTitle), () => { });
        if (at is null && index < tabs.Count && tabs[index].Title == step.OldTitle)
            return (text, InPlace, null);
        if (index >= tabs.Count)
            return (text, Skipped, "The tab was closed.");
        return (text, Skipped, at == Ambiguous
            ? $"Several tabs are called '{Short(step.NewTitle)}' now, so vd cannot tell which one it renamed."
            : $"The tab is called '{Short(tabs[index].Title)}' now; vd leaves a title it did not set.");
    }

    private const int Ambiguous = -1;

    /// <summary>The only tab with this title, <see cref="Ambiguous"/> when several have it, or null.</summary>
    private static int? FindTitle(IReadOnlyList<TerminalTab> tabs, string? title)
    {
        var matches = tabs.Where(t => title is not null && t.Title == title).ToList();
        return matches.Count switch
        {
            0 => null,
            1 => matches[0].Index,
            _ => Ambiguous,
        };
    }

    private (string, string, string?) UndoPosition(LayoutJournalStep step, State state)
    {
        if (step.DesktopId is not { } id || step.OldPosition is not { } position)
            return (step.Text, Skipped, "Nothing was recorded for this change.");

        var order = state.Order(shell);
        var index = order.IndexOf(id);
        var text = $"move desktop '{step.OldName ?? step.NewName ?? Label(shell.GetDesktops(), id)}' back to position {position + 1}";
        if (index < 0)
            return (text, Skipped, "The desktop was removed.");
        var target = Math.Min(position, order.Count - 1);
        if (index == target)
            return (text, InPlace, null);

        return Act(state, text, () => shell.MoveDesktop(id, target), () =>
        {
            order.RemoveAt(index);
            order.Insert(target, id);
        });
    }

    private (string, string, string?) UndoName(LayoutJournalStep step, State state)
    {
        if (step.DesktopId is not { } id)
            return (step.Text, Skipped, "Nothing was recorded for this change.");

        var desktop = shell.GetDesktops().FirstOrDefault(d => d.Id == id);
        var text = step.OldName is null
            ? $"remove the name '{step.NewName}' again"
            : $"rename desktop '{step.NewName}' back to '{step.OldName}'";
        if (desktop is null)
            return (text, Skipped, "The desktop was removed.");
        if (desktop.Name == step.OldName)
            return (text, InPlace, null);
        if (desktop.Name != step.NewName)
            return (text, Skipped, $"The desktop is called '{desktop.DisplayName}' now; vd leaves a name it did not set.");

        return Act(state, text, () => shell.RenameDesktop(id, step.OldName), () => { });
    }

    private (string, string, string?) UndoCreate(LayoutJournalStep step, State state)
    {
        var text = $"remove desktop '{step.NewName}' that the layout created";
        var desktops = shell.GetDesktops();
        var id = step.DesktopId;

        // vd stopped between creating the desktop and recording its id: it can only be the one desktop of that name.
        if (id is null && step.Status == LayoutJournalStep.PendingStatus && step.NewName is { } name)
        {
            var named = desktops.Where(d => d.Name == name).ToList();
            if (named.Count != 1)
            {
                return (text, Skipped, named.Count == 0
                    ? "The desktop was never created."
                    : $"vd stopped while creating it, and {named.Count} desktops are called '{name}', so it cannot tell which one it made.");
            }

            id = named[0].Id;
        }

        if (id is not { } desktopId)
            return (text, Skipped, "The desktop was never created.");

        var order = state.Order(shell);
        var index = order.IndexOf(desktopId);
        if (index < 0)
            return (text, InPlace, "It is gone already.");
        if (order.Count < 2)
            return (text, Skipped, "It is the only desktop.");

        var windows = shell.GetWindows()
            .Where(w => !w.IsOnAllDesktops && state.DesktopOf(w) == desktopId && !state.Emptied.Contains(w.Handle))
            .ToList();
        if (windows.Count > 0)
        {
            return (text, Blocked,
                $"It is kept for now: {(windows.Count == 1 ? "1 window is" : $"{windows.Count} windows are")} still on it. "
                + $"Move {(windows.Count == 1 ? "it" : "them")} off, then run 'vd layout rollback {state.JournalId}' to remove it.");
        }

        var fallback = order[index == 0 ? 1 : index - 1];
        text = $"remove desktop {Label(desktops, desktopId)} that the layout created";
        return Act(state, text, () => shell.RemoveDesktop(desktopId, fallback), () => order.RemoveAt(index));
    }

    /// <summary>Does the undo (or, in a dry run, only records its effect) and reports the outcome.</summary>
    private (string, string, string?) Act(State state, string text, Action undo, Action record, string? note = null)
    {
        if (state.DryRun)
        {
            record();
            return (text, WouldUndo, note);
        }

        try
        {
            runtime.Trace($"rollback: {text}");
            undo();
            record();
            return (text, Undone, note);
        }
        catch (CliException ex)
        {
            return (text, Failed, ex.Message);
        }
    }

    private static string Label(IReadOnlyList<DesktopInfo> desktops, Guid id) =>
        desktops.FirstOrDefault(d => d.Id == id) is { } d ? $"{d.Number} '{d.DisplayName}'" : "(removed)";

    private static string Short(string? text) => WindowFormat.Truncate(text ?? string.Empty, 40);

    /// <summary>
    /// What earlier undos changed. A real run re-reads the shell, but browser windows close a moment after their
    /// last tab leaves, so those are tracked either way; a dry run tracks every effect here.
    /// </summary>
    /// <param name="rebooted">Windows restarted since the apply: process ids and browser sessions are new.</param>
    private sealed class State(bool dryRun, bool force, string journalId, bool rebooted)
    {
        private List<Guid>? _order;

        public bool DryRun { get; } = dryRun;
        public bool Force { get; } = force;
        public string JournalId { get; } = journalId;
        public bool Rebooted { get; } = rebooted;
        public Dictionary<nint, Guid> Moved { get; } = [];
        public HashSet<nint> Emptied { get; } = [];
        public HashSet<(string App, int TabId)> TabsBack { get; } = [];

        /// <summary>A closed browser window → the window an undo opened in its place (-1 in a dry run).</summary>
        public Dictionary<(string App, int WindowId), int> Replacements { get; } = [];

        public Guid? DesktopOf(WindowInfo window) => DryRun && Moved.TryGetValue(window.Handle, out var id) ? id : window.DesktopId;

        public List<Guid> Order(IVirtualDesktopShell shell) =>
            DryRun ? _order ??= shell.GetDesktops().Select(d => d.Id).ToList() : shell.GetDesktops().Select(d => d.Id).ToList();

        /// <summary>Tabs left their windows; a window that lost every tab closes.</summary>
        public void Leave(IReadOnlyList<TabInfo> tabs, TabSnapshot snapshot)
        {
            foreach (var tab in tabs)
                TabsBack.Add((tab.App, tab.TabId!.Value));

            foreach (var window in tabs.Select(t => t.Window).OfType<WindowInfo>().DistinctBy(w => w.Handle))
            {
                var remaining = snapshot.Tabs.Count(t => t.Window?.Handle == window.Handle && t.TabId is { } id && !TabsBack.Contains((t.App, id)));
                if (remaining == 0)
                    Emptied.Add(window.Handle);
            }
        }
    }
}
