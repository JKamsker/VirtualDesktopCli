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

    public IDisposable Acquire(string command)
    {
        var mutex = new Mutex(false, Name);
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

        if (!owned)
        {
            mutex.Dispose();
            throw CliException.Conflict(
                $"Another 'vd layout apply' or 'vd layout rollback' is running, so '{command}' did not start.",
                "Wait until it has finished, then run this again.");
        }

        return new Release(mutex);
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
