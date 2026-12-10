namespace Vd.Cli.Shell;

/// <summary>
/// One layout of explorer's undocumented virtual desktop COM interfaces. Microsoft changes the IIDs and the
/// vtable order between releases, sometimes without changing the IID (E/F, H/I), so the variant is chosen
/// from the build number and the update revision (UBR), then checked by asking explorer for its interfaces.
/// See docs/windows-versions.md.
/// </summary>
/// <param name="Id">Letter A..I, oldest first.</param>
/// <param name="Releases">The Windows releases that use this layout.</param>
/// <param name="NamesSinceBuild">First build with desktop names; null when the variant has none.</param>
/// <param name="ViewsVerified">
/// Whether vd's declaration of this variant's IApplicationView is confirmed. If not, vd calls no method on a view:
/// it lists and places windows through the public IVirtualDesktopManager and cannot pin (see docs/windows-versions.md).
/// </param>
public sealed record ShellVariant(
    string Id,
    string Releases,
    int? NamesSinceBuild,
    bool ReorderDesktops,
    bool Wallpapers,
    bool AnimatedSwitch,
    bool ViewsVerified = true)
{
    public bool HasNames(int build) => NamesSinceBuild is { } since && build >= since;

    public ShellCapabilities Capabilities(int build, int ubr, bool? names = null, string? note = null) => new(
        Id,
        $"{Releases} (build {build}.{ubr})",
        names ?? HasNames(build),
        ReorderDesktops,
        Wallpapers,
        AnimatedSwitch,
        note)
    {
        WindowViews = ViewsVerified,
        UnknownBuild = build > ShellVariants.NewestKnownBuild,
    };

    public override string ToString() => $"{Id} ({Releases})";
}

public static class ShellVariants
{
    /// <summary>Windows 10 1607-1709, Windows Server 2016 (builds 14393 to 16299).</summary>
    /// <remarks>Its IApplicationView layout is unverified (no CI runner has this build), so vd never calls into a view here.</remarks>
    public static readonly ShellVariant A = new("A", "Windows 10 1607 to 1709 / Windows Server 2016", null, false, false, false, ViewsVerified: false);

    /// <summary>Windows 10 1803 (build 17134).</summary>
    public static readonly ShellVariant B = new("B", "Windows 10 1803", null, false, false, false);

    /// <summary>Windows 10 1809 to 22H2, Windows Server 2019 (builds 17763 to 19045). Names from 2004 (19041).</summary>
    public static readonly ShellVariant C = new("C", "Windows 10 1809 to 22H2 / Windows Server 2019", 19041, false, false, false);

    /// <summary>Windows Server 2022 (build 20348).</summary>
    public static readonly ShellVariant D = new("D", "Windows Server 2022", 0, false, false, false);

    /// <summary>Windows 11 21H2 (build 22000).</summary>
    public static readonly ShellVariant E = new("E", "Windows 11 21H2", 0, true, true, false);

    /// <summary>Windows 11 22H2 before update .2215 (22449 to 22621.2214). Same IIDs as E, one more slot.</summary>
    public static readonly ShellVariant F = new("F", "Windows 11 22H2 before update 2215", 0, true, true, false);

    /// <summary>Windows 11 22H2/23H2 updates .2215 to .3084.</summary>
    public static readonly ShellVariant G = new("G", "Windows 11 22H2/23H2 updates 2215 to 3084", 0, true, true, true);

    /// <summary>Windows 11 22H2/23H2 from update .3085 (January 2024).</summary>
    public static readonly ShellVariant H = new("H", "Windows 11 22H2/23H2 from update 3085", 0, true, true, true);

    /// <summary>Windows 11 24H2 and later, Windows Server 2025 (build 26100+). Same IIDs as H, one more slot.</summary>
    public static readonly ShellVariant I = new("I", "Windows 11 24H2 or later / Windows Server 2025", 0, true, true, true);

    public static readonly IReadOnlyList<ShellVariant> All = [A, B, C, D, E, F, G, H, I];

    /// <summary>Oldest supported build: Windows 10 1607 / Windows Server 2016.</summary>
    public const int MinimumBuild = 14393;

    /// <summary>
    /// The newest build vd was checked against. Newer builds use <see cref="I"/> for reading; changing anything
    /// there needs <see cref="AllowUnknownBuildVariable"/>, since a changed layout would call the wrong methods.
    /// </summary>
    public const int NewestKnownBuild = 26300;

    /// <summary>Set to 1 to let vd change desktops, windows and tabs on a build newer than <see cref="NewestKnownBuild"/>.</summary>
    public const string AllowUnknownBuildVariable = "VD_ALLOW_UNKNOWN_BUILD";

    /// <summary>
    /// The variants to try for a build, best guess first. The rest are neighbours with different IIDs, so a wrong
    /// guess (say, an unreadable UBR) fails cleanly with E_NOINTERFACE instead of calling the wrong vtable slot.
    /// Pairs that share IIDs but differ in layout (E/F, H/I) are never neighbours. Empty when unsupported.
    /// </summary>
    public static IReadOnlyList<ShellVariant> Candidates(int build, int ubr) => build switch
    {
        < MinimumBuild => [],
        < 17134 => [A, B],                // 1607, 1703, 1709 and their Insider builds
        < 17763 => [B, A, C],             // 1803
        < 20231 => [C, B],                // 1809 to 22H2, Server 2019
        < 21313 => [D, E],                // Server 2022
        < 22449 => [E, D],                // Windows 11 21H2
        < 22621 => [F, G],                // 22H2 Insider builds
        <= 22635 => ubr switch            // 22H2 (22621/22622), 23H2 (22631) and their Beta builds
        {
            < 2215 => [F, G, H],
            < 3085 => [G, H, F],
            _ => [H, G, F],
        },
        < 26100 => [],                    // Canary builds of 2023 with their own short-lived layout
        _ => [I],
    };

    public static ShellVariant? Select(int build, int ubr) => Candidates(build, ubr) is [var first, ..] ? first : null;

    /// <summary>Why a build has no variant, or null when it has one.</summary>
    public static string? UnsupportedReason(int build) => build switch
    {
        < MinimumBuild => $"Windows build {build} is older than Windows 10 1607 (build {MinimumBuild}), the oldest build vd supports.",
        > 22635 and < 26100 => $"Windows build {build} is a pre-release Insider build whose virtual desktop interfaces vd does not know.",
        _ => null,
    };
}
