using System.Globalization;
using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Desktops;

/// <summary>
/// Resolves a DESKTOP argument. Order (first match wins):
/// 1-based number → GUID → keyword (current, next, prev, first, last) → exact name → unique partial name.
/// </summary>
public static class DesktopSelector
{
    public const string Syntax = "number (1-based), name, unique part of a name, GUID, or current|next|prev|first|last";

    public static DesktopInfo Resolve(string token, IReadOnlyList<DesktopInfo> desktops)
    {
        token = token.Trim();
        if (token.Length == 0)
            throw CliException.Usage("Desktop selector is empty.", $"Use a {Syntax}.");

        if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return number >= 1 && number <= desktops.Count
                ? desktops[number - 1]
                : throw CliException.NotFound(
                    $"Desktop {number} does not exist; there are {desktops.Count} desktops.",
                    "Run 'vd desktop list' to see them.");
        }

        if (Guid.TryParse(token, out var id))
        {
            return desktops.FirstOrDefault(d => d.Id == id)
                ?? throw CliException.NotFound($"No desktop has id {id}.", "Run 'vd desktop list --json' to see ids.");
        }

        if (ResolveKeyword(token, desktops) is { } byKeyword)
            return byKeyword;

        var exact = desktops.Where(d => d.DisplayName.Equals(token, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1)
            return exact[0];
        if (exact.Count > 1)
            throw Ambiguous(token, exact);

        var partial = desktops.Where(d => d.DisplayName.Contains(token, StringComparison.OrdinalIgnoreCase)).ToList();
        return partial.Count switch
        {
            1 => partial[0],
            0 => throw CliException.NotFound($"No desktop matches '{token}'.", "Run 'vd desktop list' to see desktops."),
            _ => throw Ambiguous(token, partial),
        };
    }

    private static DesktopInfo? ResolveKeyword(string token, IReadOnlyList<DesktopInfo> desktops)
    {
        var keyword = token.ToLowerInvariant();
        if (keyword is not ("current" or "next" or "right" or "prev" or "previous" or "left" or "first" or "last"))
            return null;

        var current = desktops.FirstOrDefault(d => d.IsCurrent)
            ?? throw CliException.Conflict("The shell did not report a current desktop.");

        return keyword switch
        {
            "current" => current,
            "first" => desktops[0],
            "last" => desktops[^1],
            "next" or "right" => current.Number < desktops.Count
                ? desktops[current.Number]
                : throw CliException.NotFound($"There is no desktop after desktop {current.Number}."),
            _ => current.Number > 1
                ? desktops[current.Number - 2]
                : throw CliException.NotFound("There is no desktop before desktop 1."),
        };
    }

    private static CliException Ambiguous(string token, IEnumerable<DesktopInfo> matches) =>
        CliException.Usage(
            $"'{token}' matches several desktops: {string.Join(", ", matches.Select(d => $"{d.Number} '{d.DisplayName}'"))}.",
            "Use the desktop number instead.");
}
