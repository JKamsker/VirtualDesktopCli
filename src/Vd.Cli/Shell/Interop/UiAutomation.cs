using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop;

// Minimal UI Automation client interfaces (UIAutomationClient.h). The managed System.Windows.Automation
// wrapper needs a net*-windows target, which dotnet tools cannot use, so the COM API is declared here.
// Slots vd never calls are placeholders, but they must stay to keep the vtable layout.

internal static class UiAutomation
{
    public const int TreeScopeDescendants = 4;
    public const int TabItemControlType = 50019;
    public const int SelectionItemPattern = 10010;
    public const int SelectionItemIsSelectedProperty = 30079;

    private static readonly Guid CUIAutomation = new("ff48dba4-60ef-4201-aa87-54103eef594e");

    public static IUIAutomation Create() =>
        (IUIAutomation)(Activator.CreateInstance(Type.GetTypeFromCLSID(CUIAutomation, throwOnError: true)!)
            ?? throw new COMException("Could not create the UI Automation client."));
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
