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

    public List<string> Calls { get; } = [];

    public nint Foreground { get; set; } = 0x200;

    public static Guid Id(int n) => new($"00000000-0000-0000-0000-{n:D12}");

    public IReadOnlyList<DesktopInfo> GetDesktops() => _desktops
        .Select((d, i) => new DesktopInfo(i + 1, d.Id, d.Name, d.Name ?? $"Desktop {i + 1}", d.Id == _current, null))
        .ToList();

    public DesktopInfo CreateDesktop(string? name)
    {
        var id = Guid.NewGuid();
        _desktops.Add((id, name));
        Calls.Add($"create {name}");
        return GetDesktops()[^1];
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

    public IReadOnlyList<WindowInfo> GetWindows() => _windows.Select(ToInfo).ToList();

    public WindowInfo? DescribeWindow(nint handle) =>
        _windows.FirstOrDefault(w => w.Handle == handle) is { } w ? ToInfo(w) : null;

    public nint GetForegroundWindow() => Foreground;

    public void MoveWindow(nint handle, Guid desktopId)
    {
        _windows.Single(w => w.Handle == handle).Desktop = desktopId;
        Calls.Add($"move-window 0x{(long)handle:X} {Number(desktopId)}");
    }

    public void SetWindowPinned(nint handle, bool pinned)
    {
        _windows.Single(w => w.Handle == handle).Pinned = pinned;
        Calls.Add($"{(pinned ? "pin" : "unpin")} 0x{(long)handle:X}");
    }

    public void SetAppPinned(nint handle, bool pinned) =>
        throw CliException.Conflict("App pinning is not simulated.");

    public WindowFrame? GetWindowFrame(nint handle) =>
        _windows.FirstOrDefault(w => w.Handle == handle) is { } w ? w.Frame : null;

    public void FocusWindow(nint handle) => Calls.Add($"focus-window 0x{(long)handle:X}");

    public int CurrentNumber => Number(_current);

    public void AddWindow(nint handle, string title, string process, int desktop, WindowFrame? frame = null) =>
        _windows.Add(new FakeWindow(handle, title, 40, process, _desktops[desktop - 1].Id) { Frame = frame ?? new WindowFrame(0, 0, 800, 600, 96) });

    public void RemoveWindow(nint handle) => _windows.RemoveAll(w => w.Handle == handle);

    public void RetitleWindow(nint handle, string title) =>
        _windows[_windows.FindIndex(w => w.Handle == handle)] = _windows.Single(w => w.Handle == handle) with { Title = title };

    private int Number(Guid id) => _desktops.FindIndex(d => d.Id == id) + 1;

    private WindowInfo ToInfo(FakeWindow w)
    {
        var desktop = w.Pinned ? null : GetDesktops().FirstOrDefault(d => d.Id == w.Desktop);
        return new WindowInfo(w.Handle, w.Title, w.ProcessId, w.Process, null,
            desktop?.Id, desktop?.Number, desktop?.Name, w.Pinned, false);
    }

    private sealed record FakeWindow(nint Handle, string Title, int ProcessId, string Process, Guid? DesktopId, bool Pinned = false)
    {
        public Guid? Desktop { get; set; } = DesktopId;
        public bool Pinned { get; set; } = Pinned;
        public WindowFrame? Frame { get; init; } = new(0, 0, 800, 600, 96);
    }
}
