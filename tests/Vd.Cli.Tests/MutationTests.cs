using Vd.Cli.Common;

namespace Vd.Cli.Tests;

public class MutationTests
{
    [Fact]
    public void Remove_refuses_without_yes_when_it_cannot_prompt()
    {
        var cli = new CliHarness { CanPrompt = false };

        var result = cli.Run("desktop", "remove", "Work");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("--yes", result.Stderr);
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void Remove_never_prompts_in_json_mode_even_on_a_terminal()
    {
        var cli = new CliHarness { CanPrompt = true };

        var result = cli.Run("desktop", "remove", "Work", "--json");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Equal("interaction_required", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void Remove_quiet_refuses_even_on_a_terminal()
    {
        var cli = new CliHarness { CanPrompt = true };

        var result = cli.Run("desktop", "remove", "Work", "--quiet");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void Remove_dry_run_previews_without_mutating_and_wins_over_yes()
    {
        var cli = new CliHarness();

        var result = cli.Run("desktop", "remove", "Work", "--dry-run", "--yes", "--json");

        Assert.Equal(0, result.ExitCode);
        var data = result.Json().GetProperty("data");
        Assert.True(data.GetProperty("dryRun").GetBoolean());
        Assert.Equal(2, data.GetProperty("windowsMoved").GetInt32());
        Assert.Equal(1, data.GetProperty("fallback").GetProperty("number").GetInt32());
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void Remove_with_yes_uses_left_neighbour_as_fallback()
    {
        var cli = new CliHarness();

        var result = cli.Run("desktop", "remove", "Mail", "--yes");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["remove 3 fallback 2"], cli.Shell.Calls);
    }

    [Fact]
    public void Window_move_requires_all_when_selector_matches_several_windows()
    {
        var cli = new CliHarness();

        var ambiguous = cli.Run("window", "move", "proc:code", "1");
        Assert.Equal(ExitCodes.Usage, ambiguous.ExitCode);
        Assert.Contains("--all", ambiguous.Stderr);
        Assert.Empty(cli.Shell.Calls);

        var all = cli.Run("window", "move", "proc:code", "1", "--all");
        Assert.Equal(0, all.ExitCode);
        Assert.Equal(["move-window 0x200 1", "move-window 0x300 1"], cli.Shell.Calls);
    }

    [Fact]
    public void Moving_several_windows_names_each_one()
    {
        var cli = new CliHarness();

        foreach (var dryRun in new[] { true, false })
        {
            var result = dryRun
                ? cli.Run("window", "move", "proc:code", "1", "--all", "--dry-run")
                : cli.Run("window", "move", "proc:code", "1", "--all");

            Assert.Equal(0, result.ExitCode);
            Assert.Contains("2 windows", result.Stdout);
            Assert.Contains("0x200", result.Stdout);
            Assert.Contains("0x300", result.Stdout);
        }
    }

    [Theory]
    [InlineData("Chat", "would rename desktop 2 'Work' to 'Chat'")]
    [InlineData(null, "would remove the name of desktop 2 'Work'")]
    public void Rename_dry_run_names_the_desktop_and_the_change(string? name, string expected)
    {
        var cli = new CliHarness();

        var result = name is null
            ? cli.Run("desktop", "rename", "Work", "--clear", "--dry-run")
            : cli.Run("desktop", "rename", "Work", name, "--dry-run");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(expected, result.Stdout);
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void Window_move_active_with_follow_switches_desktop()
    {
        var cli = new CliHarness();

        var result = cli.Run("window", "move", "active", "Mail", "--follow");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["move-window 0x200 3", "switch 3"], cli.Shell.Calls);
    }

    [Fact]
    public void Rename_requires_a_name_or_clear()
    {
        var cli = new CliHarness();

        Assert.Equal(ExitCodes.Usage, cli.Run("desktop", "rename", "1").ExitCode);
        Assert.Equal(0, cli.Run("desktop", "rename", "1", "Chat").ExitCode);
        Assert.Equal(0, cli.Run("desktop", "rename", "Chat", "--clear").ExitCode);
        Assert.Equal(["rename 1 Chat", "rename 1 "], cli.Shell.Calls);
    }

    [Fact]
    public void Quiet_mutation_succeeds_silently()
    {
        var cli = new CliHarness();

        var result = cli.Run("desktop", "create", "--name", "Scratch", "--quiet");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(string.Empty, result.Stdout);
        Assert.Equal(["create Scratch"], cli.Shell.Calls);
    }
}
