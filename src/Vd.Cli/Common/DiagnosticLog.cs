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
                .AppendLine($"OS: {Environment.OSVersion} (build {ShellCompatibility.CurrentVersion}, shell variant: {ShellCompatibility.CurrentVariant?.Id ?? "unsupported"})")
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
}
