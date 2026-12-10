namespace Vd.Cli.Shell.Interop.Variants;

/// <summary>Asks explorer for the interfaces of one <see cref="ShellVariant"/>.</summary>
internal static class VariantConnector
{
    private const int ENoInterface = unchecked((int)0x80004002);

    /// <summary>
    /// Returns the variant's desktop and view interop. Throws an exception for which <see cref="IsMismatch"/> is
    /// true when this explorer does not have the variant's interfaces.
    /// </summary>
    /// <param name="note">Shown by 'vd doctor', e.g. that this variant is a fallback.</param>
    public static (IDesktopInterop Desktops, ViewCollection Views) Connect(
        ShellVariant variant, IShellServiceProvider shell, int build, int ubr, string? note)
    {
        var capabilities = variant.Capabilities(build, ubr, note: note);
        IDesktopInterop desktops = variant.Id switch
        {
            "A" or "B" or "C" => ConnectWin10(variant, shell, build, ubr, note),
            "D" => new Server2022Interop(Manager<IVirtualDesktopManagerInternalServer2022>(shell), capabilities),
            "E" => new Win11v21H2Interop(Manager<IVirtualDesktopManagerInternal21H2>(shell), capabilities),
            "F" => new Win11v22H2Interop(Manager<IVirtualDesktopManagerInternal22H2>(shell), capabilities),
            "G" => new Win11v23H2EarlyInterop(Manager<IVirtualDesktopManagerInternal23H2Early>(shell), capabilities),
            "H" => new Win11v23H2Interop(Manager<IVirtualDesktopManagerInternal23H2>(shell), capabilities),
            "I" => new Win11v24H2Interop(Manager<IVirtualDesktopManagerInternal>(shell), capabilities),
            _ => throw new ArgumentOutOfRangeException(nameof(variant), variant.Id, "Unknown shell variant."),
        };

        ViewCollection views = variant.Id switch
        {
            "A" => new Views1607(Query<IApplicationViewCollection1607>(shell, typeof(IApplicationViewCollection1607).GUID)),
            "B" => new Views1803(Query<IApplicationViewCollection1607>(shell, typeof(IApplicationViewCollection1607).GUID)),
            _ => new ViewsModern(Query<IApplicationViewCollection>(shell, typeof(IApplicationViewCollection).GUID)),
        };

        if (views.NeedsViewProbe)
            views.ProbeViewIid();

        return (desktops, views);
    }

    /// <summary>The variant's interfaces are not there: explorer answered E_NOINTERFACE.</summary>
    public static bool IsMismatch(Exception ex) => ex is InvalidCastException || ex.HResult == ENoInterface;

    private static Win10Interop ConnectWin10(ShellVariant variant, IShellServiceProvider shell, int build, int ubr, string? note)
    {
        var manager = Manager<IVirtualDesktopManagerInternalWin10>(shell);
        IVirtualDesktopManagerInternal2Win10? names = null;
        if (variant.HasNames(build))
        {
            try
            {
                names = Manager<IVirtualDesktopManagerInternal2Win10>(shell);
            }
            catch (Exception ex) when (IsMismatch(ex))
            {
                note = Join(note, "This build did not provide IVirtualDesktopManagerInternal2, so desktop names are off.");
            }
        }

        return new Win10Interop(manager, names, variant.Capabilities(build, ubr, names: names is not null, note: note));
    }

    private static string Join(string? first, string second) => first is null ? second : $"{first} {second}";

    private static T Manager<T>(IShellServiceProvider shell) => Query<T>(shell, ShellGuids.VirtualDesktopManagerInternalService);

    private static T Query<T>(IShellServiceProvider shell, Guid service)
    {
        var iid = typeof(T).GUID;
        return (T)shell.QueryService(ref service, ref iid);
    }
}
