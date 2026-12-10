using Vd.Cli.Common;

namespace Vd.Cli.Tests;

public class TabCommandTests
{
    /// <summary>
    /// Edge window 1 (0x5001) on desktop 1: Jira, GitHub PR, Docs.
    /// Edge window 2 (0x5002) on desktop 2 "Work": Jira board, GitHub issues.
    /// Terminal 0x6001 on desktop 1 with two tabs.
    /// </summary>
    private static (CliHarness Cli, FakeBrowser Edge) Scene()
    {
        var cli = new CliHarness();
        var edge = cli.Bridge.AddBrowser("edge");
        edge.AddWindow(1, 0x5001, 1,
            (11, "PROJ-101 Export settings - Jira", "https://northwind.atlassian.net/browse/PROJ-101"),
            (12, "PR #89", "https://github.com/x/orion/pull/89"),
            (13, "Docs", "https://www.learn.microsoft.com/dotnet"));
        edge.AddWindow(2, 0x5002, 2,
            (21, "Board - Jira", "https://northwind.atlassian.net/board"),
            (22, "Issues", "https://github.com/x/orion/issues"));

        cli.Shell.AddWindow(0x6001, "PowerShell", "WindowsTerminal", 1);
        cli.Terminal.Tabs[0x6001] = [new(0, "PowerShell", true), new(1, "npm run dev", false)];
        return (cli, edge);
    }

    [Fact]
    public void List_defaults_to_a_table_with_browser_and_terminal_tabs()
    {
        var (cli, _) = Scene();

        var result = cli.Run("tab", "list");

        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain("{", result.Stdout);
        Assert.Contains("edge:11", result.Stdout);
        Assert.Contains("northwind.atlassian.net", result.Stdout);
        Assert.Contains("terminal:0x6001:2", result.Stdout);
        Assert.Equal(string.Empty, result.Stderr);
    }

    [Fact]
    public void List_json_places_tabs_on_desktops()
    {
        var (cli, _) = Scene();

        var data = cli.Run("tab", "list", "--json").Json().GetProperty("data");

        Assert.Equal(7, data.GetArrayLength());
        var board = data.EnumerateArray().Single(t => t.GetProperty("id").GetString() == "edge:21");
        Assert.Equal(2, board.GetProperty("desktop").GetProperty("number").GetInt32());
        Assert.Equal("0x5002", board.GetProperty("window").GetString());
        Assert.Equal("learn.microsoft.com", data.EnumerateArray().Single(t => t.GetProperty("id").GetString() == "edge:13").GetProperty("domain").GetString());
    }

    [Fact]
    public void Group_by_domain_counts_tabs_and_desktops()
    {
        var (cli, _) = Scene();

        var groups = cli.Run("tab", "list", "--group-by", "domain", "--json").Json().GetProperty("data").EnumerateArray().ToList();

        var jira = groups.Single(g => g.GetProperty("key").GetString() == "northwind.atlassian.net");
        Assert.Equal(2, jira.GetProperty("count").GetInt32());
        Assert.Equal([1, 2], jira.GetProperty("desktops").EnumerateArray().Select(d => d.GetInt32()));
        Assert.Equal(2, groups.Single(g => g.GetProperty("key").GetString() == "(terminal)").GetProperty("count").GetInt32());
    }

    [Fact]
    public void Running_browser_without_extension_is_a_warning_not_an_error()
    {
        var cli = new CliHarness();
        cli.Shell.AddWindow(0x7001, "Something - Microsoft Edge", "msedge", 1);

        var result = cli.Run("tab", "list");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Edge is running", result.Stderr);
        Assert.Contains("vd setup edge", result.Stderr);
    }

    [Fact]
    public void Only_listing_warns_about_unconnected_browsers_other_commands_hint_when_nothing_matches()
    {
        var (cli, _) = Scene();
        cli.Shell.AddWindow(0x7001, "Something - Mozilla Firefox", "firefox", 1);

        Assert.Contains("Firefox is running", cli.Run("tab", "list").Stderr);
        Assert.Equal(string.Empty, cli.Run("tab", "show", "edge:11").Stderr);

        var missing = cli.Run("tab", "show", "title:nothing-like-this");
        Assert.Equal(ExitCodes.NotFound, missing.ExitCode);
        Assert.Contains("Firefox is running without the vd extension", missing.Stderr);
    }

    [Fact]
    public void A_window_vd_creates_is_remembered_for_later_runs()
    {
        var (cli, _) = Scene();

        cli.Run("tab", "move", "edge:12", "Mail");

        Assert.Equal((nint)0x9000, cli.Hints.Known["edge"][900]);
    }

    [Fact]
    public void Move_joins_the_browser_window_already_on_the_target_desktop()
    {
        var (cli, edge) = Scene();

        var result = cli.Run("tab", "move", "domain:atlassian.net", "Work", "--all", "--json");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["move 11 -> 2"], edge.Calls);
        Assert.Empty(cli.Shell.Calls);
        var data = result.Json().GetProperty("data");
        Assert.Equal("existing-window", data.GetProperty("moves")[0].GetProperty("kind").GetString());
        Assert.Equal("edge:21", data.GetProperty("alreadyThere")[0].GetProperty("id").GetString());
    }

    [Fact]
    public void Move_to_a_desktop_without_that_browser_opens_a_new_window_and_moves_it()
    {
        var (cli, edge) = Scene();

        var result = cli.Run("tab", "move", "title:PR #89", "Mail");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["move 12 -> new"], edge.Calls);
        Assert.Equal(["move-window 0x9000 3"], cli.Shell.Calls);
        Assert.Contains("into a new window 0x9000", result.Stdout);
    }

    [Fact]
    public void Move_of_every_tab_in_a_window_moves_the_window_itself()
    {
        var (cli, edge) = Scene();

        var result = cli.Run("tab", "move", "window:0x5002", "Mail", "--all");

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(edge.Calls);
        Assert.Equal(["move-window 0x5002 3"], cli.Shell.Calls);
    }

    [Fact]
    public void New_window_flag_skips_the_existing_window_on_the_target_desktop()
    {
        var (cli, edge) = Scene();

        var result = cli.Run("tab", "move", "edge:11", "Work", "--new-window");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["move 11 -> new"], edge.Calls);
        Assert.Equal(["move-window 0x9000 2"], cli.Shell.Calls);
    }

    [Fact]
    public void Comma_separated_ids_move_together_into_one_window()
    {
        var (cli, edge) = Scene();

        var result = cli.Run("tab", "move", "edge:13,edge:12", "Mail");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["move 12,13 -> new"], edge.Calls);
        Assert.Equal(["move-window 0x9000 3"], cli.Shell.Calls);
    }

    [Fact]
    public void New_window_splits_tabs_off_on_their_own_desktop()
    {
        var (cli, edge) = Scene();

        var result = cli.Run("tab", "move", "edge:11,edge:13", "1", "--new-window");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["move 11,13 -> new"], edge.Calls);
        Assert.Equal(["move-window 0x9000 1"], cli.Shell.Calls);
    }

    [Fact]
    public void Move_dry_run_reports_the_plan_without_touching_anything()
    {
        var (cli, edge) = Scene();

        var result = cli.Run("tab", "move", "domain:github.com", "Mail", "--all", "--dry-run", "--json");

        Assert.Equal(0, result.ExitCode);
        var data = result.Json().GetProperty("data");
        Assert.True(data.GetProperty("dryRun").GetBoolean());
        Assert.Equal("new-window", data.GetProperty("moves")[0].GetProperty("kind").GetString());
        Assert.Equal(2, data.GetProperty("moves")[0].GetProperty("tabs").GetArrayLength());
        Assert.Empty(edge.Calls);
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void Move_requires_all_when_the_selector_matches_several_tabs()
    {
        var (cli, edge) = Scene();

        var result = cli.Run("tab", "move", "domain:github.com", "Mail");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("--all", result.Stderr);
        Assert.Empty(edge.Calls);
    }

    [Fact]
    public void Single_terminal_tab_cannot_move_but_a_whole_terminal_window_can()
    {
        var (cli, _) = Scene();

        var single = cli.Run("tab", "move", "terminal:0x6001:2", "Work");
        Assert.Equal(ExitCodes.Conflict, single.ExitCode);
        Assert.Contains("cannot detach", single.Stderr);
        Assert.Empty(cli.Shell.Calls);

        var whole = cli.Run("tab", "move", "window:0x6001", "Work", "--all");
        Assert.Equal(0, whole.ExitCode);
        Assert.Equal(["move-window 0x6001 2"], cli.Shell.Calls);
    }

    [Fact]
    public void Close_refuses_without_yes_when_it_cannot_prompt()
    {
        var (cli, edge) = Scene();

        var result = cli.Run("tab", "close", "edge:11");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("--yes", result.Stderr);
        Assert.Empty(edge.Calls);
    }

    [Fact]
    public void Close_with_yes_closes_browser_tabs_and_skips_terminal_tabs()
    {
        var (cli, edge) = Scene();

        Assert.Equal(0, cli.Run("tab", "close", "edge:11", "--yes").ExitCode);
        Assert.Equal(["close 11"], edge.Calls);

        var terminal = cli.Run("tab", "close", "terminal:0x6001:1", "--yes");
        Assert.Equal(ExitCodes.Conflict, terminal.ExitCode);
        Assert.Contains("does not close Windows Terminal tabs", terminal.Stderr);
    }

    [Fact]
    public void Focus_switches_to_the_tab_desktop_then_activates_it()
    {
        var (cli, edge) = Scene();

        var result = cli.Run("tab", "focus", "edge:21");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["switch 2", "focus-window 0x5002"], cli.Shell.Calls);
        Assert.Equal(["focus 21"], edge.Calls);
    }

    [Fact]
    public void Focus_selects_terminal_tabs_through_ui_automation()
    {
        var (cli, _) = Scene();

        Assert.Equal(0, cli.Run("tab", "focus", "terminal:0x6001:2").ExitCode);
        Assert.Equal(["select 0x6001 1"], cli.Terminal.Calls);
    }

    [Fact]
    public void Terminal_tabs_can_be_renamed_and_cleared()
    {
        var (cli, _) = Scene();

        Assert.Equal(0, cli.Run("tab", "rename", "terminal:0x6001:2", "sandbox dev server").ExitCode);
        Assert.Equal(0, cli.Run("tab", "rename", "terminal:0x6001:2", "--clear").ExitCode);
        Assert.Equal(0, cli.Run("tab", "rename", "terminal:0x6001:1", "x", "--dry-run").ExitCode);

        Assert.Equal(["rename 0x6001 1 sandbox dev server", "rename 0x6001 1 (clear)"], cli.Terminal.Calls);
    }

    [Fact]
    public void Terminal_windows_on_other_desktops_are_listed_as_partial_and_cannot_be_renamed()
    {
        var (cli, _) = Scene();
        cli.Shell.AddWindow(0x6002, "npm run dev", "WindowsTerminal", 2); // Terminal exposes no tabs off-desktop

        // Its position is unknown, so the id names "the selected tab", not tab 1.
        var list = cli.Run("tab", "list", "--app", "terminal", "--json");
        var hidden = list.Json().GetProperty("data").EnumerateArray().Single(t => t.GetProperty("id").GetString() == "terminal:0x6002:active");
        Assert.True(hidden.GetProperty("partial").GetBoolean());
        Assert.Contains("current desktop", list.Json().GetProperty("meta").GetProperty("warnings")[0].GetString());

        var rename = cli.Run("tab", "rename", "terminal:0x6002:active", "dev server");
        Assert.Equal(ExitCodes.Conflict, rename.ExitCode);
        Assert.Contains("vd desktop switch 2", rename.Stderr);
        Assert.Contains("vd tab focus terminal:0x6002:active", rename.Stderr);
        Assert.Empty(cli.Terminal.Calls);
    }

    [Fact]
    public void Focusing_a_partial_terminal_entry_keeps_its_selected_tab_and_the_id_then_names_that_tab()
    {
        var (cli, _) = Scene();
        cli.Shell.AddWindow(0x6002, "npm run dev", "WindowsTerminal", 2);

        var focus = cli.Run("tab", "focus", "terminal:0x6002:active");

        Assert.Equal(0, focus.ExitCode);
        Assert.Equal(["switch 2", "focus-window 0x6002"], cli.Shell.Calls);
        Assert.Empty(cli.Terminal.Calls); // selecting "tab 1" could pick a different tab than the one listed

        // On its desktop now, Terminal shows the tabs: the active id resolves to the selected one, the second.
        cli.Terminal.Tabs[0x6002] = [new(0, "PowerShell", false), new(1, "npm run dev", true)];
        Assert.Equal(0, cli.Run("tab", "rename", "terminal:0x6002:active", "dev server").ExitCode);
        Assert.Equal(["rename 0x6002 1 dev server"], cli.Terminal.Calls);
    }

    [Fact]
    public void A_numbered_id_of_a_terminal_window_on_another_desktop_asks_to_switch_there_instead_of_not_found()
    {
        var (cli, _) = Scene();
        cli.Shell.AddWindow(0x6002, "npm run dev", "WindowsTerminal", 2);
        cli.Shell.AddWindow(0x7001, "Something - Mozilla Firefox", "firefox", 1); // unconnected: must not show up in the hint

        var show = cli.Run("tab", "show", "terminal:0x6002:2");
        Assert.Equal(ExitCodes.Conflict, show.ExitCode);
        Assert.Contains("terminal:0x6002:2 is on desktop 2", show.Stderr);
        Assert.Contains("vd tab focus terminal:0x6002:2", show.Stderr);
        Assert.DoesNotContain("Firefox", show.Stderr);

        var unknown = cli.Run("tab", "show", "terminal:0x9999:1");
        Assert.Equal(ExitCodes.NotFound, unknown.ExitCode);
        Assert.DoesNotContain("Firefox", unknown.Stderr);
        Assert.Contains("--app terminal", unknown.Stderr);
    }

    [Fact]
    public void Focusing_a_numbered_terminal_id_on_another_desktop_switches_there_then_selects_that_tab()
    {
        var (cli, _) = Scene();
        cli.Shell.AddWindow(0x6002, "npm run dev", "WindowsTerminal", 2);
        cli.Terminal.Tabs[0x6002] = [new(0, "PowerShell", false), new(1, "npm run dev", true)];
        cli.Terminal.Visible = h => cli.Shell.DescribeWindow(h)?.DesktopId == cli.Shell.GetDesktops().Single(d => d.IsCurrent).Id; // like Terminal

        var dryRun = cli.Run("tab", "focus", "terminal:0x6002:2", "--dry-run");
        Assert.Equal(0, dryRun.ExitCode);
        Assert.Contains("would switch to desktop 2", dryRun.Stdout);
        Assert.Empty(cli.Shell.Calls);

        var focus = cli.Run("tab", "focus", "terminal:0x6002:2", "--json");

        Assert.Equal(0, focus.ExitCode);
        Assert.Equal(["switch 2", "focus-window 0x6002"], cli.Shell.Calls);
        Assert.Equal(["select 0x6002 1"], cli.Terminal.Calls);
        Assert.Equal("npm run dev", focus.Json().GetProperty("data").GetProperty("tab").GetProperty("title").GetString());
    }

    [Fact]
    public void Show_of_a_partial_terminal_entry_does_not_claim_a_position()
    {
        var (cli, _) = Scene();
        cli.Shell.AddWindow(0x6002, "npm run dev", "WindowsTerminal", 2);

        var json = cli.Run("tab", "show", "terminal:0x6002:active", "--json").Json().GetProperty("data");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, json.GetProperty("index").ValueKind);

        var human = cli.Run("tab", "show", "terminal:0x6002:active");
        Assert.Contains("0x6002 (selected tab, position unknown)", human.Stdout);
        Assert.DoesNotContain("(tab 1)", human.Stdout);
    }

    [Fact]
    public void Exact_url_selects_only_the_tab_with_exactly_that_url()
    {
        var (cli, edge) = Scene();
        edge.AddWindow(3, 0x5003, 3, (31, "PR #89 files", "https://github.com/x/orion/pull/89/files"));

        var exact = cli.Run("tab", "list", "url=https://github.com/x/orion/pull/89", "--json").Json().GetProperty("data");
        Assert.Equal(["edge:12"], exact.EnumerateArray().Select(t => t.GetProperty("id").GetString()));

        var contains = cli.Run("tab", "list", "url:https://github.com/x/orion/pull/89", "--json").Json().GetProperty("data");
        Assert.Equal(2, contains.GetArrayLength());
    }

    [Fact]
    public void Focus_dry_run_reports_the_switch_without_doing_it()
    {
        var (cli, edge) = Scene();

        var result = cli.Run("tab", "focus", "edge:21", "--dry-run", "--json");

        Assert.Equal(0, result.ExitCode);
        var data = result.Json().GetProperty("data");
        Assert.True(data.GetProperty("dryRun").GetBoolean());
        Assert.True(data.GetProperty("switchedDesktop").GetBoolean());
        Assert.Empty(cli.Shell.Calls);
        Assert.Empty(edge.Calls);
    }

    [Fact]
    public void Rename_dry_run_fails_like_the_rename_when_the_tab_row_is_hidden()
    {
        var (cli, _) = Scene();
        cli.Shell.AddWindow(0x6003, "PowerShell", "WindowsTerminal", 1); // on this desktop, but no tab row

        var result = cli.Run("tab", "rename", "terminal:0x6003:1", "sandbox", "--dry-run");

        Assert.Equal(ExitCodes.Conflict, result.ExitCode);
        Assert.Contains("Always show tabs", result.Stderr);
        Assert.Empty(cli.Terminal.Calls);
    }

    [Fact]
    public void An_id_two_browser_instances_share_is_ambiguous_not_both_tabs()
    {
        var (cli, edge) = Scene();
        var beta = cli.Bridge.AddBrowser("edge"); // Edge Beta, or a second user-data folder: its own tab ids
        beta.AddWindow(7, 0x5007, 3, (11, "Bank - Statements", "https://bank.example/"));

        var single = cli.Run("tab", "close", "edge:11", "--yes");
        Assert.Equal(ExitCodes.Usage, single.ExitCode);
        Assert.Contains("same tab ids", single.Stderr);

        Assert.Equal(ExitCodes.Usage, cli.Run("tab", "close", "edge:12,edge:11", "--yes").ExitCode);
        Assert.Empty(edge.Calls);
        Assert.Empty(beta.Calls);
    }

    [Fact]
    public void A_failing_move_step_is_reported_next_to_the_steps_that_worked()
    {
        var (cli, _) = Scene();
        cli.Shell.Refusing.Add(0x6001);

        var result = cli.Run("tab", "move", "terminal:0x6001:1,terminal:0x6001:2,edge:21,edge:22", "Mail", "--json");

        Assert.Equal(ExitCodes.Conflict, result.ExitCode);
        var json = result.Json();
        Assert.False(json.GetProperty("ok").GetBoolean());
        Assert.Equal("0x5002", json.GetProperty("data").GetProperty("moves")[0].GetProperty("window").GetString());
        Assert.Equal("0x6001", json.GetProperty("data").GetProperty("failed")[0].GetProperty("move").GetProperty("window").GetString());
        Assert.Contains("cannot be moved", json.GetProperty("error").GetProperty("message").GetString());
        Assert.Equal(["move-window 0x5002 3"], cli.Shell.Calls);
    }

    [Fact]
    public void A_new_window_is_not_guessed_when_another_untitled_one_appears_at_the_same_time()
    {
        var (cli, edge) = Scene();
        edge.AfterMove = () =>
        {
            cli.Shell.RetitleWindow(0x9000, "Untitled - Microsoft Edge");
            cli.Shell.AddWindow(0x9100, "Something else - Microsoft Edge", "msedge", 1);
        };

        var result = cli.Run("tab", "move", "edge:12", "Mail");

        Assert.Equal(ExitCodes.Conflict, result.ExitCode);
        Assert.Contains("could not find that window", result.Stderr);
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void Rename_refuses_browser_tabs_and_needs_a_title_or_clear()
    {
        var (cli, _) = Scene();

        var browser = cli.Run("tab", "rename", "edge:11", "Jira");
        Assert.Equal(ExitCodes.Conflict, browser.ExitCode);
        Assert.Contains("group", browser.Stderr);

        Assert.Equal(ExitCodes.Usage, cli.Run("tab", "rename", "terminal:0x6001:2").ExitCode);
        Assert.Empty(cli.Terminal.Calls);
    }

    [Fact]
    public void Show_content_returns_the_last_lines_of_a_terminal_tab()
    {
        var (cli, _) = Scene();
        cli.Terminal.Text[(0x6001, 1)] = "PS E:\\sandbox> npm run dev\r\n\r\n  ready on http://localhost:5173\r\n  watching for changes\r\n";

        var json = cli.Run("tab", "show", "terminal:0x6001:2", "--content", "--lines", "2", "--json").Json();

        Assert.Equal("  ready on http://localhost:5173\n  watching for changes", json.GetProperty("data").GetProperty("content").GetString());
        Assert.False(cli.Run("tab", "show", "terminal:0x6001:2", "--json").Json().GetProperty("data").TryGetProperty("content", out _));
    }

    [Fact]
    public void Unknown_app_and_grouping_are_usage_errors()
    {
        var cli = new CliHarness();

        Assert.Equal(ExitCodes.Usage, cli.Run("tab", "list", "--app", "netscape").ExitCode);
        Assert.Equal(ExitCodes.Usage, cli.Run("tab", "list", "--group-by", "colour").ExitCode);
    }

    [Theory]
    [InlineData("title:")]
    [InlineData("url:")]
    [InlineData("domain:")]
    public void An_empty_selector_never_closes_every_tab(string token)
    {
        var (cli, edge) = Scene();

        var result = cli.Run("tab", "close", token, "--all", "--yes");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("nothing after the prefix", result.Stderr);
        Assert.Empty(edge.Calls);
    }

    [Fact]
    public void A_remembered_window_of_edge_beta_is_never_given_to_edge_stable()
    {
        var cli = new CliHarness();
        var stable = cli.Bridge.AddBrowser("edge");
        stable.BrowserProcessId = 100;
        stable.AddWindow(1, 0x5001, 1, (11, "Inbox", "https://mail.example/stable"));
        var beta = cli.Bridge.AddBrowser("edge"); // Edge Beta: also msedge, also "edge", its own window ids
        beta.BrowserProcessId = 200;
        beta.AddWindow(1, 0x7001, 2, (11, "Inbox", "https://mail.example/beta"));

        // A pair a run against Beta remembered: Beta's window 1 is 0x7001. Same title, same bounds.
        cli.Hints.Remember("edge", new Dictionary<int, nint> { [1] = 0x7001 });

        var tabs = cli.Run("tab", "list", "--app", "edge", "--json").Json().GetProperty("data").EnumerateArray().ToList();

        var windowOf = tabs.ToDictionary(t => t.GetProperty("url").GetString()!, t => t.GetProperty("window").GetString());
        Assert.Equal("0x5001", windowOf["https://mail.example/stable"]);
        Assert.Equal("0x7001", windowOf["https://mail.example/beta"]);
    }
}
