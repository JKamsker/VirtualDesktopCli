using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Windows;
using YamlDotNet.Serialization;

namespace Vd.Cli.Layouts;

/// <summary>
/// Describes the current state as a layout, so that applying it later puts things back here. Only durable rules
/// are written; a rule that would match something else tomorrow is worse than none.
/// <list type="bullet">
/// <item>Desktops: by name; unnamed ones, and ones whose name another desktop shares, also by id (<c>from: GUID</c>).</item>
/// <item>Windows: <c>proc:NAME</c> when all of that app's windows share a desktop (never for host processes like
/// ApplicationFrameHost, see <see cref="IsHostProcess"/>), otherwise <c>proc:NAME&amp;title:</c>
/// with spinner glyphs and the app's suffix stripped; never a bare <c>title:</c>, which could catch another app's window. Never a handle: windows without a lasting, unique title are left out with a note,
/// and so are Terminal and browser windows, whose title is only that of their selected tab.</item>
/// <item>Tabs of connected browsers: <c>url=EXACT</c>, or <c>url:</c> without the query string when that still matches
/// only this tab. Never an id. New-tab pages are left out. Their windows get no window rule: the tab rules place them.</item>
/// </list>
/// Every rule is checked against the live state to match only things on its own desktop.
/// </summary>
public static partial class LayoutExporter
{
    /// <param name="From">The desktop's id, when its name alone cannot find it again.</param>
    public sealed record SavedDesktop(string Name, string? From, IReadOnlyList<string> Windows, IReadOnlyList<string> Tabs);

    /// <param name="Unsaved">Windows and tabs left out because nothing about them lasts (their handle or id would).</param>
    /// <param name="Order">Whether to write <c>order: true</c>: only where this Windows can reorder desktops, else the file would not apply.</param>
    public sealed record Export(IReadOnlyList<SavedDesktop> Desktops, IReadOnlyList<LayoutNote> Notes, IReadOnlyList<string> Unsaved, bool Order = true)
    {
        public int Windows => Desktops.Sum(d => d.Windows.Count);
        public int Tabs => Desktops.Sum(d => d.Tabs.Count);
    }

    public static Export Build(IVirtualDesktopShell shell, TabSnapshot snapshot)
    {
        var desktops = shell.GetDesktops();
        var windows = shell.GetWindows();
        var notes = new List<LayoutNote>();
        var unsaved = new List<string>();
        var browserWindows = snapshot.Browsers.SelectMany(s => s.Windows.Values).Select(w => w.Handle).ToHashSet();

        var windowRules = desktops.ToDictionary(d => d.Id, _ => new List<string>());
        var appRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // processes saved as a bare proc:NAME
        var movable = windows.Where(w => !w.IsOnAllDesktops && !browserWindows.Contains(w.Handle)).ToList();
        foreach (var app in movable.GroupBy(w => w.ProcessName, StringComparer.OrdinalIgnoreCase))
        {
            var places = app.Select(w => w.DesktopId).Distinct().ToList();
            var proc = $"proc:{app.Key}";
            if (places is [{ } only] && !IsHostProcess(app.Key) && OnlyOn(shell, proc, only))
            {
                windowRules[only].Add(proc);
                appRules.Add(app.Key);
                continue;
            }

            foreach (var window in app)
            {
                if (window.DesktopId is not { } desktop)
                {
                    notes.Add(new LayoutNote("skipped", $"Window {Describe(window)} is on no known desktop; left out."));
                    continue;
                }

                if (WindowRule(shell, window, desktop) is { } rule)
                {
                    if (!windowRules[desktop].Contains(rule, StringComparer.Ordinal))
                        windowRules[desktop].Add(rule);
                }
                else
                {
                    unsaved.Add($"window {Describe(window)}");
                }
            }
        }

        var tabRules = desktops.ToDictionary(d => d.Id, _ => new List<string>());
        var newTabs = 0;
        foreach (var tab in snapshot.Tabs.Where(t => !t.IsTerminal))
        {
            if (tab.Window is not { IsOnAllDesktops: false, DesktopId: { } desktop })
            {
                if (tab.Window is null)
                    notes.Add(new LayoutNote("skipped", $"Tab {tab.Id} '{WindowFormat.Truncate(tab.Title, 40)}' is in a window vd could not identify; left out."));
                continue;
            }

            if (IsNewTabPage(tab.Url))
            {
                newTabs++;
                continue;
            }

            var rule = TabRule(tab, desktop, snapshot);
            if (rule is null)
                unsaved.Add($"tab '{WindowFormat.Truncate(tab.Title, 40)}' ({WindowFormat.Truncate(tab.Url ?? "no URL", 60)})");
            else if (!tabRules[desktop].Contains(rule, StringComparer.Ordinal))
                tabRules[desktop].Add(rule);
        }

        if (newTabs > 0)
            notes.Add(new LayoutNote("skipped", $"{(newTabs == 1 ? "1 new-tab page was" : $"{newTabs} new-tab pages were")} left out: a rule for one would match every new tab."));

        if (unsaved.Count > 0)
        {
            notes.Add(new LayoutNote("unsaved",
                $"Not saved: {unsaved.Count} item(s) have no stable identity (only a handle, a tab id or a title that changes): {string.Join("; ", unsaved.Take(8))}"
                + (unsaved.Count > 8 ? $"; and {unsaved.Count - 8} more." : ".")
                + " They stay wherever they are when the layout is applied."));
        }

        foreach (var app in snapshot.Unconnected)
        {
            // Its windows are titled after their selected tab, so they are saved only as a whole app (proc:NAME), if at all.
            var byApp = TabApps.ProcessName(app) is { } process && appRules.Contains(process);
            notes.Add(new LayoutNote("unconnected", byApp
                ? $"{TabApps.DisplayName(app)} is not connected, so its tabs are not saved and its windows only by app. Run 'vd setup {app}'."
                : $"{TabApps.DisplayName(app)} is not connected, so its tabs are not saved. Run 'vd setup {app}'."));
        }

        var saved = desktops.Select(d => new SavedDesktop(
                d.Name ?? d.DisplayName,
                NeedsId(d, desktops) ? d.Id.ToString() : null,
                windowRules[d.Id],
                tabRules[d.Id]))
            .ToList();
        return new Export(saved, notes, unsaved, shell.Capabilities.Supports(ShellFeature.ReorderDesktops));
    }

    /// <summary>
    /// "Desktop 3" is a position, not a name, and two desktops may share a name: such desktops are claimed by id.
    /// </summary>
    private static bool NeedsId(DesktopInfo desktop, IReadOnlyList<DesktopInfo> desktops) =>
        desktop.Name is null
        || desktops.Count(d => d.Name?.Equals(desktop.Name, StringComparison.OrdinalIgnoreCase) == true) > 1;

    private static string? WindowRule(IVirtualDesktopShell shell, WindowInfo window, Guid desktop)
    {
        // Terminal and browser windows are titled after their selected tab, which is not the window.
        if (TabApps.ByProcess(window.ProcessName) is not null)
            return null;

        // Scoped to the app: a short title like "Cloud" (an Explorer folder) must not later catch a browser or Terminal
        // window whose selected tab happens to contain the word.
        if (window.ProcessName.Contains('&') || window.ProcessName == "?")
            return null;

        var bare = StripStatus(window.Title);
        foreach (var title in new[] { StripAppSuffix(bare), bare }.Distinct(StringComparer.Ordinal))
        {
            var rule = $"proc:{window.ProcessName}{WindowSelector.AndTitle}{title}";
            if (!string.IsNullOrWhiteSpace(title) && OnlyOn(shell, rule, desktop))
                return rule;
        }

        return null;
    }

    private static string? TabRule(TabInfo tab, Guid desktop, TabSnapshot snapshot)
    {
        if (string.IsNullOrWhiteSpace(tab.Url))
            return null;

        // Query strings and fragments are mostly session and tracking noise (search ids, utm_…); without them the
        // rule lasts, as long as it still finds this tab and nothing else.
        if (Uri.TryCreate(tab.Url, UriKind.Absolute, out var uri) && (uri.Query.Length > 1 || uri.Fragment.Length > 1))
        {
            var page = $"url:{uri.GetLeftPart(UriPartial.Path)}";
            if (Matches(snapshot, page) is [var only] && only == tab)
                return page;
        }

        var exact = $"{TabSelector.ExactUrlPrefix}{tab.Url}";
        return TabsOnlyOn(snapshot, exact, desktop) ? exact : null;
    }

    /// <summary>
    /// Processes that host other apps' windows: every UWP app runs in ApplicationFrameHost, Java apps in java(w), and so
    /// on. A bare <c>proc:</c> rule for one would catch any app it hosts later, so they are always saved with a title.
    /// </summary>
    public static bool IsHostProcess(string processName) => HostProcesses.Contains(processName);

    private static readonly HashSet<string> HostProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApplicationFrameHost", "dllhost", "rundll32", "java", "javaw", "python", "pythonw", "py", "pyw", "node", "electron",
        "mmc", "wscript", "cscript", "conhost",
    };

    /// <summary>Browser start pages: a rule for one would match every new tab, everywhere.</summary>
    public static bool IsNewTabPage(string? url) => url is not null && NewTabPage().IsMatch(url);

    [GeneratedRegex(@"^(about:(blank|home|newtab|privatebrowsing)|[a-z-]+://(newtab|new-tab-page|startpage|local-ntp)(/.*)?)$", RegexOptions.IgnoreCase)]
    private static partial Regex NewTabPage();

    /// <summary>Leading spinner and status glyphs, as Claude Code and other tools put them before their title (◐ ✳ ⠋ ●).</summary>
    public static string StripStatus(string title) => LeadingStatus().Replace(title, string.Empty).Trim();

    [GeneratedRegex(@"^[\s\*·•●◐-◓✢-✽⠀-⣿]+")]
    private static partial Regex LeadingStatus();

    /// <summary>" - Visual Studio Code", " — Mozilla Firefox", " – File Explorer" and the like.</summary>
    public static string StripAppSuffix(string title) => AppSuffix().Replace(title, string.Empty).Trim();

    [GeneratedRegex(@"\s+[-–—]\s+(Mozilla Firefox|Microsoft​?\s?Edge|Google Chrome|Brave|Opera|Vivaldi|Datei-Explorer|File Explorer|Visual Studio Code|Cursor)$", RegexOptions.IgnoreCase)]
    private static partial Regex AppSuffix();

    private static bool OnlyOn(IVirtualDesktopShell shell, string rule, Guid desktop)
    {
        try
        {
            return WindowSelector.Resolve(rule, shell).Where(w => !w.IsOnAllDesktops).All(w => w.DesktopId == desktop);
        }
        catch (CliException)
        {
            return false;
        }
    }

    private static IReadOnlyList<TabInfo> Matches(TabSnapshot snapshot, string rule)
    {
        try
        {
            return TabSelector.Resolve(rule, snapshot, 0);
        }
        catch (CliException)
        {
            return [];
        }
    }

    private static bool TabsOnlyOn(TabSnapshot snapshot, string rule, Guid desktop) =>
        Matches(snapshot, rule) is { Count: > 0 } tabs && tabs.All(t => t.Window is { IsOnAllDesktops: false } w && w.DesktopId == desktop);

    private static string Describe(WindowInfo w) => $"{w.HandleHex} {w.ProcessName} '{WindowFormat.Truncate(w.Title, 40)}'";

    public static string Serialize(Export export, bool json, DateTimeOffset time)
    {
        var desktops = export.Desktops.Select(d =>
        {
            var entry = new Dictionary<string, object> { ["name"] = d.Name };
            if (d.From is not null)
                entry["from"] = d.From;
            if (d.Windows.Count > 0)
                entry["windows"] = d.Windows;
            if (d.Tabs.Count > 0)
                entry["tabs"] = d.Tabs;
            return entry;
        }).ToList();

        var options = new Dictionary<string, object> { ["others"] = "stay" };
        if (export.Order)
            options["order"] = true;
        var document = new Dictionary<string, object>
        {
            ["version"] = LayoutParser.CurrentVersion,
            ["desktops"] = desktops,
            ["options"] = options,
        };

        if (json)
        {
            return JsonSerializer.Serialize(document, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }) + Environment.NewLine;
        }

        // Quoted where YAML would read something else: a desktop called 'null', '~', 'yes' or '42' stays a name.
        var yaml = new SerializerBuilder().WithQuotingNecessaryStrings().Build().Serialize(document);
        var header = new StringBuilder()
            .AppendLine($"# vd layout, saved {time:yyyy-MM-dd HH:mm}. Apply with 'vd layout apply <this file>'; undo with 'vd layout rollback'.")
            .AppendLine("# Unnamed desktops are claimed by id ('from:'), so they keep their place after a reorder.")
            .AppendLine("# Programs to start when they are missing go under 'launch:' of a desktop; save never writes those (see docs/layouts.md).");
        if (export.Unsaved.Count > 0)
        {
            header.AppendLine($"# Not saved, because nothing about them lasts (they stay where they are when this is applied):");
            foreach (var item in export.Unsaved)
                header.AppendLine($"#   {item.ReplaceLineEndings(" ")}");
        }

        return header + yaml;
    }
}
