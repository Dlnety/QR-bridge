using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QrMost.Core;

internal enum FrameType : byte
{
    Hello = 1, Ready, Offer, Accept, Decline, Data, Finish, Saved, Cancel, Cancelled, Fail, Drawing, DrawingInk
}

internal sealed record Message(Guid Id = default, TransferKind Kind = TransferKind.File,
    string? Name = null, long Size = 0, string? Token = null, DeviceKind Device = DeviceKind.Unknown,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Text = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Drawing = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool DrawingZoom = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool DrawingPalette = false);

internal static class Wire
{
    public const int BlockSize = 64 * 1024;

    public static async Task WriteAsync(Stream stream, FrameType type, ReadOnlyMemory<byte> data, CancellationToken stop)
    {
        byte[] header = new byte[5];
        header[0] = (byte)type;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(1), data.Length);
        await stream.WriteAsync(header, stop);
        await stream.WriteAsync(data, stop);
    }

    public static Task WriteAsync(Stream stream, FrameType type, Message message, CancellationToken stop) =>
        WriteAsync(stream, type, JsonSerializer.SerializeToUtf8Bytes(message, JsonTypes.Default.Message), stop);

    public static async Task<(FrameType Type, byte[] Data)> ReadAsync(Stream stream, CancellationToken stop)
    {
        byte[] header = new byte[5];
        await stream.ReadExactlyAsync(header, stop);
        var type = (FrameType)header[0];
        int size = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1));
        int limit = type switch
        {
            FrameType.Data => BlockSize,
            FrameType.Drawing => DrawingPacket.MaxSize,
            FrameType.DrawingInk => DrawingPacket.MaxInkSize,
            _ => 16 * 1024
        };
        if (!Enum.IsDefined(type) || size <= 0 || size > limit)
            throw new InvalidDataException("Неизвестный пакет.");

        byte[] data = new byte[size];
        await stream.ReadExactlyAsync(data, stop);
        return (type, data);
    }

    public static Message ReadMessage(byte[] bytes) =>
        JsonSerializer.Deserialize(bytes, JsonTypes.Default.Message)
        ?? throw new InvalidDataException("Пустое сообщение.");
}

[JsonSerializable(typeof(Message))]
[JsonSerializable(typeof(AppState))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal partial class JsonTypes : JsonSerializerContext;
