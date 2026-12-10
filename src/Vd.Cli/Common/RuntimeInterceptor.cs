using Spectre.Console.Cli;

namespace Vd.Cli.Common;

/// <summary>Resolves global flags into <see cref="CliRuntime"/> before any command runs.</summary>
internal sealed class RuntimeInterceptor(CliRuntime runtime) : ICommandInterceptor
{
    public void Intercept(CommandContext context, CommandSettings settings)
    {
        if (settings is GlobalSettings global)
            runtime.Configure(global, context.Data as string ?? context.Name);
    }

    public void InterceptResult(CommandContext context, CommandSettings settings, ref int result)
    {
    }
}
