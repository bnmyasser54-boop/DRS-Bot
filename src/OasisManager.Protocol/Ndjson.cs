using System.Buffers;
using System.Text;
using System.Text.Json;
using OasisManager.Protocol;

namespace OasisManager.Protocol;

public static class Ndjson
{
    public static byte[] Serialize(Envelope message)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(message, ProtocolInfo.Json);
        if (data.Length > ProtocolInfo.MaxFrameBytes) throw new ProtocolViolation(ErrorCode.InvalidMessage, "Frame too large.");
        return data;
    }

    // Returns null at EOF. A line without LF at EOF is rejected rather than silently accepted.
    public static async Task<Envelope?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new ArrayBufferWriter<byte>(1024);
        var one = new byte[1];
        while (true)
        {
            int read;
            try { read = await stream.ReadAsync(one.AsMemory(), cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (IOException ex) { throw new ProtocolViolation(ErrorCode.NotConnected, "Connection closed.", ex); }
            if (read == 0)
            {
                if (buffer.WrittenCount == 0) return null;
                throw new ProtocolViolation(ErrorCode.InvalidMessage, "Unterminated frame.");
            }
            if (one[0] == '\n')
            {
                if (buffer.WrittenCount == 0 || buffer.WrittenSpan.IndexOf((byte)'\r') >= 0)
                    throw new ProtocolViolation(ErrorCode.InvalidMessage, "Empty or invalid frame.");
                try
                {
                    var message = JsonSerializer.Deserialize<Envelope>(buffer.WrittenSpan, ProtocolInfo.Json);
                    if (message == null) throw new ProtocolViolation(ErrorCode.InvalidMessage, "Null frame.");
                    Validate(message);
                    return message;
                }
                catch (JsonException ex) { throw new ProtocolViolation(ErrorCode.InvalidMessage, "Malformed JSON.", ex); }
            }
            if (buffer.WrittenCount >= ProtocolInfo.MaxFrameBytes) throw new ProtocolViolation(ErrorCode.InvalidMessage, "Frame too large.");
            buffer.Write(one);
        }
    }

    public static void Validate(Envelope message)
    {
        if (!Enum.IsDefined(message.Kind)) throw new ProtocolViolation(ErrorCode.InvalidMessage, "Unknown message kind.");
        if (message.Kind is MessageKind.Request or MessageKind.Response)
        {
            if (string.IsNullOrWhiteSpace(message.CorrelationId) || message.CorrelationId.Length > 64 || message.CorrelationId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
                throw new ProtocolViolation(ErrorCode.InvalidMessage, "Invalid correlation ID.");
        }
        if (message.Kind == MessageKind.Request && !Operations.All.Contains(message.Operation ?? ""))
            throw new ProtocolViolation(ErrorCode.UnsupportedOperation, "Unsupported operation.");
        if (message.Kind is MessageKind.Handshake or MessageKind.Request && message.Token is { Length: > 256 })
            throw new ProtocolViolation(ErrorCode.Unauthorized, "Invalid credential.");
    }
}
