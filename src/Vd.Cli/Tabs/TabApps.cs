using Vd.Cli.Common;

namespace Vd.Cli.Tabs;

/// <summary>Apps whose tabs vd knows: Chromium browsers and Firefox via the extension, Windows Terminal via UI Automation.</summary>
public static class TabApps
{
    public const string Terminal = "terminal";

    public sealed record App(string Key, string DisplayName, string ProcessName);

    public static readonly IReadOnlyList<App> All =
    [
        new("edge", "Edge", "msedge"),
        new("chrome", "Chrome", "chrome"),
        new("firefox", "Firefox", "firefox"),
        new("brave", "Brave", "brave"),
        new("opera", "Opera", "opera"),
        new("vivaldi", "Vivaldi", "vivaldi"),
        new(Terminal, "Windows Terminal", "WindowsTerminal"),
    ];

    public const string Syntax = "edge, chrome, firefox, brave, opera, vivaldi or terminal";

    public static App? Find(string key) =>
        All.FirstOrDefault(a => a.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    public static App Parse(string key) =>
        Find(key.Trim()) ?? throw CliException.Usage($"Unknown app '{key}'.", $"Use {Syntax}.");

    public static string DisplayName(string key) => Find(key)?.DisplayName ?? key;

    public static string? ProcessName(string key) => Find(key)?.ProcessName;

    public static App? ByProcess(string processName) =>
        All.FirstOrDefault(a => a.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase));
}
