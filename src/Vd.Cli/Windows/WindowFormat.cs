using Spectre.Console;
using Vd.Cli.Shell;

namespace Vd.Cli.Windows;

/// <summary>JSON shape for a window.</summary>
public sealed record WindowView(
    string Handle,
    string Title,
    int ProcessId,
    string ProcessName,
    string? AppId,
    WindowDesktopRef? Desktop,
    bool OnAllDesktops,
    bool Pinned,
    bool AppPinned)
{
    public static WindowView From(WindowInfo w) => new(
        w.HandleHex,
        w.Title,
        w.ProcessId,
        w.ProcessName,
        w.AppId,
        w.DesktopId is { } id ? new WindowDesktopRef(w.DesktopNumber ?? 0, id, w.DesktopName) : null,
        w.IsOnAllDesktops,
        w.IsPinned,
        w.IsAppPinned);
}

public sealed record WindowDesktopRef(int Number, Guid Id, string? Name);

/// <summary>Human rendering for windows.</summary>
public static class WindowFormat
{
    private const int MaxTitleLength = 70;

    public static string Label(WindowInfo w) =>
        $"[bold]{w.HandleHex}[/] {Markup.Escape(w.ProcessName)} '{Markup.Escape(Truncate(w.Title, 50))}'";

    /// <summary>Sentence subject for a mutation summary: the window's label, or "N windows".</summary>
    public static string Subject(IReadOnlyList<WindowInfo> windows) =>
        windows.Count == 1 ? Label(windows[0]) : $"{windows.Count} windows";

    /// <summary>Appended to a summary about several windows so the user sees which ones; empty for one.</summary>
    public static string Itemize(IReadOnlyList<WindowInfo> windows) =>
        windows.Count == 1 ? string.Empty : ":" + string.Concat(windows.Select(w => "\n  " + Label(w)));

    /// <summary>
    /// What to run so a window stays on one desktop. An app-pinned window only lets go through its app:
    /// unpinning the window alone changes nothing.
    /// </summary>
    public static string UnpinHint(WindowInfo w) => w.IsAppPinned
        ? $"Its app is pinned to all desktops. Run 'vd window unpin {w.HandleHex} --app' first."
        : $"It is pinned to all desktops. Run 'vd window unpin {w.HandleHex}' first.";

    public static string DesktopColumn(WindowInfo w) => w switch
    {
        { IsAppPinned: true } => "[blue]all (app)[/]",
        { IsPinned: true } => "[blue]all[/]",
        { DesktopNumber: { } n, DesktopName: { } name } => $"{n} {Markup.Escape(Truncate(name, 16))}",
        { DesktopNumber: { } n } => n.ToString(),
        _ => "[grey]?[/]",
    };

    /// <summary>
    /// Fixed columns never wrap; the title is cut to whatever width is left so one window stays one line.
    /// </summary>
    public static Table Table(IReadOnlyList<WindowInfo> windows, int consoleWidth)
    {
        const int MaxProcessLength = 18;
        const int TableChrome = 2 + 3 * 3 + 2; // Simple border: outer padding plus gaps between 4 columns

        var handleWidth = Math.Max("Handle".Length, windows.Max(w => w.HandleHex.Length));
        var desktopWidth = Math.Max("Desktop".Length, windows.Max(w => Markup.Remove(DesktopColumn(w)).Length));
        var processWidth = Math.Max("Process".Length, windows.Max(w => Math.Min(w.ProcessName.Length, MaxProcessLength)));
        var titleWidth = Math.Clamp(consoleWidth - handleWidth - desktopWidth - processWidth - TableChrome, 20, MaxTitleLength);

        var table = new Table()
            .Border(TableBorder.Simple)
            .AddColumn(new TableColumn("Handle").NoWrap())
            .AddColumn(new TableColumn("Desktop").NoWrap())
            .AddColumn(new TableColumn("Process").NoWrap())
            .AddColumn("Title");

        foreach (var w in windows)
        {
            table.AddRow(
                new Markup($"[grey]{w.HandleHex}[/]"),
                new Markup(DesktopColumn(w)),
                new Text(Truncate(w.ProcessName, MaxProcessLength)),
                new Text(Truncate(w.Title, titleWidth)));
        }

        return table;
    }

    public static Grid Details(WindowInfo w)
    {
        var grid = new Grid().AddColumn(new GridColumn().PadRight(2)).AddColumn();
        grid.AddRow("[grey]Handle[/]", w.HandleHex);
        grid.AddRow("[grey]Title[/]", Markup.Escape(w.Title));
        grid.AddRow("[grey]Process[/]", $"{Markup.Escape(w.ProcessName)} (pid {w.ProcessId})");
        grid.AddRow("[grey]App id[/]", Markup.Escape(w.AppId ?? "(none)"));
        grid.AddRow("[grey]Desktop[/]", DesktopColumn(w));
        grid.AddRow("[grey]Pinned[/]", w.IsPinned ? "window" : w.IsAppPinned ? "app" : "no");
        return grid;
    }

    public static string Truncate(string value, int max) =>
        value.Length <= max ? value : string.Concat(value.AsSpan(0, max - 1), "…");
}
