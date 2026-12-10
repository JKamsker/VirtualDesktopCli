using System.Text.Json;
using Vd.Cli.Common;
using Vd.Cli.Layouts;
using Vd.Cli.Shell;

namespace Vd.Cli.Tests;

public sealed class LayoutLaunchTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vd-tests", "launch-" + Guid.NewGuid().ToString("N"));

    public LayoutLaunchTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private const string Orion = """
        version: 1
        desktops:
          - name: Orion
            windows:
              - proc:olk
            launch:
              - run: code
                args: ["C:\\src\\orion-billing"]
                window: proc:code&title:orion-billing
                timeout: 5
        """;

    private const string Command = "\"C:\\Tools\\VS Code\\bin\\code.cmd\" C:\\src\\orion-billing";

    private string Write(string content, string name = "orion.vd.yaml")
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>The program's window shows up on the current desktop a little after it was started.</summary>
    private static void WindowAppears(CliHarness cli, int afterWaits = 2)
    {
        cli.Launcher.OnStart = _ => cli.Clock.OnWait = n =>
        {
            if (n == afterWaits)
                cli.Shell.AddWindow(0x700, "orion-billing - Visual Studio Code", "Code", cli.Shell.CurrentNumber, processId: 70);
            return true;
        };
    }

    [Fact]
    public void Launch_entries_parse_with_their_lines_and_defaults()
    {
        var file = LayoutParser.Parse("""
            desktops:
              - name: Orion
                launch:
                  - run: code
                    args: ["C:\\src\\orion-billing", "--new-window"]
                    window: proc:code&title:orion-billing
                    timeout: 30s
                  - url: https://example.com/board
                    browser: Edge
                  - url: https://example.com/wiki
                    tab: domain:example.com
            """, "x.vd.yaml");

        var launch = file.Desktops[0].Launch;
        Assert.Equal("code", launch[0].Run);
        Assert.Equal(["C:\\src\\orion-billing", "--new-window"], launch[0].Args);
        Assert.Equal(TimeSpan.FromSeconds(30), launch[0].Timeout);
        Assert.Equal(4, launch[0].Line);
        Assert.Equal("edge", launch[1].Browser);
        Assert.Equal("url:example.com/board", launch[1].Match);
        Assert.Equal(LayoutLaunch.DefaultTimeout, launch[1].Timeout);
        Assert.Equal("domain:example.com", launch[2].Match);
        Assert.Null(launch[2].Browser);
    }

    [Theory]
    [InlineData("      - run: code\n", "line 4", "needs 'window:'")]
    [InlineData("      - run: code\n        url: https://example.com\n        window: proc:code\n", "line 4", "both 'run:' and 'url:'")]
    [InlineData("      - window: proc:code\n", "line 4", "needs 'run:'")]
    [InlineData("      - run: code\n        window: active\n", "line 5", "different every time")]
    [InlineData("      - run: code\n        window: 0x1A2B\n", "line 5", "different every time")]
    [InlineData("      - run: code\n        window: 'title:'\n", "line 5", "nothing after the prefix")]
    [InlineData("      - run: code\n        window: proc:code\n        args: --new-window C:\\src\n", "line 6", "must be a list")]
    [InlineData("      - run: code\n        window: proc:code\n        timeout: 0\n", "line 6", "from 1 to 300")]
    [InlineData("      - run: code\n        window: proc:code\n        browser: edge\n", "line 6", "belongs to a page entry")]
    [InlineData("      - url: ftp://example.com/file\n", "line 4", "not a web address")]
    [InlineData("      - url: https://example.com\n        browser: netscape\n", "line 5", "not a browser vd knows")]
    [InlineData("      - url: https://example.com\n        window: proc:msedge\n", "line 5", "recognized by 'tab:'")]
    [InlineData("      - url: https://example.com\n        start: now\n", "line 5", "unknown key 'start'")]
    public void Mistakes_in_launch_entries_are_usage_errors_with_the_line(string entry, string line, string message)
    {
        var cli = new CliHarness();
        var path = Write("desktops:\n  - name: Orion\n    launch:\n" + entry);

        var result = cli.Run("layout", "plan", path, "--json");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        var error = result.Json().GetProperty("error").GetProperty("message").GetString();
        Assert.Contains(line, error);
        Assert.Contains(message, error);
        Assert.Empty(cli.Launcher.Started);
    }

    [Fact]
    public void Plan_lists_the_exact_command_and_starts_nothing()
    {
        var cli = new CliHarness();

        var json = cli.Run("layout", "plan", Write(Orion), "--json");
        var human = cli.Run("layout", "plan", Write(Orion));

        Assert.Equal(0, json.ExitCode);
        var change = json.Json().GetProperty("data").GetProperty("changes").EnumerateArray().Last();
        Assert.Equal("app.launch", change.GetProperty("kind").GetString());
        Assert.Equal(Command, change.GetProperty("command").GetString());
        Assert.Equal(7, change.GetProperty("line").GetInt32());
        Assert.Contains($"launch {Command} → Orion (waits up to 5s for 'proc:code&title:orion-billing')", human.Stdout);
        Assert.Empty(cli.Launcher.Started);
        Assert.Empty(cli.Timeline);
    }

    [Fact]
    public void A_program_that_runs_already_is_not_started_but_its_window_is_placed()
    {
        var cli = new CliHarness();
        cli.Shell.AddWindow(0x700, "orion-billing - Visual Studio Code", "Code", 2, processId: 70);

        var result = cli.Run("layout", "plan", Write(Orion), "--json").Json().GetProperty("data");

        var kinds = result.GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("kind").GetString()).ToList();
        Assert.DoesNotContain("app.launch", kinds);
        Assert.Contains(result.GetProperty("changes").EnumerateArray(), c => c.GetProperty("window").GetString() == "0x700");
        var note = result.GetProperty("notes").EnumerateArray().Single(n => n.GetProperty("kind").GetString() == "launch");
        Assert.Contains("runs already", note.GetProperty("message").GetString());
        Assert.Equal(7, note.GetProperty("line").GetInt32());

        // No 'matches no window' note for the launch's own rule when the program is missing.
        var missing = new CliHarness().Run("layout", "plan", Write(Orion), "--json").Json().GetProperty("data").GetProperty("notes");
        Assert.DoesNotContain(missing.EnumerateArray(), n => n.GetProperty("message").GetString()!.Contains("orion-billing' matches no window"));
    }

    [Fact]
    public void A_program_vd_cannot_find_is_a_note_not_a_change()
    {
        var cli = new CliHarness();

        var data = cli.Run("layout", "plan", Write(Orion.Replace("run: code", "run: rider64")), "--json").Json().GetProperty("data");

        Assert.DoesNotContain(data.GetProperty("changes").EnumerateArray(), c => c.GetProperty("kind").GetString() == "app.launch");
        Assert.Contains(data.GetProperty("notes").EnumerateArray(), n => n.GetProperty("message").GetString()!.Contains("'rider64' is not started"));
    }

    [Fact]
    public void Apply_starts_the_program_waits_for_its_window_and_moves_it()
    {
        var cli = new CliHarness();
        WindowAppears(cli);

        var result = cli.Run("layout", "apply", Write(Orion), "--yes", "--json");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal([Command], cli.Launcher.Started.Select(c => c.Display));
        Assert.Equal(
        [
            "journal: app.launch pending", $"launcher: start {Command}", "journal: app.launch pending", "journal: app.launch pending",
            "shell: move-window 0x700 4", "journal: app.launch done",
        ], cli.Timeline.SkipWhile(t => !t.Contains("app.launch")));
        Assert.Equal(4, cli.Shell.DescribeWindow(0x700)!.DesktopNumber);
        Assert.All(cli.Clock.Waits, w => Assert.Equal(LayoutExecutor.LaunchPoll, w));

        var data = result.Json();
        Assert.Contains(Command, data.GetProperty("meta").GetProperty("warnings")[0].GetString()); // --yes: the command is still printed
        var step = cli.Journal.Get(data.GetProperty("data").GetProperty("journal").GetString()!).Steps.Last();
        Assert.True(step.Launched);
        Assert.Equal(Command, step.Command);
        Assert.Equal(0x700, step.Window);
        Assert.Equal(FakeShell.Id(1), step.FromDesktopId);
    }

    [Fact]
    public void A_window_that_never_shows_up_fails_the_change_after_the_timeout_and_the_program_keeps_running()
    {
        var cli = new CliHarness();

        var result = cli.Run("layout", "apply", Write(Orion), "--yes", "--json");

        Assert.Equal(ExitCodes.Conflict, result.ExitCode);
        var json = result.Json();
        Assert.Contains("within 5s", json.GetProperty("error").GetProperty("message").GetString());
        Assert.Contains("keeps running", json.GetProperty("error").GetProperty("message").GetString());
        Assert.Contains("timeout:", json.GetProperty("error").GetProperty("hint").GetString());
        Assert.Equal(20, cli.Clock.Waits.Count); // 5s in steps of 250ms, no busy loop
        Assert.Equal("shell: move-window 0x100 4", cli.Shell.Calls.Timeline.Single(t => t.StartsWith("shell: move", StringComparison.Ordinal)));

        var step = cli.Journal.Get(json.GetProperty("data").GetProperty("journal").GetString()!).Steps.Last();
        Assert.Equal(LayoutJournalStep.FailedStatus, step.Status);
        Assert.True(step.Launched);
    }

    [Fact]
    public void Rollback_moves_the_launched_window_back_and_says_it_leaves_the_program_running()
    {
        var cli = new CliHarness();
        WindowAppears(cli);
        Assert.Equal(0, cli.Run("layout", "apply", Write(Orion), "--yes").ExitCode);

        var result = cli.Run("layout", "rollback", "--yes");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("move window 0x700 Code 'orion-billing - Visual Studio Code' back to desktop 1", result.Stdout);
        Assert.Contains($"leave {Command} running", result.Stdout);
        Assert.Contains("never closes programs a layout started", result.Stdout);
        Assert.Equal(FakeShell.Id(1), cli.Shell.DescribeWindow(0x700)!.DesktopId);
        Assert.Contains("remove 4 fallback 3", cli.Shell.Calls); // Orion emptied out, so the created desktop goes
        Assert.DoesNotContain(cli.Shell.Calls, c => c.Contains("close", StringComparison.Ordinal));
    }

    [Fact]
    public void No_launch_and_dry_run_never_start_anything()
    {
        var cli = new CliHarness();
        var path = Write(Orion);

        var dry = cli.Run("layout", "apply", path, "--dry-run", "--json");
        var plan = cli.Run("layout", "plan", path, "--no-launch", "--json").Json().GetProperty("data");
        var apply = cli.Run("layout", "apply", path, "--no-launch", "--yes", "--json");

        Assert.Equal(0, dry.ExitCode);
        Assert.Contains(dry.Json().GetProperty("data").GetProperty("changes").EnumerateArray(), c => c.GetProperty("kind").GetString() == "app.launch");
        Assert.DoesNotContain(plan.GetProperty("changes").EnumerateArray(), c => c.GetProperty("kind").GetString() == "app.launch");
        Assert.Contains(plan.GetProperty("notes").EnumerateArray(), n => n.GetProperty("message").GetString() == $"Not started (--no-launch): {Command}");
        Assert.Equal(0, apply.ExitCode);
        Assert.Empty(cli.Launcher.Started);
        Assert.NotEqual(plan.GetProperty("planId").GetString(), cli.Run("layout", "plan", path, "--json").Json().GetProperty("data").GetProperty("planId").GetString());
    }

    [Fact]
    public void Interactive_apply_shows_the_command_and_asks_naming_the_programs()
    {
        var cli = new CliHarness { CanPrompt = true, PromptAnswer = "n" };

        var result = cli.Run("layout", "apply", Write(Orion));

        Assert.Equal(ExitCodes.Cancelled, result.ExitCode);
        Assert.Contains($"launch {Command}", result.Stdout);
        Assert.Contains("Apply 3 changes? 1 of them starts a program.", result.Stderr);
        Assert.Empty(cli.Launcher.Started);
    }

    [Fact]
    public void Without_a_terminal_apply_needs_yes_and_starts_nothing()
    {
        var cli = new CliHarness();

        var result = cli.Run("layout", "apply", Write(Orion));

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("--yes", result.Stderr);
        Assert.Empty(cli.Launcher.Started);
    }

    [Fact]
    public void A_page_opens_in_a_new_window_of_its_browser_and_moves_with_it()
    {
        var cli = new CliHarness();
        var edge = cli.Bridge.AddBrowser("edge");
        edge.AddWindow(1, 0x5001, 1, (11, "Docs", "https://docs.example.com/"));
        cli.Launcher.OnStart = _ => edge.AddWindow(2, 0x5002, cli.Shell.CurrentNumber, (21, "Board", "https://example.com/board"));
        var path = Write("""
            desktops:
              - name: Mail
                launch:
                  - url: https://example.com/board
                    browser: edge
            """);

        var plan = cli.Run("layout", "plan", path);
        var result = cli.Run("layout", "apply", path, "--yes");

        Assert.Contains("launch C:\\Edge\\msedge.exe --new-window https://example.com/board → Mail (waits up to 20s for the tab)", plan.Stdout);
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("shell: move-window 0x5002 3", cli.Timeline);
        Assert.Equal(FakeShell.Id(1), cli.Shell.DescribeWindow(0x5001)!.DesktopId);

        // Open now: applying again opens nothing.
        var again = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");
        Assert.Equal(0, again.GetProperty("changes").GetArrayLength());
        Assert.Contains("is open already", again.GetProperty("notes")[0].GetProperty("message").GetString());
    }

    [Fact]
    public void A_page_in_a_browser_vd_cannot_see_into_is_not_opened_again_and_again()
    {
        var cli = new CliHarness();
        cli.Shell.AddWindow(0x5100, "Start - Google Chrome", "chrome", 1);
        var path = Write("desktops:\n  - name: Mail\n    launch:\n      - url: https://example.com/board\n        browser: chrome\n");

        var data = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");

        Assert.Equal(0, data.GetProperty("changes").GetArrayLength());
        Assert.Contains(data.GetProperty("notes").EnumerateArray(), n => n.GetProperty("message").GetString()!.Contains("vd setup chrome"));
    }

    [Fact]
    public void The_default_browser_opens_a_page_when_vd_does_not_know_it()
    {
        var cli = new CliHarness();
        cli.Launcher.Default = null;
        var path = Write("desktops:\n  - name: Mail\n    launch:\n      - url: https://example.com/board\n");

        var change = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data").GetProperty("changes")[0];

        Assert.Equal("https://example.com/board", change.GetProperty("command").GetString());
        Assert.StartsWith("open https://example.com/board in the default browser → Mail", change.GetProperty("text").GetString());
    }

    [Fact]
    public void Save_never_writes_launch_entries_but_points_to_them()
    {
        var cli = new CliHarness();
        var path = Path.Combine(_folder, "saved.vd.yaml");

        Assert.Equal(0, cli.Run("layout", "save", path).ExitCode);

        var text = File.ReadAllText(path);
        Assert.Contains("# Programs to start when they are missing go under 'launch:'", text);
        Assert.DoesNotContain("launch:\n", text.Replace("\r", string.Empty));
    }

    [Fact]
    public void Command_lines_quote_exactly_what_a_program_splits_back()
    {
        Assert.Equal("plain", CommandLine.Quote("plain"));
        Assert.Equal("\"with space\"", CommandLine.Quote("with space"));
        Assert.Equal("\"\"", CommandLine.Quote(string.Empty));
        Assert.Equal("\"say \\\"hi\\\"\"", CommandLine.Quote("say \"hi\""));
        Assert.Equal("\"C:\\a b\\\\\"", CommandLine.Quote("C:\\a b\\"));
        Assert.Equal("C:\\src\\x", CommandLine.Quote("C:\\src\\x"));
    }

    [Theory]
    [InlineData("MSEdgeHTM", "edge")]
    [InlineData("ChromeHTML", "chrome")]
    [InlineData("FirefoxURL-308046B0AF4A39CB", "firefox")]
    [InlineData("BraveHTML", "brave")]
    [InlineData("SomethingElse", null)]
    public void The_default_browser_is_known_by_its_prog_id(string progId, string? browser)
    {
        Assert.Equal(browser, SystemAppLauncher.BrowserOfProgId(progId));
    }

    [Fact]
    public void A_launch_never_takes_a_window_an_earlier_step_of_the_apply_placed()
    {
        var cli = new CliHarness();
        var path = Write("""
            desktops:
              - name: Orion
                launch:
                  - run: code
                    args: ['C:\src\orion-billing']
                    window: proc:code&title:orion
                    timeout: 5
              - name: Billing
                launch:
                  - run: code
                    args: ['C:\src\billing']
                    window: proc:code&title:billing
                    timeout: 5
            """);

        // The first window matches both entries; the second launch's own window comes a little later.
        cli.Launcher.OnStart = command =>
        {
            if (command.Arguments[0].EndsWith("orion-billing", StringComparison.Ordinal))
            {
                cli.Shell.AddWindow(0x700, "orion-billing - Visual Studio Code", "Code", cli.Shell.CurrentNumber, processId: 70);
                return;
            }

            cli.Clock.OnWait = n =>
            {
                if (n == 2)
                    cli.Shell.AddWindow(0x710, "billing - Visual Studio Code", "Code", cli.Shell.CurrentNumber, processId: 71);
                return true;
            };
        };

        var result = cli.Run("layout", "apply", path, "--yes");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("Orion", cli.Shell.DescribeWindow(0x700)!.DesktopName);
        Assert.Equal("Billing", cli.Shell.DescribeWindow(0x710)!.DesktopName);
    }

    [Fact]
    public void A_window_that_was_open_before_the_start_is_only_taken_when_the_time_is_up()
    {
        var cli = new CliHarness();
        cli.Shell.AddWindow(0x720, "scratch - Visual Studio Code", "Code", 1, processId: 72);

        // A single-instance program: starting it again opens the folder in its old window.
        cli.Launcher.OnStart = _ => cli.Shell.RetitleWindow(0x720, "orion-billing - Visual Studio Code");

        var result = cli.Run("layout", "apply", Write(Orion), "--yes");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(20, cli.Clock.Waits.Count); // waited the whole 5s for a new window first
        Assert.Equal("Orion", cli.Shell.DescribeWindow(0x720)!.DesktopName);
    }

    [Theory]
    [InlineData("https://example.com/board", "url:example.com/board")]
    [InlineData("http://www.example.com/board/", "url:example.com/board")]
    [InlineData("https://example.com/board?tab=1#top", "url:example.com/board")]
    [InlineData("https://outlook.office.com/", "domain:outlook.office.com")]
    [InlineData("https://www.example.com", "domain:example.com")]
    [InlineData("http://localhost:3000/app", "url:localhost:3000/app")]
    public void A_page_is_recognized_by_host_and_path_not_by_its_exact_url(string url, string match)
    {
        Assert.Equal(match, LayoutParser.DefaultPageMatch(new Uri(url)));
    }

    [Fact]
    public void A_page_that_redirected_to_https_and_www_is_not_opened_again()
    {
        var cli = new CliHarness();
        var edge = cli.Bridge.AddBrowser("edge");
        edge.AddWindow(1, 0x5001, 3, (11, "Board", "https://www.example.com/board/?view=week"));
        var path = Write("desktops:\n  - name: Mail\n    launch:\n      - url: http://example.com/board\n        browser: edge\n");

        var data = cli.Run("layout", "plan", path, "--json").Json().GetProperty("data");

        Assert.Equal(0, data.GetProperty("changes").GetArrayLength());
        Assert.Contains("is open already", data.GetProperty("notes")[0].GetProperty("message").GetString());
    }

    [Fact]
    public void A_page_that_never_shows_up_points_at_redirects_and_tab()
    {
        var cli = new CliHarness();
        cli.Bridge.AddBrowser("edge");
        var path = Write("desktops:\n  - name: Mail\n    launch:\n      - url: https://example.com/board\n        browser: edge\n        timeout: 1\n");

        var result = cli.Run("layout", "apply", path, "--yes", "--json");

        Assert.Equal(ExitCodes.Conflict, result.ExitCode);
        var hint = result.Json().GetProperty("error").GetProperty("hint").GetString();
        Assert.Contains("redirects", hint);
        Assert.Contains("set 'tab:' (line 4)", hint);
    }

    [Theory]
    [InlineData("C:\\src\\a&calc")]
    [InlineData("x|more")]
    [InlineData("%PATH%")]
    [InlineData("hi!")]
    [InlineData("say \"hi\"")]
    [InlineData("two\nlines")]
    public void Arguments_cmd_would_run_as_commands_are_refused_for_batch_programs(string argument)
    {
        var cli = new CliHarness();
        var path = Write(Orion.Replace("args: [\"C:\\\\src\\\\orion-billing\"]", $"args: [{JsonSerializer.Serialize(argument)}]"));

        var plan = cli.Run("layout", "plan", path, "--json");
        var apply = cli.Run("layout", "apply", path, "--yes", "--json");

        Assert.Equal(ExitCodes.Usage, plan.ExitCode);
        var error = plan.Json().GetProperty("error").GetProperty("message").GetString();
        Assert.Contains("line 7", error);
        Assert.Contains("batch file", error);
        Assert.Equal(ExitCodes.Usage, apply.ExitCode);
        Assert.Empty(cli.Launcher.Started);

        // The same arguments are fine for a real program, which gets them as they are.
        var exe = Write(Orion.Replace("run: code", "run: notepad").Replace("args: [\"C:\\\\src\\\\orion-billing\"]", $"args: [{JsonSerializer.Serialize(argument)}]"), "exe.vd.yaml");
        Assert.Equal(0, cli.Run("layout", "plan", exe).ExitCode);
    }

    [Fact]
    public void The_launcher_itself_never_hands_cmd_an_unsafe_argument()
    {
        var command = new LaunchCommand(Path.Combine(_folder, "never-created.cmd"), ["a&md pwned"]);

        var error = Assert.Throws<CliException>(() => new SystemAppLauncher().Start(command));

        Assert.Contains("batch file", error.Message);
        Assert.False(Directory.Exists(Path.Combine(_folder, "pwned")));
        Assert.Null(LaunchCommand.UnsafeBatchArgument(@"C:\Windows\notepad.exe", ["a&b"]));
        Assert.Null(LaunchCommand.UnsafeBatchArgument(@"C:\tools\code.CMD", [@"C:\src\orion billing", "--new-window"]));
    }

    [Fact]
    public void Quiet_yes_still_prints_the_commands_it_starts()
    {
        var cli = new CliHarness();
        WindowAppears(cli);

        var result = cli.Run("layout", "apply", Write(Orion), "--yes", "--quiet");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains($"starts {Command}", result.Stderr);
        Assert.Equal(string.Empty, result.Stdout);
    }

    [Fact]
    public void Journals_of_launches_keep_their_command_through_json()
    {
        var step = new LayoutJournalStep { Kind = "app.launch", Command = Command, Launched = true };

        var back = JsonSerializer.Deserialize<LayoutJournalStep>(JsonSerializer.Serialize(step))!;

        Assert.Equal(Command, back.Command);
        Assert.True(back.Launched);
    }
}
