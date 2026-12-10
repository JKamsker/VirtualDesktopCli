using System.Diagnostics;

namespace Vd.Cli.Tabs.Bridge;

/// <summary>
/// One named pipe per running native host: <c>vd-tabs.&lt;session&gt;.&lt;browser&gt;.&lt;pid&gt;</c>.
/// The session id keeps users on the same machine (and RDP sessions) apart; the pipes are also
/// created with <c>PipeOptions.CurrentUserOnly</c>.
/// </summary>
public static class PipeNames
{
    private const string Prefix = "vd-tabs.";

    private static int SessionId => Process.GetCurrentProcess().SessionId;

    public static string For(string browser, int processId) => $"{Prefix}{SessionId}.{Sanitize(browser)}.{processId}";

    /// <summary>Pipes of hosts running in this session. Stale names vanish when their host exits.</summary>
    public static IReadOnlyList<string> Discover()
    {
        var sessionPrefix = $"{Prefix}{SessionId}.";
        try
        {
            return Directory.GetFiles(@"\\.\pipe\")
                .Select(Path.GetFileName)
                .OfType<string>()
                .Where(name => name.StartsWith(sessionPrefix, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }

    private static string Sanitize(string value) =>
        new(value.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').Take(32).ToArray());
}
