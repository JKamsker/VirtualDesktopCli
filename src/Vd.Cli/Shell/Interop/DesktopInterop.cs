using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop;

internal readonly record struct DesktopRecord(Guid Id, string? Name, string? WallpaperPath);

/// <summary>
/// The desktop half of the virtual desktop shell, implemented once per interface variant (Variants/*Interop.cs).
/// Desktops are addressed by id; the COM objects never leave the variant.
/// </summary>
internal interface IDesktopInterop
{
    ShellCapabilities Capabilities { get; }

    Guid GetCurrentDesktopId();

    /// <summary>All desktops in Task View order.</summary>
    IReadOnlyList<DesktopRecord> GetDesktops();

    Guid CreateDesktop();

    void RenameDesktop(Guid id, string? name);

    void SetWallpaper(Guid id, string path);

    void MoveDesktop(Guid id, int index);

    void RemoveDesktop(Guid id, Guid fallbackId);

    void SwitchDesktop(Guid id, bool animate);

    bool CanViewMoveDesktops(ShellView view);

    void MoveViewToDesktop(ShellView view, Guid id);
}

/// <summary>
/// Shared plumbing of the variants: each one only maps the calls onto its own IVirtualDesktop and
/// IVirtualDesktopManagerInternal declarations. Features a variant lacks fail with <see cref="ShellCapabilities.Require"/>.
/// </summary>
internal abstract class DesktopInterop<TDesktop>(ShellCapabilities capabilities) : IDesktopInterop
    where TDesktop : class
{
    private static readonly Guid DesktopIid = typeof(TDesktop).GUID;

    public ShellCapabilities Capabilities { get; } = capabilities;

    protected abstract TDesktop GetCurrent();

    protected abstract IObjectArray GetDesktopArray();

    protected abstract TDesktop Find(Guid id);

    protected abstract Guid GetId(TDesktop desktop);

    protected abstract TDesktop Create();

    protected abstract void Remove(TDesktop desktop, TDesktop fallback);

    protected abstract void Switch(TDesktop desktop, bool animate);

    protected abstract bool CanViewMoveDesktops(IntPtr view);

    protected abstract void MoveViewToDesktop(IntPtr view, TDesktop desktop);

    protected virtual string? GetName(TDesktop desktop) => null;

    protected virtual string? GetWallpaperPath(TDesktop desktop) => null;

    protected virtual void SetName(TDesktop desktop, IntPtr name) => throw Missing(ShellFeature.DesktopNames);

    protected virtual void SetWallpaper(TDesktop desktop, IntPtr path) => throw Missing(ShellFeature.Wallpapers);

    protected virtual void Move(TDesktop desktop, int index) => throw Missing(ShellFeature.ReorderDesktops);

    public Guid GetCurrentDesktopId() => GetId(GetCurrent());

    public IReadOnlyList<DesktopRecord> GetDesktops()
    {
        var array = GetDesktopArray();
        try
        {
            array.GetCount(out var count);
            var desktops = new List<DesktopRecord>(count);
            var iid = DesktopIid;
            for (var i = 0; i < count; i++)
            {
                array.GetAt(i, ref iid, out var obj);
                var desktop = (TDesktop)obj;
                desktops.Add(new DesktopRecord(GetId(desktop), GetName(desktop), GetWallpaperPath(desktop)));
            }

            return desktops;
        }
        finally
        {
            Marshal.ReleaseComObject(array);
        }
    }

    public Guid CreateDesktop() => GetId(Create());

    public void RenameDesktop(Guid id, string? name)
    {
        Capabilities.Require(ShellFeature.DesktopNames);
        WithHString(name, hstring => SetName(Find(id), hstring));
    }

    public void SetWallpaper(Guid id, string path)
    {
        Capabilities.Require(ShellFeature.Wallpapers);
        WithHString(path, hstring => SetWallpaper(Find(id), hstring));
    }

    public void MoveDesktop(Guid id, int index)
    {
        Capabilities.Require(ShellFeature.ReorderDesktops);
        Move(Find(id), index);
    }

    public void RemoveDesktop(Guid id, Guid fallbackId) => Remove(Find(id), Find(fallbackId));

    public void SwitchDesktop(Guid id, bool animate) => Switch(Find(id), animate && Capabilities.AnimatedSwitch);

    public bool CanViewMoveDesktops(ShellView view) => view.Pass(CanViewMoveDesktops);

    public void MoveViewToDesktop(ShellView view, Guid id)
    {
        var desktop = Find(id);
        view.Pass(pointer => MoveViewToDesktop(pointer, desktop));
    }

    /// <summary>Reads and frees an HSTRING result; empty becomes null.</summary>
    protected static string? ReadName(IntPtr hstring) => HString.ReadAndFree(hstring) is { Length: > 0 } text ? text : null;

    private static void WithHString(string? value, Action<IntPtr> action)
    {
        var hstring = HString.Create(value);
        try
        {
            action(hstring);
        }
        finally
        {
            HString.Free(hstring);
        }
    }

    private InvalidOperationException Missing(ShellFeature feature)
    {
        Capabilities.Require(feature);
        return new InvalidOperationException($"Variant {Capabilities.Variant} has no implementation of {feature}.");
    }
}
