using Vd.Cli.Common;
using Vd.Cli.Desktops;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Terminal;
using Vd.Cli.Windows;

namespace Vd.Cli.Layouts;

/// <summary>JSON shape of one undo action.</summary>
/// <param name="Step">1-based number of the journal step (the change number of the apply).</param>
/// <param name="Outcome">undone, would-undo (dry run), in-place (nothing to undo), skipped or failed.</param>
public sealed record UndoView(int Step, string Kind, string Text, string Outcome, string? Reason);

/// <summary>
/// Inverts a journal in reverse order: windows back to their desktops, tabs back into their browser windows,
/// Terminal titles back, desktop order and names back, and desktops the layout created removed if empty.
/// Every undo first checks the live state, so steps that never happened, or were undone already, are left alone.
/// </summary>
public sealed class LayoutUndo(IVirtualDesktopShell shell, TabCatalog catalog, ITerminalTabs terminal, TabMover mover, CliRuntime runtime)
{
    public const string Undone = "undone";
    public const string WouldUndo = "would-undo";
    public const string InPlace = "in-place";
    public const string Skipped = "skipped";
    public const string Failed = "failed";

    public IReadOnlyList<UndoView> Run(LayoutJournalRecord record, bool dryRun)
    {
        var views = new List<UndoView>();
        var state = new State(dryRun);
        var origin = shell.CurrentDesktopId();
        try
        {
            for (var i = record.Steps.Count - 1; i >= 0; i--)
            {
                var step = record.Steps[i];
                foreach (var (text, outcome, reason) in Undo(step, state))
                    views.Add(new UndoView(i + 1, step.Kind, text, outcome, reason));
            }
        }
        finally
        {
            if (!dryRun && shell.GetDesktops().Any(d => d.Id == origin))
                shell.ReturnTo(origin);
        }

        return views;
    }

    private IEnumerable<(string Text, string Outcome, string? Reason)> Undo(LayoutJournalStep step, State state) => step.Kind switch
    {
        "window.move" => [UndoWindow(step, state)],
        "tab.move" when step.Mode == nameof(TabMoveKind.WholeWindow) => [UndoWindow(step, state)],
        "tab.move" => UndoTabs(step, state),
        "terminal.rename" => [UndoTitle(step, state)],
        "desktop.move" => [UndoPosition(step, state)],
        "desktop.rename" => [UndoName(step, state)],
        "desktop.create" => [UndoCreate(step, state)],
        _ => [(step.Text, Skipped, $"vd does not know how to undo '{step.Kind}'.")],
    };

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
        if (step.Process is not null && !window.ProcessName.Equals(step.Process, StringComparison.OrdinalIgnoreCase))
            return (text, Skipped, $"The handle now belongs to another window ({window.ProcessName}).");
        if (window.IsOnAllDesktops)
            return (text, Skipped, "The window is shown on all desktops now.");
        if (state.DesktopOf(window) == from)
            return (text, InPlace, null);
        if (desktops.All(d => d.Id != from))
            return (text, Skipped, "Its desktop was removed.");

        return Act(state, text, () => shell.MoveWindow(handle, from), () => state.Moved[handle] = from);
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
            var ids = group.Select(t => t.TabId).ToHashSet();
            var idText = string.Join(",", group.Select(t => $"{app}:{t.TabId}"));

            // Tabs move one by one, so read the browsers fresh for every group.
            var snapshot = catalog.Load(app);
            var session = snapshot.Browsers
                .Where(s => s.Tabs.Windows.Any(w => w.Tabs.Any(t => ids.Contains(t.Id))))
                .OrderByDescending(s => s.Tabs.Windows.Any(w => w.Id == group.Key))
                .FirstOrDefault();
            var text = $"move tabs {idText} back into their {TabApps.DisplayName(app)} window";
            if (session is null)
            {
                yield return (text, Skipped, snapshot.Unconnected.Contains(app)
                    ? $"{TabApps.DisplayName(app)} is not connected. Run 'vd setup {app}', then roll back again."
                    : "The tabs were closed.");
                continue;
            }

            var found = snapshot.Tabs.Where(t => t.Connection == session.Connection && t.TabId is { } id && ids.Contains(id)).ToList();
            var missing = ids.Count - found.Count;
            var note = missing > 0 ? $"{missing} of the tabs were closed." : null;
            var away = found.Where(t => t.BrowserWindowId != group.Key && !state.TabsBack.Contains((app, t.TabId!.Value))).ToList();
            if (away.Count == 0)
            {
                yield return (text, found.Count == 0 ? Skipped : InPlace, found.Count == 0 ? "The tabs were closed." : note);
                continue;
            }

            if (session.Tabs.Windows.Any(w => w.Id == group.Key))
            {
                yield return Act(state, text,
                    () => session.Connection.Move(away.Select(t => t.TabId!.Value).ToList(), group.Key),
                    () => state.Leave(away, snapshot),
                    note);
                continue;
            }

            // Tabs from the same closed window that an earlier undo already gathered in a new one join it.
            var key = (app, group.Key);
            if (state.Replacements.TryGetValue(key, out var replacement) && (replacement < 0 || session.Tabs.Windows.Any(w => w.Id == replacement)))
            {
                text = $"move tabs {idText} into the window that replaces their closed one";
                yield return Act(state, text,
                    () => session.Connection.Move(away.Select(t => t.TabId!.Value).ToList(), replacement),
                    () => state.Leave(away, snapshot),
                    note);
                continue;
            }

            // Their window closed when its last tab left: put them together in a new one on their old desktop.
            var desktops = shell.GetDesktops();
            var desktop = group.First().DesktopId is { } desktopId ? desktops.FirstOrDefault(d => d.Id == desktopId) : null;
            text = $"move tabs {idText} into a new {TabApps.DisplayName(app)} window on desktop {(desktop is null ? "?" : Label(desktops, desktop.Id))} (their window was closed)";
            if (desktop is null)
            {
                yield return (text, Skipped, "Their window was closed and its desktop is gone.");
                continue;
            }

            var newWindow = new TabMoveStep(TabMoveKind.NewWindow, app, away, null, session, null);
            yield return Act(state, text,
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
    }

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
        if (window is { IsOnAllDesktops: false, DesktopId: { } desktop } && desktop != shell.CurrentDesktopId())
        {
            return (text, Skipped,
                $"{TabInfo.PartialReason}, and it is on desktop {window.DesktopNumber}. Switch there, then run this rollback again.");
        }

        var tabs = terminal.GetTabs(handle);
        if (index >= tabs.Count)
            return (text, Skipped, tabs.Count == 0 ? TerminalReach.HiddenTabRow().Message : "The tab was closed.");
        if (tabs[index].Title == step.OldTitle)
            return (text, InPlace, null);
        if (tabs[index].Title != step.NewTitle)
            return (text, Skipped, $"The tab is called '{Short(tabs[index].Title)}' now; vd leaves a title it did not set.");

        return Act(state, text, () => terminal.Rename(handle, index, step.OldTitle), () => { });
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
        if (step.DesktopId is not { } id)
            return (text, Skipped, "The desktop was never created.");

        var desktops = shell.GetDesktops();
        var order = state.Order(shell);
        var index = order.IndexOf(id);
        if (index < 0)
            return (text, InPlace, "It is gone already.");
        if (order.Count < 2)
            return (text, Skipped, "It is the only desktop.");

        var windows = shell.GetWindows()
            .Where(w => !w.IsOnAllDesktops && state.DesktopOf(w) == id && !state.Emptied.Contains(w.Handle))
            .ToList();
        if (windows.Count > 0)
            return (text, Skipped, $"It is kept: {(windows.Count == 1 ? "1 window is" : $"{windows.Count} windows are")} still on it.");

        var fallback = order[index == 0 ? 1 : index - 1];
        text = $"remove desktop {Label(desktops, id)} that the layout created";
        return Act(state, text, () => shell.RemoveDesktop(id, fallback), () => order.RemoveAt(index));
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
    private sealed class State(bool dryRun)
    {
        private List<Guid>? _order;

        public bool DryRun { get; } = dryRun;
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
