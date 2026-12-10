using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;

namespace Vd.Cli.Layouts;

public sealed class LayoutRollbackSettings : MutatingSettings
{
    [CommandArgument(0, "[ID]")]
    [Description("Journal id from 'vd layout history'. Default: the latest apply that was not rolled back")]
    public string? Id { get; set; }

    [CommandOption("-y|--yes")]
    [Description("Roll back without asking for confirmation")]
    public bool Yes { get; set; }
}

/// <summary>Undoes one <c>layout apply</c> from its journal, newest change first.</summary>
public sealed class LayoutRollbackCommand(ILayoutJournal journal, LayoutUndo undo, CliRuntime runtime, ConfirmationGuard guard)
    : Command<LayoutRollbackSettings>
{
    public sealed record Result(
        string Action,
        bool DryRun,
        string Journal,
        string File,
        IReadOnlyList<UndoView> Undone,
        IReadOnlyList<UndoView> Skipped,
        IReadOnlyList<UndoView> Failed);

    public override int Execute(CommandContext context, LayoutRollbackSettings settings, CancellationToken cancellationToken)
    {
        var records = journal.List();
        LayoutJournalRecord record;
        if (settings.Id is { } id)
        {
            record = records.FirstOrDefault(r => r.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw CliException.NotFound($"No layout journal has id '{id}'.", "Run 'vd layout history' to see them.");
            if (record.RolledBackAt is { } at)
                runtime.Warn($"Journal {record.Id} was rolled back at {at.ToLocalTime():yyyy-MM-dd HH:mm}; undoing whatever is left of it.");
        }
        else
        {
            record = records.FirstOrDefault(r => r.RolledBackAt is null)
                ?? throw CliException.NotFound("There is no layout change to roll back.", "Run 'vd layout history' to see past applies; pass an ID to roll one back again.");
        }

        var label = $"{record.Id} ({Markup.Escape(Path.GetFileName(record.File))})";
        if (settings.DryRun)
        {
            var preview = undo.Run(record, dryRun: true);
            runtime.Done(ToResult(record, preview, dryRun: true),
                LayoutFormat.Block($"[grey]dry run:[/] would undo {preview.Count(v => v.Outcome == LayoutUndo.WouldUndo)} changes of {label}", Lines(preview)));
            return ExitCodes.Success;
        }

        guard.Authorize(settings.Yes, $"Undo the changes of {Markup.Escape(record.Id)}? {record.Steps.Count} change(s) are recorded.");

        var views = undo.Run(record, dryRun: false);
        var failed = views.Where(v => v.Outcome == LayoutUndo.Failed).ToList();
        record.RollbackFailed = failed.Count;
        if (failed.Count == 0)
            record.RolledBackAt = DateTimeOffset.Now;
        journal.Save(record);

        var result = ToResult(record, views, dryRun: false);
        var summary = $"Rolled back {result.Undone.Count} changes of {label}" + (result.Skipped.Count > 0 ? $"; {result.Skipped.Count} skipped" : string.Empty);
        if (failed.Count == 0)
        {
            runtime.Done(result, LayoutFormat.Block(summary, Lines(views)));
            return ExitCodes.Success;
        }

        foreach (var view in failed)
            runtime.Warn($"Could not {view.Text}: {view.Reason}");
        return runtime.DonePartially(result, LayoutFormat.Block(summary, Lines(views)), CliException.Conflict(
            $"{failed.Count} of {views.Count} undo steps failed.",
            $"Fix what blocks them, then run 'vd layout rollback {record.Id}' again; undone steps are not repeated."));
    }

    private static Result ToResult(LayoutJournalRecord record, IReadOnlyList<UndoView> views, bool dryRun) => new(
        "layout.rollback",
        dryRun,
        record.Id,
        record.File,
        views.Where(v => v.Outcome is LayoutUndo.Undone or LayoutUndo.WouldUndo).ToList(),
        views.Where(v => v.Outcome is LayoutUndo.Skipped or LayoutUndo.InPlace).ToList(),
        views.Where(v => v.Outcome == LayoutUndo.Failed).ToList());

    private static IEnumerable<string> Lines(IReadOnlyList<UndoView> views) => views.Select(v =>
    {
        var mark = v.Outcome switch
        {
            LayoutUndo.Failed => "[red]failed[/]",
            LayoutUndo.Skipped => "[yellow]skipped[/]",
            LayoutUndo.InPlace => "[grey]nothing to undo[/]",
            _ => string.Empty,
        };
        var reason = v.Reason is null ? string.Empty : $" [grey]({Markup.Escape(v.Reason)})[/]";
        return $"  {v.Step}. {Markup.Escape(v.Text)}{(mark.Length > 0 ? " " + mark : string.Empty)}{reason}";
    });
}
