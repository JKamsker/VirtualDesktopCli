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
/// <param name="Launch">Programs and pages to start when they are missing (<c>launch:</c>).</param>
public sealed record LayoutDesktop(
    string Name,
    string? From,
    IReadOnlyList<LayoutRule> Windows,
    IReadOnlyList<LayoutTabRule> Tabs,
    IReadOnlyList<LayoutLaunch> Launch,
    int Line)
{
    /// <summary>
    /// The window rules, including the <c>window:</c> of each program entry: a program's window belongs on its
    /// desktop whether vd started it or it was running already.
    /// </summary>
    public IEnumerable<LayoutRule> AllWindowRules =>
        Windows.Concat(Launch.Where(l => !l.IsUrl).Select(l => new LayoutRule(l.Match, l.Line, FromLaunch: true)));

    /// <summary>The tab rules, including how each page entry recognizes its tab.</summary>
    public IEnumerable<LayoutTabRule> AllTabRules =>
        Tabs.Concat(Launch.Where(l => l.IsUrl).Select(l => new LayoutTabRule(l.Match, false, l.Line, FromLaunch: true)));
}

/// <summary>A window selector and the line it came from.</summary>
/// <param name="FromLaunch">The <c>window:</c> of a <c>launch:</c> entry: matching nothing is no note, it is what the launch is for.</param>
public sealed record LayoutRule(string Match, int Line, bool FromLaunch = false);

/// <param name="OwnWindow"><c>window: own</c>: the matched tabs go together into a browser window of their own.</param>
/// <param name="FromLaunch">How a <c>launch: - url:</c> entry recognizes its tab.</param>
public sealed record LayoutTabRule(string Match, bool OwnWindow, int Line, bool FromLaunch = false);

/// <summary>
/// One <c>launch:</c> entry: a program (<c>run:</c>) or a page (<c>url:</c>) that <c>layout apply</c> starts when
/// nothing matches <see cref="Match"/>, waits for, and moves to the entry's desktop. Rollback never closes it.
/// </summary>
/// <param name="Run">The program: a name on PATH (or in App Paths), a full path, or a path relative to the layout file.</param>
/// <param name="Args">Its arguments, each passed as one argument.</param>
/// <param name="Url">The page to open, for a page entry.</param>
/// <param name="Browser">A <see cref="Tabs.TabApps"/> browser key, or null for the default browser.</param>
/// <param name="Match">How to recognize it: a WINDOW selector for a program, a TAB selector for a page (default: its host and path, see <see cref="LayoutParser.DefaultPageMatch"/>).</param>
/// <param name="Timeout">How long apply waits for its window or tab to show up.</param>
public sealed record LayoutLaunch(string? Run, IReadOnlyList<string> Args, string? Url, string? Browser, string Match, TimeSpan Timeout, int Line)
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    public bool IsUrl => Url is not null;

    /// <summary>What the entry starts, for messages: the program or the URL.</summary>
    public string Label => Run ?? Url!;
}

public sealed record LayoutTerminalTitle(string Tab, string Title, int Line);

/// <param name="Others">Desktop that receives every window no rule matched, or null to leave them where they are.</param>
/// <param name="Order">Reorder desktops to the order of the file.</param>
public sealed record LayoutOptions(string? Others, int OthersLine, bool Order)
{
    public static readonly LayoutOptions Default = new(null, 0, false);
}
