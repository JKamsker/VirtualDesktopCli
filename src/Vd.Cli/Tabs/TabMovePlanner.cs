using Vd.Cli.Shell;

namespace Vd.Cli.Tabs;

public enum TabMoveKind
{
    /// <summary>Every tab of a window is selected: move the window itself.</summary>
    WholeWindow,

    /// <summary>Append the tabs to a browser window that is (or is about to be) on the target desktop.</summary>
    ExistingWindow,

    /// <summary>Pull the tabs into a new browser window, then move that window.</summary>
    NewWindow,
}

public sealed record TabMoveStep(TabMoveKind Kind, string App, IReadOnlyList<TabInfo> Tabs, WindowInfo? Window, BrowserSession? Session, int? BrowserWindowId);

public sealed record SkippedTab(TabInfo Tab, string Reason);

public sealed record TabMovePlan(IReadOnlyList<TabMoveStep> Steps, IReadOnlyList<TabInfo> AlreadyThere, IReadOnlyList<SkippedTab> Skipped);

/// <summary>
/// Decides how to get tabs onto a desktop with the least disruption: join an existing window of
/// the same browser there, move whole windows when all their tabs are selected, and only then
/// open a new window. Terminal tabs can only travel with their whole window.
/// </summary>
public static class TabMovePlanner
{
    public const string TerminalLimit =
        "Windows Terminal cannot detach a single tab from outside. Drag the tab out of its window, then use 'vd window move'.";

    public static TabMovePlan Plan(IReadOnlyList<TabInfo> tabs, TabSnapshot snapshot, DesktopInfo desktop, bool newWindow)
    {
        var steps = new List<TabMoveStep>();
        var skipped = new List<SkippedTab>();
        // With --new-window, tabs already on the desktop still move: into their own window there.
        var alreadyThere = newWindow
            ? []
            : tabs.Where(t => t.Window?.DesktopId == desktop.Id && t.Window is { IsOnAllDesktops: false }).ToList();
        var pending = tabs.Except(alreadyThere).ToList();

        foreach (var window in pending.Where(t => t.IsTerminal).GroupBy(t => t.Window!.Handle))
        {
            var selected = window.ToList();
            var all = snapshot.Tabs.Count(t => t.IsTerminal && t.Window?.Handle == window.Key);
            var host = selected[0].Window!;
            if (host.IsOnAllDesktops)
                skipped.AddRange(selected.Select(t => new SkippedTab(t, "Its window is pinned to all desktops. Run 'vd window unpin' first.")));
            else if (selected.Count == all)
                steps.Add(new TabMoveStep(TabMoveKind.WholeWindow, TabApps.Terminal, selected, host, null, null));
            else
                skipped.AddRange(selected.Select(t => new SkippedTab(t, TerminalLimit)));
        }

        var browserTabs = pending.Where(t => !t.IsTerminal);
        foreach (var group in browserTabs.GroupBy(t => (t.Connection, t.Incognito)))
        {
            var session = snapshot.Browsers.First(s => s.Connection == group.Key.Connection);
            steps.AddRange(PlanBrowser(group.OrderBy(t => t.Window?.DesktopNumber).ThenBy(t => t.Index).ToList(), session, group.Key.Incognito, desktop, newWindow));
        }

        return new TabMovePlan(steps, alreadyThere, skipped);
    }

    private static IEnumerable<TabMoveStep> PlanBrowser(
        List<TabInfo> tabs, BrowserSession session, bool incognito, DesktopInfo desktop, bool newWindow)
    {
        var app = tabs[0].App;
        var windowsById = session.Tabs.Windows.ToDictionary(w => w.Id);

        if (!newWindow)
        {
            // Private and normal tabs cannot share a window.
            var target = session.Windows
                .Where(w => w.Value.DesktopId == desktop.Id && !w.Value.IsOnAllDesktops && windowsById[w.Key].Incognito == incognito)
                .OrderByDescending(w => windowsById[w.Key].Tabs.Count)
                .Select(w => (Id: w.Key, Window: w.Value))
                .FirstOrDefault();

            if (target.Window is not null)
            {
                yield return new TabMoveStep(TabMoveKind.ExistingWindow, app, tabs, target.Window, session, target.Id);
                yield break;
            }
        }

        var whole = tabs
            .GroupBy(t => t.BrowserWindowId!.Value)
            .Where(g => g.Count() == windowsById[g.Key].Tabs.Count
                && session.Windows.TryGetValue(g.Key, out var w) && !w.IsOnAllDesktops)
            .ToList();

        foreach (var window in whole)
            yield return new TabMoveStep(TabMoveKind.WholeWindow, app, window.ToList(), session.Windows[window.Key], session, window.Key);

        var rest = tabs.Except(whole.SelectMany(g => g)).ToList();
        if (rest.Count == 0)
            yield break;

        if (whole.Count > 0)
            yield return new TabMoveStep(TabMoveKind.ExistingWindow, app, rest, session.Windows[whole[0].Key], session, whole[0].Key);
        else
            yield return new TabMoveStep(TabMoveKind.NewWindow, app, rest, null, session, null);
    }
}
