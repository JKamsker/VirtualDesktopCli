using System.IO.Pipes;
using System.Text.Json;
using Spectre.Console.Testing;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Bridge;

namespace Vd.Cli.Tests;

public class TabUnitTests
{
    private static BrowserWindow Window(int id, string activeTitle, int left = 0, int width = 800) =>
        new(id, false, false, "normal", left, 0, width, 600, [new BrowserTab(id * 10, 0, activeTitle, "https://x", true, false, false, false, -1)]);

    private static BrowserWindowMatcher.Candidate Candidate(nint handle, string title, int left = 0, int width = 800, int dpi = 96) =>
        new(handle, title, new WindowFrame(left, 0, width, 600 * dpi / 96, dpi));

    [Fact]
    public void Matcher_links_windows_by_active_tab_title_despite_browser_decorations()
    {
        var matched = BrowserWindowMatcher.Match(
            [Window(1, "Inbox"), Window(2, "[PROJ-101] Export  settings page - Jira")],
            [Candidate(0xA, "[PROJ-101] Export settings page - Jira und 7 weitere Seiten - Work – Microsoft\u200B Edge"), Candidate(0xB, "Inbox - Microsoft Edge")]);

        Assert.Equal((nint)0xB, matched[1]);
        Assert.Equal((nint)0xA, matched[2]);
    }

    [Fact]
    public void Matcher_uses_bounds_scaled_by_dpi_to_split_equal_titles()
    {
        var matched = BrowserWindowMatcher.Match(
            [Window(1, "New Tab", left: 0), Window(2, "New Tab", left: 1000)],
            [Candidate(0xA, "New Tab - Edge", left: 1500, width: 1200, dpi: 144), Candidate(0xB, "New Tab - Edge", left: 0, width: 1200, dpi: 144)]);

        Assert.Equal((nint)0xB, matched[1]);
        Assert.Equal((nint)0xA, matched[2]);
    }

    [Fact]
    public void Matcher_leaves_indistinguishable_windows_unmatched()
    {
        var matched = BrowserWindowMatcher.Match(
            [Window(1, "New Tab"), Window(2, "New Tab")],
            [Candidate(0xA, "New Tab - Edge"), Candidate(0xB, "New Tab - Edge")]);

        Assert.Empty(matched);
    }

    [Fact]
    public void Matcher_uses_remembered_pairs_to_split_identical_windows()
    {
        var matched = BrowserWindowMatcher.Match(
            [Window(1, "New Tab"), Window(2, "New Tab")],
            [Candidate(0xA, "New Tab - Edge"), Candidate(0xB, "New Tab - Edge")],
            new Dictionary<int, nint> { [2] = 0xA });

        Assert.Equal((nint)0xA, matched[2]);
        Assert.Equal((nint)0xB, matched[1]);
    }

    [Fact]
    public void Matcher_ignores_remembered_pairs_whose_title_no_longer_fits()
    {
        var matched = BrowserWindowMatcher.Match(
            [Window(1, "Inbox")],
            [Candidate(0xA, "Jira - Edge"), Candidate(0xB, "Inbox - Edge")],
            new Dictionary<int, nint> { [1] = 0xA });

        Assert.Equal((nint)0xB, matched[1]);
    }

    [Fact]
    public void Matcher_does_not_guess_when_two_windows_claim_one_handle()
    {
        var matched = BrowserWindowMatcher.Match([Window(1, "Jira"), Window(2, "Jira")], [Candidate(0xA, "Jira - Edge")]);

        Assert.Empty(matched);
    }

    [Theory]
    [InlineData("active", TabQueryKind.Active, "active")]
    [InlineData("edge:123", TabQueryKind.Id, "edge:123")]
    [InlineData("terminal:0x1A2B:2", TabQueryKind.Id, "terminal:0x1A2B:2")]
    [InlineData("domain:www.GitHub.com", TabQueryKind.Domain, "github.com")]
    [InlineData("url:/pull/", TabQueryKind.Url, "/pull/")]
    [InlineData("title:Inbox", TabQueryKind.Title, "Inbox")]
    [InlineData("group:Orion", TabQueryKind.Group, "Orion")]
    [InlineData("window:0x5002", TabQueryKind.Window, "0x5002")]
    [InlineData("https://x", TabQueryKind.Text, "https://x")]
    [InlineData("jira", TabQueryKind.Text, "jira")]
    public void Tab_selector_parses_supported_forms(string token, TabQueryKind kind, string value)
    {
        var query = TabSelector.Parse(token);

        Assert.Equal(kind, query.Kind);
        Assert.Equal(value, query.Value);
    }

    [Fact]
    public void Window_selector_needs_a_handle()
    {
        Assert.Equal(ExitCodes.Usage, Assert.Throws<CliException>(() => TabSelector.Parse("window:chrome")).ExitCode);
    }

    [Theory]
    [InlineData("https://www.github.com/x", "github.com")]
    [InlineData("https://northwind.atlassian.net/browse/1", "northwind.atlassian.net")]
    [InlineData("edge://settings", "edge:")]
    [InlineData("", null)]
    public void Domain_is_the_host_without_www_or_the_scheme(string url, string? domain)
    {
        var tab = new TabInfo("edge:1", "edge", 0, "t", url, false, false, null, null);

        Assert.Equal(domain, tab.Domain);
    }

    [Fact]
    public async Task Native_messaging_frames_round_trip()
    {
        using var stream = new MemoryStream();
        await NativeMessaging.WriteAsync(stream, """{"a":"ü"}""", CancellationToken.None);
        await NativeMessaging.WriteAsync(stream, "{}", CancellationToken.None);
        stream.Position = 0;

        Assert.Equal("""{"a":"ü"}""", await NativeMessaging.ReadAsync(stream, CancellationToken.None));
        Assert.Equal("{}", await NativeMessaging.ReadAsync(stream, CancellationToken.None));
        Assert.Null(await NativeMessaging.ReadAsync(stream, CancellationToken.None));
    }

    [Fact]
    public void Native_host_is_recognized_from_browser_arguments_only()
    {
        Assert.True(NativeHost.IsInvocation(["chrome-extension://pnhelfhijkfnpojlfgdmchjpcamdccpg/", "--parent-window=0"]));
        Assert.True(NativeHost.IsInvocation(["chrome-extension://pnhelfhijkfnpojlfgdmchjpcamdccpg/"]));
        Assert.True(NativeHost.IsInvocation([@"C:\x\firefox.json", "vd-tabs@jkamsker.github.io"]));
        Assert.False(NativeHost.IsInvocation(["tab", "list"]));
        Assert.False(NativeHost.IsInvocation([]));

        // Host mode takes over stdin, so a normal command that merely mentions the add-on id must not enter it.
        Assert.False(NativeHost.IsInvocation(["tab", "list", "vd-tabs@jkamsker.github.io"]));
        Assert.False(NativeHost.IsInvocation(["vd-tabs@jkamsker.github.io"]));
        Assert.False(NativeHost.IsInvocation(["tab", "vd-tabs@jkamsker.github.io"]));
        Assert.False(NativeHost.IsInvocation(["chrome-extension://pnhelfhijkfnpojlfgdmchjpcamdccpg/", "list"]));
    }

    /// <summary>
    /// The real native host and pipe client, with this test playing the extension:
    /// requests reach the "extension" and its answers (and errors) come back to vd.
    /// </summary>
    [Fact]
    public async Task Native_host_relays_requests_between_vd_and_the_extension()
    {
        const string Browser = "vdtestbrowser";
        using var toHost = new AnonymousPipeServerStream(PipeDirection.Out);
        using var hostIn = new AnonymousPipeClientStream(PipeDirection.In, toHost.ClientSafePipeHandle);
        using var fromHost = new AnonymousPipeServerStream(PipeDirection.In);
        using var hostOut = new AnonymousPipeClientStream(PipeDirection.Out, fromHost.ClientSafePipeHandle);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(30));

        var host = Task.Run(() => NativeHost.RunAsync(hostIn, hostOut, cts.Token), cts.Token);
        await NativeMessaging.WriteAsync(toHost,
            """{"type":"hello","protocol":1,"browser":"vdtestbrowser","extensionVersion":"9.9.9","userAgent":"test"}""", cts.Token);

        var extension = Task.Run(async () =>
        {
            while (await NativeMessaging.ReadAsync(fromHost, cts.Token) is { } json)
            {
                using var request = JsonDocument.Parse(json);
                var id = request.RootElement.GetProperty("id").GetInt32();
                var reply = request.RootElement.GetProperty("method").GetString() switch
                {
                    "list" => $$$"""{"type":"response","id":{{{id}}},"result":{"windows":[{"id":1,"focused":true,"incognito":false,"state":"normal","left":0,"top":0,"width":800,"height":600,"tabs":[{"id":7,"index":0,"title":"Hi","url":"https://x","active":true,"pinned":false,"audible":false,"discarded":false,"groupId":-1}]}],"groups":[]}}""",
                    "move" => $$$"""{"type":"response","id":{{{id}}},"result":{"windowId":2,"created":true,"moved":{{{request.RootElement.GetProperty("params").GetProperty("tabIds").GetArrayLength()}}}}}""",
                    _ => $$"""{"type":"response","id":{{id}},"error":"No tab with id: 99."}""",
                };
                await NativeMessaging.WriteAsync(toHost, reply, cts.Token);
            }
        }, cts.Token);

        var runtime = new CliRuntime(new FixedConsoles());
        var bridge = new PipeTabBridge(runtime);
        IBrowserConnection? connection = null;
        while (connection is null)
        {
            cts.Token.ThrowIfCancellationRequested();
            connection = bridge.Connect().FirstOrDefault(c => c.Info.Browser == Browser);
            if (connection is null)
                await Task.Delay(50, cts.Token);
        }

        Assert.Equal("9.9.9", connection.Info.ExtensionVersion);
        Assert.Equal("Hi", connection.List().Windows[0].Tabs[0].Title);
        Assert.Equal(new BrowserMoveResult(2, true, 2), connection.Move([7, 8], null));
        var error = Assert.Throws<CliException>(() => connection.Focus(99));
        Assert.Equal("browser_error", error.Kind);
        Assert.Contains("No tab with id: 99", error.Message);

        // The browser disconnecting ends the host and takes its pipe away.
        toHost.Dispose();
        Assert.Equal(0, await host.WaitAsync(cts.Token));
        Assert.DoesNotContain(bridge.Connect(), c => c.Info.Browser == Browser);

        // The host process would exit here; closing its stdout ends the fake extension's read loop.
        hostOut.Dispose();
        await extension.WaitAsync(cts.Token);
    }

    private sealed class FixedConsoles : IConsoleFactory
    {
        public Spectre.Console.IAnsiConsole Create(bool stderr, bool noColor) => new TestConsole();
    }

    [Theory]
    [InlineData("title:")]
    [InlineData("url:")]
    [InlineData("url=")]
    [InlineData("domain:")]
    [InlineData("group: ")]
    public void Tab_selector_rejects_a_prefix_with_nothing_after_it(string token)
    {
        Assert.Equal(ExitCodes.Usage, Assert.Throws<CliException>(() => TabSelector.Parse(token)).ExitCode);
    }

    [Theory]
    [InlineData("edge:123", TabQueryKind.Id)]
    [InlineData("terminal:0x1A2B:2", TabQueryKind.Id)]
    [InlineData("terminal:6699:2", TabQueryKind.Id)]
    [InlineData("edge://settings", TabQueryKind.Text)]
    [InlineData("edge:beta", TabQueryKind.Text)]
    [InlineData("chrome:12a", TabQueryKind.Text)]
    [InlineData("terminal:0x1A2B", TabQueryKind.Text)]
    [InlineData("terminal:main:2", TabQueryKind.Text)]
    public void Only_a_number_or_the_terminal_form_after_an_app_is_a_tab_id(string token, TabQueryKind kind)
    {
        Assert.Equal(kind, TabSelector.Parse(token).Kind);
    }
}
