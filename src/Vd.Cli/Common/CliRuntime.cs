using Spectre.Console;

namespace Vd.Cli.Common;

/// <summary>
/// Per-invocation output state: resolved output mode, stdout/stderr consoles, and warnings.
/// Commands write through this so the human/JSON split and stdout/stderr routing live in one place.
/// </summary>
public sealed class CliRuntime
{
    private readonly IConsoleFactory _consoles;
    private readonly List<string> _warnings = [];
    private readonly HashSet<string> _shownWarnings = [];

    public CliRuntime(IConsoleFactory consoles)
    {
        _consoles = consoles;
        Out = consoles.Create(stderr: false, noColor: false);
        Err = consoles.Create(stderr: true, noColor: false);
    }

    public OutputMode Mode { get; private set; } = OutputMode.Human;
    public string ModeSource { get; private set; } = "default";
    public bool Quiet { get; private set; }
    public bool Verbose { get; private set; }
    public string? Command { get; private set; }
    public IAnsiConsole Out { get; private set; }
    public IAnsiConsole Err { get; private set; }

    /// <summary>Where shell and unexpected failures are logged; tests point it at a temp folder.</summary>
    public DiagnosticLog Log { get; set; } = new();
    public bool IsJson => Mode == OutputMode.Json;
    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>Before parsing: guess the mode so parse errors honor --json.</summary>
    public void Preconfigure(IReadOnlyList<string> args) =>
        Mode = OutputModeResolver.Sniff(args, Environment.GetEnvironmentVariable(OutputModeResolver.EnvVar));

    public void Configure(GlobalSettings settings, string? command)
    {
        Command = command;
        Quiet = settings.Quiet;
        Verbose = settings.Verbose;

        var resolved = OutputModeResolver.Resolve(
            settings.Json, settings.Output, Environment.GetEnvironmentVariable(OutputModeResolver.EnvVar));
        Mode = resolved.Mode;
        ModeSource = resolved.Source;

        if (settings.NoColor)
        {
            Out = _consoles.Create(stderr: false, noColor: true);
            Err = _consoles.Create(stderr: true, noColor: true);
        }

        Trace($"output mode: {Mode.ToString().ToLowerInvariant()} (from {ModeSource})");
    }

    /// <summary>
    /// Primary result: JSON envelope, or the human renderer on stdout. With <paramref name="error"/>, the
    /// envelope reports a failure (<c>ok=false</c>) that still carries <paramref name="data"/>.
    /// </summary>
    public void Emit(object data, Action<IAnsiConsole> renderHuman, JsonError? error = null, string? diagnosticLog = null)
    {
        if (IsJson)
            WriteEnvelope(new JsonEnvelope(error is null, data, error, Meta(diagnosticLog)));
        else
            renderHuman(Out);
    }

    /// <summary>Result of a mutating command: a one-line human summary (silent with --quiet).</summary>
    public void Done(object data, string summaryMarkup) =>
        Emit(data, console =>
        {
            if (!Quiet)
                console.MarkupLine(summaryMarkup);
        });

    /// <summary>
    /// Some steps of a multi-step change failed after others succeeded: report what was done (JSON: data
    /// plus the error; human: the summary on stdout, the error on stderr) and return the error's exit code.
    /// </summary>
    public int DonePartially(object data, string summaryMarkup, CliException error)
    {
        // A shell failure is as unexpected here as anywhere else, so it gets the same diagnostic log.
        var logPath = error.WantsDiagnosticLog ? Log.TryWrite(this, error) : null;

        Emit(data, console =>
        {
            if (!Quiet)
                console.MarkupLine(summaryMarkup);
        }, new JsonError(error.Kind, error.Message, error.Hint, error.ExitCode), logPath);

        if (!IsJson)
        {
            Err.MarkupLineInterpolated($"[red]error:[/] {error.Message}");
            if (error.Hint is not null)
                Err.MarkupLineInterpolated($"[grey]hint:[/] {error.Hint}");
            if (logPath is not null && !Quiet)
                Err.MarkupLineInterpolated($"[grey]Diagnostic log saved to {logPath}. Include it when reporting a bug.[/]");
        }

        return error.ExitCode;
    }

    public void Fail(JsonError error, string? diagnosticLog) =>
        WriteEnvelope(new JsonEnvelope(false, null, error, Meta(diagnosticLog)));

    /// <summary>
    /// Warnings go to meta.warnings in JSON mode and to stderr in human mode. Each distinct
    /// message is shown once, even when a polling loop runs into the same condition again.
    /// </summary>
    public void Warn(string message)
    {
        if (!_shownWarnings.Add(message))
            return;

        if (IsJson)
            _warnings.Add(message);
        else if (!Quiet)
            Err.MarkupLineInterpolated($"[yellow]warning:[/] {message}");
    }

    /// <summary>--verbose detail. Always stderr, never stdout; suppressed by --quiet.</summary>
    public void Trace(string message)
    {
        if (Verbose && !Quiet)
            Err.MarkupLineInterpolated($"[grey]vd: {message}[/]");
    }

    private JsonMeta Meta(string? diagnosticLog) =>
        new(JsonEnvelope.SchemaVersion, Command, _warnings.ToArray(), diagnosticLog);

    // Bypass Spectre rendering so JSON is never wrapped to the console width.
    private void WriteEnvelope(JsonEnvelope envelope)
    {
        var writer = Out.Profile.Out.Writer;
        writer.WriteLine(envelope.Serialize());
        writer.Flush();
    }
}
