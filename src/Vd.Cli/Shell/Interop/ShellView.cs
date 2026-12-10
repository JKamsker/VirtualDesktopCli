using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop;

/// <summary>
/// One IApplicationView of any variant. The view's IID changed in Windows 10 1803 and 1809, so each view family
/// (Variants/Views*.cs) wraps its own interface type and the rest of vd only sees this class.
/// </summary>
internal abstract class ShellView(object view, Type interfaceType)
{
    public abstract IntPtr GetThumbnailWindow();

    public abstract string GetAppUserModelId();

    public abstract Guid GetVirtualDesktopId();

    public abstract int GetShowInSwitchers();

    /// <summary>
    /// Calls a method that takes an IApplicationView* with this view's pointer for its own IID, exactly what the
    /// interop marshaller passes for a typed interface parameter.
    /// </summary>
    public T Pass<T>(Func<IntPtr, T> call)
    {
        var pointer = Marshal.GetComInterfaceForObject(view, interfaceType);
        try
        {
            return call(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    public void Pass(Action<IntPtr> call) => Pass<object?>(pointer =>
    {
        call(pointer);
        return null;
    });
}

/// <summary>The shell's IApplicationViewCollection of one view family.</summary>
internal abstract class ViewCollection
{
    /// <summary>The IApplicationView IID of this family, for <see cref="IObjectArray.GetAt"/>.</summary>
    public abstract Guid ViewIid { get; }

    /// <summary>Whether a neighbouring family shares the collection IID, so only a view itself can tell them apart.</summary>
    public virtual bool NeedsViewProbe => false;

    public abstract IObjectArray GetViewsByZOrder();

    /// <summary>Wraps an object from <see cref="GetViewsByZOrder"/>; throws <see cref="InvalidCastException"/> if it is no view.</summary>
    public abstract ShellView Wrap(object view);

    public abstract ShellView? TryGetView(IntPtr hwnd);

    /// <summary>
    /// Asks the first view for this family's IID. Throws <see cref="InvalidCastException"/> (E_NOINTERFACE) when the
    /// build uses another view family; succeeds when there are no views to ask.
    /// </summary>
    public void ProbeViewIid()
    {
        var array = GetViewsByZOrder();
        try
        {
            array.GetCount(out var count);
            if (count == 0)
                return;

            var iid = ViewIid;
            array.GetAt(0, ref iid, out _);
        }
        finally
        {
            Marshal.ReleaseComObject(array);
        }
    }
}
