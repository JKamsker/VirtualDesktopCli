using System.Text.Json.Serialization;
using Spectre.Console;
using Vd.Cli.Common;
using Vd.Cli.Windows;

namespace Vd.Cli.Tabs;

/// <summary>JSON shape for a tab.</summary>
/// <param name="Index">0-based position in its window; null for a partial Terminal entry, whose position is unknown.</param>
public sealed record TabView(
    string Id,
    string App,
    string Title,
    string? Url,
    string? Domain,
    int? Index,
    bool Active,
    bool Pinned,
    string? Group,
    string? Window,
    WindowDesktopRef? Desktop,
    bool Partial,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Content = null)
{
    public static TabView From(TabInfo t) => new(
        t.Id,
        t.App,
        t.Title,
        t.Url,
        t.Domain,
        t.Partial ? null : t.Index,
        t.Active,
        t.Pinned,
        t.Group,
        t.Window?.HandleHex,
        t.Window is { DesktopId: { } id } w ? new WindowDesktopRef(w.DesktopNumber ?? 0, id, w.DesktopName) : null,
        t.Partial);
}

public enum TabGrouping
{
    Domain,
    Desktop,
    Window,
    App,
    Group,
}

/// <summary>JSON shape for one row of <c>vd tab list --group-by</c>.</summary>
public sealed record TabGroupView(string Key, int Count, IReadOnlyList<int> Desktops, IReadOnlyList<string> TabIds);

/// <summary>Human rendering for tabs.</summary>
public static class TabFormat
{
    private const int MaxTitleLength = 70;
    private const int MaxDomainLength = 28;

    public const string GroupingSyntax = "domain, desktop, window, app or group";

    public static TabGrouping ParseGrouping(string value) =>
        Enum.TryParse<TabGrouping>(value, ignoreCase: true, out var grouping) && Enum.IsDefined(grouping)
            ? grouping
            : throw CliException.Usage($"Cannot group by '{value}'.", $"Use {GroupingSyntax}.");

    public static string Label(TabInfo t) =>
        $"[bold]{Markup.Escape(t.Id)}[/] '{Markup.Escape(WindowFormat.Truncate(t.Title, 50))}'";

    public static string Subject(IReadOnlyList<TabInfo> tabs) => tabs.Count == 1 ? Label(tabs[0]) : $"{tabs.Count} tabs";

    public static string Itemize(IReadOnlyList<TabInfo> tabs) =>
        tabs.Count == 1 ? string.Empty : ":" + string.Concat(tabs.Select(t => "\n  " + Label(t)));

    public static string DesktopColumn(TabInfo t) => t.Window is { } w ? WindowFormat.DesktopColumn(w) : "[grey]?[/]";

    public static Table Table(IReadOnlyList<TabInfo> tabs, int consoleWidth)
    {
        // Terminal-only lists have no URLs; skip the empty column rather than spend width on it.
        var showDomain = tabs.Any(t => t.Domain is not null);
        var columns = showDomain ? 5 : 4;
        var tableChrome = 2 + 3 * (columns - 1) + 2; // Simple border: outer padding plus gaps between columns

        var idWidth = Math.Max("Id".Length, tabs.Max(t => t.Id.Length));
        var desktopWidth = Math.Max("Desktop".Length, tabs.Max(t => Markup.Remove(DesktopColumn(t)).Length));
        var appWidth = Math.Max("App".Length, tabs.Max(t => t.App.Length));
        var domainWidth = showDomain ? Math.Max("Domain".Length, tabs.Max(t => Math.Min((t.Domain ?? string.Empty).Length, MaxDomainLength))) : 0;
        var titleWidth = Math.Clamp(consoleWidth - idWidth - desktopWidth - appWidth - domainWidth - tableChrome, 12, MaxTitleLength);

        var table = new Table()
            .Border(TableBorder.Simple)
            .AddColumn(new TableColumn("Id").NoWrap())
            .AddColumn(new TableColumn("Desktop").NoWrap())
            .AddColumn(new TableColumn("App").NoWrap())
            .AddColumn(new TableColumn("Title").NoWrap());
        if (showDomain)
            table.AddColumn(new TableColumn("Domain").NoWrap());

        const string PartialMark = " (+hidden?)";
        foreach (var t in tabs)
        {
            var title = WindowFormat.Truncate(t.Title, t.Partial ? Math.Max(8, titleWidth - PartialMark.Length) : titleWidth);
            var titleMarkup = t.Active ? $"[bold]{Markup.Escape(title)}[/]" : Markup.Escape(title);
            var cells = new List<Spectre.Console.Rendering.IRenderable>
            {
                new Markup($"[grey]{Markup.Escape(t.Id)}[/]"),
                new Markup(DesktopColumn(t)),
                new Text(t.App),
                new Markup(t.Partial ? $"{titleMarkup}[grey]{PartialMark}[/]" : titleMarkup),
            };
            if (showDomain)
                cells.Add(new Text(WindowFormat.Truncate(t.Domain ?? string.Empty, MaxDomainLength)));
            table.AddRow(cells);
        }

        return table;
    }

    public static IReadOnlyList<TabGroupView> GroupBy(IReadOnlyList<TabInfo> tabs, TabGrouping grouping) => tabs
        .GroupBy(t => Key(t, grouping), StringComparer.OrdinalIgnoreCase)
        .Select(g => new TabGroupView(
            g.Key,
            g.Count(),
            g.Select(t => t.Window?.DesktopNumber).OfType<int>().Distinct().Order().ToList(),
            g.Select(t => t.Id).ToList()))
        .OrderByDescending(g => g.Count)
        .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
        .ToList();

    public static Table GroupTable(IReadOnlyList<TabGroupView> groups, IReadOnlyList<TabInfo> tabs, TabGrouping grouping, int consoleWidth)
    {
        var byId = tabs.ToDictionary(t => t.Id);
        var keyWidth = Math.Min(40, Math.Max(10, groups.Max(g => g.Key.Length)));
        var exampleWidth = Math.Clamp(consoleWidth - keyWidth - 6 - 10 - (2 + 3 * 3 + 2), 20, MaxTitleLength);

        var table = new Table()
            .Border(TableBorder.Simple)
            .AddColumn(new TableColumn(grouping.ToString()).NoWrap())
            .AddColumn(new TableColumn("Tabs").RightAligned().NoWrap())
            .AddColumn(new TableColumn("Desktops").NoWrap())
            .AddColumn("Example");

        foreach (var g in groups)
        {
            table.AddRow(
                new Text(WindowFormat.Truncate(g.Key, keyWidth)),
                new Text(g.Count.ToString()),
                new Text(g.Desktops.Count == 0 ? "?" : string.Join(",", g.Desktops)),
                new Text(WindowFormat.Truncate(byId[g.TabIds[0]].Title, exampleWidth)));
        }

        return table;
    }

    public static Grid Details(TabInfo t)
    {
        var grid = new Grid().AddColumn(new GridColumn().PadRight(2)).AddColumn();
        grid.AddRow("[grey]Id[/]", Markup.Escape(t.Id));
        grid.AddRow("[grey]Title[/]", Markup.Escape(t.Title));
        if (t.Url is not null)
            grid.AddRow("[grey]URL[/]", Markup.Escape(t.Url));
        grid.AddRow("[grey]App[/]", Markup.Escape(TabApps.DisplayName(t.App)));
        grid.AddRow("[grey]Window[/]", t.Window is { } w
            ? $"{w.HandleHex} ({(t.Partial ? "selected tab, position unknown" : $"tab {t.Index + 1}")})"
            : "[grey]not identified[/]");
        grid.AddRow("[grey]Desktop[/]", DesktopColumn(t));
        if (t.Group is not null)
            grid.AddRow("[grey]Group[/]", Markup.Escape(t.Group));
        grid.AddRow("[grey]State[/]", string.Join(", ", new[] { t.Active ? "active" : null, t.Pinned ? "pinned" : null, t.Incognito ? "private" : null }
            .OfType<string>().DefaultIfEmpty("background")));
        if (t.Partial)
            grid.AddRow("[grey]Note[/]", $"[grey]{TabInfo.PartialReason}; the window may hold more tabs.[/]");
        return grid;
    }

    private static string Key(TabInfo t, TabGrouping grouping) => grouping switch
    {
        TabGrouping.Domain => t.IsTerminal ? "(terminal)" : t.Domain ?? "(no url)",
        TabGrouping.Desktop => Markup.Remove(DesktopColumn(t)),
        TabGrouping.Window => t.Window?.HandleHex ?? "(unknown window)",
        TabGrouping.App => t.App,
        _ => t.Group ?? "(no group)",
    };
}
