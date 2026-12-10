using System.Text.Json;
using Vd.Cli.Layouts;

namespace Vd.Cli.Tests;

/// <summary>
/// In-memory journal. Records are stored as JSON, like the file journal, so a test never sees a record the
/// command is still holding. Each save is logged to the shared timeline as "journal: KIND STATUS" of the last step.
/// </summary>
internal sealed class FakeLayoutJournal(List<string> timeline) : ILayoutJournal
{
    private readonly Dictionary<string, string> _records = [];
    private int _next = 1;

    public int Saves { get; private set; }

    public string NewId(DateTimeOffset time) => $"20261210-{_next++:D6}";

    public void Save(LayoutJournalRecord record)
    {
        Saves++;
        _records[record.Id] = JsonSerializer.Serialize(record);
        timeline.Add(record.Steps.Count == 0 ? "journal: (empty)" : $"journal: {record.Steps[^1].Kind} {record.Steps[^1].Status}");
    }

    public IReadOnlyList<LayoutJournalRecord> List() => _records.Values
        .Select(json => JsonSerializer.Deserialize<LayoutJournalRecord>(json)!)
        .OrderByDescending(r => r.Id, StringComparer.Ordinal)
        .ToList();

    public LayoutJournalRecord Get(string id) => List().Single(r => r.Id == id);
}
