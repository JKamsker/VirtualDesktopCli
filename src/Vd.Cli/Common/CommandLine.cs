using System.Text;

namespace Vd.Cli.Common;

/// <summary>
/// Joins arguments into one Windows command line, quoted so that a program splitting it the usual way
/// (CommandLineToArgvW, the C runtime, .NET) gets each argument back exactly. vd shows the same text it runs.
/// </summary>
public static class CommandLine
{
    public static string Join(IEnumerable<string> arguments) => string.Join(" ", arguments.Select(Quote));

    public static string Quote(string argument)
    {
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0)
            return argument;

        // Backslashes are literal, except a run of them before a quote (or the closing quote), which must be doubled.
        var quoted = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            quoted.Append('\\', c == '"' ? (backslashes * 2) + 1 : backslashes);
            quoted.Append(c);
            backslashes = 0;
        }

        quoted.Append('\\', backslashes * 2);
        return quoted.Append('"').ToString();
    }
}
