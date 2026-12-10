using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Vd.Cli.Tabs.Setup;

/// <summary>
/// Everything setup touches outside vd: files, HKCU, installed browsers, launching them, the clipboard.
/// The system implementation uses %LOCALAPPDATA% and HKCU; tests use a temp folder and record the rest.
/// </summary>
public interface ISetupEnvironment
{
    /// <summary>vd's per-user data folder (%LOCALAPPDATA%\vd).</summary>
    string DataDirectory { get; }

    /// <summary>The extension sources shipped next to vd.exe.</summary>
    string ExtensionSourceDirectory { get; }

    /// <summary>The folder vd runs from; setup copies it so the browser never locks the install.</summary>
    string HostSourceDirectory { get; }

    /// <summary>dotnet.exe for framework-dependent installs (no vd.exe next to vd.dll), else null.</summary>
    string? DotnetExecutable { get; }

    /// <summary>This vd's version; names the host copy's folder.</summary>
    string Version { get; }

    /// <summary>The code page cmd.exe reads the host launcher in (the system's OEM code page).</summary>
    int ConsoleCodePage { get; }

    /// <summary>Stops a native host process (it reported its own id) so the browser starts the new copy.</summary>
    void StopHost(int processId);

    /// <summary>Full path of an installed browser (from App Paths), or null.</summary>
    string? FindBrowser(string executableName);

    /// <summary>Reads an HKCU value; <paramref name="name"/> null means the key's default value.</summary>
    string? GetRegistryValue(string keyPath, string? name = null);

    void SetRegistryValue(string keyPath, string value, string? name = null);

    void DeleteRegistryKey(string keyPath);

    /// <summary>Starts a browser with one argument (a URL or a file to open).</summary>
    void Launch(string executable, string argument);

    void SetClipboard(string text);
}

internal sealed partial class SystemSetupEnvironment : ISetupEnvironment
{
    private const string AppPaths = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\";

    public string DataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "vd");

    public string ExtensionSourceDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "extension");

    public string HostSourceDirectory { get; } = AppContext.BaseDirectory;

    // A tool install has only vd.dll (its vd.exe shim lives elsewhere and points back into the
    // install), so the host copy needs dotnet.exe: the runtime directory is dotnet\shared\<fx>\<version>.
    public string? DotnetExecutable
    {
        get
        {
            var root = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
            var dotnet = Path.Combine(root, "dotnet.exe");
            return File.Exists(dotnet) ? dotnet : null;
        }
    }

    public string Version => Common.CliVersion.Current;

    // Not CultureInfo's OEMCodePage: vd runs with invariant globalization, which always reports 437.
    public int ConsoleCodePage => (int)GetOEMCP();

    public void StopHost(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);

            // Only ever a vd host: vd.exe, or dotnet.exe running vd.dll for tool installs.
            if (process.ProcessName is "vd" or "dotnet")
            {
                process.Kill();
                process.WaitForExit(TimeSpan.FromSeconds(3));
            }
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
        catch (InvalidOperationException)
        {
        }
    }

    public string? FindBrowser(string executableName)
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = hive.OpenSubKey(AppPaths + executableName);
            if (key?.GetValue(null) is string path && File.Exists(path.Trim('"')))
                return path.Trim('"');
        }

        return null;
    }

    public string? GetRegistryValue(string keyPath, string? name = null)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        return key?.GetValue(name) as string;
    }

    public void SetRegistryValue(string keyPath, string value, string? name = null)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath);
        key.SetValue(name, value);
    }

    public void DeleteRegistryKey(string keyPath) => Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);

    public void Launch(string executable, string argument)
    {
        using var process = Process.Start(new ProcessStartInfo(executable) { ArgumentList = { argument }, UseShellExecute = false });
    }

    public unsafe void SetClipboard(string text)
    {
        const uint CF_UNICODETEXT = 13;
        const uint GMEM_MOVEABLE = 0x0002;

        // The clipboard may be held by another app for a moment.
        for (var attempt = 0; !OpenClipboard(0); attempt++)
        {
            if (attempt == 10)
                return;
            Thread.Sleep(50);
        }

        try
        {
            EmptyClipboard();
            var bytes = (nuint)((text.Length + 1) * sizeof(char));
            var memory = GlobalAlloc(GMEM_MOVEABLE, bytes);
            if (memory == 0)
                return;

            var target = (char*)GlobalLock(memory);
            fixed (char* source = text)
            {
                Buffer.MemoryCopy(source, target, (long)bytes, text.Length * sizeof(char));
            }

            target[text.Length] = '\0';
            GlobalUnlock(memory);
            SetClipboardData(CF_UNICODETEXT, memory);
        }
        finally
        {
            CloseClipboard();
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(nint owner);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();

    [LibraryImport("user32.dll")]
    private static partial nint SetClipboardData(uint format, nint memory);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("kernel32.dll")]
    private static partial uint GetOEMCP();

    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalAlloc(uint flags, nuint bytes);

    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalLock(nint memory);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint memory);
}
