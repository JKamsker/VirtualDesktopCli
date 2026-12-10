namespace Vd.Cli.Tabs.Terminal;

/// <summary>Reads, selects and renames Windows Terminal tabs through UI Automation. Tests use a fake.</summary>
public interface ITerminalTabs
{
    /// <summary>
    /// The tabs of one Terminal window, left to right. Empty when the tab row is hidden
    /// (a single tab with "always show tabs" off); callers then treat the window as one tab.
    /// </summary>
    IReadOnlyList<TerminalTab> GetTabs(nint window);

    void Select(nint window, int index);

    /// <summary>
    /// The tab's visible text (prompt, working folder, recent output). Terminal only exposes the
    /// selected tab's text, so another tab is selected briefly and the previous selection restored.
    /// </summary>
    string ReadText(nint window, int index);

    /// <summary>Renames a tab like its "Rename tab" menu does; null restores the title the shell sets.</summary>
    void Rename(nint window, int index, string? title);
}

public sealed record TerminalTab(int Index, string Title, bool Selected);
