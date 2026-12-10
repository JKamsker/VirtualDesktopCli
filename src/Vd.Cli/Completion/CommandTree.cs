using System.Collections;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Spectre.Console.Cli;
using Spectre.Console.Cli.Help;
using Spectre.Console.Rendering;
using Vd.Cli.Common;

namespace Vd.Cli.Completion;

/// <summary>One completion: the text to insert, and a short description for the menu.</summary>
public sealed record Candidate(string Value, string? Description = null);

/// <summary>
/// The command tree as Spectre itself builds it from <see cref="Program.Configure"/>: commands, aliases, options and
/// arguments, so completion can never drift from what vd actually parses. No COM: only the values of a few
/// arguments (desktops, process names, journal ids) come from <see cref="IValueSource"/>.
/// </summary>
public static class CommandTree
{
    /// <summary>Spectre's model, captured by a help provider while a second, silent app shows its root help.</summary>
    public static ICommandModel Capture()
    {
        var capture = new ModelCapture();
        var runtime = new CliRuntime(new SilentConsoles());
        var app = new CommandApp(new TypeRegistrar(new ServiceCollection()));
        app.Configure(config =>
        {
            Program.Configure(config, runtime);
            config.SetHelpProvider(capture);
            config.Settings.Console = SilentConsoles.Silent();
        });
        app.Run(["--help"]);
        return capture.Model ?? throw new InvalidOperationException("Spectre did not hand out its command model.");
    }

    /// <summary>The candidates for the last word of <paramref name="line"/> (everything up to the cursor, starting with 'vd').</summary>
    public static IReadOnlyList<Candidate> Complete(ICommandModel model, string line, IValueSource values)
    {
        var words = Split(line, out var current);
        if (words.Count > 0 && words[0] is "&" or ".")
            words.RemoveAt(0);
        if (words.Count > 0)
            words.RemoveAt(0); // vd itself

        ICommandContainer container = model;
        ICommandInfo? command = null;
        var positional = 0;
        var given = new List<string>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        ICommandOption? awaiting = null;

        foreach (var word in words)
        {
            if (awaiting is not null)
            {
                awaiting = null;
                continue;
            }

            var target = command ?? container.DefaultCommand;
            if (word.StartsWith('-') && word.Length > 1)
            {
                if (Option(target, word) is { } option)
                {
                    used.UnionWith(Names(option));

                    // '--output=json' carries its value; only '--output json' takes the next word.
                    if (!option.IsFlag && option.ValueName is not null && !word.Contains('='))
                        awaiting = option;
                }

                continue;
            }

            if (command is null && Child(container, word) is { } child)
            {
                if (child.IsBranch)
                    container = child;
                else
                    command = child;
                continue;
            }

            // A word that is no command of the branch is the default command's argument ('vd window proc:code').
            command ??= container.DefaultCommand;
            positional++;
            given.Add(word);
        }

        IEnumerable<Candidate> candidates;
        if (awaiting is not null)
        {
            candidates = Values(awaiting.ValueName!, current, values);
        }
        else if (current.StartsWith('-'))
        {
            candidates = Options(command ?? container.DefaultCommand, container is ICommandModel && command is null, used);
        }
        else if (command is null)
        {
            candidates = Commands(container, current);
        }
        else
        {
            var arguments = command.Parameters.OfType<ICommandArgument>().Where(a => !a.IsHidden).OrderBy(a => a.Position).ToList();
            var argument = arguments.FirstOrDefault(a => a.Position == positional)
                ?? (arguments.LastOrDefault() is { } last && IsVector(last) && positional > last.Position ? last : null);
            candidates = argument is null ? [] : Values(argument.Value, current, values);

            // A list argument takes each value once: 'vd setup edge <TAB>' offers the other browsers.
            if (argument is not null && IsVector(argument))
                candidates = candidates.Where(c => !given.Contains(c.Value, StringComparer.OrdinalIgnoreCase));
        }

        return candidates
            .Where(c => c.Value.StartsWith(current, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(c => c.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Words before the cursor, and the word being typed ("" after a space). Quotes group words; ' and " count alike,
    /// since the PowerShell script turns " into ' (Windows PowerShell drops embedded double quotes).
    /// </summary>
    public static List<string> Split(string line, out string current)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        char? quote = null;
        var started = false;
        foreach (var c in line)
        {
            if (quote is not null)
            {
                if (c == quote)
                    quote = null;
                else
                    word.Append(c);
                continue;
            }

            if (c is '\'' or '"')
            {
                quote = c;
                started = true;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (started)
                    words.Add(word.ToString());
                word.Clear();
                started = false;
            }
            else
            {
                word.Append(c);
                started = true;
            }
        }

        current = started ? word.ToString() : string.Empty;
        return words;
    }

    private static IEnumerable<Candidate> Commands(ICommandContainer container, string current)
    {
        var visible = container.Commands.Where(c => !c.IsHidden && !c.IsDefaultCommand).ToList();
        var byName = visible.Select(c => new Candidate(c.Name, Describe(c.Description))).ToList();

        // Aliases only when no full name fits: 'vd d<TAB>' offers desktop, 'vd desktop g<TAB>' still finds 'go'.
        if (byName.Any(c => c.Value.StartsWith(current, StringComparison.OrdinalIgnoreCase)))
            return byName;
        return visible.SelectMany(c => Aliases(c).Select(a => new Candidate(a, $"{c.Name}: {Describe(c.Description)}")));
    }

    private static IEnumerable<Candidate> Options(ICommandInfo? command, bool root, HashSet<string> used)
    {
        var options = command?.Parameters.OfType<ICommandOption>().Where(o => !o.IsHidden).ToList() ?? [];
        foreach (var option in options.Where(o => !Names(o).Overlaps(used)))
        {
            foreach (var name in option.LongNames)
                yield return new Candidate($"--{name}", Describe(option.Description));
        }

        yield return new Candidate("--help", "Show help");
        if (root)
            yield return new Candidate("--version", "Show the version");
    }

    private static IEnumerable<Candidate> Values(string valueName, string current, IValueSource values) => valueName.ToUpperInvariant() switch
    {
        "DESKTOP" or "FALLBACK" => values.Desktops(),
        "FILE" => values.LayoutFiles(current),
        "WINDOW" => values.Windows(current),
        "TAB" => TabPrefixes,
        "APP" => Tabs.TabApps.All.Select(a => new Candidate(a.Key, a.DisplayName)),
        "BROWSER" => Tabs.Setup.BrowserSetup.Targets.Select(t => new Candidate(t.Browser, Tabs.TabApps.DisplayName(t.Browser))),
        "MODE" => [new("human"), new("json")],
        "KEY" => Enum.GetNames<Tabs.TabGrouping>().Select(n => new Candidate(n.ToLowerInvariant())),
        "POSITION" => [new("first"), new("last"), .. values.Desktops().Where(d => char.IsDigit(d.Value[0]))],
        "ID" => values.JournalIds(),
        "SHELL" => [new("powershell", "PowerShell 5.1 and 7")],
        _ => [],
    };

    private static readonly Candidate[] TabPrefixes =
    [
        new("active", "the active tab of the window in front"),
        new("domain:", "tabs of a domain"),
        new("url:", "URL contains"),
        new("url=", "exactly this URL"),
        new("title:", "title contains"),
        new("group:", "a browser tab group"),
        new("window:", "every tab of a window"),
    ];

    private static ICommandInfo? Child(ICommandContainer container, string word) =>
        container.Commands.FirstOrDefault(c => c.Name.Equals(word, StringComparison.OrdinalIgnoreCase))
        ?? container.Commands.FirstOrDefault(c => Aliases(c).Contains(word, StringComparer.OrdinalIgnoreCase));

    private static ICommandOption? Option(ICommandInfo? command, string word)
    {
        var name = word.Split('=', 2)[0];
        return command?.Parameters.OfType<ICommandOption>().FirstOrDefault(o => Names(o).Contains(name));
    }

    private static HashSet<string> Names(ICommandOption option) =>
        option.LongNames.Select(n => $"--{n}").Concat(option.ShortNames.Select(n => $"-{n}")).ToHashSet(StringComparer.Ordinal);

    /// <summary>A list argument ('vd setup edge firefox') takes every further word.</summary>
    private static bool IsVector(ICommandArgument argument) =>
        argument is ICommandParameterInfo { ParameterType.IsArray: true };

    /// <summary>
    /// Spectre's public help model has no aliases; its command object does. Read it defensively, so a Spectre update
    /// that renames it only loses alias completion (and the tests say so).
    /// </summary>
    public static IReadOnlyList<string> Aliases(ICommandInfo command) =>
        command.GetType().GetProperty("Aliases")?.GetValue(command) is IEnumerable aliases ? aliases.OfType<string>().Order().ToList() : [];

    private static string? Describe(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : Markup.Remove(description);

    private sealed class ModelCapture : IHelpProvider
    {
        public ICommandModel? Model { get; private set; }

        public IEnumerable<IRenderable> Write(ICommandModel model, ICommandInfo? command)
        {
            Model = model;
            return [];
        }
    }

    private sealed class SilentConsoles : IConsoleFactory
    {
        public IAnsiConsole Create(bool stderr, bool noColor) => Silent();

        public static IAnsiConsole Silent() => AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(TextWriter.Null) });
    }
}

/// <summary>Live values for arguments: what is cheap to read without the browsers.</summary>
public interface IValueSource
{
    /// <summary>Desktop names and numbers (reads the shell; nothing when it is unavailable).</summary>
    IEnumerable<Candidate> Desktops();

    /// <summary>Layout files and folders where <paramref name="current"/> points.</summary>
    IEnumerable<Candidate> LayoutFiles(string current);

    /// <summary>Selector prefixes, and process names after 'proc:'.</summary>
    IEnumerable<Candidate> Windows(string current);

    IEnumerable<Candidate> JournalIds();
}
