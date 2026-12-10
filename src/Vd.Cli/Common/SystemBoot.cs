namespace Vd.Cli.Common;

/// <summary>
/// When Windows last started. Window handles, process ids and browser tab ids are only unique within one boot,
/// so the layout journal records it and rollback compares. Tests set <see cref="Time"/> to simulate a restart.
/// </summary>
public sealed class SystemBoot
{
    public DateTimeOffset Time { get; set; } = DateTimeOffset.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>True when <paramref name="time"/> lies before the last start, i.e. the machine restarted since.</summary>
    public bool IsBeforeBoot(DateTimeOffset time) => time < Time;
}
