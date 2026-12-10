using Vd.Cli.Shell;
using Vd.Cli.Tabs.Bridge;

namespace Vd.Cli.Tabs;

/// <summary>
/// A tab in a browser (through the extension) or in Windows Terminal (through UI Automation).
/// <see cref="Window"/> is the top-level window holding it, when vd could identify it.
/// </summary>
public sealed record TabInfo(
    string Id,
    string App,
    int Index,
    string Title,
    string? Url,
    bool Active,
    bool Pinned,
    string? Group,
    WindowInfo? Window,
    IBrowserConnection? Connection = null,
    int? TabId = null,
    int? BrowserWindowId = null,
    bool Incognito = false,
    bool Partial = false)
{
    public bool IsTerminal => App == TabApps.Terminal;

    /// <summary>
    /// Set for a Terminal window on another desktop: Terminal only exposes its tabs while the window is on
    /// the current desktop, so this entry is the window's active tab and other tabs may be hidden.
    /// </summary>
    public const string PartialReason =
        "Windows Terminal only shows its tabs to other programs while the window is on the current desktop";

    /// <summary>Host without "www." for web pages, "scheme:" for anything else (edge:, file:, about:).</summary>
    public string? Domain
    {
        get
        {
            if (string.IsNullOrEmpty(Url) || !Uri.TryCreate(Url, UriKind.Absolute, out var uri))
                return null;
            if (uri.Scheme is not ("http" or "https"))
                return uri.Scheme + ":";
            return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        }
    }
}

/// <summary>One connected browser profile with its tabs and the window handles vd matched to its windows.</summary>
public sealed record BrowserSession(IBrowserConnection Connection, BrowserTabs Tabs, IReadOnlyDictionary<int, WindowInfo> Windows);

/// <summary>Everything a tab command needs, read once per invocation.</summary>
/// <param name="Unconnected">Running browsers (app keys) whose extension is not connected, so their tabs are missing.</param>
public sealed record TabSnapshot(
    IReadOnlyList<TabInfo> Tabs,
    IReadOnlyList<BrowserSession> Browsers,
    IReadOnlyList<WindowInfo> Windows,
    IReadOnlyList<string> Unconnected);
