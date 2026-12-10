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
    public void A_window_that_refuses_to_move_is_reported_next_to_the_ones_that_moved()
    {
        var cli = new CliHarness();
        cli.Shell.Refusing.Add(0x300);

        var human = cli.Run("window", "move", "proc:code", "Mail", "--all");
        Assert.Equal(ExitCodes.Conflict, human.ExitCode);
        Assert.Contains("Moved", human.Stdout);
        Assert.Contains("0x300 cannot be moved", human.Stderr);
        Assert.Equal(["move-window 0x200 3"], cli.Shell.Calls);

        var json = cli.Run("window", "move", "proc:code", "Work", "--all", "--json").Json();
        Assert.False(json.GetProperty("ok").GetBoolean());
        Assert.Equal("0x200", json.GetProperty("data").GetProperty("moved")[0].GetProperty("handle").GetString());
        Assert.Equal("0x300", json.GetProperty("data").GetProperty("failed")[0].GetProperty("window").GetProperty("handle").GetString());
        Assert.Equal("conflict", json.GetProperty("error").GetProperty("kind").GetString());
    }

    [Fact]
    public void A_single_window_that_refuses_to_move_is_a_plain_error()
    {
        var cli = new CliHarness();
        cli.Shell.Refusing.Add(0x200);

        var result = cli.Run("window", "move", "0x200", "Mail");

        Assert.Equal(ExitCodes.Conflict, result.ExitCode);
        Assert.Contains("cannot be moved", result.Stderr);
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void Pinning_several_windows_reports_the_ones_that_failed()
    {
        var cli = new CliHarness();
        cli.Shell.Refusing.Add(0x300);

        var result = cli.Run("window", "pin", "proc:code", "--all");

        Assert.Equal(ExitCodes.Conflict, result.ExitCode);
        Assert.Contains("Pinned", result.Stdout);
        Assert.Equal(["pin 0x200"], cli.Shell.Calls);
    }

    [Fact]
    public void A_single_failure_among_several_is_reported_once_as_the_error_not_also_as_a_warning()
    {
        var cli = new CliHarness();
        cli.Shell.Refusing.Add(0x300);

        var result = cli.Run("window", "move", "proc:code", "Mail", "--all");

        Assert.Equal(ExitCodes.Conflict, result.ExitCode);
        Assert.Contains("Moved", result.Stdout);
        Assert.Contains("error: Window 0x300 cannot be moved", result.Stderr);
        Assert.DoesNotContain("warning:", result.Stderr);
    }

    [Fact]
    public void A_shell_failure_among_several_moves_writes_a_diagnostic_log()
    {
        var cli = new CliHarness();
        cli.Shell.ShellFailing.Add(0x300);

        var result = cli.Run("window", "move", "proc:code", "Mail", "--all", "--json");

        Assert.Equal(ExitCodes.Error, result.ExitCode);
        var json = result.Json();
        Assert.Equal("shell_error", json.GetProperty("error").GetProperty("kind").GetString());
        Assert.Equal(1, json.GetProperty("data").GetProperty("moved").GetArrayLength()); // 0x200 still moved
        var path = json.GetProperty("meta").GetProperty("diagnosticLog").GetString()!;
        Assert.StartsWith(cli.LogDirectory, path);
        Assert.Contains("E_UNEXPECTED", File.ReadAllText(path));
        Directory.Delete(cli.LogDirectory, recursive: true);

        // A window that simply refuses is no bug: no log.
        var refused = new CliHarness();
        refused.Shell.Refusing.Add(0x300);
        var plain = refused.Run("window", "move", "proc:code", "Mail", "--all", "--json");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, plain.Json().GetProperty("meta").GetProperty("diagnosticLog").ValueKind);
    }

    [Fact]
    public void Unpinning_the_app_of_a_window_pinned_on_its_own_is_refused_with_the_window_hint()
    {
        var cli = new CliHarness();

        var result = cli.Run("window", "unpin", "0x400", "--app"); // Spotify is pinned as a window, not as an app

        Assert.Equal(ExitCodes.Conflict, result.ExitCode);
        Assert.Contains("only the window is pinned", result.Stderr);
        Assert.Contains("vd window unpin 0x400'", result.Stderr);
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void Unpinning_only_the_window_of_an_app_pinned_window_is_refused_with_the_app_hint()
    {
        var cli = new CliHarness();
        cli.Shell.AppPin(0x200);

        var unpin = cli.Run("window", "unpin", "0x200");
        Assert.Equal(ExitCodes.Conflict, unpin.ExitCode);
        Assert.Contains("vd window unpin 0x200 --app", unpin.Stderr);
        Assert.Empty(cli.Shell.Calls);

        var move = cli.Run("window", "move", "0x200", "Mail", "--json");
        Assert.Equal(ExitCodes.Conflict, move.ExitCode);
        Assert.Contains("vd window unpin 0x200 --app", move.Json().GetProperty("meta").GetProperty("warnings")[0].GetString());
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
