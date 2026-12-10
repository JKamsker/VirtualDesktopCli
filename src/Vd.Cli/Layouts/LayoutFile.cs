namespace Vd.Cli.Layouts;

/// <summary>
/// A declarative layout (<c>*.vd.yaml</c> or <c>.json</c>): which desktops exist, and which windows and tabs
/// belong on each. Rules reuse the WINDOW and TAB selector syntax. Every rule keeps its line for messages.
/// </summary>
public sealed record LayoutFile(
    string Path,
    int Version,
    IReadOnlyList<LayoutDesktop> Desktops,
    IReadOnlyList<LayoutTerminalTitle> Terminal,
    LayoutOptions Options);

/// <param name="From">Existing desktop to claim and rename (number, name or GUID), or null to match by <paramref name="Name"/>.</param>
public sealed record LayoutDesktop(
    string Name,
    string? From,
    IReadOnlyList<LayoutRule> Windows,
    IReadOnlyList<LayoutTabRule> Tabs,
    int Line);

/// <summary>A window selector and the line it came from.</summary>
public sealed record LayoutRule(string Match, int Line);

/// <param name="OwnWindow"><c>window: own</c>: the matched tabs go together into a browser window of their own.</param>
public sealed record LayoutTabRule(string Match, bool OwnWindow, int Line);

public sealed record LayoutTerminalTitle(string Tab, string Title, int Line);

/// <param name="Others">Desktop that receives every window no rule matched, or null to leave them where they are.</param>
/// <param name="Order">Reorder desktops to the order of the file.</param>
public sealed record LayoutOptions(string? Others, int OthersLine, bool Order)
{
    public static readonly LayoutOptions Default = new(null, 0, false);
}
