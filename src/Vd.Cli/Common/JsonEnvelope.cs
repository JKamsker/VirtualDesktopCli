using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vd.Cli.Common;

/// <summary>
/// Machine contract for every command (schema v1). Success: <c>ok=true</c>, exit 0.
/// Failure: <c>ok=false</c>, <c>error</c> set, non-zero exit. Always on stdout.
/// </summary>
public sealed record JsonEnvelope(bool Ok, object? Data, JsonError? Error, JsonMeta Meta)
{
    public const int SchemaVersion = 1;

    public static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public string Serialize() => JsonSerializer.Serialize(this, SerializerOptions);
}

public sealed record JsonError(string Kind, string Message, string? Hint, int ExitCode);

public sealed record JsonMeta(int SchemaVersion, string? Command, IReadOnlyList<string> Warnings, string? DiagnosticLog);
