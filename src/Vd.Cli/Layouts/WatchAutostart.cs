using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Vd.Cli.Common;

namespace Vd.Cli.Layouts;

/// <summary>
/// The sign-in autostart of <c>layout watch --install</c>: a small <c>vd-layout-watch.cmd</c> in the user's Startup
/// folder. It is plain text, shows up in Task Manager's Startup apps, and deleting it is all an uninstall does.
/// Tests use a fake that keeps the file in memory.
/// </summary>
public interface IWatchAutostart
{
    /// <summary>Where the entry lives (the Startup folder's <c>vd-layout-watch.cmd</c>).</summary>
    string EntryPath { get; }

    /// <summary>The entry's text, or null when there is none.</summary>
    string? Read();

    void Write(string content);

    /// <summary>Deletes the entry; false when there was none.</summary>
    bool Remove();

    /// <summary>The command that runs this vd: its exe, or dotnet.exe and vd.dll when started that way.</summary>
    IReadOnlyList<string> Self { get; }

    /// <summary>Starts this vd with <paramref name="arguments"/> in the background, without a console window.</summary>
    IBackgroundProcess StartHidden(IReadOnlyList<string> arguments);
}

/// <summary>A vd started by <see cref="IWatchAutostart.StartHidden"/>: whether it ended already, and how.</summary>
public interface IBackgroundProcess : IDisposable
{
    bool HasExited { get; }

    /// <summary>Only meaningful once <see cref="HasExited"/>.</summary>
    int ExitCode { get; }
}

/// <summary>The text of the Startup entry, and the command line it holds.</summary>
public static class WatchAutostartEntry
{
    public const string FileName = "vd-layout-watch.cmd";

    private const string Marker = "rem vd layout watch";

    /// <summary>
    /// cmd.exe reads the file line by line: <c>%</c> has to be doubled, and anything with a character cmd treats
    /// specially is quoted, so a folder like "R&amp;D" stays one argument.
    /// </summary>
    public static string Build(IReadOnlyList<string> command) =>
        "@echo off\r\n"
        + $"{Marker}: written by 'vd layout watch --install'; remove it with 'vd layout watch --uninstall'.\r\n"
        + "rem It starts a hidden 'vd layout watch' at sign-in, which places new windows by the layout file below.\r\n"
        + string.Join(" ", command.Select(CmdQuote)).Replace("%", "%%", StringComparison.Ordinal) + "\r\n";

    /// <summary>The command line of an entry vd wrote, or null for anything else.</summary>
    public static string? CommandOf(string content)
    {
        var lines = content.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!lines.Any(l => l.StartsWith(Marker, StringComparison.OrdinalIgnoreCase)))
            return null;
        return lines.LastOrDefault(l => !l.StartsWith('@') && !l.StartsWith("rem", StringComparison.OrdinalIgnoreCase))?.Replace("%%", "%", StringComparison.Ordinal);
    }

    private static string CmdQuote(string argument)
    {
        var quoted = CommandLine.Quote(argument);
        return quoted.StartsWith('"') || argument.IndexOfAny(['&', '|', '<', '>', '^', '(', ')', ',', ';', '=', '!']) < 0
            ? quoted
            : $"\"{argument}\"";
    }
}

internal sealed partial class SystemWatchAutostart : IWatchAutostart
{
    public string EntryPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), WatchAutostartEntry.FileName);

    public IReadOnlyList<string> Self
    {
        get
        {
            var process = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "vd.exe");

            // 'dotnet vd.dll' (a development build): the entry has to name the dll too. A tool install runs its own
            // vd.exe shim, whose path stays the same across 'dotnet tool update'.
            return Path.GetFileNameWithoutExtension(process).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                ? [process, Path.Combine(AppContext.BaseDirectory, "vd.dll")]
                : [process];
        }
    }

    public string? Read()
    {
        try
        {
            return File.Exists(EntryPath) ? File.ReadAllText(EntryPath, Encoding()) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw CliException.Conflict($"Cannot read {EntryPath}: {ex.Message}");
        }
    }

    public void Write(string content)
    {
        byte[] bytes;
        try
        {
            bytes = Encoding().GetBytes(content);
        }
        catch (EncoderFallbackException)
        {
            throw CliException.Conflict(
                $"The autostart command has characters that the console code page {GetOEMCP()} cannot hold, so cmd.exe could not run it.",
                "Keep the layout file (and vd) in a folder whose path has only plain letters.");
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(EntryPath)!);
            File.WriteAllBytes(EntryPath, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw CliException.Conflict($"Cannot write {EntryPath}: {ex.Message}", "Check that your Startup folder is writable.");
        }
    }

    public bool Remove()
    {
        try
        {
            if (!File.Exists(EntryPath))
                return false;
            File.Delete(EntryPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw CliException.Conflict($"Cannot delete {EntryPath}: {ex.Message}", "Delete it by hand: run 'shell:startup' in Win+R.");
        }
    }

    public IBackgroundProcess StartHidden(IReadOnlyList<string> arguments)
    {
        var self = Self;
        var start = new ProcessStartInfo(self[0])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        foreach (var argument in self.Skip(1).Concat(arguments))
            start.ArgumentList.Add(argument);

        try
        {
            return new Started(Process.Start(start) ?? throw new InvalidOperationException("No process was started."));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw CliException.Conflict($"Could not start vd in the background: {ex.Message}");
        }
    }

    private sealed class Started(Process process) : IBackgroundProcess
    {
        public bool HasExited => process.HasExited;

        public int ExitCode => process.ExitCode;

        public void Dispose() => process.Dispose();
    }

    /// <summary>cmd.exe reads batch files in the console's (OEM) code page, not UTF-8.</summary>
    private static Encoding Encoding()
    {
        System.Text.Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return System.Text.Encoding.GetEncoding((int)GetOEMCP(), EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint GetOEMCP();
}
