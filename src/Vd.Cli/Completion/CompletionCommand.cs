using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;

namespace Vd.Cli.Completion;

public sealed class CompletionSettings : GlobalSettings
{
    [CommandArgument(0, "<SHELL>")]
    [Description("The shell to complete in: [green]powershell[/] (Windows PowerShell 5.1 and PowerShell 7)")]
    public string Shell { get; set; } = string.Empty;

    public override ValidationResult Validate() =>
        Shell.Trim().ToLowerInvariant() is "powershell" or "pwsh"
            ? ValidationResult.Success()
            : ValidationResult.Error($"vd completes in PowerShell only, not in '{Shell}'. Run 'vd completion powershell'.");
}

/// <summary>
/// Prints the tab-completion script for a shell. The script asks the hidden 'vd __complete' for every TAB, which
/// reads Spectre's own command tree, so new commands and flags complete without touching the script.
/// </summary>
public sealed class CompletionCommand(CliRuntime runtime) : Command<CompletionSettings>
{
    public sealed record Result(string Action, string Shell, string Script);

    /// <summary>
    /// The line up to the cursor goes to vd as base64, because Windows PowerShell 5.1 mangles quotes in arguments of
    /// programs. A value with spaces or PowerShell's special characters comes back quoted.
    /// </summary>
    public const string PowerShellScript = """
        # vd tab completion for PowerShell. To load it in every session, add this line to your $PROFILE:
        #   vd completion powershell | Out-String | Invoke-Expression
        Register-ArgumentCompleter -Native -CommandName 'vd', 'vd.exe' -ScriptBlock {
            param($wordToComplete, $commandAst, $cursorPosition)
            $line = $commandAst.Extent.Text
            $offset = $cursorPosition - $commandAst.Extent.StartOffset
            $line = if ($offset -gt $line.Length) { $line.PadRight($offset) } else { $line.Substring(0, $offset) }
            $encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($line))
            & vd __complete $encoded --base64 2>$null | ForEach-Object {
                $value, $tip = "$_" -split "`t", 2
                if (-not $tip) { $tip = $value }
                $text = if ($value -match '[\s''"`$;&|(){}@,<>#]') { "'" + $value.Replace("'", "''") + "'" } else { $value }
                [System.Management.Automation.CompletionResult]::new($text, $value, 'ParameterValue', $tip)
            }
        }
        """;

    public override int Execute(CommandContext context, CompletionSettings settings, CancellationToken cancellationToken)
    {
        var script = PowerShellScript.ReplaceLineEndings("\r\n") + "\r\n";
        if (runtime.IsJson)
        {
            runtime.Emit(new Result("completion", "powershell", script), _ => { });
            return ExitCodes.Success;
        }

        // Raw text, not markup: the script is full of brackets and must reach Invoke-Expression unchanged.
        var writer = runtime.Out.Profile.Out.Writer;
        writer.Write(script);
        writer.Flush();
        return ExitCodes.Success;
    }
}
