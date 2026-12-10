using Spectre.Console;

namespace Vd.Cli.Common;

/// <summary>
/// Confirmation for destructive commands. Callers handle --dry-run before asking.
/// Refuses (exit 2) when it cannot prompt: JSON mode, --quiet, or stdin/stderr not a terminal.
/// Declining the prompt is an explicit cancellation (exit 10).
/// </summary>
public sealed class ConfirmationGuard(CliRuntime runtime, ITerminal terminal)
{
    private const string Hint = "Re-run with --dry-run to preview, or --yes to confirm.";

    public void Authorize(bool yes, string question)
    {
        if (yes)
            return;

        if (runtime.IsJson)
            throw CliException.InteractionRequired("Confirmation required; prompts are disabled in JSON mode.", Hint);

        if (runtime.Quiet || !terminal.CanPrompt)
            throw CliException.InteractionRequired("Confirmation required, but vd cannot prompt here.", Hint);

        var confirmed = runtime.Err.Prompt(new ConfirmationPrompt(question) { DefaultValue = false });
        if (!confirmed)
            throw CliException.Cancelled();
    }
}
