using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Vd.Cli.Common;

namespace Vd.Cli.Tabs.Bridge;

/// <summary><see cref="ITabBridge"/> over the native hosts' named pipes.</summary>
internal sealed class PipeTabBridge(CliRuntime runtime) : ITabBridge
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);

    public IReadOnlyList<IBrowserConnection> Connect()
    {
        var connections = new List<IBrowserConnection>();
        foreach (var pipe in PipeNames.Discover())
        {
            try
            {
                var info = PipeConnection.Send<HostInfo>(pipe, "info", null, ProbeTimeout);
                if (info.Protocol != BridgeProtocol.Version)
                {
                    runtime.Warn($"The {info.Browser} extension speaks bridge protocol {info.Protocol}, but this vd needs {BridgeProtocol.Version}. "
                        + "Run 'vd setup' and reload the extension.");
                    continue;
                }

                if (info.HostVersion != CliVersion.Current)
                {
                    runtime.Warn($"{TabApps.DisplayName(info.Browser)} runs vd {info.HostVersion ?? "older than 0.2.0"} as its helper, but this is vd {CliVersion.Current}. "
                        + "Run 'vd setup' to update it.");
                }

                runtime.Trace($"tab bridge: {info.Browser} extension {info.ExtensionVersion} on {pipe}");
                connections.Add(new PipeConnection(pipe, info));
            }
            catch (CliException ex)
            {
                if (IsBlockedByElevation(ex, Environment.IsPrivilegedProcess))
                    runtime.Warn(ElevatedWarning);

                // A host that is shutting down leaves its pipe name around for a moment.
                runtime.Trace($"tab bridge: skipping {pipe}: {ex.Message}");
            }
        }

        return connections;
    }

    public const string ElevatedWarning =
        "vd runs elevated (as administrator) and cannot talk to the browser extension; run it from a normal terminal.";

    /// <summary>
    /// The pipes only accept their owner. An elevated vd's token is owned by the Administrators group,
    /// so the owner check fails even for the same user; that is not a missing extension.
    /// </summary>
    internal static bool IsBlockedByElevation(CliException error, bool elevated) =>
        elevated && error.InnerException is UnauthorizedAccessException;

    private sealed class PipeConnection(string pipe, HostInfo info) : IBrowserConnection
    {
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(40);

        public HostInfo Info { get; } = info;

        public BrowserTabs List() => Send<BrowserTabs>(pipe, "list", null, RequestTimeout);

        public BrowserMoveResult Move(IReadOnlyList<int> tabIds, int? windowId) =>
            Send<BrowserMoveResult>(pipe, "move", new { tabIds, windowId }, RequestTimeout);

        public void Focus(int tabId) => Send<JsonElement>(pipe, "focus", new { tabId }, RequestTimeout);

        public void Close(IReadOnlyList<int> tabIds) => Send<JsonElement>(pipe, "close", new { tabIds }, RequestTimeout);

        public static T Send<T>(string pipe, string method, object? parameters, TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            try
            {
                // Off the caller's synchronization context, so blocking here cannot deadlock.
                return Task.Run(() => SendAsync<T>(pipe, method, parameters, cts.Token)).GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or JsonException)
            {
                throw CliException.Browser(
                    $"The browser extension did not answer '{method}': {ex.Message}",
                    "Check that the browser is still running, or run 'vd setup' again.",
                    ex);
            }
        }

        private static async Task<T> SendAsync<T>(string pipe, string method, object? parameters, CancellationToken ct)
        {
            await using var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await client.ConnectAsync(ct);

            var utf8 = new UTF8Encoding(false);
            using var reader = new StreamReader(client, utf8, false, 4096, leaveOpen: true);
            await using var writer = new StreamWriter(client, utf8, 4096, leaveOpen: true) { AutoFlush = true };

            var request = new PipeRequest(method, parameters is null ? null : JsonSerializer.SerializeToElement(parameters, BridgeProtocol.Json));
            await writer.WriteLineAsync(JsonSerializer.Serialize(request, BridgeProtocol.Json));

            var line = await reader.ReadLineAsync(ct) ?? throw new IOException("The native host closed the pipe without answering.");
            var response = JsonSerializer.Deserialize<PipeResponse>(line, BridgeProtocol.Json)
                ?? throw new IOException("The native host sent an empty answer.");

            if (response.Error is not null)
                throw CliException.Browser($"The browser extension reported an error: {response.Error}");
            if (response.Result is not { } result)
                throw new IOException($"The native host answered '{method}' without a result.");

            return result.Deserialize<T>(BridgeProtocol.Json) ?? throw new IOException($"The answer to '{method}' was empty.");
        }
    }
}
