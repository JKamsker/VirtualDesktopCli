using System.ComponentModel;
using Spectre.Console.Cli;
using Vd.Cli.Common;

namespace Vd.Cli.Layouts;

public sealed class LayoutPlanSettings : GlobalSettings
{
    [CommandArgument(0, "<FILE>")]
    [Description("Layout file (.vd.yaml, .yaml, or .json)")]
    public string File { get; set; } = string.Empty;

    [CommandOption("--no-launch")]
    [Description("Plan as 'apply --no-launch' would: 'launch:' entries become notes instead of changes")]
    public bool NoLaunch { get; set; }
}

/// <summary>Resolves a layout against the current state and prints the numbered changes. Changes nothing.</summary>
public sealed class LayoutPlanCommand(LayoutPlanner planner, CliRuntime runtime) : Command<LayoutPlanSettings>
{
    /// <param name="PlanId">Fingerprint of the changes; 'layout apply --expect PLANID' applies only this exact plan.</param>
    public sealed record Result(string Action, string File, IReadOnlyList<ChangeView> Changes, IReadOnlyList<NoteView> Notes, int InPlace, string PlanId);

    public override int Execute(CommandContext context, LayoutPlanSettings settings, CancellationToken cancellationToken)
    {
        var plan = planner.Plan(LayoutParser.Load(settings.File), launch: !settings.NoLaunch);
        var result = new Result("layout.plan", settings.File, LayoutFormat.Views(plan), plan.Notes.Select(NoteView.From).ToList(), plan.InPlace, plan.Id);

        runtime.Emit(result, console => LayoutFormat.WritePlan(console, settings.File, result.Changes, result.Notes, result.InPlace, result.PlanId));
        return ExitCodes.Success;
    }
}
