using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vd.Cli.Tabs.Bridge;

/// <summary>
/// Messages between vd, the native host and the browser extension (extension/background.js).
/// Bump <see cref="Version"/> on breaking changes; the extension sends its version in the hello.
/// </summary>
public static class BridgeProtocol
{
    public const int Version = 1;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

/// <summary>First message the extension sends after connecting.</summary>
public sealed record BrowserHello(string Type, int Protocol, string Browser, string ExtensionVersion, string UserAgent);

/// <summary>What the host reports about itself and the browser it serves.</summary>
/// <param name="HostVersion">The vd version running as the host; null from hosts older than 0.2.0.</param>
/// <param name="HostDirectory">The folder the host runs from; anything but the setup copy locks the vd install.</param>
/// <param name="BrowserProcessId">
/// The browser process that started the host and owns its windows; null from older hosts or when it was not found.
/// </param>
public sealed record HostInfo(
    int Protocol,
    string Browser,
    string ExtensionVersion,
    int HostProcessId,
    string Pipe,
    string? HostVersion = null,
    string? HostDirectory = null,
    int? BrowserProcessId = null);

public sealed record BrowserTabs(IReadOnlyList<BrowserWindow> Windows, IReadOnlyList<BrowserGroup> Groups);

public sealed record BrowserWindow(
    int Id,
    bool Focused,
    bool Incognito,
    string State,
    int Left,
    int Top,
    int Width,
    int Height,
    IReadOnlyList<BrowserTab> Tabs);

public sealed record BrowserTab(
    int Id,
    int Index,
    string Title,
    string Url,
    bool Active,
    bool Pinned,
    bool Audible,
    bool Discarded,
    int GroupId);

public sealed record BrowserGroup(int Id, int WindowId, string Title, string Color);

public sealed record BrowserMoveResult(int WindowId, bool Created, int Moved);

/// <summary>A request from vd to the host (one JSON line on the pipe).</summary>
public sealed record PipeRequest(string Method, JsonElement? Params = null);

/// <summary>The host's answer (one JSON line on the pipe).</summary>
public sealed record PipeResponse(JsonElement? Result = null, string? Error = null);
