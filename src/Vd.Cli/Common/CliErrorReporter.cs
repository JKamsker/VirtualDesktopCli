using Spectre.Console;
using Spectre.Console.Cli;

namespace Vd.Cli.Common;

/// <summary>Maps every exception to (error kind, exit code) and reports it in the resolved output mode.</summary>
public sealed class CliErrorReporter(CliRuntime runtime, DiagnosticLog log)
{
    public int Report(Exception exception)
    {
        var error = Classify(exception, out var wantsLog);
        var logPath = wantsLog ? log.TryWrite(runtime, exception) : null;

        if (runtime.IsJson)
        {
            runtime.Fail(error, logPath);
            return error.ExitCode;
        }

        var err = runtime.Err;
        if (error.Kind != "cancelled" || !runtime.Quiet)
            err.MarkupLineInterpolated($"[red]error:[/] {error.Message}");
        if (error.Hint is not null)
            err.MarkupLineInterpolated($"[grey]hint:[/] {error.Hint}");
        if (logPath is not null && !runtime.Quiet)
            err.MarkupLineInterpolated($"[grey]Diagnostic log saved to {logPath}. Include it when reporting a bug.[/]");
        if (runtime.Verbose && !runtime.Quiet)
            err.WriteException(exception, ExceptionFormats.ShortenPaths);

        return error.ExitCode;
    }

    private static JsonError Classify(Exception exception, out bool wantsLog)
    {
        wantsLog = false;
        switch (exception)
        {
            case CliException cli:
                wantsLog = cli.WantsDiagnosticLog;
                return new JsonError(cli.Kind, cli.Message, cli.Hint, cli.ExitCode);

            case CommandParseException or CommandRuntimeException:
                return new JsonError("usage", exception.Message, "Run 'vd --help' or 'vd <command> --help'.", ExitCodes.Usage);

            case OperationCanceledException:
                return new JsonError("cancelled", "Cancelled.", null, ExitCodes.Cancelled);

            default:
                wantsLog = true;
                return new JsonError(
                    "internal",
                    $"Unexpected error: {exception.Message}",
                    "This is a bug in vd. Re-run with --verbose for details.",
                    ExitCodes.Error);
        }
    }
}
