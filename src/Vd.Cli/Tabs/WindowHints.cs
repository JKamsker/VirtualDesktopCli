using System.Text.Json;

namespace Vd.Cli.Tabs;

/// <summary>
/// Remembers which window handle belongs to which browser window, so windows whose titles are
/// identical (two "New Tab" windows) can still be told apart on later runs. Entries are only
/// hints: <see cref="BrowserWindowMatcher"/> checks the title again before trusting one.
/// </summary>
public interface IWindowHints
{
    IReadOnlyDictionary<int, nint> Get(string browser);

    void Remember(string browser, IReadOnlyDictionary<int, nint> windows);
}

/// <summary>JSON file in %LOCALAPPDATA%\vd. Losing it only costs a fresh title match.</summary>
internal sealed class FileWindowHints(string? path = null) : IWindowHints
{
    public const int Capacity = 200;

    private readonly string _path = path ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "vd", "window-hints.json");

    private Dictionary<string, Dictionary<int, Hint>>? _cache;

    /// <param name="Seen">When the pair was last confirmed, as a counter per browser: higher is more recent.</param>
    public sealed record Hint(long Handle, long Seen);

    public IReadOnlyDictionary<int, nint> Get(string browser) =>
        Load().TryGetValue(browser, out var windows)
            ? windows.ToDictionary(w => w.Key, w => (nint)w.Value.Handle)
            : new Dictionary<int, nint>();

    public void Remember(string browser, IReadOnlyDictionary<int, nint> windows)
    {
        var all = Load();
        if (!all.TryGetValue(browser, out var known))
            all[browser] = known = [];

        var seen = known.Count == 0 ? 1 : known.Values.Max(h => h.Seen) + 1;
        foreach (var (id, handle) in windows)
            known[id] = new Hint(handle, seen);

        // Keep the most recently confirmed pairs so the file stays small. Not the highest ids: a restarted
        // browser numbers its windows from the start again, and those fresh pairs are the useful ones.
        foreach (var stale in known.OrderByDescending(k => k.Value.Seen).ThenByDescending(k => k.Key).Skip(Capacity).Select(k => k.Key).ToList())
            known.Remove(stale);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(all));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another vd is writing; hints are best effort.
        }
    }

    private Dictionary<string, Dictionary<int, Hint>> Load()
    {
        if (_cache is not null)
            return _cache;

        try
        {
            // A file from an older vd (bare handles) fails to parse and is simply started over.
            if (File.Exists(_path))
                return _cache = JsonSerializer.Deserialize<Dictionary<string, Dictionary<int, Hint>>>(File.ReadAllText(_path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        return _cache = [];
    }
}
