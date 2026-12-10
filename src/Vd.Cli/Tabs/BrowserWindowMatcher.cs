using System.Text;
using Vd.Cli.Shell;
using Vd.Cli.Tabs.Bridge;

namespace Vd.Cli.Tabs;

/// <summary>
/// Links browser windows (extension ids) to top-level windows (handles). Extensions cannot see
/// window handles, but a browser window's title starts with its active tab's title
/// ("Inbox - Outlook - Microsoft Edge"); remembered pairs and window bounds break ties between equal titles.
/// A window that stays ambiguous is left unmatched rather than guessed, because a wrong match
/// would move the wrong window.
/// </summary>
public static class BrowserWindowMatcher
{
    /// <summary>Summed edge distance (physical pixels) under which bounds count as the same window.</summary>
    private const int BoundsTolerance = 48;

    public sealed record Candidate(nint Handle, string Title, WindowFrame? Frame);

    /// <param name="hints">Pairs remembered from earlier runs (<see cref="IWindowHints"/>); used only while the title still fits.</param>
    public static IReadOnlyDictionary<int, nint> Match(
        IReadOnlyList<BrowserWindow> windows, IReadOnlyList<Candidate> candidates, IReadOnlyDictionary<int, nint>? hints = null)
    {
        var options = windows.ToDictionary(
            w => w.Id,
            w => candidates.Where(c => TitleMatches(c.Title, ActiveTitle(w))).ToList());

        var matched = new Dictionary<int, nint>();
        var taken = new HashSet<nint>();

        // Pass 0: remembered pairs that still fit. Two windows claiming one handle means the hint is stale.
        var confirmed = (hints ?? new Dictionary<int, nint>())
            .Where(h => options.TryGetValue(h.Key, out var list) && list.Any(c => c.Handle == h.Value))
            .GroupBy(h => h.Value)
            .Where(g => g.Count() == 1)
            .Select(g => g.Single());
        foreach (var (id, handle) in confirmed)
        {
            matched[id] = handle;
            taken.Add(handle);
        }

        // Pass 1: repeatedly take windows whose only remaining candidate is not also
        // the only candidate of another window (two windows, one handle: no way to tell).
        bool progress;
        do
        {
            progress = false;
            var single = options
                .Where(o => !matched.ContainsKey(o.Key))
                .Select(o => (Id: o.Key, Remaining: o.Value.Where(c => !taken.Contains(c.Handle)).ToList()))
                .Where(o => o.Remaining.Count == 1)
                .GroupBy(o => o.Remaining[0].Handle)
                .Where(g => g.Count() == 1)
                .Select(g => g.Single())
                .ToList();

            foreach (var (id, remaining) in single)
            {
                matched[id] = remaining[0].Handle;
                taken.Add(remaining[0].Handle);
                progress = true;
            }
        }
        while (progress);

        // Pass 2: equal titles; accept a pair only if each is the other's clear winner by bounds.
        var unmatched = windows.Where(w => !matched.ContainsKey(w.Id)).ToList();
        var pairs = unmatched
            .SelectMany(w => options[w.Id]
                .Where(c => !taken.Contains(c.Handle) && c.Frame is not null)
                .Select(c => (Window: w.Id, c.Handle, Distance: Distance(w, c.Frame!))))
            .ToList();

        foreach (var pair in pairs.Where(p => p.Distance <= BoundsTolerance).OrderBy(p => p.Distance))
        {
            if (matched.ContainsKey(pair.Window) || taken.Contains(pair.Handle))
                continue;

            var rivals = pairs.Where(p => p != pair && (p.Window == pair.Window || p.Handle == pair.Handle)
                && !matched.ContainsKey(p.Window) && !taken.Contains(p.Handle));
            if (rivals.Any(p => p.Distance <= pair.Distance + BoundsTolerance))
                continue;

            matched[pair.Window] = pair.Handle;
            taken.Add(pair.Handle);
        }

        return matched;
    }

    public static string ActiveTitle(BrowserWindow window)
    {
        var active = window.Tabs.FirstOrDefault(t => t.Active) ?? window.Tabs.FirstOrDefault();
        return active is null ? string.Empty : string.IsNullOrWhiteSpace(active.Title) ? active.Url : active.Title;
    }

    public static bool TitleMatches(string windowTitle, string activeTabTitle)
    {
        var tab = Normalize(activeTabTitle);
        return tab.Length > 0 && Normalize(windowTitle).StartsWith(tab, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Browsers decorate titles with zero-width characters and collapse whitespace differently.</summary>
    public static string Normalize(string value)
    {
        var sb = new StringBuilder(value.Length);
        var lastWasSpace = false;
        foreach (var c in value)
        {
            if (c is '​' or '‌' or '‍' or '‎' or '‏' or '⁠' or '﻿')
                continue;
            var isSpace = char.IsWhiteSpace(c);
            if (isSpace && (lastWasSpace || sb.Length == 0))
                continue;
            sb.Append(isSpace ? ' ' : c);
            lastWasSpace = isSpace;
        }

        return sb.ToString().TrimEnd();
    }

    // Browsers report bounds in device-independent pixels; scale them to the window's DPI.
    private static double Distance(BrowserWindow window, WindowFrame frame)
    {
        var scale = frame.Dpi / 96.0;
        return Math.Abs(window.Left * scale - frame.Left)
            + Math.Abs(window.Top * scale - frame.Top)
            + Math.Abs(window.Width * scale - frame.Width)
            + Math.Abs(window.Height * scale - frame.Height);
    }
}
