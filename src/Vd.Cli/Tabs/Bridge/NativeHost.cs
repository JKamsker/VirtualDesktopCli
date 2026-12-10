using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Vd.Cli.Common;
using Vd.Cli.Tabs.Setup;

namespace Vd.Cli.Tabs.Bridge;

/// <summary>
/// Native-messaging host mode. The browser starts vd.exe with the extension's origin as the first
/// argument; vd then relays requests from <c>vd tab</c> commands (named pipe) to the extension
/// (stdin/stdout) until the browser closes the connection.
/// </summary>
public static class NativeHost
{
    private static readonly TimeSpan ExtensionTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Only the exact shapes browsers use, since host mode takes over stdin and stdout: Chromium passes
    /// <c>chrome-extension://ID/</c>, on Windows followed by <c>--parent-window=N</c>; Firefox passes the host
    /// manifest path and the add-on id. Anything else (say <c>vd tab list vd-tabs@…</c>) is a normal command.
    /// </summary>
    public static bool IsInvocation(IReadOnlyList<string> args) => args switch
    {
        [var origin] => IsChromiumOrigin(origin),
        [var origin, var parent] => IsChromiumOrigin(origin) && parent.StartsWith("--parent-window=", StringComparison.Ordinal),
        _ => false,
    } || args is [var manifest, BrowserSetup.FirefoxExtensionId] && manifest.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

    private static bool IsChromiumOrigin(string arg) =>
        arg.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) && arg.EndsWith('/');

    public static int Run()
    {
        try
        {
            return RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), CancellationToken.None)
                .GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            // stdout belongs to the browser and nobody reads our stderr, so failures go to a log file.
            TryLog(ex);
            return 1;
        }
    }

    public static async Task<int> RunAsync(Stream input, Stream output, CancellationToken ct)
    {
        var helloJson = await NativeMessaging.ReadAsync(input, ct);
        if (helloJson is null)
            return 0;

        var hello = JsonSerializer.Deserialize<BrowserHello>(helloJson, BridgeProtocol.Json);
        if (hello is not { Type: "hello" })
            throw new InvalidDataException("The extension's first message was not a hello.");

        await new Session(hello, input, output).RunAsync(ct);
        return 0;
    }

    private static void TryLog(Exception ex)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "vd", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "native-host.log"), $"{DateTimeOffset.Now:O} pid {Environment.ProcessId}{Environment.NewLine}{ex}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class Session(BrowserHello hello, Stream input, Stream output)
    {
        private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private readonly string _pipe = PipeNames.For(hello.Browser, Environment.ProcessId);

        // The browser started this host, so it does not change while the host runs.
        private readonly Lazy<int?> _browserProcessId = new(() => ProcessTree.FindAncestor(Environment.ProcessId, TabApps.ProcessName(hello.Browser)));
        private int _nextId;

        public async Task RunAsync(CancellationToken ct)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var server = ServeAsync(cts.Token);
            try
            {
                await ReadExtensionAsync(cts.Token);
            }
            finally
            {
                // The browser closed the port (or quit): stop serving so the pipe name disappears.
                await cts.CancelAsync();
                try
                {
                    await server;
                }
                catch (OperationCanceledException)
                {
                }
            }
        }

        private async Task ReadExtensionAsync(CancellationToken ct)
        {
            try
            {
                while (await NativeMessaging.ReadAsync(input, ct) is { } json)
                {
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("type", out var type) && type.GetString() == "response"
                        && root.TryGetProperty("id", out var id) && id.TryGetInt32(out var requestId)
                        && _pending.TryRemove(requestId, out var waiter))
                    {
                        waiter.TrySetResult(root.Clone());
                    }
                }
            }
            finally
            {
                foreach (var waiter in _pending.Values)
                    waiter.TrySetException(new IOException("The browser closed the connection."));
            }
        }

        private async Task ServeAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                var server = new NamedPipeServerStream(
                    _pipe,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try
                {
                    await server.WaitForConnectionAsync(ct);
                }
                catch
                {
                    await server.DisposeAsync();
                    throw;
                }

                _ = HandleClientAsync(server, ct);
            }
        }

        private async Task HandleClientAsync(NamedPipeServerStream server, CancellationToken ct)
        {
            await using var _ = server;
            try
            {
                var utf8 = new UTF8Encoding(false);
                using var reader = new StreamReader(server, utf8, false, 4096, leaveOpen: true);
                await using var writer = new StreamWriter(server, utf8, 4096, leaveOpen: true) { AutoFlush = true };

                var line = await reader.ReadLineAsync(ct);
                if (line is null)
                    return;

                var response = await DispatchAsync(JsonSerializer.Deserialize<PipeRequest>(line, BridgeProtocol.Json), ct);
                await writer.WriteLineAsync(JsonSerializer.Serialize(response, BridgeProtocol.Json));
            }
            catch (Exception ex) when (ex is IOException or JsonException or OperationCanceledException)
            {
                // A client that hangs up or sends garbage only affects its own request.
            }
        }

        private async Task<PipeResponse> DispatchAsync(PipeRequest? request, CancellationToken ct)
        {
            if (request is null || string.IsNullOrEmpty(request.Method))
                return new PipeResponse(Error: "Empty request.");

            if (request.Method == "info")
            {
                var info = new HostInfo(hello.Protocol, hello.Browser, hello.ExtensionVersion, Environment.ProcessId, _pipe,
                    CliVersion.Current, AppContext.BaseDirectory, _browserProcessId.Value);
                return new PipeResponse(JsonSerializer.SerializeToElement(info, BridgeProtocol.Json));
            }

            var id = Interlocked.Increment(ref _nextId);
            var waiter = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = waiter;
            try
            {
                var message = JsonSerializer.Serialize(new { id, method = request.Method, @params = request.Params }, BridgeProtocol.Json);
                await _writeLock.WaitAsync(ct);
                try
                {
                    await NativeMessaging.WriteAsync(output, message, ct);
                }
                finally
                {
                    _writeLock.Release();
                }

                var reply = await waiter.Task.WaitAsync(ExtensionTimeout, ct);
                return reply.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String
                    ? new PipeResponse(Error: error.GetString())
                    : new PipeResponse(reply.TryGetProperty("result", out var result) ? result : null);
            }
            catch (TimeoutException)
            {
                return new PipeResponse(Error: $"The extension did not answer '{request.Method}' within {ExtensionTimeout.TotalSeconds:0} seconds.");
            }
            catch (IOException ex)
            {
                return new PipeResponse(Error: ex.Message);
            }
            finally
            {
                _pending.TryRemove(id, out _);
            }
        }
    }
}
