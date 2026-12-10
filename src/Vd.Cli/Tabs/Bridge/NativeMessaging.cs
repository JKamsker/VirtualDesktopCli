using System.Buffers.Binary;
using System.Text;

namespace Vd.Cli.Tabs.Bridge;

/// <summary>
/// Browser native-messaging framing: a 32-bit little-endian length, then that many bytes of UTF-8 JSON.
/// </summary>
public static class NativeMessaging
{
    /// <summary>Browsers refuse host-to-extension messages above 1 MB.</summary>
    public const int MaxOutgoing = 1024 * 1024;

    /// <summary>Guards against a corrupt length prefix; the extension never sends anything near this.</summary>
    public const int MaxIncoming = 64 * 1024 * 1024;

    public static async Task WriteAsync(Stream stream, string json, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(json);
        if (body.Length > MaxOutgoing)
            throw new InvalidOperationException($"Native message of {body.Length} bytes exceeds the 1 MB browser limit.");

        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        await stream.WriteAsync(header, ct);
        await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
    }

    /// <summary>Reads one message, or returns null at end of stream (the browser disconnected).</summary>
    public static async Task<string?> ReadAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[4];
        if (!await ReadExactlyOrEndAsync(stream, header, ct))
            return null;

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 0 || length > MaxIncoming)
            throw new InvalidDataException($"Invalid native message length {length}.");

        var body = new byte[length];
        if (!await ReadExactlyOrEndAsync(stream, body, ct))
            return null;
        return Encoding.UTF8.GetString(body);
    }

    private static async Task<bool> ReadExactlyOrEndAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), ct);
            if (n == 0)
                return false;
            read += n;
        }

        return true;
    }
}
