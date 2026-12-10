using System.ComponentModel;
using System.Text;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Layouts;
using Vd.Cli.Shell;
using Vd.Cli.Windows;

namespace Vd.Cli.Completion;

/// <summary>Not <see cref="GlobalSettings"/>: the words being completed are data, whatever flags they contain.</summary>
public sealed class CompleteSettings : CommandSettings
{
    [CommandArgument(0, "<LINE>")]
    [Description("The command line up to the cursor, starting with 'vd'")]
    public string Line { get; set; } = string.Empty;

    [CommandOption("--base64")]
    [Description("LINE is UTF-8 in base64, so no shell can mangle its quotes")]
    public bool Base64 { get; set; }
}

/// <summary>
/// Hidden: the shell completion scripts call it with the line being typed and print what it returns, one candidate
/// per line (value, a tab, a description). It never fails loudly: a broken line just completes to nothing.
/// </summary>
public sealed class CompleteCommand(IVirtualDesktopShell shell, ILayoutJournal journal, CliRuntime runtime) : Command<CompleteSettings>
{
    public override int Execute(CommandContext context, CompleteSettings settings, CancellationToken cancellationToken)
    {
        string line;
        try
        {
            line = settings.Base64 ? Encoding.UTF8.GetString(Convert.FromBase64String(settings.Line)) : settings.Line;
        }
        catch (FormatException)
        {
            return ExitCodes.Usage;
        }

        var writer = runtime.Out.Profile.Out.Writer;
        foreach (var candidate in CommandTree.Complete(CommandTree.Capture(), line, new LiveValues(shell, journal)))
            writer.WriteLine(candidate.Description is null ? candidate.Value : $"{candidate.Value}\t{OneLine(candidate.Description)}");
        writer.Flush();
        return ExitCodes.Success;
    }

    private static string OneLine(string text) => text.ReplaceLineEndings(" ").Replace('\t', ' ');

    /// <summary>Values read live. The shell is only asked when a desktop or 'proc:' is being completed.</summary>
    private sealed class LiveValues(IVirtualDesktopShell shell, ILayoutJournal journal) : IValueSource
    {
        public IEnumerable<Candidate> Desktops()
        {
            IReadOnlyList<DesktopInfo> desktops;
            try
            {
                desktops = shell.GetDesktops();
            }
            catch (CliException)
            {
                return [];
            }

            var named = desktops.Where(d => d.Name is not null).Select(d => new Candidate(d.Name!, $"desktop {d.Number}{(d.IsCurrent ? " (current)" : string.Empty)}"));
            var numbered = desktops.Select(d => new Candidate(d.Number.ToString(System.Globalization.CultureInfo.InvariantCulture), $"'{d.DisplayName}'{(d.IsCurrent ? " (current)" : string.Empty)}"));
            string[] keywords = ["current", "next", "prev", "first", "last"];
            return named.Concat(numbered).Concat(keywords.Select(k => new Candidate(k)));
        }

        public IEnumerable<Candidate> LayoutFiles(string current)
        {
            // The part the user typed up to the last separator is kept as typed; only the name after it completes.
            var cut = current.LastIndexOfAny(['\\', '/']) + 1;
            var prefix = current[..cut];
            var folder = prefix.Length == 0 ? "." : prefix;

            IEnumerable<string> directories, files;
            try
            {
                directories = Directory.EnumerateDirectories(folder).Select(Path.GetFileName).OfType<string>().ToList();
                files = Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>().Where(IsLayout).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return [];
            }

            return files.Order(StringComparer.OrdinalIgnoreCase).Select(f => new Candidate(prefix + f, "layout file"))
                .Concat(directories.Order(StringComparer.OrdinalIgnoreCase).Select(d => new Candidate(prefix + d + "\\", "folder")));
        }

        private static bool IsLayout(string name) =>
            name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

        public IEnumerable<Candidate> Windows(string current)
        {
            Candidate[] prefixes =
            [
                new("active", "the window in front"),
                new("proc:", "windows of a process"),
                new("title:", "title contains"),
                new("pid:", "windows of a process id"),
            ];
            if (!current.StartsWith("proc:", StringComparison.OrdinalIgnoreCase) || current.Contains('&'))
                return prefixes;

            try
            {
                return shell.GetWindows()
                    .GroupBy(w => w.ProcessName, StringComparer.OrdinalIgnoreCase)
                    .Select(g => new Candidate($"proc:{g.Key}", g.Count() == 1 ? WindowFormat.Truncate(g.First().Title, 50) : $"{g.Count()} windows"));
            }
            catch (CliException)
            {
                return prefixes;
            }
        }

        public IEnumerable<Candidate> JournalIds() =>
            journal.List().Select(r => new Candidate(r.Id, $"{Path.GetFileName(r.File)}{(r.Source is null ? string.Empty : $" ({r.Source})")}, {r.Time.ToLocalTime():yyyy-MM-dd HH:mm}"));
    }
}
