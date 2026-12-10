using System.Security.Cryptography;
using System.Text;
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

/// <summary>Starts a program or opens a page that is missing, waits for its window or tab and moves it to the desktop.</summary>
/// <param name="Command">Exactly what is started; plan and apply print it.</param>
public sealed record LaunchChange(LayoutLaunch Launch, PlannedDesktop Desktop, LaunchCommand Command) : LayoutChange("app.launch");

/// <summary>Something the plan does not change but the user should know: an unmatched rule, a skipped window or tab.</summary>
public sealed record LayoutNote(string Kind, string Message, int? Line = null);

/// <param name="InPlace">Matched windows, tabs and titles that are already where the layout wants them.</param>
public sealed record LayoutPlan(
    LayoutFile File,
    IReadOnlyList<PlannedDesktop> Desktops,
    IReadOnlyList<LayoutChange> Changes,
    IReadOnlyList<LayoutNote> Notes,
    int InPlace)
{
    /// <summary>
    /// Short fingerprint of the changes: what moves where, what gets which name. <c>layout plan</c> prints it,
    /// and <c>layout apply --expect</c> refuses a plan that came out differently. Window titles are left out, since
    /// they change all the time without changing what the plan does, and so is the order of the lines: windows are
    /// listed in z-order, which changes with every click. Desktops count by id where they exist, not only by name.
    /// </summary>
    public string Id
    {
        get
        {
            var lines = Changes.Select(change => change switch
            {
                CreateDesktopChange c => $"create|{Target(c.Desktop)}",
                RenameDesktopChange r => $"rename|{r.Desktop.Existing!.Id}|{r.NewName}",
                MoveDesktopChange m => $"order|{Target(m.Desktop)}|{m.From}|{m.To}",
                RenameTerminalChange t => $"title|{t.Tab.Id}|{t.Tab.Title}|{t.Title}",
                MoveTabsChange t => $"tabs|{t.Step.Kind}|{string.Join(",", t.Step.Tabs.Select(tab => tab.Id))}|{t.Step.Window?.HandleHex}|{Target(t.Desktop)}|{t.OwnWindow}",
                MoveWindowChange w => $"window|{w.Window.HandleHex}|{Target(w.Desktop)}",
                LaunchChange l => $"launch|{l.Command.Display}|{l.Launch.Match}|{Target(l.Desktop)}",
                _ => change.Kind,
            }).Order(StringComparer.Ordinal);
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
            return Convert.ToHexStringLower(hash)[..10];
        }
    }

    /// <summary>An existing desktop by id and name; one the plan creates by name (its id does not exist yet).</summary>
    private static string Target(PlannedDesktop desktop) =>
        desktop.Existing is { } existing ? $"{existing.Id}:{desktop.Name}" : $"new:{desktop.Name}";
}
