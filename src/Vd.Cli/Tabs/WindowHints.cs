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
internal sealed class FileWindowHints : IWindowHints
{
    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "vd", "window-hints.json");

    private Dictionary<string, Dictionary<int, long>>? _cache;

    public IReadOnlyDictionary<int, nint> Get(string browser) =>
        Load().TryGetValue(browser, out var windows)
            ? windows.ToDictionary(w => w.Key, w => (nint)w.Value)
            : new Dictionary<int, nint>();

    public void Remember(string browser, IReadOnlyDictionary<int, nint> windows)
    {
        var all = Load();
        if (!all.TryGetValue(browser, out var known))
            all[browser] = known = [];

        foreach (var (id, handle) in windows)
            known[id] = handle;

        // Browser window ids only grow within a session; keep the newest so the file stays small.
        foreach (var stale in known.Keys.OrderByDescending(k => k).Skip(200).ToList())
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

    private Dictionary<string, Dictionary<int, long>> Load()
    {
        if (_cache is not null)
            return _cache;

        try
        {
            if (File.Exists(_path))
                return _cache = JsonSerializer.Deserialize<Dictionary<string, Dictionary<int, long>>>(File.ReadAllText(_path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        return _cache = [];
    }
}
