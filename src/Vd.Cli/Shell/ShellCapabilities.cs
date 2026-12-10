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

    public bool Supports(ShellFeature feature) => feature switch
    {
        ShellFeature.DesktopNames => DesktopNames,
        ShellFeature.ReorderDesktops => ReorderDesktops,
        ShellFeature.Wallpapers => Wallpapers,
        ShellFeature.AnimatedSwitch => AnimatedSwitch,
        _ => false,
    };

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
        _ => feature.ToString(),
    };

    /// <summary>The oldest Windows that has the feature.</summary>
    public static string Requirement(ShellFeature feature) => feature switch
    {
        ShellFeature.DesktopNames => "needs Windows 10 2004 (build 19041) or newer",
        ShellFeature.ReorderDesktops => "needs Windows 11; Windows 10 and Windows Server 2016/2019/2022 cannot reorder desktops",
        ShellFeature.Wallpapers => "needs Windows 11",
        ShellFeature.AnimatedSwitch => "needs Windows 11 22H2 (build 22621.2215) or newer; vd switches without animation",
        _ => string.Empty,
    };

    private static string Action(ShellFeature feature) => feature switch
    {
        ShellFeature.DesktopNames => "Naming desktops",
        ShellFeature.ReorderDesktops => "Reordering desktops",
        ShellFeature.Wallpapers => "Setting a wallpaper per desktop",
        ShellFeature.AnimatedSwitch => "Animated switching",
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
        _ => "Run 'vd doctor' to see which features this Windows build supports.",
    };
}
