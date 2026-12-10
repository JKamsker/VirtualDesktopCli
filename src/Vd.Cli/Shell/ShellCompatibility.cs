using Vd.Cli.Common;

namespace Vd.Cli.Shell;

/// <summary>
/// The internal COM vtables change between Windows releases. This build of vd speaks the
/// Windows 11 24H2+ layout only; calling it on an older build would hit the wrong vtable slots.
/// </summary>
public static class ShellCompatibility
{
    public const int MinimumBuild = 26100;

    public static int CurrentBuild => Environment.OSVersion.Version.Build;

    public static bool IsSupported => OperatingSystem.IsWindows() && CurrentBuild >= MinimumBuild;

    public static void EnsureSupported()
    {
        if (IsSupported)
            return;

        throw CliException.Unsupported(
            $"Windows build {CurrentBuild} is not supported. vd requires Windows 11 24H2 (build {MinimumBuild}) or newer.",
            "For older builds use the matching VirtualDesktop.exe from https://github.com/MScholtes/VirtualDesktop.");
    }
}
