namespace Vd.Cli.Common;

public static class ExitCodes
{
    public const int Success = 0;
    public const int Error = 1;
    public const int Usage = 2;
    public const int NotFound = 5;
    public const int Conflict = 6;
    public const int Cancelled = 10;
}

/// <summary>
/// An expected, classified failure. <see cref="Kind"/> is the stable machine identifier
/// (envelope <c>error.kind</c>); <see cref="Hint"/> is the "what now" for humans and scripts.
/// </summary>
public sealed class CliException(string kind, int exitCode, string message, string? hint = null, Exception? inner = null)
    : Exception(message, inner)
{
    public string Kind { get; } = kind;
    public int ExitCode { get; } = exitCode;
    public string? Hint { get; } = hint;

    /// <summary>Shell failures are unexpected enough that a diagnostic log is worth writing.</summary>
    public bool WantsDiagnosticLog => Kind == "shell_error";

    public static CliException Usage(string message, string? hint = null) =>
        new("usage", ExitCodes.Usage, message, hint);

    public static CliException InteractionRequired(string message, string? hint = null) =>
        new("interaction_required", ExitCodes.Usage, message, hint);

    public static CliException NotFound(string message, string? hint = null) =>
        new("not_found", ExitCodes.NotFound, message, hint);

    public static CliException Conflict(string message, string? hint = null) =>
        new("conflict", ExitCodes.Conflict, message, hint);

    public static CliException Unsupported(string message, string? hint = null) =>
        new("unsupported", ExitCodes.Conflict, message, hint);

    public static CliException Cancelled(string message = "Cancelled.") =>
        new("cancelled", ExitCodes.Cancelled, message);

    public static CliException Shell(string message, string? hint, Exception inner) =>
        new("shell_error", ExitCodes.Error, message, hint, inner);

    /// <summary>The browser extension or its native host failed or did not answer.</summary>
    public static CliException Browser(string message, string? hint = null, Exception? inner = null) =>
        new("browser_error", ExitCodes.Error, message, hint, inner);
}
