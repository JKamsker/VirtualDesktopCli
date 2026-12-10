using Spectre.Console.Cli;
using Vd.Cli.Shell;

namespace Vd.Cli.Common;

/// <summary>
/// On a Windows build newer than any vd was checked against, vd reads with the newest interface layout but changes
/// nothing until the user opts in with VD_ALLOW_UNKNOWN_BUILD=1: if Microsoft changed the layout again, a change would
/// call the wrong methods. Runs before every command whose settings say <see cref="MutatingSettings.ChangesShell"/>.
/// </summary>
internal sealed class UnknownBuildGuard(IVirtualDesktopShell shell) : ICommandInterceptor
{
    public void Intercept(CommandContext context, CommandSettings settings)
    {
        if (settings is MutatingSettings { ChangesShell: true })
            shell.Capabilities.RequireKnownBuild(ShellCapabilities.UnknownBuildAllowed());
    }

    public void InterceptResult(CommandContext context, CommandSettings settings, ref int result)
    {
    }
}
