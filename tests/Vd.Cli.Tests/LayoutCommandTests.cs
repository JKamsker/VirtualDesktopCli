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
    public void Rollback_keeps_a_created_desktop_that_is_not_empty_and_removes_it_on_a_later_rollback()
    {
        var (cli, _) = Scene();
        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);
        cli.Shell.AddWindow(0x700, "Untitled - Notepad", "notepad", 4); // the user started working there

        var result = cli.Run("layout", "rollback", "--yes");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["Desktop 1", "Work", "Mail", "Orion"], cli.Shell.GetDesktops().Select(d => d.DisplayName));
        Assert.Contains("It is kept for now: 1 window is still on it.", result.Stdout);
        Assert.Contains("vd layout rollback 20261210-000001", result.Stdout);
        Assert.DoesNotContain(cli.Timeline, c => c.StartsWith("shell: remove", StringComparison.Ordinal));
        Assert.Null(cli.Journal.List()[0].RolledBackAt); // not done yet

        // Once the window is gone, a plain rollback picks the same journal and finishes it.
        cli.Shell.RemoveWindow(0x700);
        var again = cli.Run("layout", "rollback", "--yes", "--json");
        Assert.Equal(0, again.ExitCode);
        Assert.Equal("20261210-000001", again.Json().GetProperty("data").GetProperty("journal").GetString());
        Assert.Equal(["Desktop 1", "Work", "Mail"], cli.Shell.GetDesktops().Select(d => d.DisplayName));
        Assert.NotNull(cli.Journal.List()[0].RolledBackAt);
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
        Assert.Contains("url=https://github.com/x/orion/pull/89", text);
        Assert.Contains(FakeShell.Id(1).ToString(), text); // the unnamed desktop is claimed by id
        Assert.DoesNotContain("Spotify", text);
        Assert.DoesNotContain("msedge", text); // connected browsers are placed by their tabs

        var plan = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");
        Assert.Equal(0, plan.GetProperty("changes").GetArrayLength());
        Assert.Empty(cli.Timeline);
    }

    /// <summary>Every window and tab rule of a layout file.</summary>
    private static List<string> Rules(string path) => Vd.Cli.Layouts.LayoutParser.Load(path).Desktops
        .SelectMany(d => d.Windows.Select(w => w.Match).Concat(d.Tabs.Select(t => t.Match)))
        .ToList();

    [Fact]
    public void Save_strips_app_suffixes_and_leaves_out_windows_without_a_lasting_title()
    {
        var cli = new CliHarness();
        cli.Shell.AddWindow(0x800, "main.cs", "Code", 3); // a second Code window, on Mail, whose title is part of another's
        var path = Path.Combine(_folder, "spread.vd.yaml");

        var save = cli.Run("layout", "save", path, "--json");

        Assert.Equal(0, save.ExitCode);
        var rules = Rules(path);
        Assert.DoesNotContain("proc:Code", rules);
        Assert.Contains("proc:Code&title:notes.md", rules); // scoped to its app
        Assert.Contains("proc:Code&title:main.cs - Visual Studio Code", rules); // "…&title:main.cs" would match 0x800 too
        Assert.DoesNotContain(rules, r => r.StartsWith("0x", StringComparison.Ordinal)); // never a handle
        Assert.Equal(1, save.Json().GetProperty("data").GetProperty("unsaved").GetInt32());
        Assert.Contains("#   window 0x800 Code 'main.cs'", File.ReadAllText(path)); // named in the header instead
        Assert.Equal(0, cli.Run("layout", "plan", path, "--json").Json().GetProperty("data").GetProperty("changes").GetArrayLength());
    }

    [Fact]
    public void Save_writes_no_volatile_rules_and_planning_the_file_is_still_a_no_op()
    {
        var (cli, edge) = Scene();
        edge.AddWindow(3, 0x5003, 3,
            (31, "vd - Search", "https://www.bing.com/search?q=vd&cvid=0123456789ABCDEF&form=QBLH"),
            (32, "New tab", "edge://newtab/"));
        cli.Shell.AddWindow(0x810, "⠋ fix the bug - Claude", "claude", 2);     // spinner glyph in front
        cli.Shell.AddWindow(0x811, "✳ refactor session", "claude", 3);
        cli.Shell.AddWindow(0x820, "Reading List — Mozilla Firefox", "firefox", 1); // title of its active tab
        cli.Shell.AddWindow(0x821, "Inbox — Mozilla Firefox", "firefox", 2);
        cli.Shell.AddWindow(0x6002, "PowerShell", "WindowsTerminal", 2);            // title follows the selected tab
        cli.Shell.AddWindow(0x830, "Downloads – File Explorer", "explorer", 1);
        cli.Shell.AddWindow(0x831, "Invoices – File Explorer", "explorer", 3);
        var path = Path.Combine(_folder, "volatile.vd.yaml");

        var save = cli.Run("layout", "save", path, "--json");

        Assert.Equal(0, save.ExitCode);
        var rules = Rules(path);
        Assert.Contains("proc:claude&title:fix the bug - Claude", rules);
        Assert.Contains("proc:claude&title:refactor session", rules);
        Assert.Contains("proc:explorer&title:Downloads", rules);
        Assert.Contains("proc:explorer&title:Invoices", rules);
        Assert.Contains("url:https://www.bing.com/search", rules); // without the tracking query, still only this tab
        Assert.Contains("url=https://github.com/x/orion/pull/89", rules);
        Assert.DoesNotContain(rules, r => r.Contains("newtab", StringComparison.Ordinal));
        Assert.DoesNotContain(rules, r => r.Contains("Firefox", StringComparison.Ordinal) || r.Contains("PowerShell", StringComparison.Ordinal));
        Assert.DoesNotContain(rules, r => r.StartsWith("0x", StringComparison.Ordinal) || r.StartsWith("edge:", StringComparison.Ordinal));
        Assert.DoesNotContain(rules, r => r.Contains('⠋') || r.Contains('✳'));

        var data = save.Json().GetProperty("data");
        Assert.Equal(4, data.GetProperty("unsaved").GetInt32()); // two Firefox and two Terminal windows
        Assert.Contains(data.GetProperty("notes").EnumerateArray(), n => n.GetProperty("message").GetString()!.StartsWith("Not saved: 4", StringComparison.Ordinal));
        Assert.Equal(0, cli.Run("layout", "plan", path, "--json").Json().GetProperty("data").GetProperty("changes").GetArrayLength());
    }

    [Fact]
    public void Save_never_writes_a_bare_proc_rule_for_host_processes()
    {
        var cli = new CliHarness();
        cli.Shell.AddWindow(0x840, "Settings", "ApplicationFrameHost", 3);   // every Store app runs in ApplicationFrameHost
        cli.Shell.AddWindow(0x841, "Calculator", "ApplicationFrameHost", 3);
        cli.Shell.AddWindow(0x842, "Minecraft Launcher", "javaw", 2);
        var path = Path.Combine(_folder, "hosts.vd.yaml");

        Assert.Equal(0, cli.Run("layout", "save", path).ExitCode);

        var rules = Rules(path);
        Assert.DoesNotContain("proc:ApplicationFrameHost", rules);
        Assert.DoesNotContain("proc:javaw", rules);
        Assert.Contains("proc:ApplicationFrameHost&title:Settings", rules);
        Assert.Contains("proc:ApplicationFrameHost&title:Calculator", rules);
        Assert.Contains("proc:javaw&title:Minecraft Launcher", rules);
        Assert.Contains("proc:olk", rules); // ordinary apps still save as the whole app
        Assert.Equal(0, cli.Run("layout", "plan", path, "--json").Json().GetProperty("data").GetProperty("changes").GetArrayLength());
    }

    [Fact]
    public void Save_says_an_unconnected_browser_is_saved_by_app_only_when_it_wrote_that_rule()
    {
        var (cli, _) = Scene();
        cli.Shell.AddWindow(0x7001, "Something - Mozilla Firefox", "firefox", 1);
        var together = Path.Combine(_folder, "together.vd.yaml");

        var notes = cli.Run("layout", "save", together, "--json").Json().GetProperty("data").GetProperty("notes").EnumerateArray()
            .Select(n => n.GetProperty("message").GetString()!).ToList();
        Assert.Contains("proc:firefox", Rules(together));
        Assert.Contains(notes, n => n.StartsWith("Firefox is not connected", StringComparison.Ordinal) && n.Contains("only by app"));

        cli.Shell.AddWindow(0x7002, "Other - Mozilla Firefox", "firefox", 2); // spread over two desktops: no rule at all
        var spread = Path.Combine(_folder, "spread.vd.yaml");
        notes = cli.Run("layout", "save", spread, "--json").Json().GetProperty("data").GetProperty("notes").EnumerateArray()
            .Select(n => n.GetProperty("message").GetString()!).ToList();
        Assert.DoesNotContain(Rules(spread), r => r.Contains("firefox", StringComparison.OrdinalIgnoreCase));
        var note = Assert.Single(notes, n => n.StartsWith("Firefox is not connected", StringComparison.Ordinal));
        Assert.DoesNotContain("only by app", note);
        Assert.Contains("vd setup firefox", note);
    }

    [Fact]
    public void Save_quotes_and_disambiguates_desktop_names_so_the_file_reads_back()
    {
        var cli = new CliHarness();
        cli.Shell.RenameDesktop(FakeShell.Id(1), "null");
        cli.Shell.RenameDesktop(FakeShell.Id(3), "Work"); // two desktops called Work
        var path = Path.Combine(_folder, "names.vd.yaml");

        var save = cli.Run("layout", "save", path);

        Assert.Equal(0, save.ExitCode);
        var file = Vd.Cli.Layouts.LayoutParser.Load(path);
        Assert.Equal(["null", "Work", "Work"], file.Desktops.Select(d => d.Name));
        Assert.Equal([FakeShell.Id(2).ToString(), FakeShell.Id(3).ToString()], file.Desktops.Skip(1).Select(d => d.From));
        Assert.Equal(0, cli.Run("layout", "plan", path, "--json").Json().GetProperty("data").GetProperty("changes").GetArrayLength());
    }

    [Fact]
    public void Unnamed_desktops_match_by_id_not_by_their_generated_name_and_case_never_causes_a_rename()
    {
        var cli = new CliHarness();

        // "Desktop 1" is only the position of an unnamed desktop: a new desktop of that name is created.
        var byName = cli.Run("layout", "plan", Write("desktops:\n  - name: Desktop 1\n"), "--json").Json().GetProperty("data");
        Assert.Equal(["desktop.create"], Kinds(byName));

        // Claimed by id it is found wherever it is, and stays unnamed.
        cli.Shell.MoveDesktop(FakeShell.Id(1), 2);
        var byId = cli.Run("layout", "plan", Write($"desktops:\n  - name: Desktop 1\n    from: {FakeShell.Id(1)}\n"), "--json").Json().GetProperty("data");
        Assert.Equal(0, byId.GetProperty("changes").GetArrayLength());

        var otherCase = cli.Run("layout", "plan", Write("desktops:\n  - name: work\n  - name: MAIL\n"), "--json").Json().GetProperty("data");
        Assert.Equal(0, otherCase.GetProperty("changes").GetArrayLength());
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

    [Fact]
    public void The_file_journal_reserves_each_id_so_two_applies_in_one_second_never_share_one()
    {
        var journal = new Vd.Cli.Layouts.FileLayoutJournal(Path.Combine(_folder, "journal"));
        var time = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);

        var first = journal.NewId(time);
        var second = journal.NewId(time);

        Assert.NotEqual(first, second);
        Assert.True(File.Exists(Path.Combine(journal.Directory, first + ".json")));
        Assert.Empty(journal.List()); // a reserved id is not a journal yet
    }

    [Fact]
    public void A_rollback_that_has_to_wait_for_a_browser_keeps_its_journal_first_in_line()
    {
        var (cli, edge) = Scene();
        var before = BrowserWindows(edge);
        Assert.Equal(0, cli.Run("layout", "apply", Write("desktops:\n  - name: Mail\n    windows:\n      - title:notes.md\n", "older.vd.yaml"), "--yes").ExitCode);
        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);
        cli.Bridge.Browsers.Clear(); // Edge still runs, but its extension is not connected right now

        var first = cli.Run("layout", "rollback", "--yes", "--json");

        Assert.Equal(0, first.ExitCode);
        var data = first.Json().GetProperty("data");
        Assert.Equal("20261210-000002", data.GetProperty("journal").GetString());
        var blocked = data.GetProperty("blocked").EnumerateArray().ToList();
        Assert.Contains(blocked, b => b.GetProperty("kind").GetString() == "tab.move");
        Assert.All(blocked, b => Assert.Contains("vd layout rollback 20261210-000002", b.GetProperty("reason").GetString()));
        Assert.Contains("cannot be undone yet", first.Json().GetProperty("meta").GetProperty("warnings")[0].GetString());
        Assert.Null(cli.Journal.Get("20261210-000002").RolledBackAt);
        Assert.Equal(FakeShell.Id(3), DesktopOf(cli, 0x300)); // the older, unrelated apply is untouched

        // Connected again, a plain rollback retries the same journal, not the older one.
        cli.Bridge.Browsers.Add(edge);
        var second = cli.Run("layout", "rollback", "--yes", "--json");

        Assert.Equal(0, second.ExitCode);
        Assert.Equal("20261210-000002", second.Json().GetProperty("data").GetProperty("journal").GetString());
        Assert.Equal(before[1].Order(), BrowserWindows(edge)[1].Order());
        Assert.Equal(3, cli.Shell.GetDesktops().Count);
        Assert.NotNull(cli.Journal.Get("20261210-000002").RolledBackAt);
        Assert.Null(cli.Journal.Get("20261210-000001").RolledBackAt);
        Assert.Equal(FakeShell.Id(3), DesktopOf(cli, 0x300));
    }

    [Fact]
    public void Rollback_leaves_a_window_alone_whose_handle_now_belongs_to_another_window()
    {
        var (cli, _) = Scene();
        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);
        Assert.Equal(10, cli.Journal.List()[0].Steps.Single(s => s.Window == 0x100).ProcessId);
        cli.Shell.RemoveWindow(0x100);
        cli.Shell.AddWindow(0x100, "Inbox - Outlook", "olk", 1); // a new Outlook process got the same handle

        var result = cli.Run("layout", "rollback", "--yes", "--json");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(result.Json().GetProperty("data").GetProperty("skipped").EnumerateArray(),
            s => s.GetProperty("reason").GetString()!.Contains("no longer the same window"));
        Assert.Equal(FakeShell.Id(1), DesktopOf(cli, 0x100));
    }

    [Fact]
    public void After_a_restart_rollback_warns_and_only_takes_back_tabs_that_still_show_their_page()
    {
        var (cli, edge) = Scene();
        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);
        var journal = cli.Journal.List()[0];
        Assert.Equal(cli.Boot.Time, journal.BootTime);
        Assert.Equal(4242, journal.Steps.Single(s => s.Kind == "tab.move").Session);

        cli.Boot.Time = DateTimeOffset.Now.AddSeconds(1);                        // Windows restarted,
        edge.HostProcessId = 5151;                                              // so did the browser,
        edge.Navigate(12, "Weather", "https://weather.example.com/");           // and id 12 is another page now

        var result = cli.Run("layout", "rollback", "--yes", "--json");

        Assert.Equal(0, result.ExitCode);
        var json = result.Json();
        Assert.Contains(json.GetProperty("meta").GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains("before Windows last restarted"));
        Assert.Contains(json.GetProperty("data").GetProperty("skipped").EnumerateArray(),
            s => s.GetProperty("reason").GetString()!.Contains("no longer the same tabs"));
        Assert.Equal([21, 22], BrowserWindows(edge)[2]);  // same page: back in its window
        Assert.Equal([12], BrowserWindows(edge)[900]);     // another page: left where it is
    }

    [Fact]
    public void Rollback_skips_what_was_moved_since_the_apply_unless_forced()
    {
        var (cli, _) = Scene();
        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);
        cli.Shell.MoveWindow(0x100, FakeShell.Id(2)); // the user moved Outlook on, from Main to Work

        var result = cli.Run("layout", "rollback", "--yes", "--json");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(result.Json().GetProperty("data").GetProperty("skipped").EnumerateArray(),
            s => s.GetProperty("reason").GetString()!.Contains("moved since the apply"));
        Assert.Equal(FakeShell.Id(2), DesktopOf(cli, 0x100));

        Assert.Equal(0, cli.Run("layout", "rollback", "20261210-000001", "--force", "--yes").ExitCode);
        Assert.Equal(FakeShell.Id(3), DesktopOf(cli, 0x100));
    }

    [Fact]
    public void On_a_terminal_rollback_shows_what_it_would_undo_before_asking()
    {
        var cli = new CliHarness { CanPrompt = true, PromptAnswer = "n" };
        Assert.Equal(0, cli.Run("layout", "apply", Write("desktops:\n  - name: Mail\n    windows:\n      - proc:code\n"), "--yes").ExitCode);

        var result = cli.Run("layout", "rollback");

        Assert.Equal(ExitCodes.Cancelled, result.ExitCode);
        Assert.Contains("Rollback of 20261210-000001", result.Stdout);
        Assert.Contains("move window 0x200 Code", result.Stdout);
        Assert.Contains("Undo the changes of 20261210-000001?", result.Stderr);
        Assert.Equal(FakeShell.Id(3), DesktopOf(cli, 0x200));
    }

    [Fact]
    public void A_terminal_tab_that_shifted_since_the_plan_is_not_renamed()
    {
        var (cli, _) = Scene();
        cli.Shell.AfterCreate = () => cli.Terminal.Tabs[0x6001].Insert(0, new(0, "new tab", false)); // opened mid-apply

        var result = cli.Run("layout", "apply", Write(Sorting), "--yes", "--json");

        Assert.Equal(ExitCodes.Conflict, result.ExitCode);
        var failed = Assert.Single(result.Json().GetProperty("data").GetProperty("failed").EnumerateArray());
        Assert.Equal("terminal.rename", failed.GetProperty("change").GetProperty("kind").GetString());
        Assert.Contains("is called 'PowerShell' now, not 'npm run dev'", failed.GetProperty("reason").GetString());
        Assert.DoesNotContain(cli.Timeline, c => c.StartsWith("terminal: rename", StringComparison.Ordinal));
        Assert.Empty(result.Json().GetProperty("meta").GetProperty("warnings").EnumerateArray()); // the one failure is the error, not also a warning
    }

    [Fact]
    public void Plan_prints_a_plan_id_and_apply_with_expect_refuses_a_plan_that_changed()
    {
        var (cli, _) = Scene();
        var path = Write(Sorting);

        var planId = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data").GetProperty("planId").GetString()!;
        Assert.Matches("^[0-9a-f]{10}$", planId);
        Assert.Contains($"Plan id: {planId}", cli.Run("layout", "plan", path).Stdout);

        cli.Shell.MoveWindow(0x100, FakeShell.Id(1)); // Outlook is on desktop 1 already: the plan is different now
        cli.Timeline.Clear();
        var stale = cli.Run("layout", "apply", path, "--expect", planId, "--yes", "--json");

        Assert.Equal(ExitCodes.Conflict, stale.ExitCode);
        Assert.Contains(planId, stale.Json().GetProperty("error").GetProperty("message").GetString());
        Assert.Contains("vd layout plan", stale.Json().GetProperty("error").GetProperty("hint").GetString());
        Assert.Empty(cli.Timeline);

        var fresh = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data").GetProperty("planId").GetString()!;
        Assert.NotEqual(planId, fresh);
        Assert.Equal(0, cli.Run("layout", "apply", path, "--expect", fresh, "--yes").ExitCode);
    }

    [Fact]
    public void Others_leaves_the_foreground_window_where_it_is()
    {
        var cli = new CliHarness();
        cli.Shell.Foreground = 0x300; // the terminal running vd, say
        var path = Write("desktops:\n  - name: Work\n    windows:\n      - title:main.cs\n  - name: Archive\noptions:\n  others: Archive\n");

        var data = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");

        var moved = data.GetProperty("changes").EnumerateArray()
            .Where(c => c.GetProperty("kind").GetString() == "window.move")
            .Select(c => c.GetProperty("window").GetString());
        Assert.Equal(["0x100"], moved);
        Assert.Contains(data.GetProperty("notes").EnumerateArray(), n => n.GetProperty("kind").GetString() == "foreground");
    }

    [Fact]
    public void Numbered_terminal_ids_of_windows_on_other_desktops_are_notes_not_unmatched()
    {
        var (cli, _) = Scene();
        cli.Shell.AddWindow(0x6002, "npm run dev", "WindowsTerminal", 2);
        var path = Write("""
            desktops:
              - name: Mail
                tabs:
                  - terminal:0x6002:1
            terminal:
              - tab: terminal:0x6002:2
                title: dev server
            """);

        var data = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");

        Assert.Equal(0, data.GetProperty("changes").GetArrayLength());
        var notes = data.GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("message").GetString()!).ToList();
        Assert.Equal(2, notes.Count);
        Assert.All(notes, n => Assert.Contains("is on desktop 2 (hidden)", n));
    }

    [Fact]
    public void Two_terminal_entries_for_one_tab_with_different_titles_are_an_error()
    {
        var (cli, _) = Scene();
        var path = Write("terminal:\n  - tab: terminal:0x6001:2\n    title: a\n  - tab: title:npm run dev\n    title: b\n");

        var result = cli.Run("layout", "plan", path, "--json");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("both name tab terminal:0x6001:2", result.Json().GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public void Others_does_not_sweep_a_terminal_window_whose_tab_a_rule_placed_but_could_not_move()
    {
        var (cli, _) = Scene();
        var path = Write("desktops:\n  - name: Work\n    tabs:\n      - terminal:0x6001:2\n  - name: Archive\noptions:\n  others: Archive\n");

        var data = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");

        Assert.Contains(data.GetProperty("notes").EnumerateArray(), n => n.GetProperty("kind").GetString() == "skipped");
        Assert.DoesNotContain(data.GetProperty("changes").EnumerateArray(), c => c.GetProperty("window").GetString() == "0x6001");
    }

    [Fact]
    public void Layout_errors_never_suggest_all_and_use_the_right_article()
    {
        var (cli, _) = Scene();

        var many = cli.Run("layout", "plan", Write("terminal:\n  - tab: title:Jira\n    title: x\n"), "--json").Json().GetProperty("error");
        Assert.DoesNotContain("--all", many.GetProperty("hint").GetString());
        Assert.Contains("more specific selector", many.GetProperty("hint").GetString());

        var edgeTab = cli.Run("layout", "plan", Write("terminal:\n  - tab: edge:11\n    title: x\n"), "--json").Json().GetProperty("error");
        Assert.Contains("is an Edge tab", edgeTab.GetProperty("message").GetString());
    }

    [Fact]
    public void Apply_and_rollback_refuse_to_start_while_another_one_runs()
    {
        var (cli, _) = Scene();
        using var acquired = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var other = new Thread(() =>
        {
            using var mutex = new Mutex(false, cli.Lock.Name);
            mutex.WaitOne();
            acquired.Set();
            release.Wait();
            mutex.ReleaseMutex();
        });
        other.Start();
        acquired.Wait();
        try
        {
            var apply = cli.Run("layout", "apply", Write(Sorting), "--yes");
            Assert.Equal(ExitCodes.Conflict, apply.ExitCode);
            Assert.Contains("Another 'vd layout apply' or 'vd layout rollback' is running", apply.Stderr);
            Assert.Equal(ExitCodes.Conflict, cli.Run("layout", "rollback", "--yes").ExitCode);
            Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--dry-run").ExitCode); // previews need no lock
            Assert.Empty(cli.Timeline);
        }
        finally
        {
            release.Set();
            other.Join();
        }

        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);
    }

    [Fact]
    public void Rollback_finds_a_desktop_that_was_created_just_before_vd_stopped()
    {
        var cli = new CliHarness();
        cli.Shell.CreateDesktop("Orion"); // created, but vd stopped before it could record the new desktop's id
        cli.Journal.Save(new Vd.Cli.Layouts.LayoutJournalRecord
        {
            Id = cli.Journal.NewId(DateTimeOffset.Now),
            Time = DateTimeOffset.Now,
            File = "crashed.vd.yaml",
            Planned = 1,
            Steps = [new() { Kind = "desktop.create", Status = "pending", Text = "create desktop 'Orion'", NewName = "Orion" }],
        });
        cli.Timeline.Clear();

        var result = cli.Run("layout", "rollback", "--yes");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["Desktop 1", "Work", "Mail"], cli.Shell.GetDesktops().Select(d => d.DisplayName));
        Assert.Contains("shell: remove 4 fallback 3", cli.Timeline);
    }

    [Fact]
    public void Saved_title_rules_are_scoped_to_their_app_so_a_browser_tab_with_that_word_is_never_captured()
    {
        var cli = new CliHarness();
        cli.Shell.AddWindow(0x830, "Cloud – File Explorer", "explorer", 1);
        cli.Shell.AddWindow(0x831, "Invoices – File Explorer", "explorer", 3); // two desktops: no proc:explorer
        var path = Path.Combine(_folder, "folders.vd.yaml");
        Assert.Equal(0, cli.Run("layout", "save", path).ExitCode);
        Assert.Contains("proc:explorer&title:Cloud", Rules(path));
        Assert.DoesNotContain(Rules(path), r => r.StartsWith("title:", StringComparison.Ordinal));

        // Later a browser and a Terminal show a tab whose title contains the folder's name.
        cli.Shell.AddWindow(0x840, "Cloud pricing — Mozilla Firefox", "firefox", 2);
        cli.Shell.AddWindow(0x6002, "Cloud deploy", "WindowsTerminal", 2);

        var data = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");

        Assert.Equal(0, data.GetProperty("changes").GetArrayLength());
    }

    [Fact]
    public void Save_writes_order_only_where_windows_can_reorder_desktops()
    {
        var cli = new CliHarness();
        cli.Shell.Capabilities = ShellVariants.D.Capabilities(20348, 1); // Windows Server 2022: names, no reorder
        var path = Path.Combine(_folder, "server.vd.yaml");

        Assert.Equal(0, cli.Run("layout", "save", path).ExitCode);

        Assert.DoesNotContain("order:", File.ReadAllText(path));
        Assert.False(Vd.Cli.Layouts.LayoutParser.Load(path).Options.Order);
        Assert.Equal(0, cli.Run("layout", "plan", path).ExitCode);

        var full = new CliHarness();
        var fullPath = Path.Combine(_folder, "full.vd.yaml");
        Assert.Equal(0, full.Run("layout", "save", fullPath).ExitCode);
        Assert.True(Vd.Cli.Layouts.LayoutParser.Load(fullPath).Options.Order);
    }

    [Fact]
    public void The_plan_id_does_not_depend_on_the_z_order_of_windows()
    {
        var cli = new CliHarness();
        var path = Write("desktops:\n  - name: Mail\n    windows:\n      - proc:code\n");

        var first = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");
        cli.Shell.Raise(0x300); // the user clicked the other VS Code window
        var second = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");

        static List<string> Windows(JsonElement data) =>
            data.GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("window").GetString()!).ToList();
        Assert.Equal(["0x200", "0x300"], Windows(first));
        Assert.Equal(["0x300", "0x200"], Windows(second));
        Assert.Equal(first.GetProperty("planId").GetString(), second.GetProperty("planId").GetString());

        // Another target desktop is another plan.
        var other = cli.Run("layout", "plan", Write("desktops:\n  - name: Desktop 1\n    from: 1\n    windows:\n      - proc:code\n"), "--json");
        Assert.NotEqual(first.GetProperty("planId").GetString(), other.Json().GetProperty("data").GetProperty("planId").GetString());
    }

    [Fact]
    public void A_retried_rollback_does_not_undo_again_what_an_earlier_one_undid()
    {
        var (cli, _) = Scene();
        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);
        cli.Shell.AddWindow(0x700, "Untitled - Notepad", "notepad", 4); // keeps the created desktop for now
        Assert.Equal(0, cli.Run("layout", "rollback", "--yes").ExitCode);
        Assert.Equal(FakeShell.Id(3), DesktopOf(cli, 0x100));
        var journal = cli.Journal.Get("20261210-000001");
        Assert.Equal(Vd.Cli.Layouts.LayoutJournalStep.UndoneRollback, journal.Steps.Single(s => s.Window == 0x100).Rollback);
        Assert.Null(journal.Steps.Single(s => s.Kind == "desktop.create").Rollback);

        // The user liked Outlook on Main after all and moved it back by hand; then Notepad closes.
        cli.Shell.MoveWindow(0x100, FakeShell.Id(1));
        cli.Shell.RemoveWindow(0x700);
        var again = cli.Run("layout", "rollback", "--yes", "--json");

        Assert.Equal(0, again.ExitCode);
        Assert.Equal(FakeShell.Id(1), DesktopOf(cli, 0x100)); // not taken back a second time
        Assert.Contains(again.Json().GetProperty("data").GetProperty("skipped").EnumerateArray(),
            s => s.GetProperty("reason").GetString() == "Undone by an earlier rollback.");
        Assert.Equal(["Desktop 1", "Work", "Mail"], cli.Shell.GetDesktops().Select(d => d.DisplayName));
        Assert.NotNull(cli.Journal.Get("20261210-000001").RolledBackAt);
    }

    [Fact]
    public void Abandon_gives_up_the_blocked_steps_so_a_plain_rollback_moves_on()
    {
        var (cli, _) = Scene();
        Assert.Equal(0, cli.Run("layout", "apply", Write("desktops:\n  - name: Mail\n    windows:\n      - title:notes.md\n", "older.vd.yaml"), "--yes").ExitCode);
        Assert.Equal(0, cli.Run("layout", "apply", Write(Sorting), "--yes").ExitCode);
        cli.Shell.AddWindow(0x700, "Untitled - Notepad", "notepad", 4); // the created desktop stays in use
        Assert.Equal(0, cli.Run("layout", "rollback", "--yes").ExitCode);
        Assert.Null(cli.Journal.Get("20261210-000002").RolledBackAt);

        Assert.Equal(ExitCodes.Usage, cli.Run("layout", "rollback", "--abandon", "--force").ExitCode);
        var preview = cli.Run("layout", "rollback", "--abandon", "--dry-run", "--json");
        Assert.Equal(0, preview.ExitCode);
        Assert.Null(cli.Journal.Get("20261210-000002").AbandonedAt);
        cli.Timeline.Clear();

        var abandon = cli.Run("layout", "rollback", "--abandon", "--json");

        Assert.Equal(0, abandon.ExitCode);
        var data = abandon.Json().GetProperty("data");
        Assert.Equal("20261210-000002", data.GetProperty("journal").GetString());
        var left = Assert.Single(data.GetProperty("abandoned").EnumerateArray());
        Assert.Equal("desktop.create", left.GetProperty("kind").GetString());
        Assert.DoesNotContain(cli.Timeline, c => c.StartsWith("shell:", StringComparison.Ordinal)); // nothing on the desktops changed
        Assert.NotNull(cli.Journal.Get("20261210-000002").AbandonedAt);
        Assert.Contains("abandoned", cli.Run("layout", "history").Stdout);

        // The next plain rollback is the older apply, not the stuck one.
        var next = cli.Run("layout", "rollback", "--yes", "--json");
        Assert.Equal("20261210-000001", next.Json().GetProperty("data").GetProperty("journal").GetString());
        Assert.Equal(4, cli.Shell.GetDesktops().Count);
    }

    [Fact]
    public void Abandon_counts_only_the_changes_the_apply_made()
    {
        var (cli, _) = Scene();
        cli.Shell.Refusing.Add(0x100);
        var apply = cli.Run("layout", "apply", Write(Sorting), "--yes", "--json").Json().GetProperty("data");
        var journalId = apply.GetProperty("journal").GetString()!;
        var applied = cli.Journal.Get(journalId).Done;

        var abandon = cli.Run("layout", "rollback", journalId, "--abandon", "--json");

        Assert.Equal(0, abandon.ExitCode);
        var abandoned = abandon.Json().GetProperty("data").GetProperty("abandoned").EnumerateArray().ToList();
        Assert.Equal(applied, abandoned.Count);
        Assert.DoesNotContain(abandoned, s => s.GetProperty("text").GetString()!.Contains("0x100", StringComparison.Ordinal)); // it failed: nothing to give up
        Assert.All(cli.Journal.Get(journalId).Steps, s => Assert.NotNull(s.Rollback)); // the failed one is settled too
    }

    [Fact]
    public void Rollback_preview_counts_on_the_terminal_window_coming_back_before_its_title_is_restored()
    {
        var (cli, _) = Scene();
        var path = Write("""
            desktops:
              - name: Work
                windows:
                  - proc:WindowsTerminal
            terminal:
              - tab: terminal:0x6001:2
                title: sandbox dev server
            """);
        Assert.Equal(0, cli.Run("layout", "apply", path, "--yes").ExitCode);
        Assert.Equal(FakeShell.Id(2), DesktopOf(cli, 0x6001));
        cli.Terminal.Visible = w => cli.Shell.DescribeWindow(w)?.DesktopId == FakeShell.Id(cli.Shell.CurrentNumber);

        var preview = cli.Run("layout", "rollback", "--dry-run", "--json").Json().GetProperty("data");

        Assert.Equal(0, preview.GetProperty("blocked").GetArrayLength());
        Assert.Contains(preview.GetProperty("undone").EnumerateArray(), u => u.GetProperty("kind").GetString() == "terminal.rename");

        Assert.Equal(0, cli.Run("layout", "rollback", "--yes").ExitCode);
        Assert.Equal(FakeShell.Id(1), DesktopOf(cli, 0x6001));
        Assert.Equal("npm run dev", cli.Terminal.Tabs[0x6001][1].Title);
    }

    [Fact]
    public void Rollback_finds_a_renamed_terminal_tab_that_moved_along_the_tab_row()
    {
        var (cli, _) = Scene();
        Assert.Equal(0, cli.Run("layout", "apply", Write("terminal:\n  - tab: terminal:0x6001:2\n    title: sandbox dev server\n"), "--yes").ExitCode);
        cli.Terminal.Tabs[0x6001] = [new(0, "sandbox dev server", true), new(1, "PowerShell", false)]; // dragged to the front

        var result = cli.Run("layout", "rollback", "--yes");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["npm run dev", "PowerShell"], cli.Terminal.Tabs[0x6001].Select(t => t.Title));
    }

    [Fact]
    public void Others_leaves_a_terminal_window_alone_whose_hidden_tab_a_rule_names()
    {
        var (cli, _) = Scene();
        cli.Shell.AddWindow(0x6002, "npm run dev", "WindowsTerminal", 2); // other desktop: Terminal hides its tabs
        var path = Write("""
            desktops:
              - name: Mail
                tabs:
                  - terminal:0x6002:1
            options:
              others: Mail
            """);

        var data = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");

        Assert.Contains(data.GetProperty("notes").EnumerateArray(), n => n.GetProperty("message").GetString()!.Contains("it stays where it is"));
        Assert.DoesNotContain(data.GetProperty("changes").EnumerateArray(), c => c.TryGetProperty("window", out var w) && w.GetString() == "0x6002");
        Assert.Contains(data.GetProperty("changes").EnumerateArray(), c => c.TryGetProperty("window", out var w) && w.GetString() == "0x300"); // others still sweeps the rest
    }

    [Theory]
    [InlineData("windows:\n      - \"title:\"")]
    [InlineData("tabs:\n      - \"url:\"")]
    [InlineData("windows:\n      - \"proc:explorer&title:\"")]
    public void An_empty_selector_in_a_layout_is_a_usage_error_naming_its_line(string rules)
    {
        var cli = new CliHarness();

        var result = cli.Run("layout", "plan", Write($"desktops:\n  - name: Mail\n    {rules}\n"), "--json");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        var message = result.Json().GetProperty("error").GetProperty("message").GetString();
        Assert.Contains("line 4", message);
        Assert.Contains("nothing after the prefix", message);
    }

    [Fact]
    public void Old_journals_are_pruned_by_the_time_they_recorded_not_by_their_name()
    {
        var folder = Path.Combine(_folder, "journal");
        var journal = new Vd.Cli.Layouts.FileLayoutJournal(folder);
        var start = new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.Zero);

        // Recorded first, but its local-time id sorts last (the clock went back an hour since).
        journal.Save(new Vd.Cli.Layouts.LayoutJournalRecord { Id = "20261231-235959", Time = start, File = "a" });
        for (var i = 1; i <= Vd.Cli.Layouts.FileLayoutJournal.Capacity; i++)
            journal.Save(new Vd.Cli.Layouts.LayoutJournalRecord { Id = $"20261025-{i:D6}", Time = start.AddMinutes(i), File = "b" });

        var ids = journal.List().Select(r => r.Id).ToList();
        Assert.Equal(Vd.Cli.Layouts.FileLayoutJournal.Capacity, ids.Count);
        Assert.DoesNotContain("20261231-235959", ids);
        Assert.Contains("20261025-000001", ids);
    }
}
