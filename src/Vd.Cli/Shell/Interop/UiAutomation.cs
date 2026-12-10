using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop;

// Minimal UI Automation client interfaces (UIAutomationClient.h). The managed System.Windows.Automation
// wrapper needs a net*-windows target, which dotnet tools cannot use, so the COM API is declared here.
// Slots vd never calls are placeholders, but they must stay to keep the vtable layout.

internal static class UiAutomation
{
    public const int TreeScopeDescendants = 4;

    public const int TabItemControlType = 50019;
    public const int MenuItemControlType = 50011;
    public const int EditControlType = 50004;

    public const int InvokePattern = 10000;
    public const int SelectionItemPattern = 10010;
    public const int TextPattern = 10014;
    public const int ValuePattern = 10002;

    public const int SelectionItemIsSelectedProperty = 30079;

    private static readonly Guid CUIAutomation = new("ff48dba4-60ef-4201-aa87-54103eef594e");
    private static readonly Guid IUIAutomationElement3 = new("8471df34-aee0-4a01-a7de-7db9af12c296");

    /// <summary>IUIAutomationElement3::ShowContextMenu sits after the 82 slots of IUIAutomationElement and 6 of IUIAutomationElement2.</summary>
    private const int ShowContextMenuSlot = 3 + 82 + 6;

    public static IUIAutomation Create() =>
        (IUIAutomation)(Activator.CreateInstance(Type.GetTypeFromCLSID(CUIAutomation, throwOnError: true)!)
            ?? throw new COMException("Could not create the UI Automation client."));

    /// <summary>
    /// Opens the element's context menu the way a screen reader does. Called through the vtable so the
    /// 88 slots in front of it need no declarations.
    /// </summary>
    public static unsafe void ShowContextMenu(IUIAutomationElement element)
    {
        var unknown = Marshal.GetIUnknownForObject(element);
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in IUIAutomationElement3, out var element3));
            try
            {
                var vtable = *(nint**)element3;
                var showContextMenu = (delegate* unmanaged[Stdcall]<nint, int>)vtable[ShowContextMenuSlot];
                Marshal.ThrowExceptionForHR(showContextMenu(element3));
            }
            finally
            {
                Marshal.Release(element3);
            }
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }
}

[ComImport]
[Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomation
{
    void CompareElements();
    void CompareRuntimeIds();
    void GetRootElement();

    IUIAutomationElement ElementFromHandle(IntPtr hwnd);

    void ElementFromPoint();
    void GetFocusedElement();
    void GetRootElementBuildCache();
    void ElementFromHandleBuildCache();
    void ElementFromPointBuildCache();
    void GetFocusedElementBuildCache();
    void CreateTreeWalker();
    void get_ControlViewWalker();
    void get_ContentViewWalker();
    void get_RawViewWalker();
    void get_RawViewCondition();
    void get_ControlViewCondition();
    void get_ContentViewCondition();
    void CreateCacheRequest();

    IUIAutomationCondition CreateTrueCondition();
}

[ComImport]
[Guid("352ffba8-0973-437c-a61f-f64cafd81df9")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationCondition
{
}

[ComImport]
[Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationElement
{
    void SetFocus();
    void GetRuntimeId();
    void FindFirst();

    IUIAutomationElementArray FindAll(int scope, IUIAutomationCondition condition);

    void FindFirstBuildCache();
    void FindAllBuildCache();
    void BuildUpdatedCache();

    [return: MarshalAs(UnmanagedType.Struct)]
    object GetCurrentPropertyValue(int propertyId);

    void GetCurrentPropertyValueEx();
    void GetCachedPropertyValue();
    void GetCachedPropertyValueEx();
    void GetCurrentPatternAs();
    void GetCachedPatternAs();

    [return: MarshalAs(UnmanagedType.IUnknown)]
    object? GetCurrentPattern(int patternId);

    void GetCachedPattern();
    void GetCachedParent();
    void GetCachedChildren();

    int CurrentProcessId { get; }
    int CurrentControlType { get; }

    [return: MarshalAs(UnmanagedType.BStr)]
    string get_CurrentLocalizedControlType();

    string CurrentName { [return: MarshalAs(UnmanagedType.BStr)] get; }

    void get_CurrentAcceleratorKey();
    void get_CurrentAccessKey();
    void get_CurrentHasKeyboardFocus();
    void get_CurrentIsKeyboardFocusable();
    void get_CurrentIsEnabled();

    string CurrentAutomationId { [return: MarshalAs(UnmanagedType.BStr)] get; }

    string CurrentClassName { [return: MarshalAs(UnmanagedType.BStr)] get; }
}

[ComImport]
[Guid("14314595-b4bc-4055-95f2-58f2e42c9855")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationElementArray
{
    int Length { get; }

    IUIAutomationElement GetElement(int index);
}

[ComImport]
[Guid("a8efa66a-0fda-421a-9194-38021f3578ea")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationSelectionItemPattern
{
    void Select();
}

[ComImport]
[Guid("fb377fbe-8ea6-46d5-9c73-6499642d3059")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationInvokePattern
{
    void Invoke();
}

[ComImport]
[Guid("a94cd8b1-0844-4cd6-9d2d-640537ab39e9")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationValuePattern
{
    void SetValue([MarshalAs(UnmanagedType.BStr)] string value);
}

[ComImport]
[Guid("32eba289-3583-42c9-9c59-3b6d9a1e9b6a")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationTextPattern
{
    void RangeFromPoint();
    void RangeFromChild();
    void GetSelection();
    void GetVisibleRanges();

    IUIAutomationTextRange DocumentRange { get; }
}

[ComImport]
[Guid("a543cc6a-f4ae-494b-8239-c814481187a8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationTextRange
{
    void Clone();
    void Compare();
    void CompareEndpoints();
    void ExpandToEnclosingUnit();
    void FindAttribute();
    void FindText();
    void GetAttributeValue();
    void GetBoundingRectangles();
    void GetEnclosingElement();

    [return: MarshalAs(UnmanagedType.BStr)]
    string GetText(int maxLength);
}
