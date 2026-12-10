using System.Runtime.InteropServices;
using Vd.Cli.Common;
using Vd.Cli.Shell.Interop;

namespace Vd.Cli.Tabs.Terminal;

/// <summary><see cref="ITerminalTabs"/> over the UI Automation tree of a Terminal window's tab row.</summary>
internal sealed class UiaTerminalTabs : ITerminalTabs
{
    private IUIAutomation? _automation;

    private IUIAutomation Automation => _automation ??= UiAutomation.Create();

    public IReadOnlyList<TerminalTab> GetTabs(nint window)
    {
        try
        {
            return FindTabItems(window)
                .Select((item, index) => new TerminalTab(index, item.CurrentName, IsSelected(item)))
                .ToList();
        }
        catch (COMException)
        {
            // The window closed or does not expose UI Automation; list it as a single tab instead.
            return [];
        }
    }

    public void Select(nint window, int index)
    {
        try
        {
            var items = FindTabItems(window);
            if (index < 0 || index >= items.Count)
                throw CliException.NotFound($"Terminal window 0x{(long)window:X} has no tab {index + 1}.", "Run 'vd tab list' again.");

            if (items[index].GetCurrentPattern(UiAutomation.SelectionItemPattern) is IUIAutomationSelectionItemPattern pattern)
                pattern.Select();
        }
        catch (COMException ex)
        {
            throw CliException.Shell($"Could not select the Terminal tab (HRESULT 0x{ex.HResult:X8}).", "Run 'vd tab list' and try again.", ex);
        }
    }

    private List<IUIAutomationElement> FindTabItems(nint window)
    {
        var root = Automation.ElementFromHandle(window);
        var all = root.FindAll(UiAutomation.TreeScopeDescendants, Automation.CreateTrueCondition());
        var items = new List<IUIAutomationElement>();
        for (var i = 0; i < all.Length; i++)
        {
            var element = all.GetElement(i);
            if (element.CurrentControlType == UiAutomation.TabItemControlType)
                items.Add(element);
        }

        return items;
    }

    private static bool IsSelected(IUIAutomationElement item) =>
        item.GetCurrentPropertyValue(UiAutomation.SelectionItemIsSelectedProperty) is true;
}
