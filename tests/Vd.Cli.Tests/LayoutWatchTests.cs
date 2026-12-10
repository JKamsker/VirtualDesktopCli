using System.Text.Json;
using Vd.Cli.Common;
using Vd.Cli.Layouts;
using Vd.Cli.Shell;

namespace Vd.Cli.Tests;

public sealed class LayoutWatchTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vd-tests", "watch-" + Guid.NewGuid().ToString("N"));

    public LayoutWatchTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Teams belongs on Mail (desktop 3), VS Code on Work (desktop 2).</summary>
    private const string Comms = """
        version: 1
        desktops:
          - name: Mail
            windows:
              - proc:ms-teams
              - title:Standup
          - name: Work
            windows:
              - proc:code
        """;

    private string Write(string content = Comms, string name = "comms.vd.yaml")
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Runs the world script on each wait and stops the watch after <paramref name="looks"/> looks.</summary>
    private static void Script(CliHarness cli, int looks, Action<int>? world = null) =>
        cli.Clock.OnWait = n =>
        {
            world?.Invoke(n);
            return n < looks;
        };

    private static Guid? DesktopOf(CliHarness cli, nint handle) => cli.Shell.DescribeWindow(handle)!.DesktopId;

    [Fact]
    public void A_new_window_is_moved_to_its_rules_desktop_once_and_open_ones_are_left_alone()
    {
        var cli = new CliHarness();
        cli.Shell.AddWindow(0x210, "orion - Visual Studio Code", "Code", 1, processId: 21); // open at the start: stays
        Script(cli, 4, n =>
        {
            if (n == 1)
                cli.Shell.AddWindow(0x800, "Chat | Microsoft Teams", "ms-teams", 1, processId: 80);
            if (n == 3)
                cli.Shell.MoveWindow(0x800, FakeShell.Id(1)); // the user takes it back: watch must not fight
        });

        var result = cli.Run("layout", "watch", Write());

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["move-window 0x800 3", "move-window 0x800 1"], cli.Shell.Calls);
        Assert.Equal(FakeShell.Id(1), DesktopOf(cli, 0x210));
        Assert.Contains("Watching comms.vd.yaml every 2s for new windows. Ctrl+C stops.", result.Stdout);
        Assert.Contains("moved 0x800 ms-teams 'Chat | Microsoft Teams' → Mail (rule 'proc:ms-teams', line 5)", result.Stdout);
        Assert.Contains("Stopped watching comms.vd.yaml: moved 1 window. Undo with 'vd layout rollback 20261210-000001'.", result.Stdout);
        Assert.All(cli.Clock.Waits, w => Assert.Equal(TimeSpan.FromSeconds(2), w));

        var journal = cli.Journal.Get("20261210-000001");
        Assert.Equal(LayoutJournalRecord.WatchSource, journal.Source);
        var step = Assert.Single(journal.Steps);
        Assert.Equal(("window.move", LayoutJournalStep.DoneStatus), (step.Kind, step.Status));
        Assert.Equal(FakeShell.Id(1), step.FromDesktopId);
        Assert.Equal(FakeShell.Id(3), step.ToDesktopId);
    }

    [Fact]
    public void Existing_places_the_open_windows_once()
    {
        var cli = new CliHarness();
        cli.Shell.AddWindow(0x210, "orion - Visual Studio Code", "Code", 1, processId: 21);
        Script(cli, 3, n =>
        {
            if (n == 1)
                cli.Shell.MoveWindow(0x210, FakeShell.Id(1));
        });

        var result = cli.Run("layout", "watch", Write(), "--existing");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["move-window 0x210 2", "move-window 0x210 1"], cli.Shell.Calls); // 0x200 and 0x300 are on Work already
    }

    [Fact]
    public void A_window_is_placed_when_its_title_settles_but_not_after_the_user_moved_it()
    {
        var cli = new CliHarness();
        Script(cli, 5, n =>
        {
            if (n == 1)
            {
                cli.Shell.AddWindow(0x810, "Loading…", "olk", 1, processId: 81);
                cli.Shell.AddWindow(0x820, "Loading…", "olk", 1, processId: 82);
            }

            if (n == 2)
            {
                cli.Shell.RetitleWindow(0x810, "Standup notes");
                cli.Shell.MoveWindow(0x820, FakeShell.Id(2)); // the user put this one somewhere first
            }

            if (n == 3)
                cli.Shell.RetitleWindow(0x820, "Standup agenda");
        });

        var result = cli.Run("layout", "watch", Write());

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["move-window 0x820 2", "move-window 0x810 3"], cli.Shell.Calls);
        Assert.Equal(FakeShell.Id(2), DesktopOf(cli, 0x820));
    }

    [Fact]
    public void A_window_that_matches_nothing_for_a_minute_is_let_go()
    {
        var cli = new CliHarness();
        Script(cli, 40, n =>
        {
            if (n == 1)
                cli.Shell.AddWindow(0x830, "Loading…", "olk", 1, processId: 83);
            if (n == 35) // 68s later
                cli.Shell.RetitleWindow(0x830, "Standup notes");
        });

        Assert.Equal(0, cli.Run("layout", "watch", Write()).ExitCode);
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void Missing_desktops_are_noted_unless_create_desktops_is_passed()
    {
        var layout = Write("desktops:\n  - name: Comms\n    windows:\n      - proc:ms-teams\n");
        void Teams(CliHarness cli) => Script(cli, 2, n =>
        {
            if (n == 1)
                cli.Shell.AddWindow(0x800, "Chat | Microsoft Teams", "ms-teams", 1, processId: 80);
        });

        var noted = new CliHarness();
        Teams(noted);
        var result = noted.Run("layout", "watch", layout);
        Assert.Equal(0, result.ExitCode);
        Assert.Empty(noted.Shell.Calls);
        Assert.Contains("Desktop 'Comms' (line 2) does not exist", result.Stderr);
        Assert.Contains("--create-desktops", result.Stderr);

        var created = new CliHarness();
        Teams(created);
        Assert.Equal(0, created.Run("layout", "watch", layout, "--create-desktops").ExitCode);
        Assert.Equal(["create Comms", "move-window 0x800 4"], created.Shell.Calls);
        Assert.Equal(["desktop.create", "window.move"], created.Journal.Get("20261210-000001").Steps.Select(s => s.Kind));
    }

    [Fact]
    public void Dry_run_logs_what_it_would_move_and_changes_nothing()
    {
        var cli = new CliHarness();
        Script(cli, 2, n =>
        {
            if (n == 1)
                cli.Shell.AddWindow(0x800, "Chat | Microsoft Teams", "ms-teams", 1, processId: 80);
        });

        var result = cli.Run("layout", "watch", Write(), "--dry-run");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("dry run: would move 0x800 ms-teams 'Chat | Microsoft Teams' → Mail", result.Stdout);
        Assert.Contains("would have moved 1 window", result.Stdout);
        Assert.Empty(cli.Shell.Calls);
        Assert.Equal(0, cli.Journal.Saves);
    }

    [Fact]
    public void Json_is_one_event_per_line()
    {
        var cli = new CliHarness();
        Script(cli, 2, n =>
        {
            if (n == 1)
                cli.Shell.AddWindow(0x800, "Chat | Microsoft Teams", "ms-teams", 1, processId: 80);
        });

        var result = cli.Run("layout", "watch", Write(), "--json");

        Assert.Equal(0, result.ExitCode);
        var events = result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement).ToList();
        Assert.Equal(["started", "window.move", "stopped"], events.Select(e => e.GetProperty("event").GetString()));
        Assert.Equal("0x800", events[1].GetProperty("window").GetString());
        Assert.Equal("Mail", events[1].GetProperty("desktop").GetString());
        Assert.Equal("20261210-000001", events[1].GetProperty("journal").GetString());
        Assert.Equal(1, events[2].GetProperty("moved").GetInt32());
        Assert.Equal(string.Empty, result.Stderr);
    }

    [Fact]
    public void A_watch_session_rolls_back_like_an_apply_and_shows_in_history()
    {
        var cli = new CliHarness();
        Script(cli, 2, n =>
        {
            if (n == 1)
                cli.Shell.AddWindow(0x800, "Chat | Microsoft Teams", "ms-teams", 1, processId: 80);
        });
        Assert.Equal(0, cli.Run("layout", "watch", Write()).ExitCode);

        var history = cli.Run("layout", "history");
        var rollback = cli.Run("layout", "rollback", "20261210-000001", "--yes");

        Assert.Contains("comms.vd.yaml (watch)", history.Stdout);
        Assert.Equal(0, rollback.ExitCode);
        Assert.Equal(FakeShell.Id(1), DesktopOf(cli, 0x800));
    }

    [Fact]
    public void A_rolled_back_session_journal_is_not_overwritten_by_later_moves()
    {
        var cli = new CliHarness();
        var layout = Write();
        Script(cli, 4, n =>
        {
            if (n == 1)
                cli.Shell.AddWindow(0x800, "Chat | Microsoft Teams", "ms-teams", 1, processId: 80);
            if (n == 2)
            {
                // Another vd rolls the session back while it runs.
                var record = cli.Journal.Get("20261210-000001");
                record.RolledBackAt = DateTimeOffset.Now;
                cli.Journal.Save(record);
                cli.Shell.AddWindow(0x840, "Weekly - Microsoft Teams", "ms-teams", 1, processId: 84);
            }
        });

        Assert.Equal(0, cli.Run("layout", "watch", layout).ExitCode);

        Assert.NotNull(cli.Journal.Get("20261210-000001").RolledBackAt);
        Assert.Equal(0x840, Assert.Single(cli.Journal.Get("20261210-000002").Steps).Window);
    }

    [Fact]
    public void An_edited_file_takes_effect_on_the_next_look()
    {
        var cli = new CliHarness();
        var layout = Write();
        Script(cli, 3, n =>
        {
            if (n == 1)
            {
                File.WriteAllText(layout, Comms.Replace("proc:ms-teams", "proc:slack"));
                File.SetLastWriteTimeUtc(layout, DateTime.UtcNow.AddMinutes(1));
                cli.Shell.AddWindow(0x850, "general - Slack", "slack", 1, processId: 85);
            }
        });

        var result = cli.Run("layout", "watch", layout);

        Assert.Contains("reloaded comms.vd.yaml: 3 window rules", result.Stdout);
        Assert.Equal(["move-window 0x850 3"], cli.Shell.Calls);
    }

    [Fact]
    public void While_an_apply_holds_the_layout_lock_moves_wait_for_the_next_look()
    {
        var cli = new CliHarness();
        using var release = new ManualResetEventSlim();
        using var held = new ManualResetEventSlim();
        var apply = new Thread(() =>
        {
            using (cli.Lock.Acquire("test"))
            {
                held.Set();
                release.Wait();
            }
        });
        apply.Start();
        held.Wait();

        Script(cli, 3, n =>
        {
            if (n == 1)
                cli.Shell.AddWindow(0x800, "Chat | Microsoft Teams", "ms-teams", 1, processId: 80);
            if (n == 2)
            {
                Assert.Empty(cli.Shell.Calls);
                release.Set();
                apply.Join();
            }
        });

        Assert.Equal(0, cli.Run("layout", "watch", Write()).ExitCode);
        Assert.Equal(["move-window 0x800 3"], cli.Shell.Calls);
    }

    [Fact]
    public void Only_one_watch_runs_at_a_time()
    {
        var cli = new CliHarness();
        using var release = new ManualResetEventSlim();
        using var held = new ManualResetEventSlim();
        var other = new Thread(() =>
        {
            using (cli.WatchLock.Acquire())
            {
                held.Set();
                release.Wait();
            }
        });
        other.Start();
        held.Wait();
        try
        {
            var result = cli.Run("layout", "watch", Write(), "--json");

            Assert.Equal(ExitCodes.Conflict, result.ExitCode);
            Assert.Contains("Another 'vd layout watch'", result.Json().GetProperty("error").GetProperty("message").GetString());
            Assert.True(cli.Run("layout", "watch", "--status", "--json").Json().GetProperty("data").GetProperty("running").GetBoolean());
        }
        finally
        {
            release.Set();
            other.Join();
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("61")]
    public void The_interval_is_checked(string interval)
    {
        var cli = new CliHarness();

        var result = cli.Run("layout", "watch", Write(), "--interval", interval);

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("0.5 to 60 seconds", result.Stderr);
        Assert.Empty(cli.Clock.Waits);
    }

    [Fact]
    public void A_custom_interval_is_how_long_each_wait_takes()
    {
        var cli = new CliHarness();
        Script(cli, 3);

        Assert.Equal(0, cli.Run("layout", "watch", Write(), "--interval", "5").ExitCode);
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)], cli.Clock.Waits);
    }

    [Theory]
    [InlineData(new[] { "layout", "watch" }, "FILE is missing")]
    [InlineData(new[] { "layout", "watch", "x.vd.yaml", "--status" }, "takes no FILE")]
    [InlineData(new[] { "layout", "watch", "x.vd.yaml", "--install", "--uninstall" }, "only one of")]
    public void Wrong_combinations_are_usage_errors(string[] args, string message)
    {
        var result = new CliHarness().Run(args);

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains(message, result.Stderr);
    }

    [Fact]
    public void Install_writes_a_startup_entry_that_runs_the_watch_hidden_and_status_and_uninstall_find_it()
    {
        var cli = new CliHarness();
        var layout = Write(name: "100% focus.vd.yaml");

        var dry = cli.Run("layout", "watch", layout, "--install", "--interval", "5", "--dry-run");
        Assert.Equal(0, dry.ExitCode);
        Assert.Null(cli.Autostart.Content);

        var install = cli.Run("layout", "watch", layout, "--install", "--interval", "5");
        Assert.Equal(0, install.ExitCode);
        Assert.Contains("from your next sign-in", install.Stdout);
        var content = cli.Autostart.Content!;
        Assert.Contains($"C:\\Users\\someone\\.dotnet\\tools\\vd.exe layout watch \"{layout.Replace("%", "%%")}\" --background --interval 5", content);
        Assert.Contains("vd layout watch --uninstall", content);
        Assert.Empty(cli.Shell.Calls);

        var status = cli.Run("layout", "watch", "--status", "--json").Json().GetProperty("data");
        Assert.True(status.GetProperty("installed").GetBoolean());
        Assert.Equal($"C:\\Users\\someone\\.dotnet\\tools\\vd.exe layout watch \"{layout}\" --background --interval 5", status.GetProperty("command").GetString());
        Assert.False(status.GetProperty("running").GetBoolean());

        Assert.Equal(0, cli.Run("layout", "watch", "--uninstall").ExitCode);
        Assert.Null(cli.Autostart.Content);
        Assert.Contains("Nothing to remove", cli.Run("layout", "watch", "--uninstall").Stdout);
        Assert.False(cli.Run("layout", "watch", "--status", "--json").Json().GetProperty("data").GetProperty("installed").GetBoolean());
    }

    [Fact]
    public void A_broken_layout_is_never_installed()
    {
        var cli = new CliHarness();

        var result = cli.Run("layout", "watch", Write("desktops:\n  - name: Mail\n    windowz: []\n"), "--install");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("line 3", result.Stderr);
        Assert.Null(cli.Autostart.Content);
    }

    [Fact]
    public void Background_starts_a_hidden_watch_and_returns()
    {
        var cli = new CliHarness();
        var layout = Write();

        var result = cli.Run("layout", "watch", layout, "--background", "--existing");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["layout", "watch", layout, "--existing"], Assert.Single(cli.Autostart.Hidden));
        Assert.Empty(cli.Clock.Waits);
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void Watch_ignores_what_it_cannot_keep_applied_and_says_so()
    {
        var cli = new CliHarness();
        Script(cli, 1);
        var layout = Write("""
            desktops:
              - name: Mail
                windows:
                  - active
                tabs:
                  - domain:example.com
                launch:
                  - run: code
                    window: proc:code&title:orion
            options:
              others: Work
            """);

        var result = cli.Run("layout", "watch", layout);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("watch ignores it", result.Stderr);
        Assert.Contains("Tab rules are not watched", result.Stderr);
        Assert.Contains("never starts programs", result.Stderr);
        Assert.Contains("'options.others' is ignored", result.Stderr);
        Assert.Empty(cli.Launcher.Started);
    }
}
