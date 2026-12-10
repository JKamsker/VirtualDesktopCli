using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Bridge;
using Vd.Cli.Tabs.Setup;
using Vd.Cli.Tabs.Terminal;

namespace Vd.Cli.Tests;

/// <summary>Connected browsers for tests. Each browser window is backed by a window in <see cref="FakeShell"/>.</summary>
internal sealed class FakeTabBridge(FakeShell shell) : ITabBridge
{
    public List<FakeBrowser> Browsers { get; } = [];

    public FakeBrowser AddBrowser(string browser = "edge")
    {
        var fake = new FakeBrowser(shell, browser);
        Browsers.Add(fake);
        return fake;
    }

    public IReadOnlyList<IBrowserConnection> Connect() => Browsers;
}

/// <summary>
/// Behaves like the extension: moving tabs empties (and closes) source windows, and a new window
/// shows up in the shell on the current desktop, titled after its active tab.
/// </summary>
internal sealed class FakeBrowser(FakeShell shell, string browser) : IBrowserConnection
{
    private readonly List<FakeBrowserWindow> _windows = [];
    private int _nextWindowId = 900;
    private nint _nextHandle = 0x9000;

    public CallLog Calls { get; } = new(browser, shell.Calls.Timeline);

    /// <summary>Runs after each move, e.g. to have the user open another window at the same moment.</summary>
    public Action? AfterMove { get; set; }

    /// <summary>The vd version this browser's host runs; set an old one to simulate a host from before an update.</summary>
    public string? HostVersion { get; set; } = CliVersion.Current;

    /// <summary>Where the host runs from; setup restarts hosts that are not in its copy.</summary>
    public string? HostDirectory { get; set; }

    /// <summary>The process id of the browser's vd host; a new one simulates a browser restart.</summary>
    public int HostProcessId { get; set; } = 4242;

    /// <summary>The browser process that owns this browser's windows (the shell's windows default to process 40).</summary>
    public int BrowserProcessId { get; set; } = 40;

    public HostInfo Info => new(BridgeProtocol.Version, browser, "0.2.0", HostProcessId, "test-pipe", HostVersion, HostDirectory, BrowserProcessId);

    /// <summary>The tab shows another page now, as a reused id after a browser restart does.</summary>
    public void Navigate(int tabId, string title, string url)
    {
        var window = _windows.Single(w => w.Tabs.Any(t => t.Id == tabId));
        var index = window.Tabs.FindIndex(t => t.Id == tabId);
        window.Tabs[index] = (tabId, title, url);
    }

    public string ProcessName => browser == "edge" ? "msedge" : browser;

    public void AddWindow(int id, nint handle, int desktop, params (int Id, string Title, string Url)[] tabs)
    {
        _windows.Add(new FakeBrowserWindow(id, handle, tabs.Select(t => (t.Id, t.Title, t.Url)).ToList()));
        shell.AddWindow(handle, WindowTitle(tabs[0].Title), ProcessName, desktop, processId: BrowserProcessId);
    }

    public BrowserTabs List() => new(
        _windows.Select(w => new BrowserWindow(w.Id, false, false, "normal", 0, 0, 800, 600,
            w.Tabs.Select((t, i) => new BrowserTab(t.Id, i, t.Title, t.Url, i == 0, false, false, false, -1)).ToList())).ToList(),
        []);

    public BrowserMoveResult Move(IReadOnlyList<int> tabIds, int? windowId)
    {
        Calls.Add($"move {string.Join(",", tabIds)} -> {windowId?.ToString() ?? "new"}");
        var target = windowId is { } id
            ? _windows.SingleOrDefault(w => w.Id == id) ?? throw CliException.Browser($"No browser window with id {id}.")
            : null;
        var moved = tabIds.Select(Detach).ToList();

        if (target is null)
        {
            target = new FakeBrowserWindow(_nextWindowId++, _nextHandle++, []);
            _windows.Add(target);
            shell.AddWindow(target.Handle, WindowTitle(moved[0].Title), ProcessName, shell.CurrentNumber, processId: BrowserProcessId);
        }

        target.Tabs.AddRange(moved);
        AfterMove?.Invoke();
        return new BrowserMoveResult(target.Id, windowId is null, moved.Count);
    }

    public void Focus(int tabId) => Calls.Add($"focus {tabId}");

    public void Close(IReadOnlyList<int> tabIds)
    {
        Calls.Add($"close {string.Join(",", tabIds)}");
        foreach (var id in tabIds)
            Detach(id);
    }

    private (int Id, string Title, string Url) Detach(int tabId)
    {
        var window = _windows.Single(w => w.Tabs.Any(t => t.Id == tabId));
        var tab = window.Tabs.Single(t => t.Id == tabId);
        window.Tabs.Remove(tab);
        if (window.Tabs.Count == 0)
        {
            _windows.Remove(window);
            shell.RemoveWindow(window.Handle);
        }
        else
        {
            shell.RetitleWindow(window.Handle, WindowTitle(window.Tabs[0].Title));
        }

        return tab;
    }

    private static string WindowTitle(string activeTab) => $"{activeTab} - Profile 1 - Microsoft\u200B Edge";

    private sealed record FakeBrowserWindow(int Id, nint Handle, List<(int Id, string Title, string Url)> Tabs);
}

internal sealed class FakeWindowHints : IWindowHints
{
    public Dictionary<string, Dictionary<int, nint>> Known { get; } = [];

    public IReadOnlyDictionary<int, nint> Get(string browser) =>
        Known.TryGetValue(browser, out var windows) ? windows : new Dictionary<int, nint>();

    public void Remember(string browser, IReadOnlyDictionary<int, nint> windows)
    {
        if (!Known.TryGetValue(browser, out var known))
            Known[browser] = known = [];
        foreach (var (id, handle) in windows)
            known[id] = handle;
    }
}

internal sealed class FakeTerminalTabs : ITerminalTabs
{
    public Dictionary<nint, List<TerminalTab>> Tabs { get; } = [];

    public CallLog Calls { get; } = new("terminal");

    public Dictionary<(nint Window, int Index), string> Text { get; } = [];

    /// <summary>
    /// Set to hide a window's tabs the way Terminal does for windows on other desktops; by default every
    /// window's tabs are visible.
    /// </summary>
    public Func<nint, bool>? Visible { get; set; }

    public IReadOnlyList<TerminalTab> GetTabs(nint window) =>
        Visible?.Invoke(window) == false ? [] : Tabs.GetValueOrDefault(window) ?? [];

    public void Select(nint window, int index) => Calls.Add($"select 0x{(long)window:X} {index}");

    public string ReadText(nint window, int index) => Text.GetValueOrDefault((window, index)) ?? string.Empty;

    /// <summary>Renames like Terminal does; clearing gives the tab back the shell's title.</summary>
    public void Rename(nint window, int index, string? title)
    {
        Calls.Add($"rename 0x{(long)window:X} {index} {title ?? "(clear)"}");
        if (Tabs.TryGetValue(window, out var tabs) && index < tabs.Count)
            tabs[index] = tabs[index] with { Title = title ?? "PowerShell" };
    }
}

/// <summary>
/// Setup against a temp folder and an in-memory registry (keys are "path" or "path|value name");
/// extension sources come from the build output. Launches and clipboard writes are recorded.
/// </summary>
internal sealed class FakeSetupEnvironment : ISetupEnvironment, IDisposable
{
    public Dictionary<string, string> Registry { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> Browsers { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["msedge.exe"] = @"C:\Edge\msedge.exe",
        ["firefox.exe"] = @"C:\Firefox\firefox.exe",
    };

    public List<string> Launches { get; } = [];

    public List<int> StoppedHosts { get; } = [];

    public string? Clipboard { get; private set; }

    public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "vd-tests", Guid.NewGuid().ToString("N"));

    public string ExtensionSourceDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "extension");

    /// <summary>A tool-style install: vd.dll and friends, no vd.exe, plus a stray file that is not vd's.</summary>
    public string HostSourceDirectory
    {
        get
        {
            var source = DataDirectory + "-install";
            if (!Directory.Exists(source))
            {
                Directory.CreateDirectory(Path.Combine(source, "de"));
                File.WriteAllText(Path.Combine(source, "vd.dll"), "vd");
                File.WriteAllText(Path.Combine(source, "vd.runtimeconfig.json"), "{}");
                File.WriteAllText(Path.Combine(source, "Spectre.Console.dll"), "spectre");
                File.WriteAllText(Path.Combine(source, "de", "Spectre.Console.Cli.resources.dll"), "de");
                File.WriteAllText(Path.Combine(source, "notes.txt"), "not vd's");
            }

            return source;
        }
    }

    public string? DotnetExecutable { get; set; } = @"C:\dotnet\dotnet.exe";

    public string Version => CliVersion.Current;

    /// <summary>850 is the OEM code page of German and other Western European Windows installs.</summary>
    public int ConsoleCodePage { get; set; } = 850;

    public void StopHost(int processId) => StoppedHosts.Add(processId);

    public string? FindBrowser(string executableName) => Browsers.GetValueOrDefault(executableName);

    public string? GetRegistryValue(string keyPath, string? name = null) => Registry.GetValueOrDefault(Key(keyPath, name));

    public void SetRegistryValue(string keyPath, string value, string? name = null) => Registry[Key(keyPath, name)] = value;

    public void DeleteRegistryKey(string keyPath)
    {
        foreach (var key in Registry.Keys.Where(k => k.Equals(keyPath, StringComparison.OrdinalIgnoreCase) || k.StartsWith(keyPath + "|", StringComparison.OrdinalIgnoreCase)).ToList())
            Registry.Remove(key);
    }

    public void Launch(string executable, string argument) => Launches.Add($"{executable} {argument}");

    public void SetClipboard(string text) => Clipboard = text;

    public void Dispose()
    {
        foreach (var dir in new[] { DataDirectory, DataDirectory + "-install" }.Where(Directory.Exists))
            Directory.Delete(dir, recursive: true);
    }

    private static string Key(string keyPath, string? name) => name is null ? keyPath : $"{keyPath}|{name}";
}
