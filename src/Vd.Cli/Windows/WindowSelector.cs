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
}

public sealed record WindowQuery(WindowQueryKind Kind, string Value, nint Handle = 0, int ProcessId = 0);

/// <summary>
/// Resolves a WINDOW argument:
/// <c>active</c> | handle (<c>0x1A2B</c> or decimal) | <c>pid:1234</c> | <c>proc:NAME</c> | <c>title:TEXT</c> | TEXT (title contains).
/// </summary>
public static class WindowSelector
{
    public const string Syntax = "active, a handle (0x1A2B), pid:ID, proc:NAME, title:TEXT, or text contained in the title";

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
            return new WindowQuery(WindowQueryKind.ProcessName, StripExe(process));

        if (TryPrefix(token, "title:", out var title))
            return new WindowQuery(WindowQueryKind.Title, title);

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
            _ => shell.GetWindows()
                .Where(w => w.Title.Contains(query.Value, StringComparison.OrdinalIgnoreCase)).ToList(),
        };

        return matches.Count > 0
            ? matches
            : throw CliException.NotFound($"No window matches '{token}'.", "Run 'vd window list' to see windows and handles.");
    }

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

    private static string StripExe(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
}
