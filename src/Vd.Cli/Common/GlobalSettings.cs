using System.ComponentModel;
using Spectre.Console.Cli;

namespace Vd.Cli.Common;

/// <summary>Flags every command accepts.</summary>
public class GlobalSettings : CommandSettings
{
    [CommandOption("--json")]
    [Description("Emit the JSON envelope (schema v1) on stdout instead of human output. Same as --output json")]
    public bool Json { get; set; }

    [CommandOption("--output <MODE>")]
    [Description("Output mode: [green]human[/] or [green]json[/]. Overrides the VD_OUTPUT environment variable")]
    public string? Output { get; set; }

    [CommandOption("-q|--quiet")]
    [Description("Suppress status chatter and prompts; fail instead of asking for confirmation")]
    public bool Quiet { get; set; }

    [CommandOption("--verbose")]
    [Description("Print diagnostic detail (resolved settings, shell calls) to stderr")]
    public bool Verbose { get; set; }

    [CommandOption("--no-color")]
    [Description("Disable colors. NO_COLOR is honored too")]
    public bool NoColor { get; set; }
}

/// <summary>Flags for commands that change desktop or window state.</summary>
public class MutatingSettings : GlobalSettings
{
    [CommandOption("--dry-run")]
    [Description("Show what would change and exit without changing anything")]
    public bool DryRun { get; set; }

    /// <summary>
    /// Whether this run changes desktops or windows through the shell. On a build newer than vd knows, such runs
    /// need VD_ALLOW_UNKNOWN_BUILD=1 (see <see cref="UnknownBuildGuard"/>). Commands that only touch browsers,
    /// Terminal or vd's own files say false.
    /// </summary>
    public virtual bool ChangesShell => !DryRun;
}
