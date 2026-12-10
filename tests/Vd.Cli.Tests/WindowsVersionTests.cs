using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Tests;

/// <summary>Interface variant selection per Windows build, feature availability, and how commands report gaps.</summary>
public sealed class WindowsVersionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vd-tests", "winver-" + Guid.NewGuid().ToString("N"));

    public WindowsVersionTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(14393, 0, "A")]     // Windows 10 1607, Windows Server 2016
    [InlineData(15063, 2614, "A")]  // 1703
    [InlineData(16299, 2166, "A")]  // 1709
    [InlineData(17134, 2208, "B")]  // 1803
    [InlineData(17763, 1, "C")]     // 1809, Windows Server 2019
    [InlineData(18363, 2274, "C")]  // 1909
    [InlineData(19041, 1, "C")]     // 2004
    [InlineData(19045, 5011, "C")]  // 22H2
    [InlineData(20348, 5870, "D")]  // Windows Server 2022 (the windows-2022 runner)
    [InlineData(22000, 51, "E")]    // Windows 11 21H2
    [InlineData(22483, 1011, "F")]  // 22H2 Insider build
    [InlineData(22621, 2000, "F")]
    [InlineData(22621, 2214, "F")]
    [InlineData(22621, 2215, "G")]
    [InlineData(22631, 2715, "G")]
    [InlineData(22631, 3084, "G")]
    [InlineData(22631, 3085, "H")]
    [InlineData(22621, 4890, "H")]
    [InlineData(26100, 863, "I")]   // 24H2, Windows Server 2025 (the windows-2025 runner)
    [InlineData(26200, 9974, "I")]  // 25H2 (the windows-11-arm runner)
    [InlineData(26300, 9911, "I")]
    [InlineData(27000, 1, "I")]     // newer than any known build
    public void Build_and_update_revision_select_the_variant(int build, int ubr, string expected)
    {
        Assert.Equal(expected, ShellVariants.Select(build, ubr)?.Id);
        Assert.Null(ShellVariants.UnsupportedReason(build));
    }

    [Theory]
    [InlineData(10240)] // Windows 10 1507
    [InlineData(10586)] // 1511
    [InlineData(14392)]
    [InlineData(25314)] // Canary 2023
    public void Builds_without_a_known_layout_are_unsupported_with_a_reason(int build)
    {
        Assert.Null(ShellVariants.Select(build, 0));
        Assert.Empty(ShellVariants.Candidates(build, 0));
        Assert.Contains(build.ToString(System.Globalization.CultureInfo.InvariantCulture), ShellVariants.UnsupportedReason(build));
    }

    [Fact]
    public void Without_a_readable_update_revision_22H2_tries_every_22H2_variant()
    {
        Assert.Equal(["F", "G", "H"], ShellVariants.Candidates(22621, 0).Select(v => v.Id));
        Assert.Equal(["H", "G", "F"], ShellVariants.Candidates(22631, 4460).Select(v => v.Id));
    }

    [Fact]
    public void Variants_that_share_an_iid_but_not_a_layout_are_never_tried_for_each_other()
    {
        var builds = new[] { 14393, 17134, 17763, 19045, 20348, 21000, 22000, 22448, 22449, 22621, 22631, 26100, 26300, 30000 };
        foreach (var build in builds)
        {
            foreach (var ubr in new[] { 0, 2214, 2215, 3084, 3085, 9999 })
            {
                var ids = ShellVariants.Candidates(build, ubr).Select(v => v.Id).ToList();
                Assert.False(ids.Contains("E") && ids.Contains("F"), $"{build}.{ubr}: {string.Join(",", ids)}");
                Assert.False(ids.Contains("H") && ids.Contains("I"), $"{build}.{ubr}: {string.Join(",", ids)}");
                Assert.Equal(ids.Count, ids.Distinct().Count());
            }
        }
    }

    [Theory]
    // build, ubr, names, reorder, wallpapers, animated switch
    [InlineData(14393, 0, false, false, false, false)]
    [InlineData(17134, 0, false, false, false, false)]
    [InlineData(17763, 0, false, false, false, false)]
    [InlineData(18363, 0, false, false, false, false)]
    [InlineData(19041, 0, true, false, false, false)]
    [InlineData(19045, 0, true, false, false, false)]
    [InlineData(20348, 0, true, false, false, false)]
    [InlineData(22000, 0, true, true, true, false)]
    [InlineData(22621, 2000, true, true, true, false)]
    [InlineData(22621, 2215, true, true, true, true)]
    [InlineData(22631, 3085, true, true, true, true)]
    [InlineData(26100, 0, true, true, true, true)]
    public void Features_follow_the_variant(int build, int ubr, bool names, bool reorder, bool wallpapers, bool animated)
    {
        var capabilities = ShellVariants.Select(build, ubr)!.Capabilities(build, ubr);

        Assert.Equal(names, capabilities.Supports(ShellFeature.DesktopNames));
        Assert.Equal(reorder, capabilities.Supports(ShellFeature.ReorderDesktops));
        Assert.Equal(wallpapers, capabilities.Supports(ShellFeature.Wallpapers));
        Assert.Equal(animated, capabilities.Supports(ShellFeature.AnimatedSwitch));
    }

    [Fact]
    public void A_missing_feature_is_an_unsupported_error_naming_the_windows_version()
    {
        var capabilities = ShellVariants.C.Capabilities(17763, 1);

        var ex = Assert.Throws<CliException>(() => capabilities.Require(ShellFeature.DesktopNames));

        Assert.Equal("unsupported", ex.Kind);
        Assert.Equal(ExitCodes.Conflict, ex.ExitCode);
        Assert.Contains("Windows 10 1809 to 22H2", ex.Message);
        Assert.Contains("17763.1", ex.Message);
        Assert.Contains("19041", ex.Hint);
    }

    [Fact]
    public void Rename_before_windows_10_2004_is_unsupported_and_changes_nothing()
    {
        var cli = Cli(ShellVariants.C, 18363);

        var result = cli.Run("desktop", "rename", "2", "Code", "--json");

        Assert.Equal(ExitCodes.Conflict, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("unsupported", error.GetProperty("kind").GetString());
        Assert.Contains("Windows 10 1809 to 22H2", error.GetProperty("message").GetString());
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void Create_with_a_name_is_unsupported_without_names_even_as_a_dry_run_but_create_alone_works()
    {
        var cli = Cli(ShellVariants.A, 14393);

        Assert.Equal(ExitCodes.Conflict, cli.Run("desktop", "create", "--name", "X").ExitCode);
        Assert.Equal(ExitCodes.Conflict, cli.Run("desktop", "create", "--name", "X", "--dry-run").ExitCode);
        Assert.Empty(cli.Shell.Calls);

        Assert.Equal(0, cli.Run("desktop", "create").ExitCode);
        Assert.Equal(["create "], cli.Shell.Calls);
    }

    [Fact]
    public void Server_2022_names_and_switches_but_cannot_reorder_or_set_wallpapers()
    {
        var cli = Cli(ShellVariants.D, 20348);
        var image = Path.Combine(_folder, "wall.png");
        File.WriteAllBytes(image, [0]);

        var move = cli.Run("desktop", "move", "Mail", "1", "--json");
        Assert.Equal(ExitCodes.Conflict, move.ExitCode);
        Assert.Contains("Reordering desktops is not available on Windows Server 2022", move.Json().GetProperty("error").GetProperty("message").GetString());

        Assert.Equal(ExitCodes.Conflict, cli.Run("desktop", "wallpaper", "Mail", image).ExitCode);
        Assert.Empty(cli.Shell.Calls);

        Assert.Equal(0, cli.Run("desktop", "rename", "Mail", "Inbox").ExitCode);
        Assert.Equal(0, cli.Run("desktop", "switch", "Inbox").ExitCode);
        Assert.Equal(["rename 3 Inbox", "switch 3"], cli.Shell.Calls);
    }

    [Fact]
    public void A_layout_that_reorders_fails_up_front_where_windows_cannot_reorder()
    {
        var cli = Cli(ShellVariants.D, 20348);
        var path = Layout("""
            desktops:
              - name: Mail
              - name: Work
            options:
              order: true
            """);

        var plan = cli.Run("layout", "plan", path, "--json");
        Assert.Equal(ExitCodes.Conflict, plan.ExitCode);
        Assert.Contains("options.order", plan.Json().GetProperty("error").GetProperty("message").GetString());

        Assert.Equal(ExitCodes.Conflict, cli.Run("layout", "apply", path, "--yes").ExitCode);
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void A_layout_that_creates_desktops_fails_up_front_without_names()
    {
        var cli = Cli(ShellVariants.C, 17763);
        var path = Layout("""
            desktops:
              - name: Research
            """);

        var apply = cli.Run("layout", "apply", path, "--yes", "--json");

        Assert.Equal(ExitCodes.Conflict, apply.ExitCode);
        Assert.Equal("unsupported", apply.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(cli.Shell.Calls);
    }

    [Fact]
    public void A_layout_that_only_places_windows_on_existing_desktops_works_without_names()
    {
        var cli = Cli(ShellVariants.A, 14393);
        var path = Layout("""
            desktops:
              - name: Desktop 1
                from: 1
                windows:
                  - proc:olk
            """);

        var apply = cli.Run("layout", "apply", path, "--yes");

        Assert.Equal(0, apply.ExitCode);
        Assert.Equal(["move-window 0x100 1"], cli.Shell.Calls);
    }

    [Fact]
    public void Doctor_lists_the_features_this_windows_lacks_without_failing()
    {
        var cli = Cli(ShellVariants.C, 17763);

        var data = cli.Run("doctor", "--json").Json().GetProperty("data");

        Assert.True(data.GetProperty("healthy").GetBoolean());
        Assert.Equal("C", data.GetProperty("variant").GetString());
        Assert.False(data.GetProperty("capabilities").GetProperty("desktopNames").GetBoolean());
        var checks = data.GetProperty("checks").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!);
        Assert.False(checks["Desktop names"].GetProperty("ok").GetBoolean());
        Assert.True(checks["Desktop names"].GetProperty("informational").GetBoolean());
        Assert.Contains("19041", checks["Desktop names"].GetProperty("detail").GetString());
        Assert.Contains("variant C", checks["Shell interface"].GetProperty("detail").GetString());
    }

    private static CliHarness Cli(ShellVariant variant, int build)
    {
        var cli = new CliHarness();
        cli.Shell.Capabilities = variant.Capabilities(build, 1);
        return cli;
    }

    private string Layout(string content)
    {
        var path = Path.Combine(_folder, "layout.vd.yaml");
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Only_variant_A_has_unverified_window_views_and_there_pinning_is_off()
    {
        Assert.Equal(["A"], ShellVariants.All.Where(v => !v.ViewsVerified).Select(v => v.Id));

        foreach (var build in new[] { 14393, 15063, 16299 })
        {
            var capabilities = ShellVariants.Select(build, 0)!.Capabilities(build, 0);
            Assert.False(capabilities.WindowViews);
            Assert.False(capabilities.Supports(ShellFeature.PinWindows));
        }

        foreach (var build in new[] { 17134, 17763, 20348, 22000, 22631, 26100 })
            Assert.True(ShellVariants.Select(build, 3085)!.Capabilities(build, 3085).Supports(ShellFeature.PinWindows));
    }

    [Fact]
    public void On_1607_pinning_is_unsupported_even_as_a_dry_run_and_doctor_says_why()
    {
        var cli = Cli(ShellVariants.A, 14393);

        var pin = cli.Run("window", "pin", "0x200", "--dry-run", "--json");
        Assert.Equal(ExitCodes.Conflict, pin.ExitCode);
        Assert.Equal("unsupported", pin.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Equal(ExitCodes.Conflict, cli.Run("window", "unpin", "0x200", "--app").ExitCode);
        Assert.Empty(cli.Shell.Calls);

        // Moving still works: vd uses the public API there.
        Assert.Equal(0, cli.Run("window", "move", "0x200", "3").ExitCode);

        var checks = cli.Run("doctor", "--json").Json().GetProperty("data").GetProperty("checks").EnumerateArray()
            .ToDictionary(c => c.GetProperty("name").GetString()!);
        Assert.Equal("unverified on this build, using the public API (no pinning)", checks["Window views"].GetProperty("detail").GetString());
        Assert.True(checks["Window views"].GetProperty("warning").GetBoolean());
        Assert.False(checks["Pin to all desktops"].GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void A_build_newer_than_vd_knows_reads_but_changes_nothing_without_the_opt_in()
    {
        var cli = Cli(ShellVariants.I, ShellVariants.NewestKnownBuild + 100);
        Environment.SetEnvironmentVariable(ShellVariants.AllowUnknownBuildVariable, null);
        try
        {
            Assert.Equal(0, cli.Run("desktop", "list").ExitCode);
            Assert.Equal(0, cli.Run("window", "list").ExitCode);
            Assert.Equal(0, cli.Run("desktop", "switch", "2", "--dry-run").ExitCode);

            var refused = cli.Run("desktop", "switch", "2", "--json");
            Assert.Equal(ExitCodes.Conflict, refused.ExitCode);
            var error = refused.Json().GetProperty("error");
            Assert.Equal("unsupported", error.GetProperty("kind").GetString());
            Assert.Contains(ShellVariants.AllowUnknownBuildVariable, error.GetProperty("hint").GetString());
            Assert.Equal(ExitCodes.Conflict, cli.Run("window", "move", "0x200", "3").ExitCode);
            Assert.Empty(cli.Shell.Calls);

            var doctor = cli.Run("doctor", "--json").Json().GetProperty("data").GetProperty("checks").EnumerateArray()
                .Single(c => c.GetProperty("name").GetString() == "Newer build");
            Assert.True(doctor.GetProperty("warning").GetBoolean());
            Assert.Contains("changes nothing until", doctor.GetProperty("detail").GetString());

            Environment.SetEnvironmentVariable(ShellVariants.AllowUnknownBuildVariable, "1");
            Assert.Equal(0, cli.Run("desktop", "switch", "2").ExitCode);
            Assert.Equal(["switch 2"], cli.Shell.Calls);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ShellVariants.AllowUnknownBuildVariable, null);
        }

        // The newest checked build itself needs no opt-in.
        var known = Cli(ShellVariants.I, ShellVariants.NewestKnownBuild);
        Assert.Equal(0, known.Run("desktop", "switch", "2").ExitCode);
    }

    [Fact]
    public void Watching_and_launching_wait_for_the_opt_in_on_a_build_newer_than_vd_knows()
    {
        var cli = Cli(ShellVariants.I, ShellVariants.NewestKnownBuild + 100);
        var layout = Path.Combine(Path.GetTempPath(), "vd-tests", $"guard-{Guid.NewGuid():N}.vd.yaml");
        Directory.CreateDirectory(Path.GetDirectoryName(layout)!);
        File.WriteAllText(layout, "desktops:\n  - name: Mail\n    launch:\n      - run: notepad\n        window: proc:notepad\n");
        Environment.SetEnvironmentVariable(ShellVariants.AllowUnknownBuildVariable, null);
        try
        {
            var watch = cli.Run("layout", "watch", layout, "--json");
            Assert.Equal(ExitCodes.Conflict, watch.ExitCode);
            Assert.Equal("unsupported", watch.Json().GetProperty("error").GetProperty("kind").GetString());
            Assert.Equal(ExitCodes.Conflict, cli.Run("layout", "apply", layout, "--yes").ExitCode);
            Assert.Empty(cli.Launcher.Started);
            Assert.Empty(cli.Clock.Waits);

            // Looking, installing and checking change no desktop, so they need no opt-in.
            cli.Clock.OnWait = _ => false;
            Assert.Equal(0, cli.Run("layout", "watch", layout, "--dry-run").ExitCode);
            Assert.Equal(0, cli.Run("layout", "watch", layout, "--install").ExitCode);
            Assert.Equal(0, cli.Run("layout", "watch", "--status").ExitCode);
            Assert.Empty(cli.Shell.Calls);
        }
        finally
        {
            File.Delete(layout);
        }
    }

    [Fact]
    public void Doctor_shows_the_prediction_on_the_build_row_and_the_connection_on_the_shell_row()
    {
        var cli = Cli(ShellVariants.C, 17763);

        var checks = cli.Run("doctor", "--json").Json().GetProperty("data").GetProperty("checks").EnumerateArray()
            .ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("detail").GetString()!);

        Assert.Contains("expected", checks["Windows build"]);
        Assert.StartsWith("variant C connected", checks["Shell interface"]);
        Assert.Contains("features:", checks["Shell interface"]);
        Assert.DoesNotContain("Windows 10 1809 to 22H2", checks["Shell interface"]); // the release text is the build row's
    }

    [Theory]
    [InlineData(10240)]
    [InlineData(25314)]
    public void Connecting_on_a_build_without_a_variant_reports_why(int build)
    {
        var ex = Assert.Throws<CliException>(() => Vd.Cli.Shell.Interop.ShellServices.Connect(build, 0));

        Assert.Equal("unsupported", ex.Kind);
        Assert.Contains(build.ToString(System.Globalization.CultureInfo.InvariantCulture), ex.Message);
    }

    [Fact]
    public void Renaming_a_terminal_tab_on_a_build_newer_than_vd_knows_needs_no_opt_in_and_never_switches_desktops()
    {
        var cli = Cli(ShellVariants.I, ShellVariants.NewestKnownBuild + 100);
        cli.Shell.AddWindow(0x6001, "PowerShell", "WindowsTerminal", 1);
        cli.Terminal.Tabs[0x6001] = [new(0, "PowerShell", true)];
        Environment.SetEnvironmentVariable(ShellVariants.AllowUnknownBuildVariable, null);

        Assert.Equal(0, cli.Run("tab", "rename", "terminal:0x6001:1", "build").ExitCode);

        Assert.Equal(["rename 0x6001 0 build"], cli.Terminal.Calls);
        Assert.Empty(cli.Shell.Calls);
    }

    // Variant A lists windows with EnumWindows; this is its Alt+Tab filter.
    [Theory]
    [InlineData(true, true, 0, false, false, "Notepad", 0, true)]                         // a plain app window
    [InlineData(false, true, 0, false, false, "Notepad", 0, false)]                       // invisible
    [InlineData(true, false, 0, false, false, "Notepad", 0, false)]                       // untitled
    [InlineData(true, true, 0, false, false, "Windows.UI.Core.CoreWindow", 0, false)]     // UWP content window
    [InlineData(true, true, 0, false, false, "Windows.Internal.Shell.TabProxyWindow", 0, false)]
    [InlineData(true, true, 0, false, false, "ApplicationFrameWindow", 1, false)]         // cloaked by the app (suspended)
    [InlineData(true, true, 0, false, false, "Notepad", 4, false)]                        // cloaked with its owner
    [InlineData(true, true, 0, false, false, "Notepad", 2, true)]                         // cloaked by the shell: another desktop
    [InlineData(true, true, 0x00000080, false, false, "Palette", 0, false)]               // WS_EX_TOOLWINDOW
    [InlineData(true, true, 0x08000000, false, false, "Osd", 0, false)]                   // WS_EX_NOACTIVATE
    [InlineData(true, true, 0, true, true, "#32770", 0, false)]                           // a dialog over its visible owner
    [InlineData(true, true, 0, true, false, "WindowsForms10.Window", 0, true)]            // main window under a hidden owner
    [InlineData(true, true, 0x00040000, true, true, "#32770", 0, true)]                   // WS_EX_APPWINDOW wins over the owner
    [InlineData(true, true, 0x00040080, false, false, "Palette", 0, true)]                // ... and over WS_EX_TOOLWINDOW
    [InlineData(true, true, 0x00040000, false, false, "Notepad", 1, false)]               // but not over the app's cloak
    public void The_public_window_list_follows_the_alt_tab_rules(
        bool visible, bool titled, int exStyle, bool owned, bool ownerVisible, string className, int cloaked, bool listed)
    {
        var facts = new Vd.Cli.Shell.Interop.WindowCatalog.SwitcherFacts(visible, titled, exStyle, owned, ownerVisible, className, cloaked);

        Assert.Equal(listed, Vd.Cli.Shell.Interop.WindowCatalog.IsSwitcherWindow(facts));
    }
}
