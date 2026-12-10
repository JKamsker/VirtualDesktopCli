using System.Globalization;
using System.Text;
using Vd.Cli.Common;

namespace Vd.Cli.Layouts;

/// <summary>
/// The log of <c>layout watch</c>: one file per day, <c>watch-yyyyMMdd.log</c> in %LOCALAPPDATA%\vd\logs, one line per
/// event. The hidden watch of the sign-in autostart has no console, so this is the only place its moves and failures
/// show up. Only the newest <see cref="Keep"/> files are kept, and a file that grows past <see cref="MaxBytes"/> is
/// moved aside (<c>watch-yyyyMMdd.1.log</c>, replacing an older one). Writing never fails the watch.
/// </summary>
/// <param name="directory">The logs folder (<see cref="DiagnosticLog.Directory"/>; tests use a temp folder).</param>
public sealed class WatchLog(string directory, IClock clock)
{
    public const int Keep = 7;
    public const long MaxBytes = 1024 * 1024;

    private const string Pattern = "watch-*.log";

    private string? _pruned;

    public string Directory { get; } = directory;

    /// <summary>Today's file, where the next line goes.</summary>
    public string CurrentPath => Path.Combine(Directory, $"watch-{clock.Now.ToLocalTime().ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");

    /// <summary>The file written last, or null when no watch has written one.</summary>
    public string? Latest()
    {
        try
        {
            return System.IO.Directory.Exists(Directory)
                ? new DirectoryInfo(Directory).EnumerateFiles(Pattern).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Write(WatchEvent e) => Write(e.Event, e.Text);

    public void Write(string kind, string text)
    {
        var line = $"{clock.Now.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} {kind,-11} {text.ReplaceLineEndings(" ")}{Environment.NewLine}";
        var path = CurrentPath;
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                File.Move(path, Path.ChangeExtension(path, ".1.log"), overwrite: true);

            File.AppendAllText(path, line, Encoding.UTF8);
            if (_pruned != path)
            {
                // A new day's file: the oldest beyond Keep go.
                _pruned = path;
                Prune();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void Prune()
    {
        foreach (var file in new DirectoryInfo(Directory).EnumerateFiles(Pattern).OrderByDescending(f => f.LastWriteTimeUtc).Skip(Keep).ToList())
        {
            try
            {
                file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
