using Spectre.Console;
using Vd.Cli.Shell;

namespace Vd.Cli.Desktops;

/// <summary>JSON shape for one row of <c>desktop list</c>.</summary>
public sealed record DesktopListItem(
    int Number,
    Guid Id,
    string? Name,
    string DisplayName,
    bool IsCurrent,
    string? WallpaperPath,
    int WindowCount)
{
    public static DesktopListItem From(DesktopInfo desktop, int windowCount) => new(
        desktop.Number, desktop.Id, desktop.Name, desktop.DisplayName, desktop.IsCurrent, desktop.WallpaperPath, windowCount);
}

/// <summary>Human rendering for desktops.</summary>
public static class DesktopFormat
{
    public static string Label(DesktopInfo desktop) => desktop.Name is null
        ? $"[bold]{desktop.Number}[/]"
        : $"[bold]{desktop.Number}[/] '{Markup.Escape(desktop.Name)}'";

    public static Table Table(IEnumerable<DesktopListItem> desktops)
    {
        var table = new Table()
            .Border(TableBorder.Simple)
            .AddColumn(new TableColumn(" ").Width(1).NoWrap())
            .AddColumn(new TableColumn("#").RightAligned())
            .AddColumn("Name")
            .AddColumn(new TableColumn("Windows").RightAligned())
            .AddColumn("Id");

        foreach (var desktop in desktops)
        {
            var style = desktop.IsCurrent ? "green" : "default";
            table.AddRow(
                desktop.IsCurrent ? "[green]*[/]" : string.Empty,
                $"[{style}]{desktop.Number}[/]",
                $"[{style}]{Markup.Escape(desktop.DisplayName)}[/]" + (desktop.Name is null ? " [grey](unnamed)[/]" : string.Empty),
                desktop.WindowCount.ToString(),
                $"[grey]{desktop.Id.ToString()[..8]}[/]");
        }

        return table;
    }

    public static Grid Details(DesktopInfo desktop)
    {
        var grid = new Grid().AddColumn(new GridColumn().PadRight(2)).AddColumn();
        grid.AddRow("[grey]Number[/]", desktop.Number.ToString());
        grid.AddRow("[grey]Name[/]", Markup.Escape(desktop.Name ?? $"(unnamed, shown as '{desktop.DisplayName}')"));
        grid.AddRow("[grey]Current[/]", desktop.IsCurrent ? "[green]yes[/]" : "no");
        grid.AddRow("[grey]Id[/]", desktop.Id.ToString());
        grid.AddRow("[grey]Wallpaper[/]", Markup.Escape(desktop.WallpaperPath ?? "(default)"));
        return grid;
    }
}
