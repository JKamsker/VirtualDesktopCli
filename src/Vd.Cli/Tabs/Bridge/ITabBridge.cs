namespace Vd.Cli.Tabs.Bridge;

/// <summary>Finds the browsers whose vd extension is connected. Tests use a fake.</summary>
public interface ITabBridge
{
    IReadOnlyList<IBrowserConnection> Connect();
}

/// <summary>One connected browser profile (one extension instance and its native host).</summary>
public interface IBrowserConnection
{
    HostInfo Info { get; }

    BrowserTabs List();

    /// <summary>Moves tabs, in this order, to the end of <paramref name="windowId"/>, or into a new window when null.</summary>
    BrowserMoveResult Move(IReadOnlyList<int> tabIds, int? windowId);

    void Focus(int tabId);

    void Close(IReadOnlyList<int> tabIds);
}
