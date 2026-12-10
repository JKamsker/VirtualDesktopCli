using System.Diagnostics;
using System.Runtime.InteropServices;
using Vd.Cli.Common;
using Vd.Cli.Shell.Interop;

namespace Vd.Cli.Tabs.Terminal;

/// <summary><see cref="ITerminalTabs"/> over the UI Automation tree of a Terminal window's tab row.</summary>
internal sealed class UiaTerminalTabs : ITerminalTabs
{
    private static readonly TimeSpan UiTimeout = TimeSpan.FromSeconds(3);

    // The "Rename tab" menu item's text in the languages Terminal ships; matched by fragment.
    private static readonly string[] RenameWords =
        ["rename", "umbenennen", "renommer", "nombre", "rinomina", "renomear", "naam", "nazw", "переимен", "名", "이름"];

    private IUIAutomation? _automation;

    private IUIAutomation Automation => _automation ??= UiAutomation.Create();

    public IReadOnlyList<TerminalTab> GetTabs(nint window)
    {
        try
        {
            return FindAll(window, UiAutomation.TabItemControlType)
                .Select((item, index) => new TerminalTab(index, item.CurrentName, IsSelected(item)))
                .ToList();
        }
        catch (Exception ex) when (ex is ExternalException or ArgumentException or UnauthorizedAccessException)
        {
            // The window closed, does not expose UI Automation, or runs elevated; list it as a single tab instead.
            return [];
        }
    }

    public void Select(nint window, int index) => Ui("select the Terminal tab", () =>
    {
        // Right after a desktop switch Terminal is still building its tab tree; a window whose
        // tab row is hidden never shows one, and then the window itself is the tab.
        if (WaitFor(() => FindAll(window, UiAutomation.TabItemControlType)) is null && index == 0)
            return;
        Select(TabItem(window, index));
    });

    public string ReadText(nint window, int index) => Ui("read the Terminal tab", () =>
    {
        var items = FindAll(window, UiAutomation.TabItemControlType);
        if (items.Count == 0)
            return VisibleText(window);

        var previous = items.FindIndex(IsSelected);
        var target = TabItem(window, index);
        if (index == previous)
            return VisibleText(window);

        Select(target);
        try
        {
            // Terminal swaps the visible control after the selection changes.
            Thread.Sleep(250);
            return VisibleText(window);
        }
        finally
        {
            if (previous >= 0)
                Select(items[previous]);
        }
    });

    public void Rename(nint window, int index, string? title) => Ui("rename the Terminal tab", () =>
    {
        var item = TabItem(window, index);
        var before = item.CurrentName;

        UiAutomation.ShowContextMenu(item);
        var menu = WaitFor(() => FindAll(window, UiAutomation.MenuItemControlType))
            ?? throw CliException.Conflict("The tab's menu did not open.", "Rename the tab by double-clicking its title instead.");
        var rename = menu.FirstOrDefault(m => RenameWords.Any(w => m.CurrentName.Contains(w, StringComparison.OrdinalIgnoreCase)))
            ?? throw CliException.Conflict(
                $"The tab's menu has no rename entry (found: {string.Join(", ", menu.Select(m => m.CurrentName))}).",
                "Press Esc to close the menu, then rename the tab by double-clicking its title.");
        Invoke(rename);

        // Terminal swaps the tab title for an inline text box; leaving it (focus elsewhere) commits the text.
        var box = WaitFor(() => FindAll(window, UiAutomation.EditControlType)
                .Where(e => e.CurrentAutomationId == "HeaderRenamerTextBox")
                .ToList())?
            .First()
            ?? throw CliException.Conflict("The rename box did not appear.", "Rename the tab by double-clicking its title instead.");

        ((IUIAutomationValuePattern)box.GetCurrentPattern(UiAutomation.ValuePattern)!).SetValue(title ?? string.Empty);
        item.SetFocus();

        if (title is not null && WaitFor<bool>(() => TabItem(window, index).CurrentName == title ? [true] : null) is null)
            throw CliException.Conflict($"Terminal kept the title '{before}'.", "Rename the tab by double-clicking its title instead.");
    });

    /// <summary>
    /// COM failures surface as more than COMException: the runtime maps E_ACCESSDENIED, E_INVALIDARG and
    /// E_NOTIMPL to their .NET exceptions. All of them are failures of the call, not bugs in vd.
    /// </summary>
    internal static T Ui<T>(string what, Func<T> action)
    {
        try
        {
            return action();
        }
        catch (UnauthorizedAccessException ex)
        {
            throw CliException.Conflict($"Could not {what}: access denied.",
                "Windows Terminal may run as administrator; run vd from an elevated terminal too.", ex);
        }
        catch (Exception ex) when (ex is ExternalException or InvalidCastException or ArgumentException or NotImplementedException)
        {
            throw CliException.Shell($"Could not {what} (HRESULT 0x{ex.HResult:X8}).", "Run 'vd tab list' and try again.", ex);
        }
    }

    private static void Ui(string what, Action action) => Ui<object?>(what, () => { action(); return null; });

    private IUIAutomationElement TabItem(nint window, int index)
    {
        var items = FindAll(window, UiAutomation.TabItemControlType);
        if (items.Count == 0)
            throw TerminalReach.HiddenTabRow();
        if (index < 0 || index >= items.Count)
            throw CliException.NotFound($"Terminal window 0x{(long)window:X} has no tab {index + 1}.", "Run 'vd tab list' again.");
        return items[index];
    }

    /// <summary>Visible text of every pane of the selected tab (split panes are separate controls).</summary>
    private string VisibleText(nint window)
    {
        var root = Automation.ElementFromHandle(window);
        var all = root.FindAll(UiAutomation.TreeScopeDescendants, Automation.CreateTrueCondition());
        var panes = new List<string>();
        for (var i = 0; i < all.Length; i++)
        {
            var element = all.GetElement(i);
            if (element.CurrentClassName == "TermControl" && element.GetCurrentPattern(UiAutomation.TextPattern) is IUIAutomationTextPattern text)
                panes.Add(text.DocumentRange.GetText(-1));
        }

        return string.Join("\n", panes);
    }

    private List<IUIAutomationElement> FindAll(nint window, int controlType)
    {
        var root = Automation.ElementFromHandle(window);
        var all = root.FindAll(UiAutomation.TreeScopeDescendants, Automation.CreateTrueCondition());
        var matches = new List<IUIAutomationElement>();
        for (var i = 0; i < all.Length; i++)
        {
            var element = all.GetElement(i);
            if (element.CurrentControlType == controlType)
                matches.Add(element);
        }

        return matches;
    }

    private static List<T>? WaitFor<T>(Func<List<T>?> probe)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            if (probe() is { Count: > 0 } found)
                return found;
            if (clock.Elapsed > UiTimeout)
                return null;
            Thread.Sleep(100);
        }
    }

    private static void Select(IUIAutomationElement item) =>
        ((IUIAutomationSelectionItemPattern)item.GetCurrentPattern(UiAutomation.SelectionItemPattern)!).Select();

    private static void Invoke(IUIAutomationElement item) =>
        ((IUIAutomationInvokePattern)item.GetCurrentPattern(UiAutomation.InvokePattern)!).Invoke();

    private static bool IsSelected(IUIAutomationElement item) =>
        item.GetCurrentPropertyValue(UiAutomation.SelectionItemIsSelectedProperty) is true;
}
