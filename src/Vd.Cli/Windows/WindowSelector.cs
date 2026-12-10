using System.Globalization;
using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Windows;

public enum WindowQueryKind
{
    Active,
    Handle,
    ProcessId,
    ProcessName,
    Title,

    /// <summary><c>proc:NAME&amp;title:TEXT</c>: windows of one app whose title contains the text.</summary>
    ProcessTitle,
}

/// <param name="Value">The title text, process name, pid or handle text.</param>
/// <param name="Process">The process name of a <see cref="WindowQueryKind.ProcessTitle"/> query.</param>
public sealed record WindowQuery(WindowQueryKind Kind, string Value, nint Handle = 0, int ProcessId = 0, string? Process = null);

/// <summary>
/// Resolves a WINDOW argument:
/// <c>active</c> | handle (<c>0x1A2B</c> or decimal) | <c>pid:1234</c> | <c>proc:NAME</c> | <c>title:TEXT</c> |
/// <c>proc:NAME&amp;title:TEXT</c> (both) | TEXT (title contains).
/// </summary>
public static class WindowSelector
{
    public const string Syntax = "active, a handle (0x1A2B), pid:ID, proc:NAME, title:TEXT, proc:NAME&title:TEXT, or text contained in the title";

    /// <summary>Joins a process and a title selector: <c>proc:explorer&amp;title:Cloud</c>.</summary>
    public const string AndTitle = "&title:";

    public static WindowQuery Parse(string token)
    {
        token = token.Trim();
        if (token.Length == 0)
            throw CliException.Usage("Window selector is empty.", $"Use {Syntax}.");

        if (token.Equals("active", StringComparison.OrdinalIgnoreCase))
            return new WindowQuery(WindowQueryKind.Active, token);

        if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && long.TryParse(token.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
            return new WindowQuery(WindowQueryKind.Handle, token, (nint)hex);

        if (long.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var dec))
            return new WindowQuery(WindowQueryKind.Handle, token, (nint)dec);

        if (TryPrefix(token, "pid:", out var pidText))
        {
            return int.TryParse(pidText, NumberStyles.None, CultureInfo.InvariantCulture, out var pid)
                ? new WindowQuery(WindowQueryKind.ProcessId, pidText, ProcessId: pid)
                : throw CliException.Usage($"Invalid process id in '{token}'.");
        }

        if (TryPrefix(token, "proc:", out var process) || TryPrefix(token, "process:", out process))
        {
            // Process names never contain '&', so the first "&title:" starts the title, which may contain anything.
            var and = process.IndexOf(AndTitle, StringComparison.OrdinalIgnoreCase);
            if (and < 0)
                return new WindowQuery(WindowQueryKind.ProcessName, StripExe(NotEmpty(process, token)));

            var name = StripExe(NotEmpty(process[..and].Trim(), token));
            var text = NotEmpty(process[(and + AndTitle.Length)..].Trim(), token);
            return new WindowQuery(WindowQueryKind.ProcessTitle, text, Process: name);
        }

        if (TryPrefix(token, "title:", out var title))
            return new WindowQuery(WindowQueryKind.Title, NotEmpty(title, token));

        return new WindowQuery(WindowQueryKind.Title, token);
    }

    public static IReadOnlyList<WindowInfo> Resolve(string token, IVirtualDesktopShell shell)
    {
        var query = Parse(token);
        var matches = query.Kind switch
        {
            WindowQueryKind.Active => ByHandle(shell, shell.GetForegroundWindow()),
            WindowQueryKind.Handle => ByHandle(shell, query.Handle),
            WindowQueryKind.ProcessId => shell.GetWindows().Where(w => w.ProcessId == query.ProcessId).ToList(),
            WindowQueryKind.ProcessName => shell.GetWindows()
                .Where(w => w.ProcessName.Equals(query.Value, StringComparison.OrdinalIgnoreCase)).ToList(),
            WindowQueryKind.ProcessTitle => shell.GetWindows()
                .Where(w => w.ProcessName.Equals(query.Process, StringComparison.OrdinalIgnoreCase)
                    && w.Title.Contains(query.Value, StringComparison.OrdinalIgnoreCase)).ToList(),
            _ => shell.GetWindows()
                .Where(w => w.Title.Contains(query.Value, StringComparison.OrdinalIgnoreCase)).ToList(),
        };

        return matches.Count > 0
            ? matches
            : throw CliException.NotFound($"No window matches '{token}'.", "Run 'vd window list' to see windows and handles.");
    }

    /// <summary>
    /// Whether a window from a list matches, without asking the shell again: for loops that read the windows once and
    /// test many rules. <c>active</c> never matches here (it is a moment, not a window).
    /// </summary>
    public static bool Matches(WindowQuery query, WindowInfo window) => query.Kind switch
    {
        WindowQueryKind.Active => false,
        WindowQueryKind.Handle => window.Handle == query.Handle,
        WindowQueryKind.ProcessId => window.ProcessId == query.ProcessId,
        WindowQueryKind.ProcessName => window.ProcessName.Equals(query.Value, StringComparison.OrdinalIgnoreCase),
        WindowQueryKind.ProcessTitle => window.ProcessName.Equals(query.Process, StringComparison.OrdinalIgnoreCase)
            && window.Title.Contains(query.Value, StringComparison.OrdinalIgnoreCase),
        _ => window.Title.Contains(query.Value, StringComparison.OrdinalIgnoreCase),
    };

    /// <summary>Resolve and require exactly one match unless <paramref name="allowMany"/>.</summary>
    public static IReadOnlyList<WindowInfo> ResolveTargets(string token, IVirtualDesktopShell shell, bool allowMany)
    {
        var matches = Resolve(token, shell);
        if (matches.Count == 1 || allowMany)
            return matches;

        var preview = string.Join(", ", matches.Take(5).Select(w => $"{w.HandleHex} '{WindowFormat.Truncate(w.Title, 30)}'"));
        throw CliException.Usage(
            $"'{token}' matches {matches.Count} windows: {preview}{(matches.Count > 5 ? ", …" : string.Empty)}.",
            "Use a handle from 'vd window list', or pass --all to act on every match.");
    }

    private static List<WindowInfo> ByHandle(IVirtualDesktopShell shell, nint handle) =>
        shell.DescribeWindow(handle) is { } window ? [window] : [];

    private static bool TryPrefix(string token, string prefix, out string rest)
    {
        if (token.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            rest = token[prefix.Length..].Trim();
            return true;
        }

        rest = string.Empty;
        return false;
    }

    /// <summary>"title:" alone would match every window; a selector that empty is a mistake, not a wildcard.</summary>
    private static string NotEmpty(string value, string token) =>
        value.Length > 0
            ? value
            : throw CliException.Usage($"'{token}' has nothing after the prefix, so it would match every window.", $"Use {Syntax}.");

    private static string StripExe(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
}
