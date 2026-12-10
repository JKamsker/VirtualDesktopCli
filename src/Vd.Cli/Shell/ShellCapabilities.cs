using Vd.Cli.Common;

namespace Vd.Cli.Shell;

/// <summary>Virtual desktop features that not every Windows build offers.</summary>
public enum ShellFeature
{
    /// <summary>Reading and setting desktop names (Windows 10 2004 and later).</summary>
    DesktopNames,

    /// <summary>Moving a desktop to another position (Windows 11 only).</summary>
    ReorderDesktops,

    /// <summary>A wallpaper per desktop (Windows 11 only).</summary>
    Wallpapers,

    /// <summary>The slide animation when switching (Windows 11 22H2 .2215 and later). Without it vd switches instantly.</summary>
    AnimatedSwitch,

    /// <summary>Showing a window or app on all desktops. Needs the shell's window views, which vd does not use where they are unverified.</summary>
    PinWindows,
}

/// <summary>
/// What the virtual desktop shell of this machine can do, and which interface variant vd talks to.
/// </summary>
/// <param name="Variant">The interface variant letter, see <see cref="ShellVariants"/>.</param>
/// <param name="Platform">The Windows releases of that variant plus this machine's build, for messages.</param>
/// <param name="Note">Anything unusual about how vd connected, e.g. a fallback to a neighbouring variant.</param>
public sealed record ShellCapabilities(
    string Variant,
    string Platform,
    bool DesktopNames,
    bool ReorderDesktops,
    bool Wallpapers,
    bool AnimatedSwitch,
    string? Note = null)
{
    public static readonly IReadOnlyList<ShellFeature> AllFeatures = Enum.GetValues<ShellFeature>();

    /// <summary>Everything available, as on Windows 11 24H2 and later.</summary>
    public static ShellCapabilities Full { get; } = new("I", "Windows 11 24H2 or later", true, true, true, true);

    /// <summary>
    /// False where vd's declaration of the shell's IApplicationView is unverified (Windows 10 1607 to 1709): vd then
    /// lists and moves windows through the public IVirtualDesktopManager only, and cannot pin.
    /// </summary>
    public bool WindowViews { get; init; } = true;

    /// <summary>The build is newer than any vd was checked against: reading works, changes need VD_ALLOW_UNKNOWN_BUILD=1.</summary>
    public bool UnknownBuild { get; init; }

    public bool Supports(ShellFeature feature) => feature switch
    {
        ShellFeature.DesktopNames => DesktopNames,
        ShellFeature.ReorderDesktops => ReorderDesktops,
        ShellFeature.Wallpapers => Wallpapers,
        ShellFeature.AnimatedSwitch => AnimatedSwitch,
        ShellFeature.PinWindows => WindowViews,
        _ => false,
    };

    /// <summary>
    /// Throws <see cref="CliException.Unsupported"/> before a change on a build newer than vd knows, unless the user
    /// opted in: the newest layout is a guess there, and a wrong guess calls the wrong methods. Reading stays allowed.
    /// </summary>
    /// <param name="allowed">Whether VD_ALLOW_UNKNOWN_BUILD=1 is set.</param>
    public void RequireKnownBuild(bool allowed)
    {
        if (!UnknownBuild || allowed)
            return;

        throw CliException.Unsupported(
            $"{Platform} is newer than build {ShellVariants.NewestKnownBuild}, the newest build vd was checked against, so vd does not change desktops, windows or tabs here yet.",
            $"Reading works. To change things anyway, set {ShellVariants.AllowUnknownBuildVariable}=1. {ShellCompatibility.ReportHint}");
    }

    public static bool UnknownBuildAllowed() =>
        Environment.GetEnvironmentVariable(ShellVariants.AllowUnknownBuildVariable) is "1" or "true" or "TRUE" or "True";

    /// <summary>Throws <see cref="CliException.Unsupported"/> when this Windows cannot do <paramref name="feature"/>.</summary>
    /// <param name="context">Why the feature is needed, appended to the message (e.g. what a layout asks for).</param>
    public void Require(ShellFeature feature, string? context = null)
    {
        if (Supports(feature))
            return;

        var message = $"{Action(feature)} is not available on {Platform}.";
        throw CliException.Unsupported(context is null ? message : $"{message} {context}", Hint(feature));
    }

    public static string Label(ShellFeature feature) => feature switch
    {
        ShellFeature.DesktopNames => "Desktop names",
        ShellFeature.ReorderDesktops => "Reorder desktops",
        ShellFeature.Wallpapers => "Per-desktop wallpapers",
        ShellFeature.AnimatedSwitch => "Animated switching",
        ShellFeature.PinWindows => "Pin to all desktops",
        _ => feature.ToString(),
    };

    /// <summary>The oldest Windows that has the feature.</summary>
    public static string Requirement(ShellFeature feature) => feature switch
    {
        ShellFeature.DesktopNames => "needs Windows 10 2004 (build 19041) or newer",
        ShellFeature.ReorderDesktops => "needs Windows 11; Windows 10 and Windows Server 2016/2019/2022 cannot reorder desktops",
        ShellFeature.Wallpapers => "needs Windows 11",
        ShellFeature.AnimatedSwitch => "needs Windows 11 22H2 (build 22621.2215) or newer; vd switches without animation",
        ShellFeature.PinWindows => "needs Windows 10 1803 or newer; on 1607 to 1709 vd does not use the unverified window views pinning needs",
        _ => string.Empty,
    };

    private static string Action(ShellFeature feature) => feature switch
    {
        ShellFeature.DesktopNames => "Naming desktops",
        ShellFeature.ReorderDesktops => "Reordering desktops",
        ShellFeature.Wallpapers => "Setting a wallpaper per desktop",
        ShellFeature.AnimatedSwitch => "Animated switching",
        ShellFeature.PinWindows => "Pinning windows or apps to all desktops",
        _ => feature.ToString(),
    };

    private static string Hint(ShellFeature feature) => feature switch
    {
        ShellFeature.DesktopNames =>
            "Windows added desktop names in Windows 10 2004 (build 19041). Select desktops by number instead, e.g. 'vd desktop switch 2'.",
        ShellFeature.ReorderDesktops =>
            "Only Windows 11 can reorder desktops. Remove a desktop and create it again to put it last.",
        ShellFeature.Wallpapers =>
            "Per-desktop wallpapers need Windows 11; set one wallpaper for all desktops in Settings > Personalization.",
        ShellFeature.PinWindows =>
            "vd's view of the shell's window interface is unverified on this build, so it only moves windows (through the public API). Pin from Task View instead: right-click the window > Show this window on all desktops.",
        _ => "Run 'vd doctor' to see which features this Windows build supports.",
    };
}
