namespace Vd.Cli.Common;

/// <summary>
/// Time and waiting for the commands that poll: <c>layout apply</c> waiting for a launched program's window and
/// <c>layout watch</c> between two looks at the windows. Tests use a fake that advances time on every wait, so
/// nothing in the test run sleeps.
/// </summary>
public interface IClock
{
    DateTimeOffset Now { get; }

    /// <summary>Blocks for <paramref name="delay"/>. Returns false when <paramref name="cancellationToken"/> stopped the wait.</summary>
    bool Wait(TimeSpan delay, CancellationToken cancellationToken);
}

internal sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.Now;

    // A wait handle, not a spin: the thread sleeps until the delay is over or Ctrl+C cancels the token.
    public bool Wait(TimeSpan delay, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested && !cancellationToken.WaitHandle.WaitOne(delay);
}
