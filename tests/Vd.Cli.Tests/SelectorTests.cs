using Vd.Cli.Common;
using Vd.Cli.Desktops;
using Vd.Cli.Windows;

namespace Vd.Cli.Tests;

public class SelectorTests
{
    private static readonly FakeShell Shell = new();

    [Theory]
    [InlineData("2", 2)]
    [InlineData("work", 2)]
    [InlineData("Mai", 3)]
    [InlineData("current", 1)]
    [InlineData("next", 2)]
    [InlineData("last", 3)]
    [InlineData("00000000-0000-0000-0000-000000000003", 3)]
    public void Desktop_selector_resolves_supported_forms(string token, int expectedNumber)
    {
        Assert.Equal(expectedNumber, DesktopSelector.Resolve(token, Shell.GetDesktops()).Number);
    }

    [Fact]
    public void Desktop_selector_rejects_ambiguous_partial_names()
    {
        // "Desktop 1" is the only unnamed desktop, but "o" is in "Desktop 1" and "Work".
        var ex = Assert.Throws<CliException>(() => DesktopSelector.Resolve("o", Shell.GetDesktops()));
        Assert.Equal(ExitCodes.Usage, ex.ExitCode);
    }

    [Theory]
    [InlineData("4")]
    [InlineData("prev")]
    [InlineData("nope")]
    public void Desktop_selector_reports_not_found(string token)
    {
        var ex = Assert.Throws<CliException>(() => DesktopSelector.Resolve(token, Shell.GetDesktops()));
        Assert.Equal(ExitCodes.NotFound, ex.ExitCode);
    }

    [Theory]
    [InlineData("active", WindowQueryKind.Active, "active")]
    [InlineData("0x1A2B", WindowQueryKind.Handle, "0x1A2B")]
    [InlineData("6699", WindowQueryKind.Handle, "6699")]
    [InlineData("pid:42", WindowQueryKind.ProcessId, "42")]
    [InlineData("proc:chrome.exe", WindowQueryKind.ProcessName, "chrome")]
    [InlineData("title:Inbox", WindowQueryKind.Title, "Inbox")]
    [InlineData("Visual Studio", WindowQueryKind.Title, "Visual Studio")]
    public void Window_selector_parses_supported_forms(string token, WindowQueryKind kind, string value)
    {
        var query = WindowSelector.Parse(token);

        Assert.Equal(kind, query.Kind);
        Assert.Equal(value, query.Value);
    }

    [Fact]
    public void Window_selector_parses_hex_handles()
    {
        Assert.Equal((nint)0x1A2B, WindowSelector.Parse("0x1a2b").Handle);
    }

    [Fact]
    public void Window_selector_combines_an_app_and_a_title()
    {
        var query = WindowSelector.Parse("proc:explorer.exe&title:Cloud & Co");

        Assert.Equal(WindowQueryKind.ProcessTitle, query.Kind);
        Assert.Equal("explorer", query.Process);
        Assert.Equal("Cloud & Co", query.Value);

        var shell = new FakeShell();
        shell.AddWindow(0x830, "Cloud – File Explorer", "explorer", 1);
        shell.AddWindow(0x840, "Cloud pricing — Mozilla Firefox", "firefox", 1);
        Assert.Equal([(nint)0x830], WindowSelector.Resolve("proc:explorer&title:cloud", shell).Select(w => w.Handle));
    }

    [Theory]
    [InlineData("title:")]
    [InlineData("title:   ")]
    [InlineData("proc:")]
    [InlineData("process:")]
    [InlineData("proc:explorer&title:")]
    [InlineData("proc:&title:Cloud")]
    public void Window_selector_rejects_a_prefix_with_nothing_after_it(string token)
    {
        var ex = Assert.Throws<CliException>(() => WindowSelector.Parse(token));

        Assert.Equal(ExitCodes.Usage, ex.ExitCode);
        Assert.Contains("nothing after the prefix", ex.Message);
    }
}
