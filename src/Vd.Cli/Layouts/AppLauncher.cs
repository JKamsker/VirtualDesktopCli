using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;
using Vd.Cli.Common;
using Vd.Cli.Tabs;

namespace Vd.Cli.Layouts;

/// <summary>Exactly what a <c>launch:</c> entry runs. Plan and apply print <see cref="Display"/>, which is what is started.</summary>
/// <param name="Executable">The resolved program (a full path), or the URL when <paramref name="ShellOpen"/>.</param>
/// <param name="Browser">For a page: the browser it opens in (a <see cref="TabApps"/> key), when vd knows it.</param>
/// <param name="ShellOpen">Open <paramref name="Executable"/> (a URL) with whatever program Windows has for it.</param>
public sealed record LaunchCommand(string Executable, IReadOnlyList<string> Arguments, string? Browser = null, bool ShellOpen = false)
{
    public string Display => ShellOpen ? Executable : CommandLine.Join([Executable, .. Arguments]);

    public string ArgumentText => CommandLine.Join(Arguments);

    /// <summary>Asks a browser for a new window, so the page lands on the current desktop and nowhere else.</summary>
    public static string NewWindowFlag(string browser) => browser == "firefox" ? "-new-window" : "--new-window";

    /// <summary>What cmd.exe reads as more than text in a batch file's arguments; no quoting makes all of them safe.</summary>
    public static readonly char[] BatchSpecial = ['&', '|', '<', '>', '^', '%', '!', '"', '\r', '\n'];

    /// <summary>Whether Windows runs <paramref name="executable"/> through cmd.exe (a .cmd or .bat file).</summary>
    public static bool IsBatch(string executable) => Path.GetExtension(executable).ToLowerInvariant() is ".cmd" or ".bat";

    /// <summary>
    /// The first argument cmd.exe would not pass through as text when <paramref name="executable"/> is a batch file
    /// (cmd.exe re-reads the whole command line, so <c>a&amp;calc</c> would run calc), or null when all are safe.
    /// </summary>
    public static string? UnsafeBatchArgument(string executable, IReadOnlyList<string> arguments) =>
        IsBatch(executable) ? arguments.FirstOrDefault(a => a.IndexOfAny(BatchSpecial) >= 0) : null;
}

/// <summary>Finds and starts the programs of <c>launch:</c> entries. Tests use a fake that starts nothing.</summary>
public interface IAppLauncher
{
    /// <summary>
    /// The full path of a program: a path as given (a relative one from <paramref name="baseDirectory"/>, the layout
    /// file's folder), otherwise the first match on PATH (with PATHEXT) or in App Paths. Null when there is none.
    /// </summary>
    string? FindProgram(string program, string baseDirectory);

    /// <summary>The default web browser as a <see cref="TabApps"/> key, or null when it is none vd knows.</summary>
    string? DefaultBrowser();

    /// <summary>The installed browser's executable, or null.</summary>
    string? FindBrowser(string browser);

    /// <summary>Starts the program and returns at once. Throws a <see cref="CliException"/> when Windows refuses.</summary>
    void Start(LaunchCommand command);
}

internal sealed class SystemAppLauncher : IAppLauncher
{
    private const string AppPaths = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\";

    public string? FindProgram(string program, string baseDirectory)
    {
        var name = Environment.ExpandEnvironmentVariables(program.Trim().Trim('"'));
        if (name.Length == 0)
            return null;

        // A path is taken as given; the current directory is never searched for a bare name.
        if (Path.IsPathRooted(name) || name.Contains('\\') || name.Contains('/'))
            return WithExtension(Path.GetFullPath(name, baseDirectory));

        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                if (WithExtension(Path.Combine(Environment.ExpandEnvironmentVariables(folder.Trim('"')), name)) is { } found)
                    return found;
            }
            catch (ArgumentException)
            {
                // A malformed PATH entry.
            }
        }

        return FromAppPaths(Path.HasExtension(name) ? name : name + ".exe");
    }

    public string? DefaultBrowser()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
        return key?.GetValue("ProgId") is string progId ? BrowserOfProgId(progId) : null;
    }

    /// <summary>The ProgIds browsers register for https links, e.g. MSEdgeHTM, ChromeHTML, FirefoxURL-308046B0AF4A39CB.</summary>
    public static string? BrowserOfProgId(string progId) =>
        progId.StartsWith("MSEdge", StringComparison.OrdinalIgnoreCase) ? "edge"
        : progId.StartsWith("ChromeHTML", StringComparison.OrdinalIgnoreCase) ? "chrome"
        : progId.StartsWith("FirefoxURL", StringComparison.OrdinalIgnoreCase) ? "firefox"
        : progId.StartsWith("Brave", StringComparison.OrdinalIgnoreCase) ? "brave"
        : progId.StartsWith("Opera", StringComparison.OrdinalIgnoreCase) ? "opera"
        : progId.StartsWith("Vivaldi", StringComparison.OrdinalIgnoreCase) ? "vivaldi"
        : null;

    public string? FindBrowser(string browser) =>
        TabApps.ProcessName(browser) is { } process ? FromAppPaths(process + ".exe") : null;

    public void Start(LaunchCommand command)
    {
        ProcessStartInfo start;
        if (command.ShellOpen)
        {
            start = new ProcessStartInfo(command.Executable) { UseShellExecute = true };
        }
        else if (LaunchCommand.IsBatch(command.Executable))
        {
            // cmd.exe runs it and reads the arguments again, as commands; the plan refused these already.
            if (LaunchCommand.UnsafeBatchArgument(command.Executable, command.Arguments) is { } unsafeArgument)
            {
                throw CliException.Conflict(
                    $"Did not start {command.Display}: it is a batch file, and cmd.exe would run part of the argument '{unsafeArgument}' as a command.",
                    "Leave & | < > ^ % ! \" and line breaks out of the arguments of a .cmd or .bat program, or run the program it starts directly.");
            }

            // Launcher scripts (code.cmd and friends) start the real program and exit; they get a console of their
            // own that nobody sees, instead of sharing (and printing into) vd's.
            start = new ProcessStartInfo(command.Executable, command.ArgumentText) { UseShellExecute = false, CreateNoWindow = true };
        }
        else
        {
            // As if started from Run (Win+R): a console program gets a console window of its own.
            start = new ProcessStartInfo(command.Executable, command.ArgumentText) { UseShellExecute = true };
        }

        try
        {
            using var process = Process.Start(start);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            throw CliException.Conflict($"Could not start {command.Display}: {ex.Message}", "Check the 'run:' path and that you may run it.");
        }
    }

    private static string? WithExtension(string path)
    {
        if (Path.HasExtension(path) && File.Exists(path))
            return path;

        var extensions = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return extensions.Select(e => path + e.ToLowerInvariant()).FirstOrDefault(File.Exists);
    }

    private static string? FromAppPaths(string executable)
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = hive.OpenSubKey(AppPaths + executable);
            if (key?.GetValue(null) is string path && File.Exists(Environment.ExpandEnvironmentVariables(path.Trim('"'))))
                return Environment.ExpandEnvironmentVariables(path.Trim('"'));
        }

        return null;
    }
}
