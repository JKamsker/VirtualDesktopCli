using Vd.Cli.Common;
using Vd.Cli.Layouts;

namespace Vd.Cli.Tests;

public class LayoutParserTests
{
    [Fact]
    public void Parses_the_documented_example_with_short_and_long_tab_rules()
    {
        var file = LayoutParser.Parse("""
            version: 1
            desktops:
              - name: Main
                windows:
                  - proc:spotify
                tabs:
                  - domain:bing.com
              - name: Orion
                from: 4
                windows:
                  - proc:rider64
                  - title:orion-billing
                tabs:
                  - match: url:github.com/northwind/orion-billing
                    window: own
                  - domain:claude.ai
            terminal:
              - tab: terminal:0x40E0E:1
                title: devtools claude
            options:
              others: stay
              order: false
            """, "example.vd.yaml");

        Assert.Equal(["Main", "Orion"], file.Desktops.Select(d => d.Name));
        var orion = file.Desktops[1];
        Assert.Equal("4", orion.From);
        Assert.Equal(["proc:rider64", "title:orion-billing"], orion.Windows.Select(w => w.Match));
        Assert.Equal(12, orion.Windows[1].Line);
        Assert.True(orion.Tabs[0].OwnWindow);
        Assert.False(orion.Tabs[1].OwnWindow);
        Assert.Equal(16, orion.Tabs[1].Line);
        Assert.Equal("devtools claude", file.Terminal[0].Title);
        Assert.Null(file.Options.Others);
        Assert.False(file.Options.Order);
    }

    [Fact]
    public void Json_with_the_same_shape_is_accepted_even_when_indented_with_tabs()
    {
        var file = LayoutParser.Parse(
            "{\n\t\"version\": 1,\n\t\"desktops\": [\n\t\t{ \"name\": \"Work\", \"windows\": [\"proc:code\"], \"tabs\": [{ \"match\": \"domain:github.com\", \"window\": \"own\" }] }\n\t],\n\t\"options\": { \"order\": true }\n}",
            "layout.json", json: true);

        Assert.Equal("Work", file.Desktops[0].Name);
        Assert.True(file.Desktops[0].Tabs[0].OwnWindow);
        Assert.True(file.Options.Order);
    }

    [Theory]
    [InlineData("desktops:\n  - name: Work\n    windowz:\n      - proc:code\n", 3, "unknown key 'windowz'")]
    [InlineData("desktops:\n  - name: Work\n    windows: proc:code\n", 3, "'windows' must be a list")]
    [InlineData("desktops:\n  - windows:\n      - proc:code\n", 2, "needs 'name:'")]
    [InlineData("desktops:\n  - name: Work\n    windows:\n      - pid:abc\n", 4, "Invalid process id")]
    [InlineData("desktops:\n  - name: Work\n    tabs:\n      - match: domain:x.com\n        window: separate\n", 5, "'window: separate' is not valid")]
    [InlineData("version: 2\ndesktops:\n  - name: Work\n", 1, "version 2 is not supported")]
    [InlineData("desktops:\n  - name: Work\n options:\n  order: true\n", 3, "")]
    [InlineData("desktops:\n  - name: [Work, Mail]\n", 2, "'name' must be a single value")]
    [InlineData("options:\n  order: maybe\ndesktops:\n  - name: Work\n", 2, "'order' must be true or false")]
    [InlineData("desktops:\n  - name: Work\nterminal:\n  - tab: terminal:0x1:1\n", 4, "needs 'title:'")]
    public void Problems_name_the_line_and_field_and_exit_2(string yaml, int line, string message)
    {
        var error = Assert.Throws<CliException>(() => LayoutParser.Parse(yaml, "bad.vd.yaml"));

        Assert.Equal(ExitCodes.Usage, error.ExitCode);
        Assert.Contains($"bad.vd.yaml, line {line}:", error.Message);
        Assert.Contains(message, error.Message);
        Assert.NotNull(error.Hint);
    }

    [Fact]
    public void Json_errors_carry_line_numbers_too()
    {
        var error = Assert.Throws<CliException>(() => LayoutParser.Parse(
            "{\n  \"desktops\": [\n    { \"name\": \"Work\", \"colour\": \"blue\" }\n  ]\n}", "layout.json", json: true));

        Assert.Contains("layout.json, line 3: unknown key 'colour'", error.Message);
    }

    [Fact]
    public void An_empty_layout_or_one_without_entries_is_a_usage_error()
    {
        Assert.Equal(ExitCodes.Usage, Assert.Throws<CliException>(() => LayoutParser.Parse("", "empty.vd.yaml")).ExitCode);
        Assert.Contains("nothing to arrange", Assert.Throws<CliException>(() => LayoutParser.Parse("version: 1\n", "v.vd.yaml")).Message);
    }
}
