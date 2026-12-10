using System.Globalization;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Windows;

namespace Vd.Cli.Tabs;

public enum TabQueryKind
{
    Active,
    Id,
    Domain,
    Url,
    UrlExact,
    Title,
    Group,
    Window,
    Text,
}

/// <param name="Handle">The window of a <c>window:</c> query, or of a <c>terminal:0x1A2B:active</c> id.</param>
public sealed record TabQuery(TabQueryKind Kind, string Value, nint Handle = 0);

/// <summary>
/// Resolves a TAB argument: <c>active</c> | id (<c>edge:123</c>, <c>terminal:0x1A2B:2</c>, <c>terminal:0x1A2B:active</c>) |
/// <c>domain:HOST</c> | <c>url:TEXT</c> | <c>url=EXACT-URL</c> | <c>title:TEXT</c> | <c>group:NAME</c> | <c>window:HANDLE</c> | TEXT (in title or URL).
/// </summary>
public static class TabSelector
{
    public const string Syntax =
        "active, ids from 'vd tab list' (edge:123 or edge:1,edge:2), domain:HOST, url:TEXT, url=EXACT-URL, title:TEXT, group:NAME, window:HANDLE, or text in the title or URL";

    /// <summary>Prefix of the exact-URL selector, <c>url=https://example.com/page</c>.</summary>
    public const string ExactUrlPrefix = "url=";

    /// <summary>Last part of <c>terminal:0x1A2B:active</c>, the selected tab of a Terminal window.</summary>
    public const string ActiveSuffix = "active";

    public static TabQuery Parse(string token)
    {
        token = token.Trim();
        if (token.Length == 0)
            throw CliException.Usage("Tab selector is empty.", $"Use {Syntax}.");

        if (token.Equals("active", StringComparison.OrdinalIgnoreCase))
            return new TabQuery(TabQueryKind.Active, token);

        // Checked before the "prefix:" forms, because the URL itself contains a colon.
        if (token.StartsWith(ExactUrlPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var url = token[ExactUrlPrefix.Length..].Trim();
            return url.Length > 0
                ? new TabQuery(TabQueryKind.UrlExact, url)
                : throw CliException.Usage($"'{token}' needs a URL, like url=https://example.com/page.", "Run 'vd tab list --json' to see tab URLs.");
        }

        var colon = token.IndexOf(':');
        if (colon > 0)
        {
            var prefix = token[..colon].ToLowerInvariant();
            var rest = token[(colon + 1)..].Trim();
            switch (prefix)
            {
                case "domain":
                    return new TabQuery(TabQueryKind.Domain, StripWww(NotEmpty(rest, token).ToLowerInvariant()));
                case "url":
                    return new TabQuery(TabQueryKind.Url, NotEmpty(rest, token));
                case "title":
                    return new TabQuery(TabQueryKind.Title, NotEmpty(rest, token));
                case "group":
                    return new TabQuery(TabQueryKind.Group, NotEmpty(rest, token));
                case "window":
                    var window = WindowSelector.Parse(rest);
                    return window.Kind == WindowQueryKind.Handle
                        ? new TabQuery(TabQueryKind.Window, rest, window.Handle)
                        : throw CliException.Usage($"'{token}' needs a window handle, like window:0x1A2B.", "Run 'vd window list' to see handles.");
            }

            if (prefix == TabApps.Terminal && rest.EndsWith(":" + ActiveSuffix, StringComparison.OrdinalIgnoreCase))
                return new TabQuery(TabQueryKind.Id, token, ActiveTerminalHandle(token, rest[..^(ActiveSuffix.Length + 1)]));

            // edge:123 or terminal:0x1A2B:2; "edge://settings" or "edge:beta" are text, not ids.
            if (TabApps.Find(prefix) is not null && IsIdPart(prefix, rest))
                return new TabQuery(TabQueryKind.Id, token);
        }

        return new TabQuery(TabQueryKind.Text, token);
    }

    /// <summary>What follows "app:" in a tab id: a number, or for Terminal a window handle and a number.</summary>
    private static bool IsIdPart(string app, string rest)
    {
        if (IsNumber(rest))
            return true;
        if (app != TabApps.Terminal)
            return false;

        var colon = rest.LastIndexOf(':');
        if (colon <= 0 || !IsNumber(rest[(colon + 1)..]))
            return false;
        try
        {
            return WindowSelector.Parse(rest[..colon]).Kind == WindowQueryKind.Handle;
        }
        catch (CliException)
        {
            return false;
        }
    }

    private static bool IsNumber(string text) =>
        text.Length > 0 && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _);

    /// <summary>"title:" alone would match every tab, so `vd tab close "title:" --all` would close them all.</summary>
    private static string NotEmpty(string value, string token) =>
        value.Length > 0
            ? value
            : throw CliException.Usage($"'{token}' has nothing after the prefix, so it would match every tab.", $"Use {Syntax}.");

    private static nint ActiveTerminalHandle(string token, string handle)
    {
        var window = WindowSelector.Parse(handle);
        return window.Kind == WindowQueryKind.Handle
            ? window.Handle
            : throw CliException.Usage($"'{token}' needs a window handle, like terminal:0x1A2B:active.", "Run 'vd tab list' to see tab ids.");
    }

    public static IReadOnlyList<TabInfo> Resolve(string token, TabSnapshot snapshot, nint foreground)
    {
        if (IdList(token) is { } ids)
            return ids.SelectMany(id => Resolve(id, snapshot, foreground)).Distinct().ToList();

        var query = Parse(token);
        var tabs = snapshot.Tabs;
        var matches = query.Kind switch
        {
            TabQueryKind.Active => tabs.Where(t => t.Active && t.Window?.Handle == foreground),
            // terminal:0x1A2B:active: the partial entry while the window is elsewhere, its selected tab once it is here.
            TabQueryKind.Id when query.Handle != 0 => tabs.Where(t => t.IsTerminal && t.Active && t.Window?.Handle == query.Handle),
            TabQueryKind.Id => tabs.Where(t => t.Id.Equals(query.Value, StringComparison.OrdinalIgnoreCase)),
            TabQueryKind.Domain => tabs.Where(t => t.Domain is { } d
                && (d.Equals(query.Value, StringComparison.OrdinalIgnoreCase) || d.EndsWith("." + query.Value, StringComparison.OrdinalIgnoreCase))),
            TabQueryKind.Url => tabs.Where(t => t.Url?.Contains(query.Value, StringComparison.OrdinalIgnoreCase) == true),
            TabQueryKind.UrlExact => tabs.Where(t => t.Url?.Equals(query.Value, StringComparison.OrdinalIgnoreCase) == true),
            TabQueryKind.Title => tabs.Where(t => t.Title.Contains(query.Value, StringComparison.OrdinalIgnoreCase)),
            TabQueryKind.Group => tabs.Where(t => t.Group?.Equals(query.Value, StringComparison.OrdinalIgnoreCase) == true),
            TabQueryKind.Window => tabs.Where(t => t.Window?.Handle == query.Handle),
            _ => tabs.Where(t => t.Title.Contains(query.Value, StringComparison.OrdinalIgnoreCase)
                || t.Url?.Contains(query.Value, StringComparison.OrdinalIgnoreCase) == true),
        };

        var list = matches.ToList();

        // Two instances of one browser (Edge and Edge Beta, or two user-data folders) number their tabs
        // independently, so an id can exist twice. Acting on both would hit a tab the user never meant.
        if (query.Kind == TabQueryKind.Id && list.Count > 1)
        {
            var preview = string.Join(", ", list.Take(5).Select(t => $"'{WindowFormat.Truncate(t.Title, 30)}'"
                + (t.Window is { } w ? $" in window {w.HandleHex}" : string.Empty)));
            throw CliException.Usage(
                $"'{query.Value}' names {list.Count} tabs, because two connected {TabApps.DisplayName(list[0].App)} instances use the same tab ids: {preview}.",
                "Select the tab by title:TEXT or url:TEXT instead.");
        }

        if (list.Count > 0)
            return list;

        // terminal:0x1A2B:2 in a Terminal window on another desktop: the tab exists, vd just cannot see it from here.
        if (HiddenTerminalTab(token, snapshot) is { } hidden)
            throw TerminalReach.OnOtherDesktop(token.Trim(), hidden.Window);

        // Terminal tabs never come from the extension, so the hint about unconnected browsers would mislead.
        if (query.Kind == TabQueryKind.Id && IsTerminalId(query.Value))
            throw CliException.NotFound($"No tab matches '{token}'.", "Run 'vd tab list --app terminal' to see Terminal tabs and ids.");

        var hint = query.Kind == TabQueryKind.Active
            ? "The foreground window is not a connected browser or Terminal window."
            : "Run 'vd tab list' to see tabs and ids.";
        if (snapshot.Unconnected.Count > 0)
        {
            var names = string.Join(" and ", snapshot.Unconnected.Select(TabApps.DisplayName));
            hint += $" {names} {(snapshot.Unconnected.Count == 1 ? "is" : "are")} running without the vd extension, so {(snapshot.Unconnected.Count == 1 ? "its" : "their")} tabs were not searched; run 'vd setup'.";
        }
        throw CliException.NotFound($"No tab matches '{token}'.", hint);
    }

    /// <summary>Resolve and require exactly one match unless <paramref name="allowMany"/>.</summary>
    public static IReadOnlyList<TabInfo> ResolveTargets(string token, TabSnapshot snapshot, nint foreground, bool allowMany)
    {
        var matches = Resolve(token, snapshot, foreground);

        // A list of ids already names every tab, so it needs no --all.
        if (matches.Count == 1 || allowMany || IdList(token) is not null)
            return matches;

        var preview = string.Join(", ", matches.Take(5).Select(t => $"{t.Id} '{WindowFormat.Truncate(t.Title, 30)}'"));
        throw CliException.Usage(
            $"'{token}' matches {matches.Count} tabs: {preview}{(matches.Count > 5 ? ", …" : string.Empty)}.",
            "Use an id from 'vd tab list', or pass --all to act on every match.");
    }

    /// <summary>
    /// A numbered Terminal id (<c>terminal:0x1A2B:2</c>) of a window on another desktop, where Terminal hides its tabs:
    /// that window and the 0-based position. Null for anything else, including ids of tabs vd can see.
    /// </summary>
    public static (WindowInfo Window, int Index)? HiddenTerminalTab(string token, TabSnapshot snapshot)
    {
        token = token.Trim();
        if (!IsTerminalId(token))
            return null;

        var rest = token[(TabApps.Terminal.Length + 1)..];
        var colon = rest.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(rest.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1)
            return null;

        WindowQuery window;
        try
        {
            window = WindowSelector.Parse(rest[..colon]);
        }
        catch (CliException)
        {
            return null;
        }

        if (window.Kind != WindowQueryKind.Handle)
            return null;

        // The catalog lists such a window as one partial entry: its selected tab, terminal:0x…:active.
        var partial = snapshot.Tabs.FirstOrDefault(t => t.IsTerminal && t.Partial && t.Window?.Handle == window.Handle);
        return partial?.Window is { } host ? (host, number - 1) : null;
    }

    private static bool IsTerminalId(string token) => token.StartsWith(TabApps.Terminal + ":", StringComparison.OrdinalIgnoreCase);

    /// <summary>"edge:1,edge:2" selects exactly those tabs. Only id lists split on commas; titles may contain them.</summary>
    private static string[]? IdList(string token)
    {
        var parts = token.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 && parts.All(p => Parse(p).Kind == TabQueryKind.Id) ? parts : null;
    }

    private static string StripWww(string host) => host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
}
