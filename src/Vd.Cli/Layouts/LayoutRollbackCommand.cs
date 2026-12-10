using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;

namespace Vd.Cli.Layouts;

public sealed class LayoutRollbackSettings : MutatingSettings
{
    [CommandArgument(0, "[ID]")]
    [Description("Journal id from 'vd layout history'. Default: the latest apply that was not completely rolled back")]
    public string? Id { get; set; }

    [CommandOption("-y|--yes")]
    [Description("Roll back without asking for confirmation")]
    public bool Yes { get; set; }

    [CommandOption("--force")]
    [Description("Also move back windows and tabs that were moved again after the apply")]
    public bool Force { get; set; }
}

/// <summary>Undoes one <c>layout apply</c> from its journal, newest change first.</summary>
public sealed class LayoutRollbackCommand(
    ILayoutJournal journal,
    LayoutUndo undo,
    LayoutLock layoutLock,
    SystemBoot boot,
    CliRuntime runtime,
    ConfirmationGuard guard)
    : Command<LayoutRollbackSettings>
{
    /// <param name="Blocked">Steps that cannot be undone right now; rolling back this journal again tries them again.</param>
    public sealed record Result(
        string Action,
        bool DryRun,
        string Journal,
        string File,
        IReadOnlyList<UndoView> Undone,
        IReadOnlyList<UndoView> Skipped,
        IReadOnlyList<UndoView> Blocked,
        IReadOnlyList<UndoView> Failed);

    public override int Execute(CommandContext context, LayoutRollbackSettings settings, CancellationToken cancellationToken)
    {
        using var held = settings.DryRun ? null : layoutLock.Acquire("vd layout rollback");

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
            // A journal that is only partly rolled back stays first in line, so a plain rollback never skips ahead
            // to an older, unrelated apply.
            record = records.FirstOrDefault(r => r.RolledBackAt is null)
                ?? throw CliException.NotFound("There is no layout change to roll back.", "Run 'vd layout history' to see past applies; pass an ID to roll one back again.");
        }

        if (boot.IsBeforeBoot(record.Time))
        {
            runtime.Warn($"Journal {record.Id} was recorded before Windows last restarted. Window handles and tab ids may belong to other "
                + "windows and tabs now, so vd only undoes what it can still identify.");
        }

        var label = $"{record.Id} ({Markup.Escape(Path.GetFileName(record.File))})";
        if (settings.DryRun)
        {
            var preview = undo.Run(record, dryRun: true, settings.Force);
            runtime.Done(ToResult(record, preview, dryRun: true),
                LayoutFormat.Block($"[grey]dry run:[/] would undo {preview.Count(v => v.Outcome == LayoutUndo.WouldUndo)} changes of {label}", Lines(preview)));
            return ExitCodes.Success;
        }

        // The question needs the undo steps in front of it; with --yes the outcome lists them instead.
        if (!settings.Yes && !runtime.IsJson && !runtime.Quiet)
        {
            var preview = undo.Run(record, dryRun: true, settings.Force);
            runtime.Out.MarkupLine($"[bold]Rollback of {label}[/]");
            foreach (var line in Lines(preview))
                runtime.Out.MarkupLine(line);
        }

        guard.Authorize(settings.Yes, $"Undo the changes of {Markup.Escape(record.Id)}? {record.Steps.Count} change(s) are recorded.");

        var views = undo.Run(record, dryRun: false, settings.Force);
        var failed = views.Where(v => v.Outcome == LayoutUndo.Failed).ToList();
        var blocked = views.Where(v => v.Outcome == LayoutUndo.Blocked).ToList();
        record.RollbackFailed = failed.Count;
        record.RollbackBlocked = blocked.Count;
        if (failed.Count == 0 && blocked.Count == 0)
            record.RolledBackAt = DateTimeOffset.Now;
        journal.Save(record);

        var result = ToResult(record, views, dryRun: false);
        var summary = $"Rolled back {result.Undone.Count} changes of {label}"
            + (result.Skipped.Count > 0 ? $"; {result.Skipped.Count} skipped" : string.Empty)
            + (blocked.Count > 0 ? $"; {blocked.Count} not yet" : string.Empty);

        if (blocked.Count > 0)
        {
            runtime.Warn($"{(blocked.Count == 1 ? "1 change" : $"{blocked.Count} changes")} of {record.Id} cannot be undone yet (see the reasons). "
                + $"Once that is sorted out, run 'vd layout rollback {record.Id}'; until then 'vd layout rollback' picks this journal again.");
        }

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
        views.Where(v => v.Outcome == LayoutUndo.Blocked).ToList(),
        views.Where(v => v.Outcome == LayoutUndo.Failed).ToList());

    private static IEnumerable<string> Lines(IReadOnlyList<UndoView> views) => views.Select(v =>
    {
        var mark = v.Outcome switch
        {
            LayoutUndo.Failed => "[red]failed[/]",
            LayoutUndo.Skipped => "[yellow]skipped[/]",
            LayoutUndo.Blocked => "[yellow]not yet[/]",
            LayoutUndo.InPlace => "[grey]nothing to undo[/]",
            _ => string.Empty,
        };
        var reason = v.Reason is null ? string.Empty : $" [grey]({Markup.Escape(v.Reason)})[/]";
        return $"  {v.Step}. {Markup.Escape(v.Text)}{(mark.Length > 0 ? " " + mark : string.Empty)}{reason}";
    });
}
