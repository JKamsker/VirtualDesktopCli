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
