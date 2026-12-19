using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using OasisManager.Infrastructure;
using OasisManager.Protocol;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Plugins;

namespace OasisManager.Bridge;

public sealed class BridgePlugin : IPlugin
{
    private BridgeServer? _server;
    public string InternalName => "OasisManager.Bridge";
    public void Initialize() => _server = BridgeServer.TryStart();
    public void OnLoadCharacter() => _server?.CharacterChanged();
    public void Dispose() => _server?.Dispose();
}

public sealed class BridgeServer : IDisposable
{
    private readonly string _pipeName;
    private readonly string _token;
    private readonly string _expectedSession;
    private readonly string _expectedProfile;
    private readonly DateTime _startedUtc = Process.GetCurrentProcess().StartTime.ToUniversalTime();
    private readonly Channel<Envelope> _events = Channel.CreateBounded<Envelope>(new BoundedChannelOptions(ProtocolInfo.MaxQueuedEvents) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = false });
    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private Task? _acceptTask;
    private NamedPipeServerStream? _pipe;
    private Task? _clientTask;
    private volatile bool _characterLoaded;
    private string? _characterName;
    private bool _lastAutomation;
    private bool _disposed;

    public static BridgeServer? TryStart()
    {
        string pipe = Environment.GetEnvironmentVariable("OASISBOT_BRIDGE_PIPE") ?? "";
        string token = Environment.GetEnvironmentVariable("OASISBOT_BRIDGE_TOKEN") ?? "";
        if (pipe.Length is < 8 or > 80 || !pipe.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') || token.Length != 64 || !token.All(Uri.IsHexDigit)) return null;
        try { return new BridgeServer(pipe, token); }
        catch (Exception ex) { SafeLog("Bridge disabled: " + ex.GetType().Name); return null; }
    }

    private BridgeServer(string pipeName, string token)
    {
        _pipeName = pipeName;
        _token = token;
        _expectedSession = Environment.GetEnvironmentVariable("OASISBOT_BRIDGE_SESSION") ?? "";
        _expectedProfile = Environment.GetEnvironmentVariable("OASISBOT_BRIDGE_PROFILE") ?? ProfileManager.SelectedProfile;
        _pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.WriteThrough);
        _acceptTask = Task.Run(AcceptLoopAsync);
        EventManager.SubscribeEvent("OnLoadCharacter", (Action)CharacterChanged);
        EventManager.SubscribeEvent("OnExitClient", (Action)CharacterUnloaded);
        EventManager.SubscribeEvent("OnStartBot", (Action)(() => AutomationChanged(true)));
        EventManager.SubscribeEvent("OnStopBot", (Action)(() => AutomationChanged(false)));
        EventManager.SubscribeEvent("OnAddLog", new Action<string, LogLevel>(OnBotLog));
    }

    private async Task AcceptLoopAsync()
    {
        while (!_shutdown.IsCancellationRequested)
        {
            try
            {
                var pipe = _pipe!;
                await pipe.WaitForConnectionAsync(_shutdown.Token).ConfigureAwait(false);
                if (_clientTask is { IsCompleted: false }) { pipe.Dispose(); _pipe = NewPipe(); continue; }
                _clientTask = Task.Run(() => ClientLoopAsync(pipe, _shutdown.Token));
                _pipe = NewPipe();
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex) { SafeLog("Accept failure: " + ex.GetType().Name); await Task.Delay(500, _shutdown.Token).ConfigureAwait(false); }
        }
    }

    private NamedPipeServerStream NewPipe() => new(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.WriteThrough);

    private async Task ClientLoopAsync(Stream stream, CancellationToken cancellation)
    {
        bool authenticated = false;
        string? correlation = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var hello = await Ndjson.ReadAsync(stream, timeout.Token).ConfigureAwait(false);
            if (hello?.Kind != MessageKind.Handshake || hello.ProtocolVersion != ProtocolInfo.Version || !Secrets.FixedEquals(hello.Token, _token) ||
                (_expectedSession.Length > 0 && !Secrets.FixedEquals(_expectedSession, hello.SessionId)) ||
                !string.Equals(_expectedProfile, hello.Profile, StringComparison.Ordinal))
            {
                await WriteAsync(stream, Failure(Guid.NewGuid().ToString("N"), ErrorCode.Unauthorized, "Authentication failed."), timeout.Token).ConfigureAwait(false);
                return;
            }
            authenticated = true;
            timeout.CancelAfter(Timeout.InfiniteTimeSpan);
            await WriteAsync(stream, new Envelope { Kind = MessageKind.HandshakeResult, Success = true, ProtocolVersion = ProtocolInfo.Version, SessionId = hello.SessionId, Profile = _expectedProfile, ProcessId = Environment.ProcessId, ProcessStartUtc = _startedUtc, Capabilities = [.. Operations.All] }, cancellation).ConfigureAwait(false);
            await WriteAsync(stream, Event("status.changed", Status()), cancellation).ConfigureAwait(false);
            Task<Envelope?> nextRequest = Ndjson.ReadAsync(stream, CancellationToken.None);
            while (!cancellation.IsCancellationRequested)
            {
                if (nextRequest.IsCompleted)
                {
                    var request = await nextRequest.ConfigureAwait(false);
                    if (request == null) break;
                    if (request.Kind != MessageKind.Request) throw new ProtocolViolation(ErrorCode.InvalidMessage, "Expected request.");
                    if (!_requestGate.Wait(0)) { await WriteAsync(stream, Failure(request.CorrelationId!, ErrorCode.Busy, "Another operation is running."), cancellation).ConfigureAwait(false); }
                    else
                    {
                        try { await WriteAsync(stream, Dispatch(request), cancellation).ConfigureAwait(false); }
                        finally { _requestGate.Release(); }
                    }
                    nextRequest = Ndjson.ReadAsync(stream, CancellationToken.None);
                }
                else if (_events.Reader.TryRead(out var pushed)) await WriteAsync(stream, pushed, cancellation).ConfigureAwait(false);
                else
                {
                    var eventWait = _events.Reader.WaitToReadAsync(cancellation).AsTask();
                    var completed = await Task.WhenAny(nextRequest, eventWait).ConfigureAwait(false);
                    if (completed == eventWait && !_events.Reader.TryRead(out pushed)) continue;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (ProtocolViolation ex) { if (authenticated && correlation != null) { try { await WriteAsync(stream, Failure(correlation, ex.Code, ex.Message), CancellationToken.None).ConfigureAwait(false); } catch { } } }
        catch (Exception ex) { SafeLog("Client failure: " + ex.GetType().Name); }
        finally { stream.Dispose(); QueueEvent(new Envelope { Kind = MessageKind.Event, Event = "connection.disconnected", Payload = JsonSerializer.SerializeToElement(new { atUtc = DateTime.UtcNow }, ProtocolInfo.Json) }); }
    }

    private async Task WriteAsync(Stream stream, Envelope message, CancellationToken token)
    {
        byte[] frame = Ndjson.Serialize(message);
        await stream.WriteAsync(frame.AsMemory(), token).ConfigureAwait(false);
        await stream.WriteAsync("\n"u8.ToArray(), token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    private Envelope Dispatch(Envelope request)
    {
        try
        {
            object? result = request.Operation switch
            {
                "system.status" => Status(),
                "system.startAutomation" => StartAutomation(),
                "system.stopAutomation" => StopAutomation(),
                "system.shutdownProcess" => ShutdownProcess(),
                "general.read" => ReadSettings("general"),
                "general.update" => UpdateSettings("general", request.Payload),
                "skills.read" => ReadSettings("skills"),
                "skills.update" => UpdateSettings("skills", request.Payload),
                "protection.read" => ReadSettings("protection"),
                "protection.update" => UpdateSettings("protection", request.Payload),
                "coverage.read" => Coverage(),
                "logs.read" => Logs(request.Payload),
                _ => throw new ProtocolViolation(ErrorCode.UnsupportedOperation, "Unsupported operation.")
            };
            return new Envelope { Kind = MessageKind.Response, CorrelationId = request.CorrelationId, Success = true, Payload = result == null ? default : JsonSerializer.SerializeToElement(result, ProtocolInfo.Json) };
        }
        catch (ProtocolViolation ex) { return Failure(request.CorrelationId!, ex.Code, ex.Message); }
        catch (Exception ex) { SafeLog("Operation failed: " + ex.GetType().Name); return Failure(request.CorrelationId!, ErrorCode.InternalError, "Operation failed. Check local logs."); }
    }

    private object StartAutomation()
    {
        if (!_characterLoaded || !Game.Ready || Game.Player == null) throw new ProtocolViolation(ErrorCode.CharacterNotLoaded, "Log in and wait for the character to load.");
        if (Kernel.Bot?.Botbase == null) throw new ProtocolViolation(ErrorCode.IncompatibleState, "Select a botbase in Original Bot before starting automation.");
        Kernel.Bot.Start();
        return new { started = Kernel.Bot.Running, message = Kernel.Bot.Running ? "Automation started." : "Automation was not started." };
    }
    private object StopAutomation() { Kernel.Bot?.Stop(); return new { stopped = Kernel.Bot?.Running != true }; }
    private object ShutdownProcess()
    {
        Kernel.Bot?.Stop();
        using var process = Process.GetCurrentProcess();
        // No arbitrary exit IPC: only this pre-authorized process may close its own original main window.
        bool closed = process.CloseMainWindow();
        QueueEvent(Event("process.shutdownRequested", new { graceful = closed }));
        if (!closed) throw new ProtocolViolation(ErrorCode.IncompatibleState, "No main window is available. Close Original Bot manually.");
        return new { graceful = true };
    }

    private BridgeStatus Status() => new()
    {
        Profile = _expectedProfile, ProcessId = Environment.ProcessId, ProcessStartUtc = _startedUtc,
        CharacterLoaded = _characterLoaded && Game.Ready && Game.Player != null, CharacterName = _characterLoaded ? Game.Player?.Name : null,
        AutomationRunning = Kernel.Bot?.Running == true, Botbase = Kernel.Bot?.Botbase?.Name,
        Capabilities = [.. Operations.All]
    };

    public void CharacterChanged() { _characterLoaded = true; _characterName = Game.Player?.Name; QueueEvent(Event("character.loaded", new { character = _characterName })); QueueEvent(Event("status.changed", Status())); }
    private void CharacterUnloaded() { _characterLoaded = false; _characterName = null; QueueEvent(Event("character.unloaded", new { })); }
    private void AutomationChanged(bool running) { if (_lastAutomation != running) { _lastAutomation = running; QueueEvent(Event(running ? "automation.started" : "automation.stopped", Status())); } }

    private void OnBotLog(string message, LogLevel level)
    {
        if (message.Contains("token", StringComparison.OrdinalIgnoreCase) || message.Contains("password", StringComparison.OrdinalIgnoreCase)) return;
        string severity = level switch { LogLevel.Error => "Error", LogLevel.Warning => "Warning", LogLevel.Debug => "Debug", _ => "Info" };
        var entry = new { atUtc = DateTime.UtcNow, severity, source = "OasisBot", message = Secrets.Redact(message) };
        QueueEvent(Event("log.appended", entry));
    }

    private static List<SettingValue> ReadSettings(string group)
    {
        bool player = group != "general";
        if (player && !Game.Ready) throw new ProtocolViolation(ErrorCode.CharacterNotLoaded, "Log in to read character settings.");
        return SettingCatalog.ForGroup(group).Select(d => new SettingValue(d.Key, d.Type,
            ReadValue(player, d, out _), d.Writable, d.Writable ? "Saved" : "Original UI Only")).ToList();
    }

    private static JsonElement ReadValue(bool player, SettingCatalog.Definition d, out bool exists)
    {
        string? raw = player ? PlayerConfig.Get<string?>(d.Key, null) : GlobalConfig.Get<string?>(d.Key, null);
        exists = raw != null;
        return raw switch
        {
            null => JsonSerializer.SerializeToElement<object>(d.Type == "boolean" ? false : d.Type == "string" ? "" : 0, ProtocolInfo.Json),
            "True" or "False" when d.Type == "boolean" => JsonSerializer.SerializeToElement(bool.Parse(raw), ProtocolInfo.Json),
            _ when d.Type == "string" => JsonSerializer.SerializeToElement(raw, ProtocolInfo.Json),
            _ when d.Type is "integer" or "number" && decimal.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var number) => JsonSerializer.SerializeToElement(number, ProtocolInfo.Json),
            _ => JsonSerializer.SerializeToElement(raw, ProtocolInfo.Json)
        };
    }

    private static object UpdateSettings(string group, JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object) throw new ProtocolViolation(ErrorCode.InvalidPayload, "Expected settings object.");
        bool player = group != "general";
        if (player && !Game.Ready) throw new ProtocolViolation(ErrorCode.CharacterNotLoaded, "Log in to change character settings.");
        var definitions = SettingCatalog.ForGroup(group).ToDictionary(d => d.Key, StringComparer.Ordinal);
        var applied = new List<string>();
        var rejected = new List<object>();
        foreach (var property in payload.EnumerateObject())
        {
            if (!definitions.TryGetValue(property.Name, out var d) || !d.Writable) { rejected.Add(new { key = property.Name, reason = "Unsupported or read-only." }); continue; }
            try
            {
                SettingCatalog.ValidateValue(d, property.Value);
                string value = d.Type == "boolean" ? property.Value.GetBoolean().ToString() : property.Value.GetRawText().Trim('"');
                if (player) PlayerConfig.Set(d.Key, value); else GlobalConfig.Set(d.Key, value);
                applied.Add(d.Key);
            }
            catch (ProtocolViolation ex) { rejected.Add(new { key = property.Name, reason = ex.Message }); }
        }
        if (applied.Count > 0)
        {
            string configPath = player ? Path.Combine(AppPaths.ProfileRoot(ProfileManager.SelectedProfile), Game.Player!.Name + ".rs") : Path.Combine(AppPaths.ProfileRoot(ProfileManager.SelectedProfile), ProfileManager.SelectedProfile + ".rs");
            if (File.Exists(configPath)) Atomic.BackupThenWrite(configPath, File.ReadAllText(configPath));
            if (player) PlayerConfig.Save(); else GlobalConfig.Save();
        }
        return new { status = applied.Count > 0 ? "Saved" : "Rejected", applied, rejected };
    }

    private static List<CoverageItem> Coverage() =>
    [
        new() { Feature = "Dashboard / process status", Status = "Partially Implemented", Details = "Live IPC status implemented; Windows integration not yet verified." },
        new() { Feature = "General settings", Status = "Partially Implemented", Details = "15 traced settings; credential/login automation controls excluded." },
        new() { Feature = "Skills settings", Status = "Original UI Only", Details = "Skill selection requires live skill objects; simple traced settings are exposed." },
        new() { Feature = "Protection settings", Status = "Partially Implemented", Details = "30 traced scalar settings; complex skill selection remains Original UI Only." },
        new() { Feature = "Original UI", Status = "Original UI Only", Details = "Verified safe fallback uses Show/Hide; HWND reparenting is not claimed." },
        new() { Feature = "Secure updates", Status = "Not Verified", Details = "RSA-SHA256 manifest verification and rollback implemented; no signing key configured." }
    ];

    private static object Logs(JsonElement payload)
    {
        int count = 100;
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("count", out var n) && n.TryGetInt32(out var requested)) count = Math.Clamp(requested, 1, 500);
        return new { entries = Array.Empty<object>(), count, note = "Live logs are pushed as log.appended events; historical bot UI log export remains Original UI Only." };
    }

    private static Envelope Event(string name, object data) => new() { Kind = MessageKind.Event, Event = name, Payload = JsonSerializer.SerializeToElement(data, ProtocolInfo.Json) };
    private static Envelope Failure(string correlation, ErrorCode code, string message) => new() { Kind = MessageKind.Response, CorrelationId = correlation, Success = false, ErrorCode = code, Message = message };
    private void QueueEvent(Envelope item)
    {
        _events.Writer.TryWrite(item);
    }
    private static void SafeLog(string message) { try { Directory.CreateDirectory(AppPaths.Logs); File.AppendAllText(Path.Combine(AppPaths.Logs, "bridge.log"), $"{DateTime.UtcNow:O} {Secrets.Redact(message)}{Environment.NewLine}"); } catch { } }
    public void Dispose() { if (_disposed) return; _disposed = true; _shutdown.Cancel(); _pipe?.Dispose(); _acceptTask?.Wait(TimeSpan.FromSeconds(2)); _clientTask?.Wait(TimeSpan.FromSeconds(2)); _shutdown.Dispose(); }
}
