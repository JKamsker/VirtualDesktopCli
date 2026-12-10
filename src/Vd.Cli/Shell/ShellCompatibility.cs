using Microsoft.Win32;
using Vd.Cli.Common;

namespace Vd.Cli.Shell;

/// <summary>
/// The internal COM vtables change between Windows releases. vd knows the layouts from Windows 10 1607 /
/// Windows Server 2016 (build 14393) on and picks one from the build and update revision (UBR); see
/// <see cref="ShellVariants"/>. Builds newer than the newest known one use the newest layout for reading; changes
/// there need VD_ALLOW_UNKNOWN_BUILD=1.
/// </summary>
public static class ShellCompatibility
{
    public const int MinimumBuild = ShellVariants.MinimumBuild;

    public const string ReportHint =
        "Run 'vd doctor --json' and report the output at https://github.com/JKamsker/VirtualDesktopCli/issues (see docs/windows-versions.md).";

    private static readonly Lazy<int> Ubr = new(ReadUbr);

    public static int CurrentBuild => Environment.OSVersion.Version.Build;

    /// <summary>The update build revision, e.g. 3085 of 22631.3085; 0 if unreadable.</summary>
    public static int CurrentUbr => Ubr.Value;

    public static string CurrentVersion => $"{CurrentBuild}.{CurrentUbr}";

    /// <summary>The variant this build should use, before asking explorer; null when unsupported.</summary>
    public static ShellVariant? CurrentVariant => OperatingSystem.IsWindows() ? ShellVariants.Select(CurrentBuild, CurrentUbr) : null;

    public static bool IsSupported => CurrentVariant is not null;

    /// <summary>What vd actually connected to in this process (variant and features), for diagnostics; null until then.</summary>
    public static ShellCapabilities? Connected { get; internal set; }

    /// <summary>Newer than any build vd was checked against; vd still tries the newest layout.</summary>
    public static bool IsNewerThanKnown => CurrentBuild > ShellVariants.NewestKnownBuild;

    public static void EnsureSupported()
    {
        if (IsSupported)
            return;

        throw CliException.Unsupported(
            ShellVariants.UnsupportedReason(CurrentBuild) ?? $"Windows build {CurrentBuild} is not supported.",
            $"vd supports Windows 10 1607 / Windows Server 2016 (build {MinimumBuild}) and newer; see docs/windows-versions.md.");
    }

    private static int ReadUbr()
    {
        try
        {
            return Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR", 0) is int ubr ? ubr : 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}
