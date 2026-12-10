using System.Text;
using Vd.Cli.Common;
using Vd.Cli.Completion;

namespace Vd.Cli.Tests;

public sealed class CompletionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vd-tests", "completion-" + Guid.NewGuid().ToString("N"));

    public CompletionTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>What 'vd __complete' prints for <paramref name="line"/>: the values, without their descriptions.</summary>
    private static List<string> Complete(CliHarness cli, string line)
    {
        var result = cli.Run("__complete", line);
        Assert.Equal(0, result.ExitCode);
        return result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split('\t')[0])
            .ToList();
    }

    private static List<string> Complete(string line) => Complete(new CliHarness(), line);

    [Fact]
    public void The_powershell_script_registers_a_native_completer_that_asks_vd()
    {
        var result = new CliHarness().Run("completion", "powershell");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Register-ArgumentCompleter -Native -CommandName 'vd', 'vd.exe'", result.Stdout);
        Assert.Contains("vd __complete $encoded --base64", result.Stdout);
        Assert.Contains("vd completion powershell | Out-String | Invoke-Expression", result.Stdout);
        Assert.Equal(string.Empty, result.Stderr);

        var json = new CliHarness().Run("completion", "pwsh", "--json").Json().GetProperty("data");
        Assert.Equal("powershell", json.GetProperty("shell").GetString());
        Assert.Contains("Register-ArgumentCompleter", json.GetProperty("script").GetString());
    }

    [Fact]
    public void Other_shells_are_a_usage_error()
    {
        var result = new CliHarness().Run("completion", "bash");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("PowerShell only", result.Stderr);
    }

    [Fact]
    public void Commands_come_from_the_command_tree_without_hidden_ones()
    {
        var root = Complete("vd ");

        Assert.Equal(["desktop", "window", "tab", "layout", "setup", "doctor", "completion"], root);
        Assert.Contains("watch", Complete("vd layout "));
        Assert.Equal(["desktop", "doctor"], Complete("vd d"));
    }

    [Fact]
    public void Every_branch_of_the_model_completes_to_its_visible_commands()
    {
        var model = CommandTree.Capture();

        foreach (var branch in model.Commands.Where(c => c.IsBranch && !c.IsHidden))
        {
            var expected = branch.Commands.Where(c => !c.IsHidden && !c.IsDefaultCommand).Select(c => c.Name).ToList();
            Assert.Equal(expected, Complete($"vd {branch.Name} "));
        }
    }

    [Fact]
    public void Aliases_lead_into_their_command_and_complete_when_no_name_fits()
    {
        Assert.Contains("switch", Complete("vd d "));
        Assert.Equal(["go"], Complete("vd desktop g"));
        Assert.Contains("--dry-run", Complete("vd l apply work.vd.yaml --"));
        Assert.Contains("--follow", Complete("vd w mv active 2 --f"));
        Assert.Contains("ls", CommandTree.Aliases(CommandTree.Capture().Commands.Single(c => c.Name == "desktop").Commands.Single(c => c.Name == "list")));
    }

    [Fact]
    public void Options_are_the_commands_own_minus_hidden_and_used_ones()
    {
        var apply = Complete("vd layout apply work.vd.yaml --");
        Assert.Contains("--yes", apply);
        Assert.Contains("--no-launch", apply);
        Assert.Contains("--expect", apply);
        Assert.Contains("--json", apply);

        Assert.DoesNotContain("--yes", Complete("vd layout apply work.vd.yaml --yes --"));
        Assert.DoesNotContain("--yes", Complete("vd layout apply work.vd.yaml -y --"));
        Assert.DoesNotContain("--background", Complete("vd layout watch work.vd.yaml --"));
        Assert.Contains("--interval", Complete("vd layout watch work.vd.yaml --"));

        // A branch with a default command takes that command's flags; the root has only its own.
        Assert.Contains("--json", Complete("vd desktop --"));
        Assert.Equal(["--help", "--version"], Complete("vd --"));
    }

    [Theory]
    [InlineData("vd tab list --app ", "terminal")]
    [InlineData("vd tab list --app f", "firefox")]
    [InlineData("vd desktop list --output ", "json")]
    [InlineData("vd tab list --group-by ", "domain")]
    [InlineData("vd desktop move 2 ", "last")]
    [InlineData("vd completion ", "powershell")]
    [InlineData("vd tab move ", "domain:")]
    [InlineData("vd window move ", "proc:")]
    public void Option_and_argument_values_complete(string line, string expected)
    {
        Assert.Contains(expected, Complete(line));
    }

    [Fact]
    public void An_option_written_with_its_value_does_not_take_the_next_word()
    {
        Assert.Contains("switch", Complete("vd desktop --output=json "));
        Assert.Equal(["Work", "Mail", "1", "2", "3", "current", "next", "prev", "first", "last"], Complete("vd desktop switch --output=json "));
        Assert.DoesNotContain("--interval", Complete("vd layout watch work.vd.yaml --interval=5 --"));
    }

    [Fact]
    public void Desktop_arguments_complete_to_names_numbers_and_keywords_from_the_shell()
    {
        Assert.Equal(["Work", "Mail", "1", "2", "3", "current", "next", "prev", "first", "last"], Complete("vd desktop switch "));
        Assert.Equal(["Mail"], Complete("vd window move active M"));
        Assert.Equal(["Work"], Complete("vd desktop remove 3 --fallback w"));
    }

    [Fact]
    public void Static_completions_never_need_the_shell()
    {
        var cli = new CliHarness();
        cli.Shell.Broken = true; // any shell call would throw

        Assert.Contains("layout", Complete(cli, "vd "));
        Assert.Contains("--dry-run", Complete(cli, "vd desktop switch 2 --"));
        Assert.Empty(Complete(cli, "vd desktop switch ")); // the one that needs it quietly offers nothing
    }

    [Fact]
    public void Process_names_complete_after_proc()
    {
        Assert.Equal(["proc:olk", "proc:Code", "proc:Spotify"], Complete("vd window move proc:"));
    }

    [Fact]
    public void Layout_files_and_folders_complete_where_the_word_points()
    {
        File.WriteAllText(Path.Combine(_folder, "work.vd.yaml"), "x");
        File.WriteAllText(Path.Combine(_folder, "home.json"), "x");
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "x");
        Directory.CreateDirectory(Path.Combine(_folder, "old"));

        var all = Complete($"vd layout plan {_folder}\\");
        Assert.Equal([$"{_folder}\\home.json", $"{_folder}\\work.vd.yaml", $"{_folder}\\old\\"], all);
        Assert.Equal([$"{_folder}\\work.vd.yaml"], Complete($"vd layout watch {_folder}\\w"));
    }

    [Fact]
    public void Rollback_ids_come_from_the_journal()
    {
        var cli = new CliHarness();
        var layout = Path.Combine(_folder, "work.vd.yaml");
        File.WriteAllText(layout, "desktops:\n  - name: Mail\n    windows:\n      - proc:code\n");
        Assert.Equal(0, cli.Run("layout", "apply", layout, "--yes").ExitCode);

        Assert.Equal(["20261210-000001"], Complete(cli, "vd layout rollback "));
    }

    [Fact]
    public void A_list_argument_offers_each_value_once()
    {
        var browsers = Complete("vd setup edge ");

        Assert.Contains("firefox", browsers);
        Assert.DoesNotContain("edge", browsers);
    }

    [Fact]
    public void Quoted_words_and_base64_lines_are_read_like_the_shell_typed_them()
    {
        Assert.Equal(["--follow"], Complete("vd window move 'title:a b' 2 --f"));
        Assert.Equal(["--follow"], Complete("vd window move \"title:a b\" 2 --f"));

        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes("vd layout pl"));
        var result = new CliHarness().Run("__complete", encoded, "--base64");
        Assert.Equal("plan", result.Stdout.Split('\t')[0]);
    }

    [Fact]
    public void Candidates_carry_a_plain_description()
    {
        var result = new CliHarness().Run("__complete", "vd desktop rem");

        Assert.StartsWith("remove\tDestructive: remove a desktop", result.Stdout);
        Assert.DoesNotContain("[red]", result.Stdout);
    }

    [Fact]
    public void The_hidden_command_stays_out_of_help()
    {
        var help = new CliHarness().Run("--help");

        Assert.Contains("completion", help.Stdout);
        Assert.DoesNotContain("__complete", help.Stdout);
    }
}
