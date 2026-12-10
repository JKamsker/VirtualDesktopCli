using System.Reflection;

namespace Vd.Cli.Common;

public static class CliVersion
{
    /// <summary>The informational version, e.g. "0.2.0+0d60919…"; the native host reports the same string.</summary>
    public static string Current { get; } =
        typeof(CliVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(CliVersion).Assembly.GetName().Version?.ToString()
        ?? "0.0.0";
}
