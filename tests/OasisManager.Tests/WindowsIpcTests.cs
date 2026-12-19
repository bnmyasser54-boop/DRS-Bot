using System.IO.Pipes;
using System.Text.Json;
using OasisManager.Infrastructure;
using OasisManager.Protocol;

namespace OasisManager.Tests;

public static class WindowsIpcTests
{
    public static bool Enabled => OperatingSystem.IsWindows();

    public static async Task RunAllAsync()
    {
        await ExchangeAsync(true, ProtocolInfo.Version, "Profile 1", expectSuccess: true);
        await ExchangeAsync(false, ProtocolInfo.Version, "Profile 1", expectSuccess: false);
        await ExchangeAsync(true, ProtocolInfo.Version + 1, "Profile 1", expectSuccess: false);
        await ExchangeAsync(true, ProtocolInfo.Version, "Other", expectSuccess: false);
        Console.WriteLine("PASS Windows Named Pipe handshake: valid/invalid token/version/profile");
    }

    private static async Task ExchangeAsync(bool validToken, int version, string profile, bool expectSuccess)
    {
        string name = "oasis-test-" + Guid.NewGuid().ToString("N");
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var serverTask = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            var hello = await Ndjson.ReadAsync(server, CancellationToken.None);
            bool valid = hello!.Kind == MessageKind.Handshake && hello.ProtocolVersion == version && (!validToken || Secrets.FixedEquals(hello.Token, new string('a', 64))) && hello.Profile == profile;
            if (valid != expectSuccess) throw new Exception($"Server expectation mismatch: expected={expectSuccess}, actual={valid}, kind={hello.Kind}, version={hello.ProtocolVersion}, tokenLength={hello.Token?.Length}, profile={hello.Profile}");
            var response = new Envelope { Kind = MessageKind.HandshakeResult, Success = valid, ProtocolVersion = version, SessionId = "test", Profile = hello.Profile, ProcessId = 123, ProcessStartUtc = DateTime.UnixEpoch, ErrorCode = valid ? null : ErrorCode.Unauthorized, Message = valid ? null : "Rejected" };
            byte[] frame = Ndjson.Serialize(response);
            await server.WriteAsync(frame);
            await server.WriteAsync("\n"u8.ToArray());
            await server.FlushAsync();
        });
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(3000);
        var hello = new Envelope { Kind = MessageKind.Handshake, ProtocolVersion = version, Token = new string(validToken ? 'a' : 'b', 64), SessionId = "test", Profile = profile };
        byte[] helloFrame = Ndjson.Serialize(hello);
        await client.WriteAsync(helloFrame); await client.WriteAsync("\n"u8.ToArray()); await client.FlushAsync();
        var result = await Ndjson.ReadAsync(client, CancellationToken.None);
        if (result!.Success != expectSuccess) throw new Exception($"Unexpected handshake result: expected={expectSuccess}, actual={result.Success}, kind={result.Kind}, error={result.ErrorCode}, message={result.Message}");
        await serverTask;
    }
}
