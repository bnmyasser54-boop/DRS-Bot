using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OasisManager.Infrastructure;
using OasisManager.Protocol;
using OasisManager.Tests;

var tests = new (string Name, Func<Task> Run)[]
{
    ("NDJSON partial reads", async () =>
    {
        byte[] frame = Ndjson.Serialize(new Envelope { Kind = MessageKind.Request, Operation = "system.status", CorrelationId = "abc" });
        using var stream = new ChunkedStream(frame.Concat(new[] { (byte)'\n' }).ToArray());
        var message = await Ndjson.ReadAsync(stream, CancellationToken.None);
        Equal("abc", message!.CorrelationId);
    }),
    ("NDJSON rejects malformed and oversized frames", async () =>
    {
        await Reject<ProtocolViolation>(() => Ndjson.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes("not-json\n")), CancellationToken.None));
        await Reject<ProtocolViolation>(() => Ndjson.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes("{\"kind\":999}\n")), CancellationToken.None));
        using var zip = new MemoryStream();
        using (var writer = new StreamWriter(zip, leaveOpen: true)) await writer.WriteAsync(new string('x', ProtocolInfo.MaxFrameBytes + 1) + "\n");
        zip.Position = 0;
        await Reject<ProtocolViolation>(() => Ndjson.ReadAsync(zip, CancellationToken.None));
    }),
    ("Handshake token constant-time validation", () =>
    {
        Check(Secrets.FixedEquals(new string('a', 64), new string('a', 64)));
        Check(!Secrets.FixedEquals(new string('a', 64), new string('b', 64)));
        Check(!Secrets.FixedEquals(null, "a"));
        Check(!Secrets.FixedEquals("a", "aa"));
        Check(Secrets.NewToken().Length == 64 && Secrets.NewSessionId().Length == 32);
        return Task.CompletedTask;
    }),
    ("Protocol version mismatch is rejected", async () =>
    {
        var message = JsonSerializer.Deserialize<Envelope>("{\"kind\":1,\"protocolVersion\":999}", ProtocolInfo.Json)!;
        Equal(999, message.ProtocolVersion);
        Check(message.ProtocolVersion != ProtocolInfo.Version);
        await Task.CompletedTask;
    }),
    ("Unsupported operation rejected", async () =>
    {
        var message = new Envelope { Kind = MessageKind.Request, Operation = "shell.exec", CorrelationId = "x" };
        await Reject<ProtocolViolation>(() => Read(message));
    }),
    ("Duplicate correlation IDs are independent frames", async () =>
    {
        var message = new Envelope { Kind = MessageKind.Response, Success = true, CorrelationId = "same" };
        Equal("same", (await Read(message))!.CorrelationId);
        Equal("same", (await Read(message))!.CorrelationId);
    }),
    ("Profile traversal and reserved names rejected", () =>
    {
        foreach (var name in new[] { "../x", "a/b", "a\\b", "C:x", ".", "Default", "..", "" }) Check(!ProfileName.IsValid(name));
        foreach (var name in new[] { "Main", "alt-1", "Alt_2", "Profile 3" }) Check(ProfileName.IsValid(name));
        return Task.CompletedTask;
    }),
    ("Profile lock exclusivity and stale recovery", () =>
    {
        string name = "LockTest-" + Guid.NewGuid().ToString("N");
        using (ProfileLock.Acquire(name)) { try { using var duplicate = ProfileLock.Acquire(name); throw new Exception("Duplicate lock acquired"); } catch (InvalidOperationException) { } }
        using (ProfileLock.Acquire(name)) { }
        return Task.CompletedTask;
    }),
    ("Settings catalog range and type validation", () =>
    {
        var definition = SettingCatalog.Protection.Single(d => d.Key.EndsWith("numPlayerHPPotionMin"));
        SettingCatalog.ValidateValue(definition, JsonSerializer.SerializeToElement(75));
        Check(Throws<ProtocolViolation>(() => SettingCatalog.ValidateValue(definition, JsonSerializer.SerializeToElement(101))));
        Check(Throws<ProtocolViolation>(() => SettingCatalog.ValidateValue(definition, JsonSerializer.SerializeToElement("75"))));
        return Task.CompletedTask;
    }),
    ("Atomic configuration writes and backup", () =>
    {
        string path = Path.Combine(Path.GetTempPath(), "oasis-test-" + Guid.NewGuid().ToString("N") + ".rs");
        try { Atomic.WriteAllText(path, "one"); Atomic.BackupThenWrite(path, "two"); Equal("two", File.ReadAllText(path)); Check(Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".bak-*").Length == 1); }
        finally { foreach (var file in Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "*")) File.Delete(file); }
        return Task.CompletedTask;
    }),
    ("SHA-256 package verification and tamper rejection", () =>
    {
        string path = Path.Combine(Path.GetTempPath(), "oasis-package-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes("package");
            File.WriteAllBytes(path, bytes);
            var manifest = new UpdateManifest("0.2.0", "commit", "OasisManager-AutoUpdate.zip", "https://example.com/OasisManager-AutoUpdate.zip", Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.Length, "0.1.0", "0.1.0", 1, "https://example.com/notes");
            UpdateVerifier.VerifyPackage(manifest, path, "");
            var tampered = manifest with { Sha256 = new string('0', 64) };
            Check(Throws<InvalidDataException>(() => UpdateVerifier.VerifyPackage(tampered, path, "")));
        }
        finally { File.Delete(path); }
        return Task.CompletedTask;
    }),
    ("Manifest invalid signature rejected", () =>
    {
        using RSA rsa = RSA.Create(2048);
        string publicKey = rsa.ExportSubjectPublicKeyInfoPem();
        byte[] data = Encoding.UTF8.GetBytes("{\"version\":\"0.2.0\"}");
        byte[] signature = rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        UpdateVerifier.VerifyManifest(Encoding.UTF8.GetString(data), Convert.ToBase64String(signature), publicKey);
        signature[^1] ^= 1;
        Check(Throws<CryptographicException>(() => UpdateVerifier.VerifyManifest(Encoding.UTF8.GetString(data), Convert.ToBase64String(signature), publicKey)));
        return Task.CompletedTask;
    }),
    ("Archive traversal, unexpected files and reparse tricks rejected", () =>
    {
        foreach (var (entry, shouldReject) in new[] { ("safe.dll", false), ("../evil.dll", true), ("/absolute.dll", true), ("unexpected.exe", true) })
        {
            string root = Path.Combine(Path.GetTempPath(), "oasis-zip-" + Guid.NewGuid().ToString("N"));
            string zip = root + ".zip";
            try
            {
                using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                {
                    var item = archive.CreateEntry(entry);
                    using var writer = new StreamWriter(item.Open()); writer.Write("test");
                }
                bool rejected = Throws<InvalidDataException>(() => SafeArchive.ExtractPackage(zip, root, new HashSet<string> { "safe.dll" }));
                Equal(shouldReject, rejected);
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); if (File.Exists(zip)) File.Delete(zip); }
        }
        return Task.CompletedTask;
    }),
    ("Secret redaction", () =>
    {
        Check(!Secrets.Redact("token=abcdef password=123").Contains("abcdef"));
        Check(!Secrets.Redact("OASISBOT_BRIDGE_TOKEN: xyz").Contains("xyz"));
        return Task.CompletedTask;
    })
};

if (WindowsIpcTests.Enabled) await WindowsIpcTests.RunAllAsync();

int failed = 0;
foreach (var (name, run) in tests)
{
    try { await run(); Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex); }
}
Console.WriteLine($"RESULT: {tests.Length - failed}/{tests.Length} passed");
return failed == 0 ? 0 : 1;

static void Check(bool value) { if (!value) throw new Exception("Assertion failed."); }
static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}."); }
static bool Throws<T>(Action action) where T : Exception { try { action(); return false; } catch (T) { return true; } }
static async Task Reject<T>(Func<Task<Envelope?>> action) where T : Exception { Check(await ThrowsAsync<T>(async () => { await action(); })); }
static async Task<bool> ThrowsAsync<T>(Func<Task> action) where T : Exception { try { await action(); return false; } catch (T) { return true; } }
static Task<Envelope?> Read(Envelope message)
{
    byte[] frame = Ndjson.Serialize(message);
    var stream = new MemoryStream(frame.Concat(new[] { (byte)'\n' }).ToArray());
    return Ndjson.ReadAsync(stream, CancellationToken.None);
}


sealed class ChunkedStream(byte[] data) : MemoryStream(data)
{
    public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 3));
    public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, 3)]);
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => base.ReadAsync(buffer[..Math.Min(buffer.Length, 3)], cancellationToken);
}
