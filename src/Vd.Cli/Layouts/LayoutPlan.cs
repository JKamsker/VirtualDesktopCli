using Vd.Cli.Shell;
using Vd.Cli.Tabs;

namespace Vd.Cli.Layouts;

/// <summary>One desktop of the layout, mapped onto the machine.</summary>
public sealed class PlannedDesktop(string name, LayoutDesktop? entry, DesktopInfo? existing)
{
    public string Name { get; } = name;

    /// <summary>The file's entry; null for an existing desktop that only <c>options.others</c> names.</summary>
    public LayoutDesktop? Entry { get; } = entry;

    /// <summary>The desktop it maps to; null when the layout creates it.</summary>
    public DesktopInfo? Existing { get; } = existing;

    /// <summary>The existing desktop's id, or a stand-in for one that will be created.</summary>
    public Guid PlanId { get; } = existing?.Id ?? Guid.NewGuid();

    public bool Created => Existing is null;

    /// <summary>A stand-in <see cref="DesktopInfo"/> so a desktop that does not exist yet can be planned against.</summary>
    public DesktopInfo Info => Existing ?? new DesktopInfo(0, PlanId, Name, Name, false, null);
}

/// <summary>One numbered change of a plan. Executed in list order.</summary>
public abstract record LayoutChange(string Kind);

public sealed record CreateDesktopChange(PlannedDesktop Desktop) : LayoutChange("desktop.create");

public sealed record RenameDesktopChange(PlannedDesktop Desktop, string? OldName, string NewName) : LayoutChange("desktop.rename");

/// <param name="From">1-based position before this step.</param>
/// <param name="To">1-based position after it.</param>
public sealed record MoveDesktopChange(PlannedDesktop Desktop, int From, int To) : LayoutChange("desktop.move");

public sealed record RenameTerminalChange(TabInfo Tab, string Title, int Line) : LayoutChange("terminal.rename");

/// <param name="Step">Planned by <see cref="TabMovePlanner"/>; its tabs and windows describe the state after the window moves.</param>
public sealed record MoveTabsChange(TabMoveStep Step, PlannedDesktop Desktop, bool OwnWindow) : LayoutChange("tab.move");

/// <param name="Reason">The rule that placed it, for the plan output.</param>
public sealed record MoveWindowChange(WindowInfo Window, PlannedDesktop Desktop, string Reason) : LayoutChange("window.move");

/// <summary>Something the plan does not change but the user should know: an unmatched rule, a skipped window or tab.</summary>
public sealed record LayoutNote(string Kind, string Message, int? Line = null);

/// <param name="InPlace">Matched windows, tabs and titles that are already where the layout wants them.</param>
public sealed record LayoutPlan(
    LayoutFile File,
    IReadOnlyList<PlannedDesktop> Desktops,
    IReadOnlyList<LayoutChange> Changes,
    IReadOnlyList<LayoutNote> Notes,
    int InPlace);
