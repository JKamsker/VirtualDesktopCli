using System.Text.Json;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs.Terminal;

namespace Vd.Cli.Tests;

public sealed class LayoutCommandTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vd-tests", "layouts-" + Guid.NewGuid().ToString("N"));

    public LayoutCommandTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>
    /// Desktops 1 (unnamed, current), 2 "Work", 3 "Mail". Outlook 0x100 on Mail, VS Code 0x200 and 0x300 on Work,
    /// Spotify 0x400 pinned. Edge 0x5001 on desktop 1: Jira 11, PR 12, Docs 13. Edge 0x5002 on Work: Jira 21, Issues 22.
    /// Terminal 0x6001 on desktop 1 with tabs "PowerShell" and "npm run dev".
    /// </summary>
    private static (CliHarness Cli, FakeBrowser Edge) Scene(bool canPrompt = false)
    {
        var cli = new CliHarness { CanPrompt = canPrompt };
        var edge = cli.Bridge.AddBrowser("edge");
        edge.AddWindow(1, 0x5001, 1,
            (11, "BILL-316 Receipt - Jira", "https://northwind.atlassian.net/browse/BILL-316"),
            (12, "PR #89", "https://github.com/x/orion/pull/89"),
            (13, "Docs", "https://www.learn.microsoft.com/dotnet"));
        edge.AddWindow(2, 0x5002, 2,
            (21, "Board - Jira", "https://northwind.atlassian.net/board"),
            (22, "Issues", "https://github.com/x/orion/issues"));

        cli.Shell.AddWindow(0x6001, "PowerShell", "WindowsTerminal", 1);
        cli.Terminal.Tabs[0x6001] = [new(0, "PowerShell", true), new(1, "npm run dev", false)];
        return (cli, edge);
    }

    private const string Sorting = """
        version: 1
        desktops:
          - name: Main
            from: 1
            windows:
              - proc:olk
            tabs:
              - domain:learn.microsoft.com
          - name: Orion
            windows:
              - title:main.cs
            tabs:
              - domain:github.com
        terminal:
          - tab: terminal:0x6001:2
            title: sandbox dev server
        """;

    private string Write(string content, string name = "layout.vd.yaml")
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static List<string> Kinds(JsonElement data) =>
        data.GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("kind").GetString()!).ToList();

    private static Guid DesktopOf(CliHarness cli, nint handle) => cli.Shell.DescribeWindow(handle)!.DesktopId!.Value;

    private static Dictionary<int, List<int>> BrowserWindows(FakeBrowser edge) =>
        edge.List().Windows.ToDictionary(w => w.Id, w => w.Tabs.Select(t => t.Id).ToList());

    [Fact]
    public void Plan_lists_numbered_changes_in_apply_order_and_changes_nothing()
    {
        var (cli, _) = Scene();

        var result = cli.Run("layout", "plan", Write(Sorting), "--json");

        Assert.Equal(0, result.ExitCode);
        var data = result.Json().GetProperty("data");
        Assert.Equal(["desktop.create", "desktop.rename", "terminal.rename", "tab.move", "window.move", "window.move"], Kinds(data));
        var changes = data.GetProperty("changes");
        Assert.Equal("create desktop 'Orion'", changes[0].GetProperty("text").GetString());
        Assert.Equal("rename desktop 1 'Desktop 1' → 'Main'", changes[1].GetProperty("text").GetString());
        Assert.Equal("new-window", changes[3].GetProperty("mode").GetString());
        Assert.Equal(["edge:12", "edge:22"], changes[3].GetProperty("tabs").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal("0x100", changes[4].GetProperty("window").GetString());
        Assert.Equal(5, changes[4].GetProperty("number").GetInt32());
        Assert.Equal(1, data.GetProperty("inPlace").GetInt32()); // Docs is already on desktop 1
        Assert.Empty(cli.Timeline);
        Assert.Equal(0, cli.Journal.Saves);
    }

    [Fact]
    public void Plan_human_output_is_a_numbered_list_with_notes()
    {
        var (cli, _) = Scene();
        var path = Write(Sorting.Replace("      - proc:olk", "      - proc:olk\n      - proc:spotify\n      - proc:nothing"));

        var result = cli.Run("layout", "plan", path);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Changes (6)", result.Stdout);
        Assert.Contains("  1. create desktop 'Orion'", result.Stdout);
        Assert.Contains("  6. move window 0x200 Code", result.Stdout);
        Assert.Contains("shown on all desktops; skipped", result.Stdout);
        Assert.Contains("'proc:nothing' matches no window", result.Stdout);
    }

    [Fact]
    public void An_item_matched_by_rules_of_two_desktops_is_a_usage_error_naming_both_rules()
    {
        var (cli, _) = Scene();
        var path = Write("""
            desktops:
              - name: Work
                windows:
                  - proc:code
                tabs:
                  - domain:github.com
              - name: Mail
                windows:
                  - title:main.cs
                tabs:
                  - url:pull
            """);

        var result = cli.Run("layout", "plan", path);

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("2 items are matched by rules of two desktops", result.Stderr);
        Assert.Contains("0x200 Code", result.Stderr);
        Assert.Contains("'proc:code' (line 4, Work) and 'title:main.cs' (line 9, Mail)", result.Stderr);
        Assert.Contains("tab edge:12", result.Stderr);
        Assert.Contains("hint:", result.Stderr);
    }

    [Theory]
    [InlineData("desktops:\n  - name: Orion\n    from: 2\n  - name: Work\n", "both claim desktop 2")]
    [InlineData("desktops:\n  - name: Mail\n    from: 1\n", "desktop 3 is already called that")]
    [InlineData("desktops:\n  - name: Work\n  - name: work\n", "listed twice")]
    [InlineData("desktops:\n  - name: Work\nterminal:\n  - tab: edge:11\n    title: x\n", "only Windows Terminal tabs can be renamed")]
    public void Desktop_and_terminal_entries_that_cannot_work_are_usage_errors(string yaml, string message)
    {
        var (cli, _) = Scene();

        var result = cli.Run("layout", "plan", Write(yaml), "--json");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains(message, result.Json().GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public void A_missing_file_is_not_found_and_a_broken_one_names_the_line()
    {
        var (cli, _) = Scene();

        Assert.Equal(ExitCodes.NotFound, cli.Run("layout", "plan", Path.Combine(_folder, "nope.vd.yaml")).ExitCode);

        var broken = cli.Run("layout", "apply", Write("desktops:\n  - name: Work\n    windows:\n      - proc:code\n    tabz: []\n"), "--yes", "--json");
        Assert.Equal(ExitCodes.Usage, broken.ExitCode);
        Assert.Contains("line 5: unknown key 'tabz'", broken.Json().GetProperty("error").GetProperty("message").GetString());
        Assert.Empty(cli.Timeline);
    }

    [Fact]
    public void Apply_journals_each_change_before_making_it_in_plan_order()
    {
        var (cli, _) = Scene();

        var result = cli.Run("layout", "apply", Write(Sorting), "--yes", "--json");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(
        [
            "journal: desktop.create pending", "shell: create Orion", "journal: desktop.create done",
            "journal: desktop.rename pending", "shell: rename 1 Main", "journal: desktop.rename done",
            "journal: terminal.rename pending", "terminal: rename 0x6001 1 sandbox dev server", "journal: terminal.rename done",
            "journal: tab.move pending", "edge: move 12,22 -> new", "shell: move-window 0x9000 4", "journal: tab.move done",
            "journal: window.move pending", "shell: move-window 0x100 1", "journal: window.move done",
            "journal: window.move pending", "shell: move-window 0x200 4", "journal: window.move done",
        ], cli.Timeline);

        var data = result.Json().GetProperty("data");
        Assert.Equal("layout.apply", data.GetProperty("action").GetString());
        Assert.False(data.GetProperty("dryRun").GetBoolean());
        Assert.Equal(0, data.GetProperty("failed").GetArrayLength());
        Assert.All(data.GetProperty("changes").EnumerateArray(), c => Assert.Equal("done", c.GetProperty("status").GetString()));

        var journal = cli.Journal.Get(data.GetProperty("journal").GetString()!);
        Assert.Equal(6, journal.Done);
        Assert.Equal(FakeShell.Id(3), journal.Steps[4].FromDesktopId); // Outlook came from Mail
        Assert.Equal("npm run dev", journal.Steps[2].OldTitle);
        Assert.Equal(1, journal.Steps[3].Tabs!.Single(t => t.TabId == 12).WindowId);
    }

    [Fact]
    public void Apply_human_output_names_the_journal_and_the_undo_command()
    {
        var (cli, _) = Scene();

        var result = cli.Run("layout", "apply", Write(Sorting), "--yes");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Applied 6 of 6 changes", result.Stdout);
        Assert.Contains("vd layout rollback", result.Stdout);
        Assert.Contains("20261210-000001", result.Stdout);
        Assert.Contains("  4. move tabs edge:12,edge:22 (2 tabs, new window) → Orion", result.Stdout);
    }

    [Fact]
    public void Apply_keeps_the_user_on_the_desktop_they_were_viewing()
    {
        var (cli, edge) = Scene();
        edge.AfterMove = () => cli.Shell.SwitchToDesktop(FakeShell.Id(2), animate: false); // Windows followed the new window

        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);

        Assert.Equal(1, cli.Shell.CurrentNumber);
        Assert.Equal("shell: switch 1", cli.Timeline[^1]);
    }

    [Fact]
    public void Dry_run_changes_nothing_writes_no_journal_and_never_prompts()
    {
        var (cli, _) = Scene();

        var result = cli.Run("layout", "apply", Write(Sorting), "--dry-run", "--json");

        Assert.Equal(0, result.ExitCode);
        var data = result.Json().GetProperty("data");
        Assert.True(data.GetProperty("dryRun").GetBoolean());
        Assert.Equal(6, data.GetProperty("changes").GetArrayLength());
        Assert.True(data.GetProperty("journal").ValueKind == JsonValueKind.Null);
        Assert.Empty(cli.Timeline);
        Assert.Equal(0, cli.Journal.Saves);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Apply_without_yes_refuses_when_it_cannot_prompt(bool json)
    {
        var (cli, _) = Scene();
        string[] args = json ? ["layout", "apply", Write(Sorting), "--json"] : ["layout", "apply", Write(Sorting)];

        var result = cli.Run(args);

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        if (json)
            Assert.Equal("interaction_required", result.Json().GetProperty("error").GetProperty("kind").GetString());
        else
            Assert.Contains("--yes", result.Stderr);
        Assert.Empty(cli.Timeline);
        Assert.Equal(0, cli.Journal.Saves);
    }

    [Theory]
    [InlineData("n", ExitCodes.Cancelled)]
    [InlineData("y", ExitCodes.Success)]
    public void On_a_terminal_apply_shows_the_plan_then_asks(string answer, int exitCode)
    {
        var cli = new CliHarness { CanPrompt = true, PromptAnswer = answer };
        var path = Write("desktops:\n  - name: Mail\n    windows:\n      - proc:code\n");

        var result = cli.Run("layout", "apply", path);

        Assert.Equal(exitCode, result.ExitCode);
        Assert.Contains("1. move window 0x200 Code", result.Stdout);
        Assert.Contains("Apply 2 changes?", result.Stderr);
        Assert.Equal(answer == "y" ? 6 : 0, cli.Timeline.Count); // 2 changes: pending, move, done each
    }

    [Fact]
    public void Quiet_needs_yes_too_and_a_layout_that_already_matches_needs_no_confirmation()
    {
        var (cli, _) = Scene(canPrompt: true);

        Assert.Equal(ExitCodes.Usage, cli.Run("layout", "apply", Write(Sorting), "--quiet").ExitCode);

        var noop = cli.Run("layout", "apply", Write("desktops:\n  - name: Work\n    windows:\n      - proc:code\n"));
        Assert.Equal(0, noop.ExitCode);
        Assert.Contains("already matches", noop.Stdout);
        Assert.Equal(0, cli.Journal.Saves);
    }

    [Fact]
    public void Rollback_restores_windows_tabs_titles_names_and_removes_the_empty_created_desktop()
    {
        var (cli, edge) = Scene();
        var before = BrowserWindows(edge);
        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);
        Assert.Equal(4, cli.Shell.GetDesktops().Count);
        cli.Timeline.Clear();

        var result = cli.Run("layout", "rollback", "--yes", "--json");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["Desktop 1", "Work", "Mail"], cli.Shell.GetDesktops().Select(d => d.DisplayName));
        Assert.Null(cli.Shell.GetDesktops()[0].Name);
        Assert.Equal(FakeShell.Id(2), DesktopOf(cli, 0x200));
        Assert.Equal(FakeShell.Id(3), DesktopOf(cli, 0x100));
        Assert.Equal("npm run dev", cli.Terminal.Tabs[0x6001][1].Title);
        Assert.Null(cli.Shell.DescribeWindow(0x9000)); // the window vd opened for the tabs closed with its last tab

        var after = BrowserWindows(edge);
        Assert.Equal(before.Keys, after.Keys);
        Assert.Equal(before[1].Order(), after[1].Order()); // tabs come back at the end of their window
        Assert.Equal(before[2].Order(), after[2].Order());

        // Reverse order: windows first, the created desktop last.
        Assert.Equal("shell: move-window 0x200 2", cli.Timeline[0]);
        Assert.Equal("shell: remove 4 fallback 3", cli.Timeline.Last(c => c.StartsWith("shell:", StringComparison.Ordinal)));
        Assert.StartsWith("journal:", cli.Timeline[^1]); // then the journal is marked rolled back

        var data = result.Json().GetProperty("data");
        Assert.Equal(7, data.GetProperty("undone").GetArrayLength()); // tabs from two windows are two undo steps
        Assert.Equal(0, data.GetProperty("failed").GetArrayLength());
        Assert.NotNull(cli.Journal.List()[0].RolledBackAt);
    }

    [Fact]
    public void Rollback_keeps_a_created_desktop_that_is_not_empty()
    {
        var (cli, _) = Scene();
        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);
        cli.Shell.AddWindow(0x700, "Untitled - Notepad", "notepad", 4); // the user started working there

        var result = cli.Run("layout", "rollback", "--yes");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["Desktop 1", "Work", "Mail", "Orion"], cli.Shell.GetDesktops().Select(d => d.DisplayName));
        Assert.Contains("It is kept: 1 window is still on it.", result.Stdout);
        Assert.DoesNotContain(cli.Timeline, c => c.StartsWith("shell: remove", StringComparison.Ordinal));
    }

    [Fact]
    public void A_failing_change_is_reported_the_rest_is_applied_and_rollback_still_works()
    {
        var (cli, _) = Scene();
        cli.Shell.Refusing.Add(0x100);

        var apply = cli.Run("layout", "apply", Write(Sorting), "--yes", "--json");

        Assert.Equal(ExitCodes.Conflict, apply.ExitCode);
        var json = apply.Json();
        Assert.False(json.GetProperty("ok").GetBoolean());
        var data = json.GetProperty("data");
        var failed = Assert.Single(data.GetProperty("failed").EnumerateArray());
        Assert.Equal("0x100", failed.GetProperty("change").GetProperty("window").GetString());
        Assert.Contains("cannot be moved", failed.GetProperty("reason").GetString());
        Assert.Equal(FakeShell.Id(3), DesktopOf(cli, 0x100));
        Assert.Equal("Orion", cli.Shell.DescribeWindow(0x200)!.DesktopName); // the change after it still ran
        var journalId = data.GetProperty("journal").GetString()!;
        Assert.Equal(1, cli.Journal.Get(journalId).Failed);

        var rollback = cli.Run("layout", "rollback", "--yes", "--json");

        Assert.Equal(0, rollback.ExitCode);
        Assert.Equal(3, cli.Shell.GetDesktops().Count);
        Assert.Equal(FakeShell.Id(2), DesktopOf(cli, 0x200));
        Assert.Contains(rollback.Json().GetProperty("data").GetProperty("skipped").EnumerateArray(),
            s => s.GetProperty("outcome").GetString() == "in-place" && s.GetProperty("kind").GetString() == "window.move");
    }

    [Fact]
    public void Rollback_dry_run_previews_and_changes_nothing()
    {
        var (cli, _) = Scene();
        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);
        cli.Timeline.Clear();

        var result = cli.Run("layout", "rollback", "--dry-run", "--json");

        Assert.Equal(0, result.ExitCode);
        var undone = result.Json().GetProperty("data").GetProperty("undone").EnumerateArray().ToList();
        Assert.All(undone, u => Assert.Equal("would-undo", u.GetProperty("outcome").GetString()));
        Assert.Contains(undone, u => u.GetProperty("kind").GetString() == "desktop.create"); // empty once the rest is undone
        Assert.Empty(cli.Timeline);
        Assert.Null(cli.Journal.List()[0].RolledBackAt);
    }

    [Fact]
    public void Rollback_needs_yes_when_it_cannot_prompt_and_something_to_roll_back()
    {
        var (cli, _) = Scene();

        Assert.Equal(ExitCodes.NotFound, cli.Run("layout", "rollback", "--yes").ExitCode);

        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);
        cli.Timeline.Clear();
        var refused = cli.Run("layout", "rollback");
        Assert.Equal(ExitCodes.Usage, refused.ExitCode);
        Assert.Contains("--yes", refused.Stderr);
        Assert.Empty(cli.Timeline);

        Assert.Equal(0, cli.Run("layout", "rollback", "--yes").ExitCode);
        Assert.Equal(ExitCodes.NotFound, cli.Run("layout", "rollback", "--yes").ExitCode); // nothing left to roll back
    }

    [Fact]
    public void Tabs_split_from_a_window_that_closed_come_back_together_in_a_new_window()
    {
        var (cli, edge) = Scene();
        var path = Write("""
            desktops:
              - name: Work
                tabs:
                  - edge:11
              - name: Mail
                tabs:
                  - edge:12,edge:13
            """);

        Assert.Equal(0, cli.Run("layout", "apply", path, "--yes").ExitCode);
        Assert.Equal(["move 11 -> 2", "move 12,13 -> new"], edge.Calls);
        Assert.Null(cli.Shell.DescribeWindow(0x5001)); // its last tabs left

        Assert.Equal(0, cli.Run("layout", "rollback", "--yes").ExitCode);

        var restored = edge.List().Windows.Single(w => w.Tabs.Any(t => t.Id == 11));
        Assert.Equal([12, 13, 11], restored.Tabs.Select(t => t.Id));
        Assert.Equal([21, 22], BrowserWindows(edge)[2]);
        var handle = cli.Hints.Known["edge"][restored.Id];
        Assert.Equal(FakeShell.Id(1), DesktopOf(cli, handle));
    }

    [Fact]
    public void Tab_rules_win_over_a_window_rule_for_the_tabs_they_match()
    {
        var (cli, edge) = Scene();
        var path = Write("""
            desktops:
              - name: Mail
                windows:
                  - proc:msedge
              - name: Work
                tabs:
                  - domain:atlassian.net
            """);

        var plan = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");
        Assert.Equal(["tab.move", "window.move", "window.move"], Kinds(plan));

        Assert.Equal(0, cli.Run("layout", "apply", path, "--yes").ExitCode);

        // The Jira tabs leave first, into their own window on Work, because Work's Edge window moves to Mail.
        Assert.Equal(["move 11,21 -> new"], edge.Calls);
        Assert.Equal(FakeShell.Id(2), DesktopOf(cli, 0x9000));
        Assert.Equal(FakeShell.Id(3), DesktopOf(cli, 0x5001));
        Assert.Equal(FakeShell.Id(3), DesktopOf(cli, 0x5002));
    }

    [Fact]
    public void A_window_whose_every_tab_is_placed_by_tab_rules_is_not_moved_by_its_window_rule()
    {
        var (cli, edge) = Scene();
        var path = Write("""
            desktops:
              - name: Work
                windows:
                  - proc:msedge
              - name: Mail
                tabs:
                  - window:0x5002
            """);

        var result = cli.Run("layout", "plan", path, "--json");

        var data = result.Json().GetProperty("data");
        var changes = data.GetProperty("changes").EnumerateArray().ToList();
        Assert.Equal("whole-window", changes[0].GetProperty("mode").GetString());
        Assert.Equal("0x5002", changes[0].GetProperty("window").GetString());
        Assert.Equal("0x5001", changes[1].GetProperty("window").GetString());
        Assert.Equal(2, changes.Count);
        Assert.Contains(data.GetProperty("notes").EnumerateArray(), n => n.GetProperty("kind").GetString() == "tab-rules");
        Assert.Empty(edge.Calls);
    }

    [Fact]
    public void Own_window_tabs_get_a_window_of_their_own_once_and_then_stay_put()
    {
        var (cli, edge) = Scene();
        var path = Write("""
            desktops:
              - name: Work
                tabs:
                  - match: domain:github.com
                    window: own
            """);

        var plan = cli.Run("layout", "plan", path);
        Assert.Contains("(2 tabs, own window) → Work", plan.Stdout);

        Assert.Equal(0, cli.Run("layout", "apply", path, "--yes").ExitCode);
        Assert.Equal(["move 12,22 -> new"], edge.Calls);
        Assert.Equal(FakeShell.Id(2), DesktopOf(cli, 0x9000));

        var again = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");
        Assert.Equal(0, again.GetProperty("changes").GetArrayLength());
        Assert.Equal(2, again.GetProperty("inPlace").GetInt32());
    }

    [Fact]
    public void Order_option_reorders_desktops_and_rollback_puts_them_back()
    {
        var cli = new CliHarness();
        var path = Write("""
            desktops:
              - name: Mail
              - name: Work
            options:
              order: true
            """);

        var plan = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");
        Assert.Equal(["desktop.move", "desktop.move"], Kinds(plan));

        Assert.Equal(0, cli.Run("layout", "apply", path, "--yes").ExitCode);
        Assert.Equal(["Mail", "Work", "Desktop 3"], cli.Shell.GetDesktops().Select(d => d.DisplayName));

        Assert.Equal(0, cli.Run("layout", "rollback", "--yes").ExitCode);
        Assert.Equal(["Desktop 1", "Work", "Mail"], cli.Shell.GetDesktops().Select(d => d.DisplayName));
    }

    [Fact]
    public void Others_sweeps_unmatched_windows_but_not_pinned_or_placed_ones()
    {
        var cli = new CliHarness();
        var path = Write("""
            desktops:
              - name: Work
                windows:
                  - title:main.cs
              - name: Archive
            options:
              others: Archive
            """);

        var data = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");

        var moved = data.GetProperty("changes").EnumerateArray()
            .Where(c => c.GetProperty("kind").GetString() == "window.move")
            .Select(c => c.GetProperty("window").GetString())
            .ToList();
        Assert.Equal(["0x100", "0x300"], moved.Order());
        Assert.Equal("desktop.create", Kinds(data)[0]);
    }

    [Fact]
    public void Terminal_tabs_on_other_desktops_are_notes_not_changes()
    {
        var (cli, _) = Scene();
        cli.Shell.AddWindow(0x6002, "npm run dev", "WindowsTerminal", 2);
        var path = Write("""
            terminal:
              - tab: terminal:0x6002:active
                title: dev server
              - tab: terminal:0x6001:1
                title: PowerShell
            """);

        var data = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");

        Assert.Equal(0, data.GetProperty("changes").GetArrayLength());
        Assert.Equal(1, data.GetProperty("inPlace").GetInt32()); // tab 1 already has that title
        var note = Assert.Single(data.GetProperty("notes").EnumerateArray());
        Assert.Contains("is on desktop 2", note.GetProperty("message").GetString());
        Assert.Equal(2, note.GetProperty("line").GetInt32());
    }

    [Theory]
    [InlineData("today.vd.yaml")]
    [InlineData("today.json")]
    public void Save_then_plan_is_a_no_op(string name)
    {
        var (cli, _) = Scene();
        var path = Path.Combine(_folder, name);

        var save = cli.Run("layout", "save", path, "--json");

        Assert.Equal(0, save.ExitCode);
        Assert.Equal(string.Empty, save.Stderr);
        var data = save.Json().GetProperty("data");
        Assert.Equal(3, data.GetProperty("desktops").GetInt32());
        Assert.Equal(5, data.GetProperty("tabs").GetInt32());

        var text = File.ReadAllText(path);
        Assert.Contains("proc:olk", text);
        Assert.Contains("proc:Code", text);
        Assert.Contains("url:https://github.com/x/orion/pull/89", text);
        Assert.DoesNotContain("Spotify", text);
        Assert.DoesNotContain("msedge", text); // connected browsers are placed by their tabs

        var plan = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");
        Assert.Equal(0, plan.GetProperty("changes").GetArrayLength());
        Assert.Empty(cli.Timeline);
    }

    [Fact]
    public void Save_uses_titles_or_handles_when_an_app_spreads_over_desktops()
    {
        var cli = new CliHarness();
        cli.Shell.AddWindow(0x800, "main.cs", "Code", 3); // a second Code window, on Mail, whose title is part of another's
        var path = Path.Combine(_folder, "spread.vd.yaml");

        Assert.Equal(0, cli.Run("layout", "save", path).ExitCode);

        var text = File.ReadAllText(path);
        Assert.DoesNotContain("proc:Code", text);
        Assert.Contains("title:notes.md - Visual Studio Code", text);
        Assert.Contains("title:main.cs - Visual Studio Code", text);
        Assert.Contains("0x800", text); // "title:main.cs" would match the Work window too
        Assert.Equal(0, cli.Run("layout", "plan", path, "--json").Json().GetProperty("data").GetProperty("changes").GetArrayLength());
    }

    [Fact]
    public void Save_refuses_to_overwrite_without_force()
    {
        var cli = new CliHarness();
        var path = Write("keep me");

        var refused = cli.Run("layout", "save", path);
        Assert.Equal(ExitCodes.Conflict, refused.ExitCode);
        Assert.Contains("--force", refused.Stderr);
        Assert.Equal("keep me", File.ReadAllText(path));

        Assert.Equal(0, cli.Run("layout", "save", path, "--force").ExitCode);
        Assert.Contains("desktops:", File.ReadAllText(path));
    }

    [Fact]
    public void History_lists_applies_and_whether_they_were_rolled_back()
    {
        var (cli, _) = Scene();
        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);

        var item = cli.Run("layout", "history", "--json").Json().GetProperty("data")[0];
        Assert.Equal(6, item.GetProperty("changes").GetInt32());
        Assert.Equal(0, item.GetProperty("failed").GetInt32());
        Assert.False(item.GetProperty("rolledBack").GetBoolean());

        Assert.Equal(0, cli.Run("layout", "rollback", "--yes").ExitCode);
        Assert.True(cli.Run("layout", "history", "--json").Json().GetProperty("data")[0].GetProperty("rolledBack").GetBoolean());
        Assert.Contains("layout.vd.yaml", cli.Run("layout", "history").Stdout);
    }

    [Fact]
    public void Unconnected_browsers_are_a_note_when_the_layout_has_tab_rules()
    {
        var (cli, _) = Scene();
        cli.Shell.AddWindow(0x7001, "Something - Mozilla Firefox", "firefox", 1);

        var data = cli.Run("layout", "plan", Write(Sorting), "--json").Json().GetProperty("data");

        Assert.Contains(data.GetProperty("notes").EnumerateArray(), n => n.GetProperty("message").GetString()!.Contains("vd setup firefox"));
    }

    [Fact]
    public void The_file_journal_keeps_the_newest_twenty_and_survives_a_round_trip()
    {
        var folder = Path.Combine(_folder, "journal");
        var journal = new Vd.Cli.Layouts.FileLayoutJournal(folder);
        var time = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);

        for (var i = 0; i < 22; i++)
        {
            var id = journal.NewId(time);
            journal.Save(new Vd.Cli.Layouts.LayoutJournalRecord
            {
                Id = id,
                Time = time.AddSeconds(i),
                File = "x.vd.yaml",
                Steps = [new() { Kind = "window.move", Status = "done", Window = 0x200, FromDesktopId = FakeShell.Id(2) }],
            });
        }

        var records = journal.List();
        Assert.Equal(20, records.Count);
        Assert.Equal(0x200, records[0].Steps[0].Window);
        Assert.Equal(FakeShell.Id(2), records[0].Steps[0].FromDesktopId);
        Assert.Equal(20, Directory.GetFiles(folder, "*.json").Length);
    }
}
