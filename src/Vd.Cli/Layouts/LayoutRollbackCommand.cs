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

    [CommandOption("--abandon")]
    [Description("Give up the steps not undone yet, without changing anything, so a plain rollback stops picking this journal")]
    public bool Abandon { get; set; }

    /// <summary>--abandon only marks the journal.</summary>
    public override bool ChangesShell => !DryRun && !Abandon;

    public override ValidationResult Validate() =>
        Abandon && Force
            ? ValidationResult.Error("--abandon and --force cannot be combined: --abandon undoes nothing.")
            : ValidationResult.Success();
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

    /// <param name="Abandoned">The steps given up: not undone, and no later rollback tries them.</param>
    public sealed record AbandonResult(string Action, bool DryRun, string Journal, string File, IReadOnlyList<UndoView> Abandoned);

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
            else if (record.AbandonedAt is { } gaveUp)
                runtime.Warn($"Journal {record.Id} was abandoned at {gaveUp.ToLocalTime():yyyy-MM-dd HH:mm}; only steps undone neither before nor abandoned are tried.");
        }
        else
        {
            // A journal that is only partly rolled back stays first in line, so a plain rollback never skips ahead
            // to an older, unrelated apply, until it is finished or abandoned.
            record = records.FirstOrDefault(r => r.Open)
                ?? throw CliException.NotFound("There is no layout change to roll back.", "Run 'vd layout history' to see past applies; pass an ID to roll one back again.");
        }

        if (settings.Abandon)
            return Abandon(record, settings.DryRun);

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

        var views = undo.Run(record, dryRun: false, settings.Force, journal.Save);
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

    /// <summary>
    /// Gives up the steps no rollback undid, e.g. a desktop the user keeps working on or tabs of a browser that is
    /// gone for good. Changes nothing on the desktops; the journal just stops being first in line.
    /// </summary>
    private int Abandon(LayoutJournalRecord record, bool dryRun)
    {
        // Every unsettled step is given up, but only the ones the apply made (or may have made, if it was interrupted)
        // are reported: a change that failed during the apply left nothing behind to abandon.
        var left = record.Steps
            .Select((step, index) => (Step: step, Number: index + 1))
            .Where(s => s.Step.Rollback is null && s.Step.Status != LayoutJournalStep.FailedStatus)
            .Reverse()
            .Select(s => new UndoView(s.Number, s.Step.Kind, s.Step.Text, LayoutJournalStep.AbandonedRollback, null))
            .ToList();
        var label = $"{record.Id} ({Markup.Escape(Path.GetFileName(record.File))})";
        var lines = left.Select(v => $"  {v.Step}. {Markup.Escape(v.Text)}");

        if (dryRun)
        {
            runtime.Done(new AbandonResult("layout.rollback.abandon", true, record.Id, record.File, left),
                LayoutFormat.Block($"[grey]dry run:[/] would abandon {left.Count} change(s) of {label}", lines));
            return ExitCodes.Success;
        }

        foreach (var step in record.Steps.Where(s => s.Rollback is null))
            step.Rollback = LayoutJournalStep.AbandonedRollback;
        record.AbandonedAt ??= DateTimeOffset.Now;
        journal.Save(record);

        runtime.Done(new AbandonResult("layout.rollback.abandon", false, record.Id, record.File, left),
            LayoutFormat.Block($"Abandoned {left.Count} change(s) of {label}; nothing on your desktops changed, and 'vd layout rollback' no longer picks it", lines));
        return ExitCodes.Success;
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
