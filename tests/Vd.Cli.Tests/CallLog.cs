namespace Vd.Cli.Tests;

/// <summary>
/// The calls one fake received. Each call is also appended, prefixed with its source, to a timeline shared by
/// the fakes of one harness, so a test can check the order across the shell, browsers, Terminal and journal.
/// </summary>
internal sealed class CallLog(string source, List<string>? timeline = null) : List<string>
{
    public List<string> Timeline { get; set; } = timeline ?? [];

    public new void Add(string call)
    {
        base.Add(call);
        Timeline.Add($"{source}: {call}");
    }
}
