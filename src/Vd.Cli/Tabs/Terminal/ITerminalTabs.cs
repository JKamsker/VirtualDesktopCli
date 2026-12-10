namespace Vd.Cli.Tabs.Terminal;

/// <summary>Reads and selects Windows Terminal tabs through UI Automation. Tests use a fake.</summary>
public interface ITerminalTabs
{
    /// <summary>
    /// The tabs of one Terminal window, left to right. Empty when the tab row is hidden
    /// (a single tab with "always show tabs" off); callers then treat the window as one tab.
    /// </summary>
    IReadOnlyList<TerminalTab> GetTabs(nint window);

    void Select(nint window, int index);
}

public sealed record TerminalTab(int Index, string Title, bool Selected);
