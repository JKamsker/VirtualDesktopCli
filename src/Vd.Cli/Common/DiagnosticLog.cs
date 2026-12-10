using System.Text;
using Vd.Cli.Shell;

namespace Vd.Cli.Common;

/// <summary>Writes a timestamped log for unexpected failures to %LOCALAPPDATA%\vd\logs.</summary>
public sealed class DiagnosticLog(string? directory = null)
{
    public string Directory { get; } = directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "vd", "logs");

    public string? TryWrite(CliRuntime runtime, Exception exception)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            var path = Path.Combine(Directory, $"vd-error-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.log");

            var log = new StringBuilder()
                .AppendLine($"Timestamp: {DateTimeOffset.UtcNow:O}")
                .AppendLine($"CommandLine: {Environment.CommandLine}")
                .AppendLine($"Command: {runtime.Command ?? "(not resolved)"}")
                .AppendLine($"OutputMode: {runtime.Mode} (from {runtime.ModeSource})")
                .AppendLine($"OS: {Environment.OSVersion} (build {ShellCompatibility.CurrentVersion}, predicted shell variant: {ShellCompatibility.CurrentVariant?.Id ?? "unsupported"})")
                .AppendLine($"Shell: {Connected(ShellCompatibility.Connected)}")
                .AppendLine($"Runtime: {Environment.Version}, 64-bit process: {Environment.Is64BitProcess}")
                .AppendLine($"Apartment: {Thread.CurrentThread.GetApartmentState()}")
                .AppendLine()
                .AppendLine("Exception:")
                .AppendLine(exception.ToString());

            File.WriteAllText(path, log.ToString());
            return path;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Connected(ShellCapabilities? connected) => connected is null
        ? "not connected"
        : $"connected variant {connected.Variant}, {connected.Platform}; features: {DescribeFeatures(connected)}"
            + (connected.Note is { } note ? $". {note}" : string.Empty);

    /// <summary>"desktop names, reorder desktops, …" or "none of the optional ones".</summary>
    public static string DescribeFeatures(ShellCapabilities capabilities)
    {
        var features = ShellCapabilities.AllFeatures.Where(capabilities.Supports).Select(f => ShellCapabilities.Label(f).ToLowerInvariant()).ToList();
        return features.Count == 0 ? "none of the optional ones" : string.Join(", ", features);
    }
}
