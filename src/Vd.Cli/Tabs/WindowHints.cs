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

    /// <summary>The file exists but could not be read (another vd is writing it): writing now would drop the other browsers' hints.</summary>
    private bool _readFailed;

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

        if (_readFailed)
            return;

        var temp = $"{_path}.{Environment.ProcessId}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

            // Written whole and swapped in, so a reader never sees half a file.
            File.WriteAllText(temp, JsonSerializer.Serialize(all));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another vd is writing; hints are best effort.
            try
            {
                File.Delete(temp);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private Dictionary<string, Dictionary<int, Hint>> Load()
    {
        if (_cache is not null)
            return _cache;

        try
        {
            if (!File.Exists(_path))
                return _cache = [];

            // A file from an older vd (bare handles), or a damaged one, fails to parse and is simply started over.
            var loaded = JsonSerializer.Deserialize<Dictionary<string, Dictionary<int, Hint>?>>(File.ReadAllText(_path)) ?? [];

            // {"edge": null} or a null pair is nothing to remember, not a reason to fail.
            return _cache = loaded
                .Where(b => b.Value is not null)
                .ToDictionary(b => b.Key, b => b.Value!.Where(h => h.Value is not null).ToDictionary(h => h.Key, h => h.Value));
        }
        catch (JsonException)
        {
            return _cache = [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _readFailed = true;
            return _cache = [];
        }
    }
}
