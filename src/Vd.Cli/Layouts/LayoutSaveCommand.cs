using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;

namespace Vd.Cli.Layouts;

public sealed class LayoutSaveSettings : GlobalSettings
{
    [CommandArgument(0, "<FILE>")]
    [Description("File to write: YAML, or JSON when it ends in .json")]
    public string File { get; set; } = string.Empty;

    [CommandOption("--force")]
    [Description("Overwrite the file if it exists")]
    public bool Force { get; set; }
}

/// <summary>Writes the current desktops, windows and tabs as a layout file that 'layout apply' can restore.</summary>
public sealed class LayoutSaveCommand(IVirtualDesktopShell shell, TabCatalog catalog, LayoutPlanner planner, CliRuntime runtime)
    : Command<LayoutSaveSettings>
{
    /// <param name="Unsaved">Windows and tabs left out because they have no stable identity.</param>
    public sealed record Result(string Action, string File, int Desktops, int Windows, int Tabs, IReadOnlyList<NoteView> Notes, int Unsaved);

    public override int Execute(CommandContext context, LayoutSaveSettings settings, CancellationToken cancellationToken)
    {
        var path = settings.File;
        if (File.Exists(path) && !settings.Force)
            throw CliException.Conflict($"{path} exists already.", "Pass --force to overwrite it, or choose another file name.");

        var export = LayoutExporter.Build(shell, catalog.Load());
        var text = LayoutExporter.Serialize(export, LayoutParser.IsJson(path), DateTimeOffset.Now);

        // Checked before anything is written: a file vd cannot read back is worse than none, and must not
        // replace a good one. Planning it right now has to come out empty, too.
        LayoutPlan check;
        try
        {
            check = planner.Plan(LayoutParser.Parse(text, path, LayoutParser.IsJson(path)));
        }
        catch (CliException ex) when (ex.Kind is "usage" or "not_found")
        {
            throw new CliException("internal", ExitCodes.Error,
                $"vd built a layout it cannot read back, so it did not write {path}: {ex.Message}",
                "This is a bug in vd; please report it, with the names of your desktops.");
        }

        try
        {
            if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } folder)
                Directory.CreateDirectory(folder);
            File.WriteAllText(path, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw CliException.Conflict($"Cannot write {path}: {ex.Message}", "Choose a folder you can write to.");
        }

        if (check.Changes.Count > 0)
        {
            runtime.Warn($"Applying {path} right now would still make {check.Changes.Count} change(s), e.g. "
                + $"{LayoutFormat.View(1, check.Changes[0]).Text}. Run 'vd layout plan {path}' to see them.");
        }

        var notes = export.Notes.Select(NoteView.From).ToList();
        var result = new Result("layout.save", Path.GetFullPath(path), export.Desktops.Count, export.Windows, export.Tabs, notes, export.Unsaved.Count);
        runtime.Done(result, LayoutFormat.Block(
            $"Saved {export.Desktops.Count} desktops, {export.Windows} window rules and {export.Tabs} tab rules to {Markup.Escape(path)}",
            LayoutFormat.NoteLines(notes)));
        return ExitCodes.Success;
    }
}
