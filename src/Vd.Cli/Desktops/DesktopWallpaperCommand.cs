using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Desktops;

public sealed class DesktopWallpaperSettings : MutatingSettings
{
    [CommandArgument(0, "<DESKTOP>")]
    [Description("Desktop to change: " + DesktopSelector.Syntax)]
    public string Desktop { get; set; } = string.Empty;

    [CommandArgument(1, "<IMAGE>")]
    [Description("Path to the wallpaper image")]
    public string Image { get; set; } = string.Empty;
}

public sealed class DesktopWallpaperCommand(IVirtualDesktopShell shell, CliRuntime runtime) : Command<DesktopWallpaperSettings>
{
    public sealed record Result(string Action, bool DryRun, int Number, Guid Id, string? OldPath, string NewPath);

    public override int Execute(CommandContext context, DesktopWallpaperSettings settings, CancellationToken cancellationToken)
    {
        var path = Path.GetFullPath(settings.Image);
        if (!File.Exists(path))
            throw CliException.NotFound($"Image not found: {path}", "Check the path; relative paths resolve from the current directory.");

        shell.Capabilities.Require(ShellFeature.Wallpapers);
        var desktop = DesktopSelector.Resolve(settings.Desktop, shell.GetDesktops());
        var result = new Result("desktop.wallpaper", settings.DryRun, desktop.Number, desktop.Id, desktop.WallpaperPath, path);

        if (settings.DryRun)
        {
            runtime.Done(result, $"[grey]dry run:[/] would set the wallpaper of desktop {DesktopFormat.Label(desktop)} to {Markup.Escape(path)}");
            return ExitCodes.Success;
        }

        shell.SetWallpaper(desktop.Id, path);
        runtime.Done(result, $"Set the wallpaper of desktop {DesktopFormat.Label(desktop)} to {Markup.Escape(path)}");
        return ExitCodes.Success;
    }
}
