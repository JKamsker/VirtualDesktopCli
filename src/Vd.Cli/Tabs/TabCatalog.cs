using System.Globalization;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs.Bridge;
using Vd.Cli.Tabs.Terminal;

namespace Vd.Cli.Tabs;

/// <summary>Collects tabs from connected browsers and Windows Terminal and places them on desktops.</summary>
public sealed class TabCatalog(IVirtualDesktopShell shell, ITabBridge bridge, ITerminalTabs terminal, IWindowHints hints, CliRuntime runtime)
{
    /// <param name="app">Only this app's tabs (a <see cref="TabApps"/> key), or all when null.</param>
    /// <param name="warnUnconnected">
    /// Warn about running browsers without the extension. Listing warns because tabs are missing from
    /// the output; commands that act on a selector only mention it when nothing matches.
    /// </param>
    public TabSnapshot Load(string? app = null, bool warnUnconnected = false)
    {
        var windows = shell.GetWindows();
        List<BrowserSession> sessions = app == TabApps.Terminal ? [] : LoadBrowsers(windows, app);
        var tabs = sessions.SelectMany(ToTabs).ToList();

        if (app is null or TabApps.Terminal)
            tabs.AddRange(LoadTerminal(windows));

        var unconnected = UnconnectedBrowsers(windows, sessions, app);
        if (warnUnconnected)
        {
            foreach (var browser in unconnected)
            {
                runtime.Warn($"{browser.DisplayName} is running, but its vd extension is not connected, so its tabs are missing. "
                    + $"Run 'vd setup {browser.Key}'.");
            }
        }

        return new TabSnapshot(tabs, sessions, windows, unconnected.Select(b => b.Key).ToList());
    }

    private List<BrowserSession> LoadBrowsers(IReadOnlyList<WindowInfo> windows, string? app)
    {
        var sessions = new List<BrowserSession>();
        var taken = new HashSet<nint>();

        foreach (var connection in bridge.Connect())
        {
            if (app is not null && connection.Info.Browser != app)
                continue;

            BrowserTabs list;
            try
            {
                list = connection.List();
            }
            catch (CliException ex)
            {
                runtime.Warn($"Skipped {TabApps.DisplayName(connection.Info.Browser)}: {ex.Message}");
                continue;
            }

            var processName = TabApps.ProcessName(connection.Info.Browser);
            var own = windows
                .Where(w => w.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase) && !taken.Contains(w.Handle))
                .ToList();

            // Edge and Edge Beta are both msedge and share the hints of "edge": only the windows of the browser
            // process behind this connection may match, or a remembered pair could hand one the other's window.
            // If none of them belongs to that process, the guess is off and the title match alone decides, as before.
            var owner = connection.Info.BrowserProcessId ?? ProcessTree.FindAncestor(connection.Info.HostProcessId, processName);
            if (owner is { } browserProcess && own.Any(w => w.ProcessId == browserProcess))
                own = own.Where(w => w.ProcessId == browserProcess).ToList();

            var candidates = own
                .Select(w => new BrowserWindowMatcher.Candidate(w.Handle, w.Title, shell.GetWindowFrame(w.Handle)))
                .ToList();

            var byHandle = windows.ToDictionary(w => w.Handle);
            var pairs = BrowserWindowMatcher.Match(list.Windows, candidates, hints.Get(connection.Info.Browser));
            hints.Remember(connection.Info.Browser, pairs);
            var matched = pairs.ToDictionary(m => m.Key, m => byHandle[m.Value]);
            taken.UnionWith(matched.Values.Select(w => w.Handle));

            runtime.Trace($"tab bridge: {connection.Info.Browser}: {list.Windows.Count} windows, {matched.Count} matched to handles");
            sessions.Add(new BrowserSession(connection, list, matched));
        }

        return sessions;
    }

    private static IEnumerable<TabInfo> ToTabs(BrowserSession session)
    {
        var browser = session.Connection.Info.Browser;
        var groups = session.Tabs.Groups.ToDictionary(g => g.Id);

        foreach (var window in session.Tabs.Windows)
        {
            var handle = session.Windows.GetValueOrDefault(window.Id);
            foreach (var tab in window.Tabs.OrderBy(t => t.Index))
            {
                string? group = tab.GroupId < 0 ? null
                    : groups.TryGetValue(tab.GroupId, out var g) && !string.IsNullOrEmpty(g.Title) ? g.Title
                    : "(unnamed group)";

                yield return new TabInfo(
                    $"{browser}:{tab.Id.ToString(CultureInfo.InvariantCulture)}",
                    browser,
                    tab.Index,
                    tab.Title,
                    tab.Url,
                    tab.Active,
                    tab.Pinned,
                    group,
                    handle,
                    session.Connection,
                    tab.Id,
                    window.Id,
                    window.Incognito);
            }
        }
    }

    private IEnumerable<TabInfo> LoadTerminal(IReadOnlyList<WindowInfo> windows)
    {
        var current = shell.CurrentDesktopId();
        foreach (var window in windows.Where(w => w.ProcessName.Equals("WindowsTerminal", StringComparison.OrdinalIgnoreCase)))
        {
            var tabs = terminal.GetTabs(window.Handle);
            if (tabs.Count == 0)
            {
                // On the current desktop: the tab row is hidden and the window is its single tab.
                // Elsewhere Terminal exposes nothing, so only the active tab (the window title) is known,
                // not its position: the id names "whichever tab is selected", not tab 1.
                var partial = window.DesktopId != current && !window.IsOnAllDesktops;
                var id = partial ? ActiveTerminalId(window) : TerminalId(window, 0);
                yield return new TabInfo(id, TabApps.Terminal, 0, window.Title, null, true, false, null, window, Partial: partial);
                continue;
            }

            foreach (var tab in tabs)
                yield return new TabInfo(TerminalId(window, tab.Index), TabApps.Terminal, tab.Index, tab.Title, null, tab.Selected, false, null, window);
        }
    }

    /// <summary>terminal:0x1A2B:2 = second tab of that window (1-based, as the tab row shows them).</summary>
    public static string TerminalId(WindowInfo window, int index) => $"{TabApps.Terminal}:{window.HandleHex}:{index + 1}";

    /// <summary>
    /// terminal:0x1A2B:active = the selected tab of that window. Listed for Terminal windows on other desktops,
    /// whose tab positions are unknown; once the window is on the current desktop it resolves to the selected tab.
    /// </summary>
    public static string ActiveTerminalId(WindowInfo window) => $"{TabApps.Terminal}:{window.HandleHex}:{TabSelector.ActiveSuffix}";

    private static List<TabApps.App> UnconnectedBrowsers(IReadOnlyList<WindowInfo> windows, IReadOnlyList<BrowserSession> sessions, string? app)
    {
        var connected = sessions.Select(s => s.Connection.Info.Browser).ToHashSet();
        return windows
            .Select(w => TabApps.ByProcess(w.ProcessName))
            .OfType<TabApps.App>()
            .Where(a => a.Key != TabApps.Terminal && (app is null || a.Key == app) && !connected.Contains(a.Key))
            .DistinctBy(a => a.Key)
            .ToList();
    }
}
