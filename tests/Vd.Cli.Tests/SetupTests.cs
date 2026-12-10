using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vd.Cli.Common;
using Vd.Cli.Tabs.Setup;

namespace Vd.Cli.Tests;

public sealed class SetupTests : IDisposable
{
    private const string EdgeHostKey = @"Software\Microsoft\Edge\NativeMessagingHosts\com.jkamsker.vd";

    private readonly CliHarness _cli = new();

    public void Dispose() => _cli.Setup.Dispose();

    [Fact]
    public void Setup_registers_every_installed_browser()
    {
        var result = _cli.Run("setup", "--json");

        Assert.Equal(0, result.ExitCode);
        var browsers = result.Json().GetProperty("data").GetProperty("browsers").EnumerateArray().ToList();
        Assert.Equal(["edge", "firefox"], browsers.Select(b => b.GetProperty("browser").GetString()));
        Assert.All(browsers, b => Assert.True(b.GetProperty("registered").GetBoolean()));
        Assert.Equal("Unpacked", browsers[0].GetProperty("route").GetString());
        Assert.Contains("Load unpacked", browsers[0].GetProperty("nextStep").GetString());

        using var manifest = JsonDocument.Parse(File.ReadAllText(_cli.Setup.Registry[EdgeHostKey]));
        Assert.Equal(Path.Combine(HostDirectory, "vd-host.cmd"), manifest.RootElement.GetProperty("path").GetString());
        Assert.Equal($"chrome-extension://{BrowserSetup.ChromiumExtensionId}/", manifest.RootElement.GetProperty("allowed_origins")[0].GetString());

        var extension = Path.Combine(_cli.Setup.DataDirectory, "extension", "chromium");
        Assert.True(File.Exists(Path.Combine(extension, "manifest.json")));
        Assert.True(File.Exists(Path.Combine(extension, "background.js")));
    }

    private string HostDirectory => Directory.GetDirectories(Path.Combine(_cli.Setup.DataDirectory, "host")).Single();

    [Fact]
    public void Browsers_run_a_copy_of_vd_so_tool_updates_are_not_blocked()
    {
        Assert.Equal(0, _cli.Run("setup", "edge", "--no-open").ExitCode);

        // Only vd's own files are copied; a tool install has no vd.exe, so a launcher runs vd.dll with dotnet.
        Assert.True(File.Exists(Path.Combine(HostDirectory, "vd.dll")));
        Assert.True(File.Exists(Path.Combine(HostDirectory, "de", "Spectre.Console.Cli.resources.dll")));
        Assert.False(File.Exists(Path.Combine(HostDirectory, "notes.txt")));
        Assert.Equal("@\"C:\\dotnet\\dotnet.exe\" \"%~dp0vd.dll\" %*\r\n", File.ReadAllText(Path.Combine(HostDirectory, "vd-host.cmd")));
    }

    [Fact]
    public void Setup_replaces_host_copies_of_other_versions()
    {
        var old = Path.Combine(_cli.Setup.DataDirectory, "host", "0.1.0");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "vd.dll"), "old");

        _cli.Run("setup", "edge", "--no-open");

        Assert.False(Directory.Exists(old));
    }

    [Fact]
    public void Setting_up_one_browser_moves_every_registered_browser_to_the_new_host_copy()
    {
        // Edge was set up by an older vd: its manifest names that version's host copy.
        Assert.Equal(0, _cli.Run("setup", "edge", "--no-open").ExitCode);
        var current = HostDirectory;
        var old = Path.Combine(_cli.Setup.DataDirectory, "host", "0.1.0");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "vd-host.cmd"), "old");
        var edgeManifest = _cli.Setup.Registry[EdgeHostKey];
        var outdated = JsonNode.Parse(File.ReadAllText(edgeManifest))!;
        outdated["path"] = Path.Combine(old, "vd-host.cmd");
        File.WriteAllText(edgeManifest, outdated.ToJsonString());

        Assert.Equal(0, _cli.Run("setup", "firefox", "--no-open").ExitCode);

        Assert.False(Directory.Exists(old));
        using var manifest = JsonDocument.Parse(File.ReadAllText(edgeManifest));
        Assert.Equal(Path.Combine(current, "vd-host.cmd"), manifest.RootElement.GetProperty("path").GetString());
    }

    [Fact]
    public void Setting_up_one_browser_refreshes_the_unpacked_extension_every_registered_chromium_browser_loads()
    {
        Assert.Equal(0, _cli.Run("setup", "edge", "--no-open").ExitCode);
        var script = Path.Combine(_cli.Setup.DataDirectory, "extension", "chromium", "background.js");
        File.WriteAllText(script, "// the extension of an older vd");

        Assert.Equal(0, _cli.Run("setup", "firefox", "--no-open").ExitCode);

        Assert.Equal(File.ReadAllText(Path.Combine(_cli.Setup.ExtensionSourceDirectory, "background.js")), File.ReadAllText(script));
    }

    [Fact]
    public void The_launcher_is_written_in_the_console_code_page_so_cmd_reads_non_ascii_paths()
    {
        _cli.Setup.DotnetExecutable = @"C:\Users\Jürgen\.dotnet\dotnet.exe";

        Assert.Equal(0, _cli.Run("setup", "edge", "--no-open").ExitCode);

        var bytes = File.ReadAllBytes(Path.Combine(HostDirectory, "vd-host.cmd"));
        Assert.Contains((byte)0x81, bytes); // ü in code page 850; UTF-8 would be C3 BC
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Assert.Equal("@\"C:\\Users\\Jürgen\\.dotnet\\dotnet.exe\" \"%~dp0vd.dll\" %*\r\n", Encoding.GetEncoding(850).GetString(bytes));
    }

    [Fact]
    public void A_dotnet_path_the_console_code_page_cannot_hold_fails_before_registering()
    {
        _cli.Setup.DotnetExecutable = @"C:\Users\Юрий\.dotnet\dotnet.exe";

        var result = _cli.Run("setup", "edge", "--no-open");

        Assert.Equal(ExitCodes.Conflict, result.ExitCode);
        Assert.Contains("code page 850", result.Stderr);
        Assert.Contains("standalone vd.exe", result.Stderr);
        Assert.Empty(_cli.Setup.Registry);
    }

    [Fact]
    public void Doctor_tells_a_running_browser_without_its_extension_from_one_that_is_closed()
    {
        _cli.Run("setup", "edge", "firefox", "--no-open");
        _cli.Shell.AddWindow(0x7001, "Start - Mozilla Firefox", "firefox", 1);

        var checks = _cli.Run("doctor", "--json").Json().GetProperty("data").GetProperty("checks").EnumerateArray()
            .ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("detail").GetString()!);

        Assert.Contains("Firefox is running, but its extension is not connected; run 'vd setup firefox'", checks["Tabs: Firefox"]);
        Assert.Contains("Edge is not running", checks["Tabs: Edge"]);
    }

    [Fact]
    public void Setup_restarts_a_host_left_over_from_another_vd_version()
    {
        var edge = _cli.Bridge.AddBrowser("edge");
        edge.HostVersion = "0.1.0";

        var result = _cli.Run("setup", "edge", "--no-wait", "--json");

        Assert.Equal([4242], _cli.Setup.StoppedHosts);
        Assert.Contains("reconnects within a minute", result.Json().GetProperty("data").GetProperty("browsers")[0].GetProperty("nextStep").GetString());
        Assert.Empty(_cli.Setup.Launches);
    }

    [Fact]
    public void Setup_restarts_a_current_host_that_runs_from_the_install_and_locks_it()
    {
        _cli.Bridge.AddBrowser("edge").HostDirectory = @"C:\Users\x\.dotnet\tools\.store\virtualdesktopcli\0.2.0\";

        _cli.Run("setup", "edge", "--no-wait");

        Assert.Equal([4242], _cli.Setup.StoppedHosts);
    }

    [Fact]
    public void Interactive_setup_puts_the_extension_folder_in_the_clipboard()
    {
        var result = _cli.Run("setup", "edge", "--no-wait");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(Path.Combine(_cli.Setup.DataDirectory, "extension", "chromium"), _cli.Setup.Clipboard);
        Assert.Contains("paste the folder path", result.Stdout);

        // Chromium opens an empty window for edge:// URLs passed on the command line, so vd does not try.
        Assert.Empty(_cli.Setup.Launches);
    }

    [Fact]
    public void Scripts_never_get_browsers_opened_or_the_clipboard_touched()
    {
        Assert.Equal(0, _cli.Run("setup", "--json").ExitCode);
        Assert.Equal(0, _cli.Run("setup", "--quiet").ExitCode);
        Assert.Equal(0, _cli.Run("setup", "--no-open").ExitCode);

        Assert.Empty(_cli.Setup.Launches);
        Assert.Null(_cli.Setup.Clipboard);
    }

    [Fact]
    public void Firefox_with_a_signed_add_on_gets_its_install_prompt()
    {
        var source = Path.Combine(_cli.Setup.DataDirectory, "source");
        Directory.CreateDirectory(source);
        foreach (var file in Directory.GetFiles(_cli.Setup.ExtensionSourceDirectory))
            File.Copy(file, Path.Combine(source, Path.GetFileName(file)));
        File.WriteAllText(Path.Combine(source, BrowserSetup.SignedAddOnFile), "signed");
        _cli.Setup.ExtensionSourceDirectory = source;

        var result = _cli.Run("setup", "firefox", "--no-wait", "--json");
        Assert.Equal("SignedAddOn", result.Json().GetProperty("data").GetProperty("browsers")[0].GetProperty("route").GetString());

        _cli.Run("setup", "firefox", "--no-wait");
        Assert.Equal([$@"C:\Firefox\firefox.exe {Path.Combine(source, BrowserSetup.SignedAddOnFile)}"], _cli.Setup.Launches);
    }

    [Fact]
    public void Firefox_without_a_signed_add_on_falls_back_to_a_temporary_add_on()
    {
        var result = _cli.Run("setup", "firefox", "--no-wait");

        Assert.Equal([@"C:\Firefox\firefox.exe about:debugging#/runtime/this-firefox"], _cli.Setup.Launches);
        Assert.EndsWith(@"firefox\manifest.json", _cli.Setup.Clipboard);
        Assert.Contains("forgets it on restart", result.Stdout);
        Assert.Contains("run 'vd setup firefox' again after each restart", result.Stdout);
    }

    [Fact]
    public void Connected_browsers_are_left_alone()
    {
        _cli.Bridge.AddBrowser("edge").HostDirectory = new BrowserSetup(_cli.Setup).HostDirectory;

        var result = _cli.Run("setup", "edge", "--no-wait");

        Assert.Empty(_cli.Setup.Launches);
        Assert.Contains("All set", result.Stdout);
    }

    [Fact]
    public void Setup_dry_run_writes_and_opens_nothing()
    {
        var result = _cli.Run("setup", "edge", "--dry-run");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("dry run", result.Stdout);
        Assert.Empty(_cli.Setup.Registry);
        Assert.Empty(_cli.Setup.Launches);
        Assert.False(Directory.Exists(_cli.Setup.DataDirectory));
    }

    [Fact]
    public void Remove_unregisters_and_deletes_files_no_other_browser_needs()
    {
        _cli.Run("setup", "edge", "firefox", "--no-open");

        Assert.Equal(0, _cli.Run("setup", "edge", "--remove").ExitCode);

        Assert.DoesNotContain(EdgeHostKey, _cli.Setup.Registry.Keys);
        Assert.False(Directory.Exists(Path.Combine(_cli.Setup.DataDirectory, "extension", "chromium")));
        Assert.True(Directory.Exists(Path.Combine(_cli.Setup.DataDirectory, "extension", "firefox")));
    }

    [Fact]
    public void Unsupported_browser_is_a_usage_error()
    {
        Assert.Equal(2, _cli.Run("setup", "netscape").ExitCode);
    }

    [Fact]
    public void Chromium_extension_id_matches_the_key_in_the_manifest()
    {
        var manifest = ReadManifest("chromium");
        var key = Convert.FromBase64String(manifest.GetProperty("key").GetString()!);

        // Chromium: first 128 bits of SHA-256 over the public key, hex digits mapped 0-f -> a-p.
        var hash = SHA256.HashData(key);
        var id = string.Concat(hash.Take(16).SelectMany(b => new[] { (char)('a' + (b >> 4)), (char)('a' + (b & 0xF)) }));

        Assert.Equal(BrowserSetup.ChromiumExtensionId, id);
    }

    [Fact]
    public void Firefox_add_on_id_and_versions_match()
    {
        var firefox = ReadManifest("firefox");
        var chromium = ReadManifest("chromium");

        Assert.Equal(BrowserSetup.FirefoxExtensionId, firefox.GetProperty("browser_specific_settings").GetProperty("gecko").GetProperty("id").GetString());
        Assert.Equal(chromium.GetProperty("version").GetString(), firefox.GetProperty("version").GetString());
    }

    private static JsonElement ReadManifest(string flavor) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "extension", $"manifest.{flavor}.json"))).RootElement;
}
