using Spectre.Console;

namespace Vd.Cli.Common;

public interface IConsoleFactory
{
    IAnsiConsole Create(bool stderr, bool noColor);
}

/// <summary>Whether a confirmation prompt can be shown (stdin and stderr are terminals).</summary>
public interface ITerminal
{
    bool CanPrompt { get; }
}

internal sealed class SystemConsoleFactory : IConsoleFactory
{
    public IAnsiConsole Create(bool stderr, bool noColor) => AnsiConsole.Create(new AnsiConsoleSettings
    {
        Out = new AnsiConsoleOutput(stderr ? Console.Error : Console.Out),
        Ansi = noColor ? AnsiSupport.No : AnsiSupport.Detect,
        ColorSystem = noColor ? ColorSystemSupport.NoColors : ColorSystemSupport.Detect,
    });
}

internal sealed class SystemTerminal : ITerminal
{
    public bool CanPrompt => !Console.IsInputRedirected && !Console.IsErrorRedirected;
}
