using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vd.Cli.Common;

namespace Vd.Cli.Layouts;

/// <summary>
/// Where <c>layout apply</c> records what it changes, so <c>layout rollback</c> can undo it. Apply saves the record
/// before each change and again after it, so even an interrupted run leaves an accurate trail. Tests use a fake.
/// </summary>
public interface ILayoutJournal
{
    /// <summary>A fresh, sortable id (yyyyMMdd-HHmmss, with a suffix if that second is taken), reserved for the caller.</summary>
    string NewId(DateTimeOffset time);

    void Save(LayoutJournalRecord record);

    /// <summary>Every kept record, newest first.</summary>
    IReadOnlyList<LayoutJournalRecord> List();
}

/// <summary>One <c>layout apply</c> run.</summary>
public sealed class LayoutJournalRecord
{
    public string Id { get; set; } = string.Empty;
    public DateTimeOffset Time { get; set; }

    /// <summary>Full path of the layout file that was applied.</summary>
    public string File { get; set; } = string.Empty;

    public int Planned { get; set; }
    public List<LayoutJournalStep> Steps { get; set; } = [];

    /// <summary>What recorded it: null for <c>layout apply</c>, <see cref="WatchSource"/> for a <c>layout watch</c> session.</summary>
    public string? Source { get; set; }

    public const string WatchSource = "watch";

    /// <summary>When Windows started before this apply. Handles, process ids and tab ids only mean the same thing within one boot.</summary>
    public DateTimeOffset? BootTime { get; set; }

    /// <summary>
    /// Set once a rollback undid everything it could: nothing failed, and nothing is only waiting for a better
    /// moment (a browser to connect, a desktop to be switched to). Until then a plain rollback picks this journal again.
    /// </summary>
    public DateTimeOffset? RolledBackAt { get; set; }

    /// <summary>Steps the last rollback attempt could not undo; a later rollback of this id tries again.</summary>
    public int RollbackFailed { get; set; }

    /// <summary>Steps the last rollback attempt left for later, e.g. because the browser was not connected.</summary>
    public int RollbackBlocked { get; set; }

    /// <summary>
    /// Set by <c>layout rollback --abandon</c>: the steps not undone by then are given up, so a plain rollback no
    /// longer picks this journal.
    /// </summary>
    public DateTimeOffset? AbandonedAt { get; set; }

    /// <summary>Neither rolled back completely nor abandoned: a plain rollback still picks it.</summary>
    [JsonIgnore]
    public bool Open => RolledBackAt is null && AbandonedAt is null;

    [JsonIgnore]
    public int Done => Steps.Count(s => s.Status == LayoutJournalStep.DoneStatus);

    [JsonIgnore]
    public int Failed => Steps.Count(s => s.Status == LayoutJournalStep.FailedStatus);
}

/// <summary>
/// One change and what it takes to invert it. Written with status <c>pending</c> before the change, then
/// <c>done</c> or <c>failed</c>. Rollback inverts all three: each undo first checks whether there is anything to undo.
/// </summary>
public sealed class LayoutJournalStep
{
    public const string PendingStatus = "pending";
    public const string DoneStatus = "done";
    public const string FailedStatus = "failed";

    /// <summary><see cref="Rollback"/>: a rollback undid it (or found nothing to undo), so a retry leaves it alone.</summary>
    public const string UndoneRollback = "undone";

    /// <summary><see cref="Rollback"/>: given up with <c>layout rollback --abandon</c>.</summary>
    public const string AbandonedRollback = "abandoned";

    public string Kind { get; set; } = string.Empty;

    /// <summary>
    /// What rollback did with this step: null until it is undone, then <see cref="UndoneRollback"/> or
    /// <see cref="AbandonedRollback"/>. A later rollback skips the step, so it never undoes again what the user re-did by hand.
    /// </summary>
    public string? Rollback { get; set; }

    /// <summary>tab.move: the browser windows (<see cref="LayoutJournalTab.WindowId"/>) whose tabs a rollback took back already.</summary>
    public List<int>? UndoneWindows { get; set; }
    public string Status { get; set; } = PendingStatus;
    public string? Error { get; set; }

    /// <summary>The change as the plan described it.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>desktop.*: the desktop (for desktop.create, set once it exists).</summary>
    public Guid? DesktopId { get; set; }
    public string? OldName { get; set; }
    public string? NewName { get; set; }

    /// <summary>desktop.move: 0-based positions.</summary>
    public int? OldPosition { get; set; }
    public int? NewPosition { get; set; }

    /// <summary>window.move, whole-window tab.move and terminal.rename: the window handle.</summary>
    public long? Window { get; set; }
    public string? Process { get; set; }

    /// <summary>The window's process id: a handle reused by another window after a restart has another one.</summary>
    public int? ProcessId { get; set; }

    public string? Title { get; set; }
    public Guid? FromDesktopId { get; set; }
    public Guid? ToDesktopId { get; set; }

    /// <summary>terminal.rename: 0-based tab position and the titles before and after.</summary>
    public int? TabIndex { get; set; }
    public string? OldTitle { get; set; }
    public string? NewTitle { get; set; }

    /// <summary>tab.move: the browser (<see cref="Tabs.TabApps"/> key), how the tabs moved, and where each one was.</summary>
    public string? App { get; set; }
    public string? Mode { get; set; }
    public List<LayoutJournalTab>? Tabs { get; set; }

    /// <summary>tab.move: the browser's id of the window the tabs went into; rollback only takes back tabs still there.</summary>
    public int? ToWindowId { get; set; }

    /// <summary>app.launch: the exact command, as plan and apply showed it.</summary>
    public string? Command { get; set; }

    /// <summary>app.launch: the program was started. Rollback leaves it running; it only moves its window back.</summary>
    public bool? Launched { get; set; }

    /// <summary>
    /// tab.move: the process id of the browser's vd host. It lives as long as the browser session, so another one
    /// means the browser restarted and its tab ids may name other tabs now.
    /// </summary>
    public int? Session { get; set; }
}

/// <param name="WindowId">The browser's id of the window the tab was in.</param>
/// <param name="Index">Its position there; tabs return to the end of the window, the bridge cannot insert at a position.</param>
public sealed record LayoutJournalTab(int TabId, int WindowId, int Index, Guid? DesktopId, string Title, string? Url);

/// <summary>JSON files in %LOCALAPPDATA%\vd\layouts\journal, one per apply. Keeps the newest <see cref="Capacity"/>.</summary>
/// <param name="boot">When Windows started (tests pass one); a watch journal from before it belongs to a watch that ended.</param>
public sealed class FileLayoutJournal(string? directory = null, DateTimeOffset? boot = null) : ILayoutJournal
{
    public const int Capacity = 20;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly DateTimeOffset _boot = boot ?? new SystemBoot().Time;

    public string Directory { get; } = directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "vd", "layouts", "journal");

    public string NewId(DateTimeOffset time)
    {
        var id = time.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        try
        {
            System.IO.Directory.CreateDirectory(Directory);

            // Creating the file claims the id: two applies in the same second can never share a journal.
            for (var n = 1; ; n++)
            {
                var candidate = n == 1 ? id : $"{id}-{n}";
                try
                {
                    new FileStream(PathOf(candidate), FileMode.CreateNew, FileAccess.Write).Dispose();
                    return candidate;
                }
                catch (IOException) when (File.Exists(PathOf(candidate)) && n < 1000)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CliException("journal_error", ExitCodes.Error, $"Cannot create a layout journal in {Directory}: {ex.Message}",
                $"vd stops before changing anything it could not record. Check that {Directory} is writable.");
        }
    }

    public void Save(LayoutJournalRecord record)
    {
        var path = PathOf(record.Id);
        bool isNew;
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            // NewId leaves an empty file to reserve the id; the first real save is the new journal.
            isNew = !File.Exists(path) || new FileInfo(path).Length == 0;

            // Write a temp file and swap it in, so a crash mid-write never leaves a truncated journal.
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(record, Options));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CliException("journal_error", ExitCodes.Error, $"Cannot write the layout journal {path}: {ex.Message}",
                $"vd stops before changing anything it could not record. Check that {Directory} is writable.");
        }

        if (isNew)
            Prune();
    }

    public IReadOnlyList<LayoutJournalRecord> List()
    {
        if (!System.IO.Directory.Exists(Directory))
            return [];

        var records = new List<LayoutJournalRecord>();
        foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<LayoutJournalRecord>(File.ReadAllText(file), Options) is { Id.Length: > 0 } record)
                    records.Add(record);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // A damaged or foreign file is not a journal; history and rollback skip it.
            }
        }

        return records.OrderByDescending(r => r.Time).ThenByDescending(r => SortKey(r.Id)).ToList();
    }

    /// <summary>Ids sort by time, then by the suffix of a second that was taken ("…-2" after "…", "…-10" after "…-9").</summary>
    private static (string Time, int Suffix) SortKey(string id)
    {
        var dash = id.LastIndexOf('-');
        return dash > 9 && int.TryParse(id.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? (id[..dash], n)
            : (id, 1);
    }

    /// <summary>
    /// Keeps the <see cref="Capacity"/> journals written last (in UTC, so neither daylight saving time nor a time
    /// zone change reorders them; ids are local time). A journal that was just rolled back counts as recent. The
    /// journal of a watch session that may still run (one from this boot that was not rolled back) is never
    /// deleted: the watch keeps adding moves to it, and without it they could not be rolled back.
    /// </summary>
    private void Prune()
    {
        var files = System.IO.Directory.EnumerateFiles(Directory, "*.json")
            .Select(f => (File: f, Written: LastWritten(f)))
            .OrderByDescending(f => f.Written)
            .ThenByDescending(f => SortKey(Path.GetFileNameWithoutExtension(f.File)))
            .Skip(Capacity)
            .Select(f => f.File)
            .Where(f => !IsLiveWatch(f));
        foreach (var file in files.ToList())
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static DateTime LastWritten(string file)
    {
        try
        {
            return File.GetLastWriteTimeUtc(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    private bool IsLiveWatch(string file)
    {
        try
        {
            return new FileInfo(file).Length > 0
                && JsonSerializer.Deserialize<LayoutJournalRecord>(File.ReadAllText(file), Options) is { Source: LayoutJournalRecord.WatchSource, Open: true } record
                && record.Time >= _boot;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    private string PathOf(string id) => Path.Combine(Directory, id + ".json");
}
