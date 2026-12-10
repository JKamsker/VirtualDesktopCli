using System.Text.Encodings.Web;
using System.Text.Json;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Windows;
using YamlDotNet.Serialization;

namespace Vd.Cli.Layouts;

/// <summary>
/// Describes the current state as a layout, so that applying it later puts things back here.
/// <list type="bullet">
/// <item>Windows: <c>proc:NAME</c> when all of that app's windows share a desktop, otherwise one <c>title:</c> rule per
/// window, or its handle when the title also matches windows elsewhere.</item>
/// <item>Tabs of connected browsers: <c>url:</c> with the exact URL (an id when the URL is also open elsewhere). Their
/// windows get no window rule: the tab rules place them.</item>
/// </list>
/// Every rule is checked against the live state to match only things on its own desktop.
/// </summary>
public static class LayoutExporter
{
    public sealed record SavedDesktop(string Name, IReadOnlyList<string> Windows, IReadOnlyList<string> Tabs);

    public sealed record Export(IReadOnlyList<SavedDesktop> Desktops, IReadOnlyList<LayoutNote> Notes)
    {
        public int Windows => Desktops.Sum(d => d.Windows.Count);
        public int Tabs => Desktops.Sum(d => d.Tabs.Count);
    }

    public static Export Build(IVirtualDesktopShell shell, TabSnapshot snapshot)
    {
        var desktops = shell.GetDesktops();
        var windows = shell.GetWindows();
        var notes = new List<LayoutNote>();
        var browserWindows = snapshot.Browsers.SelectMany(s => s.Windows.Values).Select(w => w.Handle).ToHashSet();

        var windowRules = desktops.ToDictionary(d => d.Id, _ => new List<string>());
        var movable = windows.Where(w => !w.IsOnAllDesktops && !browserWindows.Contains(w.Handle)).ToList();
        foreach (var app in movable.GroupBy(w => w.ProcessName, StringComparer.OrdinalIgnoreCase))
        {
            var places = app.Select(w => w.DesktopId).Distinct().ToList();
            var proc = $"proc:{app.Key}";
            if (places is [{ } only] && OnlyOn(shell, proc, only))
            {
                windowRules[only].Add(proc);
                continue;
            }

            foreach (var window in app)
            {
                if (window.DesktopId is not { } desktop)
                {
                    notes.Add(new LayoutNote("skipped", $"Window {window.HandleHex} {window.ProcessName} '{WindowFormat.Truncate(window.Title, 40)}' is on no known desktop; left out."));
                    continue;
                }

                var title = $"title:{window.Title}";
                windowRules[desktop].Add(!string.IsNullOrWhiteSpace(window.Title) && OnlyOn(shell, title, desktop) ? title : window.HandleHex);
            }
        }

        var tabRules = desktops.ToDictionary(d => d.Id, _ => new List<string>());
        foreach (var tab in snapshot.Tabs.Where(t => !t.IsTerminal))
        {
            if (tab.Window is not { IsOnAllDesktops: false, DesktopId: { } desktop })
            {
                if (tab.Window is null)
                    notes.Add(new LayoutNote("skipped", $"Tab {tab.Id} '{WindowFormat.Truncate(tab.Title, 40)}' is in a window vd could not identify; left out."));
                continue;
            }

            var rule = TabRule(tab, desktop, snapshot);
            if (rule is null)
                notes.Add(new LayoutNote("skipped", $"Tab {tab.Id} '{WindowFormat.Truncate(tab.Title, 40)}' cannot be told apart from tabs on other desktops; left out."));
            else if (!tabRules[desktop].Contains(rule, StringComparer.Ordinal))
                tabRules[desktop].Add(rule);
        }

        foreach (var app in snapshot.Unconnected)
            notes.Add(new LayoutNote("unconnected", $"{TabApps.DisplayName(app)} is not connected, so its windows are saved whole, without tab rules. Run 'vd setup {app}'."));

        var saved = desktops.Select(d => new SavedDesktop(d.Name ?? d.DisplayName, windowRules[d.Id], tabRules[d.Id])).ToList();
        return new Export(saved, notes);
    }

    private static string? TabRule(TabInfo tab, Guid desktop, TabSnapshot snapshot)
    {
        if (!string.IsNullOrWhiteSpace(tab.Url) && TabsOnlyOn(snapshot, $"url:{tab.Url}", desktop))
            return $"url:{tab.Url}";
        return TabsOnlyOn(snapshot, tab.Id, desktop) ? tab.Id : null;
    }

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

    private static bool TabsOnlyOn(TabSnapshot snapshot, string rule, Guid desktop)
    {
        try
        {
            return TabSelector.Resolve(rule, snapshot, 0).All(t => t.Window is { IsOnAllDesktops: false } w && w.DesktopId == desktop);
        }
        catch (CliException)
        {
            return false;
        }
    }

    public static string Serialize(Export export, bool json, DateTimeOffset time)
    {
        var desktops = export.Desktops.Select(d =>
        {
            var entry = new Dictionary<string, object> { ["name"] = d.Name };
            if (d.Windows.Count > 0)
                entry["windows"] = d.Windows;
            if (d.Tabs.Count > 0)
                entry["tabs"] = d.Tabs;
            return entry;
        }).ToList();

        var document = new Dictionary<string, object>
        {
            ["version"] = LayoutParser.CurrentVersion,
            ["desktops"] = desktops,
            ["options"] = new Dictionary<string, object> { ["others"] = "stay", ["order"] = true },
        };

        if (json)
        {
            return JsonSerializer.Serialize(document, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }) + Environment.NewLine;
        }

        var yaml = new SerializerBuilder().Build().Serialize(document);
        return $"# vd layout, saved {time:yyyy-MM-dd HH:mm}. Apply with 'vd layout apply <this file>'; undo with 'vd layout rollback'.{Environment.NewLine}{yaml}";
    }
}
