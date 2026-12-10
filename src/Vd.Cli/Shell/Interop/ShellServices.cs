using System.Runtime.InteropServices;
using Vd.Cli.Common;
using Vd.Cli.Shell.Interop.Variants;

namespace Vd.Cli.Shell.Interop;

/// <summary>Connected COM objects from explorer's immersive shell, in the interface variant of this Windows build.</summary>
internal sealed class ShellServices
{
    private ShellServices(
        ShellVariant variant,
        IDesktopInterop desktops,
        ViewCollection views,
        IVirtualDesktopManager publicManager,
        PinnedApps pinned)
    {
        Variant = variant;
        Desktops = desktops;
        Views = views;
        PublicManager = publicManager;
        Pinned = pinned;
    }

    public ShellVariant Variant { get; }
    public IDesktopInterop Desktops { get; }
    public ViewCollection Views { get; }
    public IVirtualDesktopManager PublicManager { get; }
    public PinnedApps Pinned { get; }

    public ShellCapabilities Capabilities => Desktops.Capabilities;

    public static ShellServices Connect() => Connect(ShellCompatibility.CurrentBuild, ShellCompatibility.CurrentUbr);

    /// <summary>
    /// Tries the variants of <see cref="ShellVariants.Candidates"/> in order: the one the build and UBR point to,
    /// then neighbours with other IIDs. Explorer answers E_NOINTERFACE for interfaces it does not have, so a wrong
    /// guess is detected before any call into a vtable.
    /// </summary>
    public static ShellServices Connect(int build, int ubr)
    {
        var candidates = ShellVariants.Candidates(build, ubr);
        if (candidates.Count == 0)
        {
            throw CliException.Unsupported(
                ShellVariants.UnsupportedReason(build) ?? $"Windows build {build} is not supported.",
                $"vd supports Windows 10 1607 / Windows Server 2016 (build {ShellVariants.MinimumBuild}) and newer; see docs/windows-versions.md.");
        }

        var shell = (IShellServiceProvider)CreateInstance(ShellGuids.ImmersiveShell);
        var failures = new List<string>();
        foreach (var variant in candidates)
        {
            var note = failures.Count == 0
                ? null
                : $"Variant {candidates[0].Id}, which build {build}.{ubr} points to, did not answer; vd uses neighbour {variant.Id}.";
            (IDesktopInterop Desktops, ViewCollection Views) connected;
            try
            {
                connected = VariantConnector.Connect(variant, shell, build, ubr, note);
            }
            catch (Exception ex) when (VariantConnector.IsMismatch(ex))
            {
                failures.Add($"{variant.Id} ({variant.Releases})");
                continue;
            }

            ShellCompatibility.Connected = connected.Desktops.Capabilities;

            // The same on every variant.
            return new ShellServices(
                variant,
                connected.Desktops,
                connected.Views,
                (IVirtualDesktopManager)CreateInstance(ShellGuids.VirtualDesktopManager),
                new PinnedApps(Query<IVirtualDesktopPinnedApps>(shell, ShellGuids.VirtualDesktopPinnedAppsService)));
        }

        throw CliException.Unsupported(
            $"Windows build {build}.{ubr} does not have the virtual desktop interfaces vd knows for it (tried variant {string.Join(", then ", failures)}).",
            ShellCompatibility.ReportHint);
    }

    public ShellView? TryGetView(IntPtr hwnd) => Views.TryGetView(hwnd);

    private static object CreateInstance(Guid clsid)
    {
        var type = Type.GetTypeFromCLSID(clsid, throwOnError: true)!;
        return Activator.CreateInstance(type)
            ?? throw new COMException($"Could not create COM object {clsid}.");
    }

    private static T Query<T>(IShellServiceProvider shell, Guid service)
    {
        var iid = typeof(T).GUID;
        return (T)shell.QueryService(ref service, ref iid);
    }
}
