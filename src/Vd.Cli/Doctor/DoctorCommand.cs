using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Doctor;

/// <summary>Checks whether vd can talk to the virtual desktop shell on this machine. Always exits 0.</summary>
public sealed class DoctorCommand(IVirtualDesktopShell shell, CliRuntime runtime) : Command<GlobalSettings>
{
    public sealed record Check(string Name, bool Ok, string Detail);

    public sealed record Result(bool Healthy, int WindowsBuild, int MinimumBuild, IReadOnlyList<Check> Checks);

    public override int Execute(CommandContext context, GlobalSettings settings, CancellationToken cancellationToken)
    {
        var checks = new List<Check>
        {
            new("Windows build", ShellCompatibility.IsSupported,
                $"{ShellCompatibility.CurrentBuild} (needs {ShellCompatibility.MinimumBuild}+)"),
        };

        if (ShellCompatibility.IsSupported)
        {
            checks.Add(Probe("Desktop API", () => $"{shell.GetDesktops().Count} desktops"));
            checks.Add(Probe("Window API", () => $"{shell.GetWindows().Count} switchable windows"));
        }

        var result = new Result(checks.All(c => c.Ok), ShellCompatibility.CurrentBuild, ShellCompatibility.MinimumBuild, checks);
        runtime.Emit(result, console =>
        {
            var table = new Table().Border(TableBorder.Simple).AddColumn("Check").AddColumn("Status").AddColumn("Detail");
            foreach (var check in checks)
                table.AddRow(check.Name, check.Ok ? "[green]ok[/]" : "[red]fail[/]", Markup.Escape(check.Detail));
            console.Write(table);
            console.MarkupLine(result.Healthy ? "[green]vd can manage virtual desktops here.[/]" : "[red]vd cannot manage virtual desktops here.[/]");
        });
        return ExitCodes.Success;
    }

    private static Check Probe(string name, Func<string> probe)
    {
        try
        {
            return new Check(name, true, probe());
        }
        catch (CliException ex)
        {
            return new Check(name, false, ex.Message);
        }
    }
}
