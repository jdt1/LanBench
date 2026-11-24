using System.Buffers.Binary;
using System.Text.Json;

namespace LanBench.Core;

public static class Wire
{
    public static async Task WriteJsonAsync<T>(Stream stream, T value, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        if (bytes.Length > 2048) throw new InvalidDataException("Handshake too large.");
        var size = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(size, bytes.Length);
        await stream.WriteAsync(size, token);
        await stream.WriteAsync(bytes, token);
    }
    public static async Task<T> ReadJsonAsync<T>(Stream stream, CancellationToken token)
    {
        var size = new byte[4];
        await stream.ReadExactlyAsync(size, token);
        int length = BinaryPrimitives.ReadInt32LittleEndian(size);
        if (length is < 1 or > 2048) throw new InvalidDataException("Invalid handshake length.");
        var data = new byte[length];
        await stream.ReadExactlyAsync(data, token);
        return JsonSerializer.Deserialize<T>(data) ?? throw new InvalidDataException("Missing handshake.");
    }
}
