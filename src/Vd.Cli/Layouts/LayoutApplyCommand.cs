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

    [CommandOption("--no-launch")]
    [Description("Do not start the programs and pages of 'launch:' entries; they are listed as notes")]
    public bool NoLaunch { get; set; }

    [CommandOption("-y|--yes")]
    [Description("Apply without asking for confirmation")]
    public bool Yes { get; set; }

    [CommandOption("--expect <PLANID>")]
    [Description("Plan id from 'vd layout plan': refuse if the layout now plans anything else")]
    public string? Expect { get; set; }
}

/// <summary>
/// Plans the layout, asks, then makes the changes: desktops, Terminal titles, tabs, windows. Every change is
/// journaled before it is made, so <c>layout rollback</c> can undo the run, even a partial one.
/// </summary>
public sealed class LayoutApplyCommand(LayoutPlanner planner, LayoutExecutor executor, LayoutLock layoutLock, CliRuntime runtime, ConfirmationGuard guard)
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
        IReadOnlyList<FailedChangeView> Failed,
        string PlanId);

    public override int Execute(CommandContext context, LayoutApplySettings settings, CancellationToken cancellationToken)
    {
        // Held from planning to the last change, so a second apply or a rollback cannot plan against half of this one.
        using var held = settings.DryRun ? null : layoutLock.Acquire("vd layout apply");

        var plan = planner.Plan(LayoutParser.Load(settings.File), launch: !settings.NoLaunch);
        var changes = LayoutFormat.Views(plan);
        var notes = plan.Notes.Select(NoteView.From).ToList();
        var file = Markup.Escape(Path.GetFileName(settings.File));

        // Apply plans again against the state of now; --expect makes sure that is still the plan that was reviewed.
        if (settings.Expect is { } expected && !expected.Trim().Equals(plan.Id, StringComparison.OrdinalIgnoreCase))
        {
            throw CliException.Conflict(
                $"The layout now plans different changes (plan {plan.Id}) than the reviewed plan {expected.Trim()}, so nothing was applied.",
                $"Something changed since 'vd layout plan'. Run 'vd layout plan {settings.File}' again, check the changes, and apply with its new plan id.");
        }

        if (settings.DryRun || changes.Count == 0)
        {
            runtime.Emit(new Result("layout.apply", settings.DryRun, settings.File, null, changes, notes, plan.InPlace, [], plan.Id), console =>
            {
                if (settings.DryRun && changes.Count > 0)
                    console.MarkupLine("[grey]dry run:[/] nothing was changed.");
                LayoutFormat.WritePlan(console, settings.File, changes, notes, plan.InPlace, plan.Id);
            });
            return ExitCodes.Success;
        }

        // The question needs the plan in front of it; with --yes the outcome lists the changes instead.
        var showPlan = !settings.Yes && !runtime.IsJson && !runtime.Quiet;
        if (showPlan)
            LayoutFormat.WritePlan(runtime.Out, settings.File, changes, notes, plan.InPlace, plan.Id);
        var launches = plan.Changes.OfType<LaunchChange>().ToList();
        var starts = launches.Count switch
        {
            0 => string.Empty,
            1 => " 1 of them starts a program.",
            var n => $" {n} of them start programs.",
        };

        // A layout file can run programs: whoever did not see the plan (--yes, --quiet, JSON) still gets the exact
        // commands, before anything starts. --quiet does not hide them: they go to stderr regardless.
        if (launches.Count > 0 && !showPlan)
        {
            var commands = $"{Path.GetFileName(settings.File)} starts {string.Join("; ", launches.Select(l => l.Command.Display))}";
            if (runtime.IsJson)
                runtime.Warn(commands);
            else
                runtime.Err.MarkupLineInterpolated($"[yellow]warning:[/] {commands}");
        }

        guard.Authorize(settings.Yes, (changes.Count == 1 ? "Apply 1 change?" : $"Apply {changes.Count} changes?") + starts);

        var outcome = executor.Apply(plan);
        var failed = outcome.Failed.Select(f => new FailedChangeView(f.Change, f.Error.Message)).ToList();
        var result = new Result("layout.apply", false, settings.File, outcome.Journal.Id, outcome.Changes, notes, plan.InPlace, failed, plan.Id);

        var done = outcome.Changes.Count(c => c.Status == LayoutJournalStep.DoneStatus);
        var summary = $"Applied {done} of {changes.Count} changes from {file}. Undo with 'vd layout rollback' (journal {outcome.Journal.Id}).";
        var details = LayoutFormat.ChangeLines(outcome.Changes).Concat(showPlan ? [] : LayoutFormat.NoteLines(notes));

        if (failed.Count == 0)
        {
            runtime.Done(result, LayoutFormat.Block(summary, details));
            return ExitCodes.Success;
        }

        // A single failure is the error itself; repeating it as a warning would only say it twice.
        if (failed.Count > 1)
        {
            foreach (var (change, error) in outcome.Failed)
                runtime.Warn($"Change {change.Number} ({change.Text}) failed: {error.Message}");
        }

        return runtime.DonePartially(result, LayoutFormat.Block(summary, details), CliException.Partial(
            outcome.Failed.Select(f => f.Error).ToList(),
            $"{failed.Count} of {changes.Count} changes failed; the others were made. Run 'vd layout rollback {outcome.Journal.Id}' to undo them."));
    }
}
