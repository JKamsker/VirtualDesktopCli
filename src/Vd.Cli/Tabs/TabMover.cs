using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Tabs;

/// <summary>
/// Carries out one <see cref="TabMoveStep"/>: moves a whole window, appends tabs to a browser window, or pulls
/// tabs into a new window and moves that. Shared by <c>tab move</c> and <c>layout apply</c>/<c>rollback</c>.
/// </summary>
public sealed class TabMover(IVirtualDesktopShell shell, IWindowHints hints, CliRuntime runtime)
{
    private static readonly TimeSpan NewWindowTimeout = TimeSpan.FromSeconds(5);

    /// <returns>The window the tabs are in afterwards, when vd knows it.</returns>
    public WindowInfo? Execute(TabMoveStep step, DesktopInfo desktop) => Execute(step, desktop, out _);

    /// <param name="browserWindowId">The browser's id of the window the tabs are in afterwards, when known.</param>
    public WindowInfo? Execute(TabMoveStep step, DesktopInfo desktop, out int? browserWindowId)
    {
        browserWindowId = step.BrowserWindowId;
        switch (step.Kind)
        {
            case TabMoveKind.WholeWindow:
                runtime.Trace($"moving whole window {step.Window!.HandleHex} to desktop {desktop.Number}");
                shell.MoveWindow(step.Window.Handle, desktop.Id);
                return step.Window;

            case TabMoveKind.ExistingWindow:
                runtime.Trace($"moving {step.Tabs.Count} {step.App} tabs into window {step.Window?.HandleHex ?? step.BrowserWindowId.ToString()}");
                step.Session!.Connection.Move(step.Tabs.Select(t => t.TabId!.Value).ToList(), step.BrowserWindowId);
                return step.Window;

            default:
                var processName = TabApps.ProcessName(step.App);
                var before = shell.GetWindows().Select(w => w.Handle).ToHashSet();
                runtime.Trace($"moving {step.Tabs.Count} {step.App} tabs into a new window");
                var created = step.Session!.Connection.Move(step.Tabs.Select(t => t.TabId!.Value).ToList(), null);
                browserWindowId = created.WindowId;

                var window = WaitForNewWindow(processName, before, step.Tabs[0].Title)
                    ?? throw CliException.Conflict(
                        $"Moved {step.Tabs.Count} {TabApps.DisplayName(step.App)} tab(s) into a new window, but could not find that window to move it to desktop {desktop.Number}.",
                        "Run 'vd window list' and move the new window with 'vd window move'.");

                // vd knows this pair for certain; later runs can tell the window apart even if its title is not unique.
                hints.Remember(step.App, new Dictionary<int, nint> { [created.WindowId] = window.Handle });
                shell.MoveWindow(window.Handle, desktop.Id);
                return window;
        }
    }

    private WindowInfo? WaitForNewWindow(string? processName, HashSet<nint> before, string firstTitle)
    {
        var deadline = DateTime.UtcNow + NewWindowTimeout;
        while (true)
        {
            var fresh = shell.GetWindows()
                .Where(w => !before.Contains(w.Handle) && w.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (fresh.Count == 1)
                return fresh[0];
            // Several new windows (the user opened one meanwhile): only a title match is safe to move.
            if (fresh.Count > 1)
                return fresh.FirstOrDefault(w => BrowserWindowMatcher.TitleMatches(w.Title, firstTitle));
            if (DateTime.UtcNow >= deadline)
                return null;
            Thread.Sleep(150);
        }
    }
}
