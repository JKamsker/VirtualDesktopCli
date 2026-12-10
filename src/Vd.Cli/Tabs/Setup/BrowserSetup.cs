using System.Text;
using System.Text.Json;
using Vd.Cli.Common;

namespace Vd.Cli.Tabs.Setup;

public enum ExtensionFlavor
{
    Chromium,
    Firefox,
}

/// <summary>How the extension gets into a browser. Browsers never let a tool install one silently.</summary>
public enum InstallRoute
{
    /// <summary>Store listing: an external-extension registry entry makes the browser offer it on next start.</summary>
    Store,

    /// <summary>No store listing: the user loads the folder with Developer mode's "Load unpacked".</summary>
    Unpacked,

    /// <summary>Firefox with a Mozilla-signed .xpi: opening it shows Firefox's install prompt.</summary>
    SignedAddOn,

    /// <summary>Firefox without a signed .xpi: a temporary add-on that lasts until Firefox restarts.</summary>
    TemporaryAddOn,
}

/// <summary>A browser vd can register its native host with.</summary>
/// <param name="ExternalExtensionsRoot">Where the browser looks for store extensions offered by other programs.</param>
/// <param name="StoreId">The extension's id in this browser's store, once it is listed there.</param>
public sealed record SetupTarget(
    string Browser,
    ExtensionFlavor Flavor,
    string Executable,
    string RegistryRoot,
    string ExtensionsPage,
    string? ExternalExtensionsRoot = null,
    string? StoreId = null,
    string? StoreUpdateUrl = null,
    string? StorePage = null)
{
    public string RegistryKey => RegistryRoot + BrowserSetup.HostName;

    public string? ExternalExtensionKey => ExternalExtensionsRoot is null || StoreId is null ? null : ExternalExtensionsRoot + StoreId;
}

/// <summary>
/// Installs the pieces the browser needs to start vd as a native host: the extension files,
/// a host manifest naming vd.exe and the allowed extensions, and an HKCU key pointing at that manifest.
/// </summary>
public sealed class BrowserSetup(ISetupEnvironment env)
{
    public const string HostName = "com.jkamsker.vd";

    /// <summary>Fixed by the "key" in extension/manifest.chromium.json; a test keeps the two in sync.</summary>
    public const string ChromiumExtensionId = "pnhelfhijkfnpojlfgdmchjpcamdccpg";

    public const string FirefoxExtensionId = "vd-tabs@jkamsker.github.io";

    /// <summary>Set once the extension is listed in Microsoft Edge Add-ons; switches Edge to <see cref="InstallRoute.Store"/>.</summary>
    public const string? EdgeStoreId = null;

    /// <summary>Set once the extension is listed in the Chrome Web Store; switches Chrome to <see cref="InstallRoute.Store"/>.</summary>
    public const string? ChromeStoreId = null;

    public const string ReleasesUrl = "https://github.com/JKamsker/VirtualDesktopCli/releases/latest";

    public const string SignedAddOnFile = "vd-tabs-firefox.xpi";

    public static readonly IReadOnlyList<SetupTarget> Targets =
    [
        new("edge", ExtensionFlavor.Chromium, "msedge.exe", @"Software\Microsoft\Edge\NativeMessagingHosts\", "edge://extensions/",
            @"Software\Microsoft\Edge\Extensions\", EdgeStoreId, "https://edge.microsoft.com/extensionwebstorebase/v1/crx",
            $"https://microsoftedge.microsoft.com/addons/detail/{EdgeStoreId}"),
        new("chrome", ExtensionFlavor.Chromium, "chrome.exe", @"Software\Google\Chrome\NativeMessagingHosts\", "chrome://extensions/",
            @"Software\Google\Chrome\Extensions\", ChromeStoreId, "https://clients2.google.com/service/update2/crx",
            $"https://chromewebstore.google.com/detail/{ChromeStoreId}"),
        new("brave", ExtensionFlavor.Chromium, "brave.exe", @"Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\", "brave://extensions/"),
        new("firefox", ExtensionFlavor.Firefox, "firefox.exe", @"Software\Mozilla\NativeMessagingHosts\", "about:debugging#/runtime/this-firefox"),
    ];

    public const string Syntax = "edge, chrome, brave or firefox";

    public static SetupTarget Parse(string browser) =>
        Targets.FirstOrDefault(t => t.Browser.Equals(browser.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw CliException.Usage($"vd setup does not support '{browser}'.", $"Use {Syntax}.");

    public bool IsInstalled(SetupTarget target) => env.FindBrowser(target.Executable) is not null;

    public string? BrowserPath(SetupTarget target) => env.FindBrowser(target.Executable);

    public string ExtensionDirectory(ExtensionFlavor flavor) =>
        Path.Combine(env.DataDirectory, "extension", flavor.ToString().ToLowerInvariant());

    public string HostManifestPath(ExtensionFlavor flavor) =>
        Path.Combine(env.DataDirectory, "native-host", $"{flavor.ToString().ToLowerInvariant()}.json");

    public const string HostLauncher = "vd-host.cmd";

    /// <summary>
    /// The browser runs this copy of vd, never the install itself: a running host locks its files,
    /// and `dotnet tool update` could then not replace them.
    /// </summary>
    public string HostDirectory => Path.Combine(env.DataDirectory, "host", SafeFolderName(env.Version));

    /// <summary>vd.exe when the install has one (standalone, apphost); otherwise a launcher running vd.dll with dotnet.</summary>
    public string HostExecutable => File.Exists(Path.Combine(env.HostSourceDirectory, "vd.exe"))
        ? Path.Combine(HostDirectory, "vd.exe")
        : Path.Combine(HostDirectory, HostLauncher);

    public string Version => env.Version;

    public void StopHost(int processId) => env.StopHost(processId);

    /// <summary>A host of this version running from the setup copy (so it does not lock the install).</summary>
    public bool IsCurrentHost(Bridge.HostInfo info) =>
        info.HostVersion == env.Version
        && info.HostDirectory is { } dir
        && Path.GetFullPath(dir).TrimEnd('\\').Equals(Path.GetFullPath(HostDirectory).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public void Launch(string browser, string argument) => env.Launch(browser, argument);

    public void CopyToClipboard(string text) => env.SetClipboard(text);

    /// <summary>The Mozilla-signed add-on shipped with this vd (release builds only), or null.</summary>
    public string? SignedAddOn =>
        Path.Combine(env.ExtensionSourceDirectory, SignedAddOnFile) is var path && File.Exists(path) ? path : null;

    public InstallRoute RouteFor(SetupTarget target) => target.Flavor switch
    {
        ExtensionFlavor.Chromium when target.ExternalExtensionKey is not null => InstallRoute.Store,
        ExtensionFlavor.Chromium => InstallRoute.Unpacked,
        _ when SignedAddOn is not null => InstallRoute.SignedAddOn,
        _ => InstallRoute.TemporaryAddOn,
    };

    /// <summary>True when the browser's registry key points at this vd's host manifest.</summary>
    public bool IsRegistered(SetupTarget target) =>
        string.Equals(env.GetRegistryValue(target.RegistryKey), HostManifestPath(target.Flavor), StringComparison.OrdinalIgnoreCase)
        && File.Exists(HostManifestPath(target.Flavor));

    /// <summary>
    /// Copies this vd into <see cref="HostDirectory"/>, points every registered browser's host manifest at it,
    /// then removes copies of other versions that are not running.
    /// </summary>
    public void InstallHost()
    {
        var source = env.HostSourceDirectory;
        var files = Directory.EnumerateFiles(source)
            .Concat(Directory.EnumerateDirectories(source).SelectMany(Directory.EnumerateFiles))
            .Where(f => IsHostFile(Path.GetRelativePath(source, f)));

        foreach (var file in files)
        {
            var target = Path.Combine(HostDirectory, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            try
            {
                File.Copy(file, target, overwrite: true);
            }
            catch (IOException) when (File.Exists(target))
            {
                // This exact version is already running as a host and holds its files.
            }
        }

        if (HostExecutable.EndsWith(HostLauncher, StringComparison.Ordinal))
            WriteLauncher(env.DotnetExecutable ?? "dotnet");

        // 'vd setup firefox' after an update must not break Edge: its manifest still names the old copy,
        // which is about to be deleted. Every registered browser moves to this copy first, and the unpacked
        // Chromium extension those browsers load from vd's folder gets this version's files with it.
        foreach (var flavor in Targets.Where(IsRegistered).Select(t => t.Flavor).Distinct().ToList())
        {
            WriteHostManifest(flavor);
            if (flavor == ExtensionFlavor.Chromium)
                CopyExtension(flavor);
        }

        RemoveOtherHosts();
    }

    /// <summary>
    /// cmd.exe reads batch files in the console's code page, not UTF-8, so a dotnet path like
    /// C:\Users\Jürgen\.dotnet\dotnet.exe must be written in that code page or it arrives garbled.
    /// </summary>
    private void WriteLauncher(string dotnet)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var codePage = env.ConsoleCodePage;
        var encoding = Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

        byte[] content;
        try
        {
            content = encoding.GetBytes($"@\"{dotnet}\" \"%~dp0vd.dll\" %*\r\n");
        }
        catch (EncoderFallbackException)
        {
            throw CliException.Conflict(
                $"The path of dotnet.exe ({dotnet}) has characters that the console code page {codePage} cannot hold, so the browser could not start vd.",
                $"Use the standalone vd.exe instead (vd-<version>-win-x64.zip from {ReleasesUrl}), and run 'vd setup' from there.");
        }

        File.WriteAllBytes(HostExecutable, content);
    }

    /// <summary>Deletes host copies of other versions; ones a browser still runs stay until the next setup.</summary>
    /// <param name="attempts">
    /// Right after stopping a host, the browser's cmd.exe (whose working directory is the host folder)
    /// exits a moment later than the host itself, so a few short retries let its folder go too.
    /// </param>
    public void RemoveOtherHosts(int attempts = 1)
    {
        var hosts = Path.GetDirectoryName(HostDirectory)!;
        if (!Directory.Exists(hosts))
            return;

        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            var remaining = 0;
            foreach (var old in Directory.EnumerateDirectories(hosts).Where(d => !d.Equals(HostDirectory, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                try
                {
                    Directory.Delete(old, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    remaining++;
                }
            }

            if (remaining == 0 || attempt == attempts)
                return;
            Thread.Sleep(300);
        }
    }

    public void Install(SetupTarget target)
    {
        CopyExtension(target.Flavor);
        WriteHostManifest(target.Flavor);
        env.SetRegistryValue(target.RegistryKey, HostManifestPath(target.Flavor));

        if (target.ExternalExtensionKey is { } key)
            env.SetRegistryValue(key, target.StoreUpdateUrl!, "update_url");
    }

    /// <summary>Removes the registration; shared files go once no browser of that flavor uses them.</summary>
    public void Remove(SetupTarget target)
    {
        env.DeleteRegistryKey(target.RegistryKey);
        if (target.ExternalExtensionKey is { } key)
            env.DeleteRegistryKey(key);

        if (!Targets.Any(t => env.GetRegistryValue(t.RegistryKey) is not null))
        {
            try
            {
                Directory.Delete(Path.GetDirectoryName(HostDirectory)!, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A browser still runs the host until it notices the extension's host is gone.
            }
        }

        var stillUsed = Targets.Any(t => t.Flavor == target.Flavor && t != target && env.GetRegistryValue(t.RegistryKey) is not null);
        if (stillUsed)
            return;

        if (File.Exists(HostManifestPath(target.Flavor)))
            File.Delete(HostManifestPath(target.Flavor));
        if (Directory.Exists(ExtensionDirectory(target.Flavor)))
            Directory.Delete(ExtensionDirectory(target.Flavor), recursive: true);
    }

    /// <summary>
    /// Only vd's own files: a standalone vd.exe may sit in a busy folder like Downloads.
    /// Top level: vd.exe, assemblies, vd's json; one level down: the extension and satellite resources.
    /// </summary>
    private static bool IsHostFile(string relative)
    {
        var parts = relative.Split(Path.DirectorySeparatorChar);
        var name = parts[^1];
        return parts.Length switch
        {
            1 => name.Equals("vd.exe", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                || name is "vd.deps.json" or "vd.runtimeconfig.json",
            2 => parts[0].Equals("extension", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".resources.dll", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private static string SafeFolderName(string version) =>
        new(version.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' ? c : '_').ToArray());

    private void CopyExtension(ExtensionFlavor flavor)
    {
        var source = env.ExtensionSourceDirectory;
        var manifest = Path.Combine(source, $"manifest.{flavor.ToString().ToLowerInvariant()}.json");
        var script = Path.Combine(source, "background.js");
        if (!File.Exists(manifest) || !File.Exists(script))
        {
            throw CliException.NotFound(
                $"The extension files are missing from {source}.",
                "Reinstall vd: dotnet tool update -g VirtualDesktopCli");
        }

        var target = ExtensionDirectory(flavor);
        Directory.CreateDirectory(target);
        File.Copy(manifest, Path.Combine(target, "manifest.json"), overwrite: true);
        File.Copy(script, Path.Combine(target, "background.js"), overwrite: true);
    }

    private void WriteHostManifest(ExtensionFlavor flavor)
    {
        object manifest = flavor == ExtensionFlavor.Chromium
            ? new
            {
                name = HostName,
                description = "vd tabs bridge",
                path = HostExecutable,
                type = "stdio",
                allowed_origins = new[] { ChromiumExtensionId, EdgeStoreId, ChromeStoreId }
                    .OfType<string>().Distinct().Select(id => $"chrome-extension://{id}/").ToArray(),
            }
            : new
            {
                name = HostName,
                description = "vd tabs bridge",
                path = HostExecutable,
                type = "stdio",
                allowed_extensions = new[] { FirefoxExtensionId },
            };

        var path = HostManifestPath(flavor);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
    }
}
