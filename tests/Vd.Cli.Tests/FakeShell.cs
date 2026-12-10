using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Tests;

/// <summary>In-memory virtual desktop shell: three desktops (unnamed, "Work", "Mail") and a few windows.</summary>
internal sealed class FakeShell : IVirtualDesktopShell
{
    private readonly List<(Guid Id, string? Name)> _desktops =
    [
        (Id(1), null),
        (Id(2), "Work"),
        (Id(3), "Mail"),
    ];

    private readonly List<FakeWindow> _windows =
    [
        new(0x100, "Inbox - Outlook", 10, "olk", Id(3)),
        new(0x200, "main.cs - Visual Studio Code", 20, "Code", Id(2)),
        new(0x300, "notes.md - Visual Studio Code", 20, "Code", Id(2)),
        new(0x400, "Spotify Premium", 30, "Spotify", null, Pinned: true),
    ];

    private Guid _current = Id(1);

    public CallLog Calls { get; } = new("shell");

    /// <summary>What the simulated Windows build can do; everything by default, like Windows 11 24H2.</summary>
    public ShellCapabilities Capabilities { get; set; } = ShellCapabilities.Full;

    public nint Foreground { get; set; } = 0x200;

    /// <summary>Windows that refuse to move or be pinned, like elevated or system windows.</summary>
    public HashSet<nint> Refusing { get; } = [];

    /// <summary>The desktop API fails, as when explorer restarted or the build changed the interface.</summary>
    public bool Broken { get; set; }

    /// <summary>Windows whose move fails with a shell error (an unexpected COM failure), not a refusal.</summary>
    public HashSet<nint> ShellFailing { get; } = [];

    /// <summary>Runs after each created desktop, e.g. to change the world in the middle of an apply.</summary>
    public Action? AfterCreate { get; set; }

    public static Guid Id(int n) => new($"00000000-0000-0000-0000-{n:D12}");

    public IReadOnlyList<DesktopInfo> GetDesktops() => Broken
        ? throw CliException.Shell("Virtual desktop shell call failed. (HRESULT 0x80004005)", null, new InvalidOperationException())
        : _desktops
            .Select((d, i) => new DesktopInfo(i + 1, d.Id, d.Name, d.Name ?? $"Desktop {i + 1}", d.Id == _current, null))
            .ToList();

    public DesktopInfo CreateDesktop(string? name)
    {
        var id = Guid.NewGuid();
        _desktops.Add((id, name));
        Calls.Add($"create {name}");
        var created = GetDesktops()[^1];
        AfterCreate?.Invoke();
        return created;
    }

    public void RenameDesktop(Guid desktopId, string? name)
    {
        var index = _desktops.FindIndex(d => d.Id == desktopId);
        _desktops[index] = (desktopId, name);
        Calls.Add($"rename {index + 1} {name}");
    }

    public void SwitchToDesktop(Guid desktopId, bool animate)
    {
        _current = desktopId;
        Calls.Add($"switch {Number(desktopId)}");
    }

    public void MoveDesktop(Guid desktopId, int targetIndex)
    {
        var desktop = _desktops.Single(d => d.Id == desktopId);
        _desktops.Remove(desktop);
        _desktops.Insert(targetIndex, desktop);
        Calls.Add($"move-desktop {targetIndex}");
    }

    public void RemoveDesktop(Guid desktopId, Guid fallbackDesktopId)
    {
        Calls.Add($"remove {Number(desktopId)} fallback {Number(fallbackDesktopId)}");
        foreach (var w in _windows.Where(w => w.Desktop == desktopId))
            w.Desktop = fallbackDesktopId;
        _desktops.RemoveAll(d => d.Id == desktopId);
    }

    public void SetWallpaper(Guid desktopId, string path) => Calls.Add($"wallpaper {Number(desktopId)}");

    public IReadOnlyList<WindowInfo> GetWindows() => Broken
        ? throw CliException.Shell("Virtual desktop shell call failed. (HRESULT 0x80010108)", null, new InvalidOperationException("RPC_E_DISCONNECTED"))
        : _windows.Select(ToInfo).ToList();

    /// <summary>How often a caller dropped the connection to connect again.</summary>
    public int Reconnects { get; private set; }

    public void Reconnect() => Reconnects++;

    public WindowInfo? DescribeWindow(nint handle) =>
        _windows.FirstOrDefault(w => w.Handle == handle) is { } w ? ToInfo(w) : null;

    public nint GetForegroundWindow() => Foreground;

    public void MoveWindow(nint handle, Guid desktopId)
    {
        if (ShellFailing.Contains(handle))
            throw CliException.Shell($"Moving window 0x{(long)handle:X} failed. (HRESULT 0x8000FFFF)", null, new InvalidOperationException("E_UNEXPECTED"));
        Refuse(handle);
        _windows.Single(w => w.Handle == handle).Desktop = desktopId;
        Calls.Add($"move-window 0x{(long)handle:X} {Number(desktopId)}");
    }

    public void SetWindowPinned(nint handle, bool pinned)
    {
        Refuse(handle);
        _windows.Single(w => w.Handle == handle).Pinned = pinned;
        Calls.Add($"{(pinned ? "pin" : "unpin")} 0x{(long)handle:X}");
    }

    /// <summary>Shows every window of this window's app on all desktops (only set up by tests).</summary>
    public void AppPin(nint handle) => _windows.Single(w => w.Handle == handle).AppPinned = true;

    private void Refuse(nint handle)
    {
        if (Refusing.Contains(handle))
            throw CliException.Conflict($"Window 0x{(long)handle:X} cannot be moved between desktops.", "Some system and elevated windows refuse desktop moves.");
    }

    public void SetAppPinned(nint handle, bool pinned) =>
        throw CliException.Conflict("App pinning is not simulated.");

    public WindowFrame? GetWindowFrame(nint handle) =>
        _windows.FirstOrDefault(w => w.Handle == handle) is { } w ? w.Frame : null;

    public void FocusWindow(nint handle) => Calls.Add($"focus-window 0x{(long)handle:X}");

    public int CurrentNumber => Number(_current);

    public void AddWindow(nint handle, string title, string process, int desktop, WindowFrame? frame = null, int processId = 40) =>
        _windows.Add(new FakeWindow(handle, title, processId, process, _desktops[desktop - 1].Id) { Frame = frame ?? new WindowFrame(0, 0, 800, 600, 96) });

    public void RemoveWindow(nint handle) => _windows.RemoveAll(w => w.Handle == handle);

    /// <summary>Brings a window to the top of the z-order, as a click does; <see cref="GetWindows"/> lists it first.</summary>
    public void Raise(nint handle)
    {
        var window = _windows.Single(w => w.Handle == handle);
        _windows.Remove(window);
        _windows.Insert(0, window);
    }

    public void RetitleWindow(nint handle, string title) =>
        _windows[_windows.FindIndex(w => w.Handle == handle)] = _windows.Single(w => w.Handle == handle) with { Title = title };

    private int Number(Guid id) => _desktops.FindIndex(d => d.Id == id) + 1;

    private WindowInfo ToInfo(FakeWindow w)
    {
        var desktop = w.Pinned || w.AppPinned ? null : GetDesktops().FirstOrDefault(d => d.Id == w.Desktop);
        return new WindowInfo(w.Handle, w.Title, w.ProcessId, w.Process, null,
            desktop?.Id, desktop?.Number, desktop?.Name, w.Pinned, w.AppPinned);
    }

    private sealed record FakeWindow(nint Handle, string Title, int ProcessId, string Process, Guid? DesktopId, bool Pinned = false)
    {
        public Guid? Desktop { get; set; } = DesktopId;
        public bool Pinned { get; set; } = Pinned;
        public bool AppPinned { get; set; }
        public WindowFrame? Frame { get; init; } = new(0, 0, 800, 600, 96);
    }
}
