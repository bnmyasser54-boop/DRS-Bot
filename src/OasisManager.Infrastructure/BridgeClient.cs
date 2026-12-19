using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using OasisManager.Protocol;

namespace OasisManager.Infrastructure;

public sealed class BridgeClient : IAsyncDisposable
{
    private readonly string _pipeName;
    private readonly string _token;
    private readonly string _sessionId;
    private readonly string _profile;
    private readonly RotatingLog _log;
    private NamedPipeClientStream? _stream;
    private Task? _reader;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly Dictionary<string, TaskCompletionSource<Envelope>> _pending = [];
    private int _sequence;
    public event Action<BridgeStatus>? StatusChanged;
    public event Action<Envelope>? EventReceived;
    public event Action<bool>? ConnectionChanged;
    public bool Connected { get; private set; }
    public BridgeStatus? LastStatus { get; private set; }

    public BridgeClient(string pipeName, string token, string sessionId, string profile, RotatingLog log)
    { _pipeName = pipeName; _token = token; _sessionId = sessionId; _profile = profile; _log = log; }

    public async Task ConnectAsync(int processId, DateTime processStartUtc, CancellationToken token)
    {
        var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.WriteThrough);
        await pipe.ConnectAsync(8000, token).ConfigureAwait(false);
        _stream = pipe;
        await WriteAsync(new Envelope { Kind = MessageKind.Handshake, ProtocolVersion = ProtocolInfo.Version, Token = _token, SessionId = _sessionId, Profile = _profile }, token).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var result = await Ndjson.ReadAsync(pipe, timeout.Token).ConfigureAwait(false);
        if (result?.Kind != MessageKind.HandshakeResult || !result.Success || result.ProcessId != processId || result.ProcessStartUtc != processStartUtc || result.Profile != _profile)
        {
            pipe.Dispose();
            throw new ProtocolViolation(result?.ErrorCode ?? ErrorCode.Unauthorized, result?.Message ?? "Bridge handshake failed.");
        }
        Connected = true;
        ConnectionChanged?.Invoke(true);
        _reader = Task.Run(() => ReadLoopAsync(pipe));
        _log.Write("Info", "IPC", $"Authenticated profile {_profile}, process {processId}.");
    }

    private async Task ReadLoopAsync(Stream stream)
    {
        try
        {
            while (Connected)
            {
                var message = await Ndjson.ReadAsync(stream, CancellationToken.None).ConfigureAwait(false);
                if (message == null) break;
                if (message.Kind == MessageKind.Response && message.CorrelationId != null && _pending.Remove(message.CorrelationId, out var tcs)) tcs.TrySetResult(message);
                else if (message.Kind == MessageKind.Event)
                {
                    EventReceived?.Invoke(message);
                    if (message.Event == "status.changed" && message.Payload.ValueKind == JsonValueKind.Object)
                    {
                        var status = message.Payload.Deserialize<BridgeStatus>(ProtocolInfo.Json);
                        if (status != null) { LastStatus = status; StatusChanged?.Invoke(status); }
                    }
                    if (message.Event == "log.appended" && message.Payload.ValueKind == JsonValueKind.Object && message.Payload.TryGetProperty("message", out var text))
                        _log.Write(message.Payload.TryGetProperty("severity", out var sev) ? sev.ToString() : "Info", "OasisBot", text.GetString() ?? "");
                }
            }
        }
        catch (ProtocolViolation ex) { _log.Write("Warning", "IPC", ex.Message); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
        finally
        {
            Connected = false;
            ConnectionChanged?.Invoke(false);
            foreach (var pending in _pending.Values) pending.TrySetCanceled();
            _pending.Clear();
        }
    }

    public Task<Envelope> RequestAsync(string operation, object? payload = null, int timeoutMs = 10000)
    {
        if (!Connected || _stream == null) return Task.FromException<Envelope>(new IOException("Bridge is not connected."));
        string correlation = Interlocked.Increment(ref _sequence).ToString("N");
        var tcs = new TaskCompletionSource<Envelope>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending.Add(correlation, tcs);
        return RunAsync();

        async Task<Envelope> RunAsync()
        {
            using var timeout = new CancellationTokenSource(timeoutMs);
            try
            {
                await WriteAsync(new Envelope { Kind = MessageKind.Request, Operation = operation, CorrelationId = correlation, Payload = payload == null ? default : JsonSerializer.SerializeToElement(payload, ProtocolInfo.Json) }, timeout.Token).ConfigureAwait(false);
                return await tcs.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { _pending.Remove(correlation, out _); throw new TimeoutException("The Bridge did not respond in time."); }
            finally { _pending.Remove(correlation, out _); }
        }
    }

    private async Task WriteAsync(Envelope message, CancellationToken token)
    {
        if (_stream == null) throw new IOException("Pipe is closed.");
        byte[] frame = Ndjson.Serialize(message);
        await _writeGate.WaitAsync(token).ConfigureAwait(false);
        try { await _stream.WriteAsync(frame.AsMemory(), token).ConfigureAwait(false); await _stream.WriteAsync("\n"u8.ToArray(), token).ConfigureAwait(false); await _stream.FlushAsync(token).ConfigureAwait(false); }
        finally { _writeGate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        Connected = false;
        ConnectionChanged?.Invoke(false);
        if (_stream != null) { await _stream.DisposeAsync().ConfigureAwait(false); _stream = null; }
        if (_reader != null) await _reader.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        foreach (var pending in _pending.Values) pending.TrySetCanceled();
        _pending.Clear();
        _writeGate.Dispose();
    }
}
