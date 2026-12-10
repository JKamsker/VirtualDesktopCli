using Vd.Cli.Common;

namespace Vd.Cli.Layouts;

/// <summary>
/// One <c>layout apply</c> or <c>rollback</c> at a time per Windows session: two runs at once would plan against
/// each other's half-made changes and write over each other's journal. The second one fails fast.
/// </summary>
/// <param name="name">A named mutex; tests pass their own so parallel test classes do not collide.</param>
public sealed class LayoutLock(string name = LayoutLock.DefaultName)
{
    public const string DefaultName = @"Local\vd-layout";

    public string Name { get; } = name;

    public IDisposable Acquire(string command) =>
        TryAcquire() ?? throw CliException.Conflict(
            $"Another 'vd layout apply' or 'vd layout rollback' is running, so '{command}' did not start.",
            "Wait until it has finished, then run this again.");

    /// <summary>The lock, or null while another run holds it (<c>layout watch</c> then tries again on its next look).</summary>
    public IDisposable? TryAcquire() => TryHold(Name);

    /// <summary>Holds the named mutex, or returns null when another process holds it.</summary>
    internal static IDisposable? TryHold(string name)
    {
        var mutex = new Mutex(false, name);
        bool owned;
        try
        {
            owned = mutex.WaitOne(TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            // A run that crashed left it behind; its journal is still on disk, so taking over is safe.
            owned = true;
        }

        if (owned)
            return new Release(mutex);

        mutex.Dispose();
        return null;
    }

    private sealed class Release(Mutex mutex) : IDisposable
    {
        public void Dispose()
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }
}

/// <summary>
/// One <c>layout watch</c> per Windows session: two watchers would race each other for every new window. It also
/// tells <c>layout watch --status</c> whether a watcher runs.
/// </summary>
/// <param name="name">A named mutex; tests pass their own.</param>
public sealed class LayoutWatchLock(string name = LayoutWatchLock.DefaultName)
{
    public const string DefaultName = @"Local\vd-layout-watch";

    public IDisposable Acquire() =>
        LayoutLock.TryHold(name) ?? throw CliException.Conflict(
            "Another 'vd layout watch' is running in this Windows session.",
            "Run 'vd layout watch --status' to see whether it is the one that starts at sign-in; end it (vd.exe in Task Manager) to start another.");

    /// <summary>Whether a watcher holds the lock right now.</summary>
    public bool IsHeld()
    {
        using var probe = LayoutLock.TryHold(name);
        return probe is null;
    }
}
