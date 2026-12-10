using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;

namespace Vd.Cli.Layouts;

public sealed class LayoutApplySettings : MutatingSettings
{
    [CommandArgument(0, "<FILE>")]
    [Description("Layout file (.vd.yaml, .yaml, or .json)")]
    public string File { get; set; } = string.Empty;

    [CommandOption("-y|--yes")]
    [Description("Apply without asking for confirmation")]
    public bool Yes { get; set; }
}

/// <summary>
/// Plans the layout, asks, then makes the changes: desktops, Terminal titles, tabs, windows. Every change is
/// journaled before it is made, so <c>layout rollback</c> can undo the run, even a partial one.
/// </summary>
public sealed class LayoutApplyCommand(LayoutPlanner planner, LayoutExecutor executor, CliRuntime runtime, ConfirmationGuard guard)
    : Command<LayoutApplySettings>
{
    public sealed record Result(
        string Action,
        bool DryRun,
        string File,
        string? Journal,
        IReadOnlyList<ChangeView> Changes,
        IReadOnlyList<NoteView> Notes,
        int InPlace,
        IReadOnlyList<FailedChangeView> Failed);

    public override int Execute(CommandContext context, LayoutApplySettings settings, CancellationToken cancellationToken)
    {
        var plan = planner.Plan(LayoutParser.Load(settings.File));
        var changes = LayoutFormat.Views(plan);
        var notes = plan.Notes.Select(NoteView.From).ToList();
        var file = Markup.Escape(Path.GetFileName(settings.File));

        if (settings.DryRun || changes.Count == 0)
        {
            runtime.Emit(new Result("layout.apply", settings.DryRun, settings.File, null, changes, notes, plan.InPlace, []), console =>
            {
                if (settings.DryRun && changes.Count > 0)
                    console.MarkupLine("[grey]dry run:[/] nothing was changed.");
                LayoutFormat.WritePlan(console, settings.File, changes, notes, plan.InPlace);
            });
            return ExitCodes.Success;
        }

        // The question needs the plan in front of it; with --yes the outcome lists the changes instead.
        var showPlan = !settings.Yes && !runtime.IsJson && !runtime.Quiet;
        if (showPlan)
            LayoutFormat.WritePlan(runtime.Out, settings.File, changes, notes, plan.InPlace);
        guard.Authorize(settings.Yes, changes.Count == 1 ? "Apply 1 change?" : $"Apply {changes.Count} changes?");

        var outcome = executor.Apply(plan);
        var failed = outcome.Failed.Select(f => new FailedChangeView(f.Change, f.Error.Message)).ToList();
        var result = new Result("layout.apply", false, settings.File, outcome.Journal.Id, outcome.Changes, notes, plan.InPlace, failed);

        var done = outcome.Changes.Count(c => c.Status == LayoutJournalStep.DoneStatus);
        var summary = $"Applied {done} of {changes.Count} changes from {file}. Undo with 'vd layout rollback' (journal {outcome.Journal.Id}).";
        var details = LayoutFormat.ChangeLines(outcome.Changes).Concat(showPlan ? [] : LayoutFormat.NoteLines(notes));

        if (failed.Count == 0)
        {
            runtime.Done(result, LayoutFormat.Block(summary, details));
            return ExitCodes.Success;
        }

        foreach (var (change, error) in outcome.Failed)
            runtime.Warn($"Change {change.Number} ({change.Text}) failed: {error.Message}");
        return runtime.DonePartially(result, LayoutFormat.Block(summary, details), CliException.Partial(
            outcome.Failed.Select(f => f.Error).ToList(),
            $"{failed.Count} of {changes.Count} changes failed; the others were made. Run 'vd layout rollback' to undo them."));
    }
}
