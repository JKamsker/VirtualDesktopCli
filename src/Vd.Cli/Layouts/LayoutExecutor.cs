using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Terminal;

namespace Vd.Cli.Layouts;

/// <summary>
/// Applies a <see cref="LayoutPlan"/> in its order. Each change is first recorded in the journal (status pending)
/// with what it takes to undo it, then made, then marked done or failed. A failing change does not stop the rest.
/// The user stays on the desktop they were looking at.
/// </summary>
public sealed class LayoutExecutor(
    IVirtualDesktopShell shell,
    ITerminalTabs terminal,
    TabMover mover,
    ILayoutJournal journal,
    SystemBoot boot,
    CliRuntime runtime)
{
    public sealed record Outcome(LayoutJournalRecord Journal, IReadOnlyList<ChangeView> Changes, IReadOnlyList<(ChangeView Change, CliException Error)> Failed);

    public Outcome Apply(LayoutPlan plan)
    {
        var now = DateTimeOffset.Now;
        var record = new LayoutJournalRecord
        {
            Id = journal.NewId(now),
            Time = now,
            File = Path.GetFullPath(plan.File.Path),
            Planned = plan.Changes.Count,
            BootTime = boot.Time,
        };

        var created = new Dictionary<PlannedDesktop, Guid>();
        var views = LayoutFormat.Views(plan).Select(v => v with { Status = LayoutJournalStep.PendingStatus }).ToArray();
        var failed = new List<(ChangeView, CliException)>();
        var origin = shell.CurrentDesktopId();
        try
        {
            for (var i = 0; i < plan.Changes.Count; i++)
            {
                var step = new LayoutJournalStep { Kind = plan.Changes[i].Kind, Text = views[i].Text };
                record.Steps.Add(step);
                try
                {
                    var change = Prepare(plan.Changes[i], step, created);

                    // Recorded before it happens: an interrupted run can still be rolled back.
                    journal.Save(record);
                    runtime.Trace($"layout: {step.Text}");
                    change();
                    step.Status = LayoutJournalStep.DoneStatus;
                }
                catch (CliException ex) when (ex.Kind != "journal_error")
                {
                    step.Status = LayoutJournalStep.FailedStatus;
                    step.Error = ex.Message;
                    failed.Add((views[i] with { Status = step.Status }, ex));
                }

                views[i] = views[i] with { Status = step.Status };
                journal.Save(record);
            }
        }
        finally
        {
            if (shell.GetDesktops().Any(d => d.Id == origin))
                shell.ReturnTo(origin);
        }

        return new Outcome(record, views, failed);
    }

    /// <summary>Fills the journal step from the live state and returns the change itself.</summary>
    private Action Prepare(LayoutChange change, LayoutJournalStep step, Dictionary<PlannedDesktop, Guid> created)
    {
        switch (change)
        {
            case CreateDesktopChange c:
                // Journaled with the name before the desktop exists: if vd stops between creating it and recording
                // its id, rollback can still find it by this name.
                step.NewName = c.Desktop.Name;
                return () =>
                {
                    var desktop = shell.CreateDesktop(c.Desktop.Name);
                    created[c.Desktop] = desktop.Id;
                    step.DesktopId = desktop.Id;
                };

            case RenameDesktopChange r:
            {
                var desktop = Desktop(r.Desktop, created);
                step.DesktopId = desktop.Id;
                step.OldName = desktop.Name;
                step.NewName = r.NewName;
                return () => shell.RenameDesktop(desktop.Id, r.NewName);
            }

            case MoveDesktopChange m:
            {
                var desktop = Desktop(m.Desktop, created);
                var count = shell.GetDesktops().Count;
                var target = Math.Min(m.To, count) - 1;
                step.DesktopId = desktop.Id;
                step.OldPosition = desktop.Number - 1;
                step.NewPosition = target;
                return () => shell.MoveDesktop(desktop.Id, target);
            }

            case RenameTerminalChange t:
            {
                // Tabs are addressed by position, and a tab opened or closed since the plan shifts the others:
                // only rename the tab that still carries the title the plan saw there.
                var window = Live(t.Tab.Window!.Handle);
                var live = terminal.GetTabs(window.Handle);
                if (t.Tab.Index >= live.Count || live[t.Tab.Index].Title != t.Tab.Title)
                {
                    var now = t.Tab.Index < live.Count ? $"is called '{live[t.Tab.Index].Title}' now" : "is gone";
                    throw CliException.Conflict(
                        $"Tab {t.Tab.Index + 1} of Terminal window {window.HandleHex} {now}, not '{t.Tab.Title}' as planned, so it was not renamed.",
                        "Run 'vd layout plan' again to see the tabs as they are now.");
                }

                step.Window = window.Handle;
                step.Process = window.ProcessName;
                step.ProcessId = window.ProcessId;
                step.TabIndex = t.Tab.Index;
                step.OldTitle = live[t.Tab.Index].Title;
                step.NewTitle = t.Title;
                return () => terminal.Rename(window.Handle, t.Tab.Index, t.Title);
            }

            case MoveTabsChange t:
            {
                var desktop = Desktop(t.Desktop, created);
                var tabStep = t.Step;
                step.App = tabStep.App;
                step.ToDesktopId = desktop.Id;
                step.Mode = tabStep.Kind.ToString();
                step.Session = tabStep.Tabs.Select(tab => tab.Connection?.Info.HostProcessId).FirstOrDefault(pid => pid is not null);

                var desktopOf = tabStep.Tabs.Select(tab => tab.Window?.Handle).OfType<nint>().Distinct()
                    .ToDictionary(h => h, h => shell.DescribeWindow(h)?.DesktopId);
                step.Tabs = tabStep.Tabs.Where(tab => tab.TabId is not null && tab.BrowserWindowId is not null)
                    .Select(tab => new LayoutJournalTab(tab.TabId!.Value, tab.BrowserWindowId!.Value, tab.Index,
                        tab.Window is { } w ? desktopOf[w.Handle] : null, tab.Title, tab.Url))
                    .ToList();

                if (tabStep.Kind == TabMoveKind.WholeWindow)
                {
                    var window = Live(tabStep.Window!.Handle);
                    step.Window = window.Handle;
                    step.Process = window.ProcessName;
                    step.ProcessId = window.ProcessId;
                    step.Title = window.Title;
                    step.FromDesktopId = window.DesktopId;
                }

                return () =>
                {
                    // Recorded even when finding the new window fails afterwards: the tabs did move into it.
                    int? target = null;
                    try
                    {
                        mover.Execute(tabStep, desktop, out target);
                    }
                    finally
                    {
                        step.ToWindowId = target;
                    }
                };
            }

            case MoveWindowChange w:
            {
                var desktop = Desktop(w.Desktop, created);
                var window = Live(w.Window.Handle);
                step.Window = window.Handle;
                step.Process = window.ProcessName;
                step.ProcessId = window.ProcessId;
                step.Title = window.Title;
                step.FromDesktopId = window.DesktopId;
                step.ToDesktopId = desktop.Id;
                return () => shell.MoveWindow(window.Handle, desktop.Id);
            }

            default:
                throw new InvalidOperationException($"Unknown change {change.Kind}.");
        }
    }

    private WindowInfo Live(nint handle) =>
        shell.DescribeWindow(handle) ?? throw CliException.NotFound($"Window 0x{(long)handle:X} was closed.");

    private DesktopInfo Desktop(PlannedDesktop desktop, Dictionary<PlannedDesktop, Guid> created)
    {
        var id = desktop.Existing?.Id
            ?? (created.TryGetValue(desktop, out var made) ? made : throw CliException.Conflict($"Desktop '{desktop.Name}' was not created, so nothing can go there."));
        return shell.GetDesktops().FirstOrDefault(d => d.Id == id)
            ?? throw CliException.NotFound($"Desktop '{desktop.Name}' no longer exists.");
    }
}
