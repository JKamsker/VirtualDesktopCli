using Vd.Cli.Common;
using Vd.Cli.Windows;

namespace Vd.Cli.Tabs;

public enum TabQueryKind
{
    Active,
    Id,
    Domain,
    Url,
    Title,
    Group,
    Window,
    Text,
}

public sealed record TabQuery(TabQueryKind Kind, string Value, nint Handle = 0);

/// <summary>
/// Resolves a TAB argument: <c>active</c> | id (<c>edge:123</c>, <c>terminal:0x1A2B:2</c>) | <c>domain:HOST</c> |
/// <c>url:TEXT</c> | <c>title:TEXT</c> | <c>group:NAME</c> | <c>window:HANDLE</c> | TEXT (in title or URL).
/// </summary>
public static class TabSelector
{
    public const string Syntax =
        "active, an id from 'vd tab list' (edge:123), domain:HOST, url:TEXT, title:TEXT, group:NAME, window:HANDLE, or text in the title or URL";

    public static TabQuery Parse(string token)
    {
        token = token.Trim();
        if (token.Length == 0)
            throw CliException.Usage("Tab selector is empty.", $"Use {Syntax}.");

        if (token.Equals("active", StringComparison.OrdinalIgnoreCase))
            return new TabQuery(TabQueryKind.Active, token);

        var colon = token.IndexOf(':');
        if (colon > 0)
        {
            var prefix = token[..colon].ToLowerInvariant();
            var rest = token[(colon + 1)..].Trim();
            switch (prefix)
            {
                case "domain":
                    return new TabQuery(TabQueryKind.Domain, StripWww(rest.ToLowerInvariant()));
                case "url":
                    return new TabQuery(TabQueryKind.Url, rest);
                case "title":
                    return new TabQuery(TabQueryKind.Title, rest);
                case "group":
                    return new TabQuery(TabQueryKind.Group, rest);
                case "window":
                    var window = WindowSelector.Parse(rest);
                    return window.Kind == WindowQueryKind.Handle
                        ? new TabQuery(TabQueryKind.Window, rest, window.Handle)
                        : throw CliException.Usage($"'{token}' needs a window handle, like window:0x1A2B.", "Run 'vd window list' to see handles.");
            }

            if (TabApps.Find(prefix) is not null && rest.Length > 0)
                return new TabQuery(TabQueryKind.Id, token);
        }

        return new TabQuery(TabQueryKind.Text, token);
    }

    public static IReadOnlyList<TabInfo> Resolve(string token, TabSnapshot snapshot, nint foreground)
    {
        var query = Parse(token);
        var tabs = snapshot.Tabs;
        var matches = query.Kind switch
        {
            TabQueryKind.Active => tabs.Where(t => t.Active && t.Window?.Handle == foreground),
            TabQueryKind.Id => tabs.Where(t => t.Id.Equals(query.Value, StringComparison.OrdinalIgnoreCase)),
            TabQueryKind.Domain => tabs.Where(t => t.Domain is { } d
                && (d.Equals(query.Value, StringComparison.OrdinalIgnoreCase) || d.EndsWith("." + query.Value, StringComparison.OrdinalIgnoreCase))),
            TabQueryKind.Url => tabs.Where(t => t.Url?.Contains(query.Value, StringComparison.OrdinalIgnoreCase) == true),
            TabQueryKind.Title => tabs.Where(t => t.Title.Contains(query.Value, StringComparison.OrdinalIgnoreCase)),
            TabQueryKind.Group => tabs.Where(t => t.Group?.Equals(query.Value, StringComparison.OrdinalIgnoreCase) == true),
            TabQueryKind.Window => tabs.Where(t => t.Window?.Handle == query.Handle),
            _ => tabs.Where(t => t.Title.Contains(query.Value, StringComparison.OrdinalIgnoreCase)
                || t.Url?.Contains(query.Value, StringComparison.OrdinalIgnoreCase) == true),
        };

        var list = matches.ToList();
        if (list.Count > 0)
            return list;

        var hint = query.Kind == TabQueryKind.Active
            ? "The foreground window is not a connected browser or Terminal window."
            : "Run 'vd tab list' to see tabs and ids.";
        throw CliException.NotFound($"No tab matches '{token}'.", hint);
    }

    /// <summary>Resolve and require exactly one match unless <paramref name="allowMany"/>.</summary>
    public static IReadOnlyList<TabInfo> ResolveTargets(string token, TabSnapshot snapshot, nint foreground, bool allowMany)
    {
        var matches = Resolve(token, snapshot, foreground);
        if (matches.Count == 1 || allowMany)
            return matches;

        var preview = string.Join(", ", matches.Take(5).Select(t => $"{t.Id} '{WindowFormat.Truncate(t.Title, 30)}'"));
        throw CliException.Usage(
            $"'{token}' matches {matches.Count} tabs: {preview}{(matches.Count > 5 ? ", …" : string.Empty)}.",
            "Use an id from 'vd tab list', or pass --all to act on every match.");
    }

    private static string StripWww(string host) => host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
}
