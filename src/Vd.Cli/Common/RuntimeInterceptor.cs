using Spectre.Console.Cli;

namespace Vd.Cli.Common;

/// <summary>Resolves global flags into <see cref="CliRuntime"/> before any command runs.</summary>
internal sealed class RuntimeInterceptor(CliRuntime runtime) : ICommandInterceptor
{
    public void Intercept(CommandContext context, CommandSettings settings)
    {
        if (settings is GlobalSettings global)
            runtime.Configure(global, context.Data as string ?? context.Name);

        // Strict parsing rejects unknown flags, but Spectre still hands everything after '--' to the command as
        // "remaining" arguments. No vd command reads them, so 'vd window list -- foo' must not list every window.
        if (context.Remaining.Raw.Count > 0)
        {
            throw CliException.Usage(
                $"Unexpected argument(s) after '--': {string.Join(" ", context.Remaining.Raw)}.",
                $"No vd command takes extra arguments. Run 'vd {context.Data as string ?? context.Name} --help' to see what it accepts.");
        }
    }

    public void InterceptResult(CommandContext context, CommandSettings settings, ref int result)
    {
    }
}
