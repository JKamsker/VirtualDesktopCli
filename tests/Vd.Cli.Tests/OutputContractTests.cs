using Vd.Cli.Common;

namespace Vd.Cli.Tests;

public class OutputContractTests
{
    [Fact]
    public void Help_lists_branches_and_exits_zero()
    {
        var result = new CliHarness().Run("--help");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("desktop", result.Stdout);
        Assert.Contains("window", result.Stdout);
        Assert.Contains("doctor", result.Stdout);
    }

    [Fact]
    public void Desktop_help_marks_remove_as_destructive()
    {
        var result = new CliHarness().Run("desktop", "--help");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Destructive", result.Stdout);
    }

    [Theory]
    [InlineData("desktop", "--help", "--no-color")]   // used to run the default command (desktop list)
    [InlineData("desktop", "-h", "--json")]
    [InlineData("desktop", "--no-color", "--help")]
    [InlineData("layout", "--help", "--no-color")]    // used to fail: unknown option on a branch without a default
    [InlineData("layout", "--no-color", "--help", "--verbose")]
    [InlineData("layout", "--output", "json", "--help")]
    [InlineData("window", "move", "--help", "--quiet")]
    public void Help_wins_over_global_flags_wherever_they_are(params string[] args)
    {
        var cli = new CliHarness();

        var result = cli.Run(args);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(string.Empty, result.Stderr);
        Assert.Contains($"vd {string.Join(' ', args.TakeWhile(a => !a.StartsWith('-')))} ", result.Stdout); // the usage line
        Assert.DoesNotContain("\"ok\"", result.Stdout);
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void Help_args_leave_other_command_lines_alone()
    {
        string[] plain = ["window", "move", "active", "2", "--no-color", "--json"];
        Assert.Same(plain, Program.HelpArgs(plain));

        string[] afterDashes = ["window", "list", "--", "--help"]; // after '--' it is no flag
        Assert.Same(afterDashes, Program.HelpArgs(afterDashes));

        Assert.Equal(["layout", "plan", "--help"], Program.HelpArgs(["layout", "--json", "plan", "--help", "x.yaml"]));
    }

    [Fact]
    public void Desktop_list_defaults_to_a_human_table_not_json()
    {
        var result = new CliHarness().Run("desktop", "list");

        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain("{", result.Stdout);
        Assert.Contains("Work", result.Stdout);
        Assert.Contains("Windows", result.Stdout); // column header
    }

    [Fact]
    public void Desktop_list_json_is_a_versioned_envelope()
    {
        var result = new CliHarness().Run("desktop", "list", "--json");

        Assert.Equal(0, result.ExitCode);
        var json = result.Json();
        Assert.True(json.GetProperty("ok").GetBoolean());
        Assert.Equal(1, json.GetProperty("meta").GetProperty("schemaVersion").GetInt32());
        Assert.Equal("desktop list", json.GetProperty("meta").GetProperty("command").GetString());

        var desktops = json.GetProperty("data");
        Assert.Equal(3, desktops.GetArrayLength());
        Assert.Equal("Work", desktops[1].GetProperty("name").GetString());
        Assert.Equal(2, desktops[1].GetProperty("windowCount").GetInt32());
        Assert.Equal(string.Empty, result.Stderr);
    }

    [Fact]
    public void Not_found_in_json_mode_is_an_error_envelope_on_stdout_with_exit_5()
    {
        var result = new CliHarness().Run("desktop", "switch", "9", "--json");

        Assert.Equal(ExitCodes.NotFound, result.ExitCode);
        var json = result.Json();
        Assert.False(json.GetProperty("ok").GetBoolean());
        Assert.Equal("not_found", json.GetProperty("error").GetProperty("kind").GetString());
        Assert.Equal(string.Empty, result.Stderr);
    }

    [Fact]
    public void Not_found_in_human_mode_goes_to_stderr_with_a_hint()
    {
        var result = new CliHarness().Run("desktop", "switch", "9");

        Assert.Equal(ExitCodes.NotFound, result.ExitCode);
        Assert.Equal(string.Empty, result.Stdout);
        Assert.Contains("Desktop 9 does not exist", result.Stderr);
        Assert.Contains("hint:", result.Stderr);
    }

    [Fact]
    public void Unknown_command_with_json_flag_still_emits_an_envelope()
    {
        var result = new CliHarness().Run("frobnicate", "--json");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
    }

    [Fact]
    public void A_mistyped_flag_is_a_usage_error_and_changes_nothing()
    {
        var cli = new CliHarness();

        var human = cli.Run("desktop", "switch", "Mail", "--dryrun");
        Assert.Equal(ExitCodes.Usage, human.ExitCode);
        Assert.Contains("dryrun", human.Stderr);
        Assert.Contains("hint:", human.Stderr);

        var json = cli.Run("window", "move", "active", "Mail", "--folow", "--json");
        Assert.Equal(ExitCodes.Usage, json.ExitCode);
        Assert.Equal("usage", json.Json().GetProperty("error").GetProperty("kind").GetString());

        Assert.Empty(cli.Shell.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Arguments_after_a_double_dash_are_a_usage_error_not_ignored(bool json)
    {
        var cli = new CliHarness();
        string[] args = json ? ["window", "list", "--json", "--", "foo"] : ["window", "list", "--", "foo"];

        var result = cli.Run(args);

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        if (json)
            Assert.Contains("'--'", result.Json().GetProperty("error").GetProperty("message").GetString());
        else
            Assert.Contains("Unexpected argument(s) after '--': foo", result.Stderr);
        Assert.DoesNotContain("0x100", result.Stdout);
    }

    [Fact]
    public void Every_example_in_the_help_parses_with_strict_parsing()
    {
        var result = new CliHarness { ValidateExamples = true }.Run("desktop", "list");

        Assert.Equal(0, result.ExitCode);
    }

    [Theory]
    [InlineData("tab", "list", "--group-by", "domain")]
    [InlineData("tab", "move", "domain:atlassian.net", "Mail", "--all", "--dry-run")]
    [InlineData("window", "list", "proc:code", "--json")]
    [InlineData("desktop", "create", "--name", "Work", "--switch", "--dry-run")]
    [InlineData("tab", "rename", "terminal:0x6001:2", "sandbox dev server", "--dry-run")]
    [InlineData("tab", "focus", "terminal:0x6001:active", "--dry-run")]
    [InlineData("setup", "edge", "firefox", "--dry-run")]
    [InlineData("window", "unpin", "proc:spotify", "--app", "--dry-run")]
    public void Documented_command_lines_parse(params string[] args)
    {
        var result = new CliHarness().Run(args);

        // Selectors may find nothing in the fake shell; what matters is that the flags are known.
        Assert.DoesNotContain("Unknown option", result.Stderr);
        Assert.DoesNotContain("Unexpected", result.Stderr);
        Assert.Contains(result.ExitCode, new[] { 0, ExitCodes.NotFound, ExitCodes.Conflict });
    }

    [Fact]
    public void Doctor_exits_6_but_still_reports_when_vd_cannot_manage_desktops()
    {
        var cli = new CliHarness();
        cli.Shell.Broken = true;

        var human = cli.Run("doctor");
        Assert.Equal(ExitCodes.Conflict, human.ExitCode);
        Assert.Contains("cannot manage virtual desktops", human.Stdout);

        var json = cli.Run("doctor", "--json").Json();
        Assert.False(json.GetProperty("ok").GetBoolean());
        Assert.False(json.GetProperty("data").GetProperty("healthy").GetBoolean());
        Assert.Equal("unsupported", json.GetProperty("error").GetProperty("kind").GetString());
    }

    [Fact]
    public void Warnings_go_to_meta_in_json_mode()
    {
        var result = new CliHarness().Run("window", "move", "proc:Spotify", "1", "--json");

        Assert.Equal(ExitCodes.Conflict, result.ExitCode);
        var warnings = result.Json().GetProperty("meta").GetProperty("warnings");
        Assert.Equal(1, warnings.GetArrayLength());
        Assert.Contains("pinned", warnings[0].GetString());
        Assert.Equal(string.Empty, result.Stderr);
    }

    [Theory]
    [InlineData(true, null, null, OutputMode.Json, "--json")]
    [InlineData(false, "json", "human", OutputMode.Json, "--output")]
    [InlineData(false, "human", "json", OutputMode.Human, "--output")]
    [InlineData(false, null, "json", OutputMode.Json, "VD_OUTPUT")]
    [InlineData(false, null, null, OutputMode.Human, "default")]
    public void Output_mode_precedence_is_flag_then_env_then_default(
        bool json, string? output, string? env, OutputMode expected, string source)
    {
        var resolved = OutputModeResolver.Resolve(json, output, env);

        Assert.Equal(expected, resolved.Mode);
        Assert.Equal(source, resolved.Source);
    }

    [Fact]
    public void Json_flag_conflicting_with_output_human_is_a_usage_error()
    {
        var ex = Assert.Throws<CliException>(() => OutputModeResolver.Resolve(true, "human", null));
        Assert.Equal(ExitCodes.Usage, ex.ExitCode);
    }
}
