namespace Vd.Cli.Common;

public enum OutputMode
{
    Human,
    Json,
}

public sealed record ResolvedOutput(OutputMode Mode, string Source);

/// <summary>
/// Precedence: <c>--json</c> / <c>--output</c> flag → <c>VD_OUTPUT</c> env var → human.
/// <c>--json</c> combined with <c>--output human</c> is a usage error.
/// </summary>
public static class OutputModeResolver
{
    public const string EnvVar = "VD_OUTPUT";

    public static ResolvedOutput Resolve(bool jsonFlag, string? outputFlag, string? envValue)
    {
        var flagMode = outputFlag is null ? (OutputMode?)null : Parse(outputFlag, "--output");

        if (jsonFlag && flagMode == OutputMode.Human)
            throw CliException.Usage("--json conflicts with --output human.", "Pass only one of them.");

        if (jsonFlag)
            return new ResolvedOutput(OutputMode.Json, "--json");

        if (flagMode is { } mode)
            return new ResolvedOutput(mode, "--output");

        if (!string.IsNullOrWhiteSpace(envValue))
            return new ResolvedOutput(Parse(envValue, EnvVar), EnvVar);

        return new ResolvedOutput(OutputMode.Human, "default");
    }

    /// <summary>Best-effort detection before argument parsing succeeded (used for parse errors).</summary>
    public static OutputMode Sniff(IReadOnlyList<string> args, string? envValue)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--json")
                return OutputMode.Json;
            if (args[i] == "--output" && i + 1 < args.Count)
                return string.Equals(args[i + 1], "json", StringComparison.OrdinalIgnoreCase) ? OutputMode.Json : OutputMode.Human;
        }

        return string.Equals(envValue?.Trim(), "json", StringComparison.OrdinalIgnoreCase) ? OutputMode.Json : OutputMode.Human;
    }

    private static OutputMode Parse(string value, string source) => value.Trim().ToLowerInvariant() switch
    {
        "human" => OutputMode.Human,
        "json" => OutputMode.Json,
        _ => throw CliException.Usage($"Invalid output mode '{value}' from {source}.", "Use 'human' or 'json'."),
    };
}
