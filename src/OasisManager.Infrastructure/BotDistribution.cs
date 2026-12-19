using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

using OasisManager.Protocol;

namespace OasisManager.Infrastructure;

public static class BotDistribution
{
    public const string ExpectedVersion = "2.10.1";
    public const string BridgeName = "OasisManager.Bridge.dll";

    public static string ValidateFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) throw new InvalidDataException("Select an existing OasisBot 2.10.1 folder.");
        string root = Path.GetFullPath(folder);
        string exe = Path.Combine(root, "OasisBot.exe");
        if (!File.Exists(exe) || !File.Exists(Path.Combine(root, "OasisBot.runtimeconfig.json")) || !File.Exists(Path.Combine(root, "Data", "Plugins")) || !File.Exists(Path.Combine(root, "Data", "Bots")))
            throw new InvalidDataException("This is not a complete OasisBot distribution.");
        var version = FileVersionInfo.GetVersionInfo(exe);
        if (version.FileMajorPart != 2 || version.FileMinorPart != 10 || version.FileBuildPart != 1 || version.FilePrivatePart != 0)
            throw new InvalidDataException($"Expected OasisBot 2.10.1, found {version.FileVersion}.");
        using var stream = File.OpenRead(exe);
        using var reader = new BinaryReader(stream);
        stream.Position = 0x3c;
        int peOffset = reader.ReadInt32();
        if (peOffset <= 0 || peOffset > stream.Length - 6) throw new InvalidDataException("Invalid OasisBot executable.");
        stream.Position = peOffset;
        if (reader.ReadUInt32() != 0x00004550 || reader.ReadUInt16() != 0x014c)
            throw new InvalidDataException("OasisBot must be x86.");
        return root;
    }

    public static string Fingerprint(string root)
    {
        using var sha = SHA256.Create();
        using var stream = File.OpenRead(Path.Combine(root, "OasisBot.exe"));
        var hash = sha.ComputeHash(stream);
        return Hashes.Hex(hash).Substring(0, 16).ToLowerInvariant();
    }

    // Stage an immutable runtime; never write into the selected/user installation.
    public static string StageRuntime(string selectedRoot, string patchRoot)
    {
        string source = ValidateFolder(selectedRoot);
        string patchCore = Path.Combine(patchRoot, "RSBot.Core.dll");
        string patchGeneral = Path.Combine(Path.Combine(patchRoot, "Data", "Plugins"), "RSBot.General.dll");
        if (!File.Exists(patchCore) || !File.Exists(patchGeneral)) throw new InvalidDataException("The OasisBot profile-isolation patch is missing. Reinstall OasisManager Lite.");
        string fingerprint = Fingerprint(source);
        string target = AppPaths.RuntimeRoot(fingerprint);
        string marker = Path.Combine(target, ".complete");
        string patchHash = Hashes.Sha256File(patchCore);
        if (File.Exists(marker) && File.ReadAllText(marker) == ExpectedVersion + "|" + fingerprint + "|" + patchHash) return target;
        string temp = target + ".staging-" + Guid.NewGuid().ToString("N");
        try
        {
            CopyDirectory(source, temp);
            File.Copy(patchCore, Path.Combine(temp, "RSBot.Core.dll"), true);
            File.Copy(patchCore, Path.Combine(temp, "Data", "Plugins", "RSBot.Core.dll"), true);
            File.Copy(patchGeneral, Path.Combine(temp, "Data", "Plugins", "RSBot.General.dll"), true);
            File.WriteAllText(Path.Combine(temp, ".complete"), ExpectedVersion + "|" + fingerprint + "|" + patchHash);
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.Move(temp, target);
            return target;
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }

    public static void InstallBridge(string runtimeRoot, string bridgePath)
    {
        string destination = Path.Combine(runtimeRoot, "Data", "Plugins", BridgeName);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (File.Exists(destination))
        {
            if (Hashes.Sha256File(destination) == Hashes.Sha256File(bridgePath)) return;
            File.Copy(destination, destination + ".bak-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"));
        }
        File.Copy(bridgePath, destination, true);
    }

    public static void SeedProfile(string profile, string gameFolder, string clientExecutable)
    {
        if (!File.Exists(Path.Combine(gameFolder, "media.pk2")) || !File.Exists(Path.Combine(gameFolder, "data.pk2"))) throw new InvalidDataException("The Silkroad folder must contain media.pk2 and data.pk2.");
        ProfileName.SafeOrThrow(profile);
        string root = AppPaths.ProfileRoot(profile);
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, profile + ".rs");
        if (File.Exists(path)) return;
        string config = $"RSBot.SilkroadDirectory{{{gameFolder}}}\nRSBot.SilkroadExecutable{{{clientExecutable}}}\nRSBot.DivisionIndex{{0}}\nRSBot.GatewayIndex{{0}}\nRSBot.General.StartBot{{False}}\nRSBot.General.EnableAutomatedLogin{{False}}\n";
        Atomic.WriteAllText(path, config);
        Atomic.WriteAllText(Path.Combine(root, "Profiles.rs"), $"RSBot.Profiles{{{profile}}}\nRSBot.SelectedProfile{{{profile}}}\nRSBot.ShowProfileDialog{{False}}\n");
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            if (dir.Equals(Path.Combine(source, "User"), StringComparison.OrdinalIgnoreCase) || dir.StartsWith(Path.Combine(source, "User") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.Combine(target, Paths.Relative(source, dir)));
        }
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            if (file.StartsWith(Path.Combine(source, "User") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
            File.Copy(file, Path.Combine(target, Paths.Relative(source, file)), false);
        }
    }
}

public sealed class BotSession : IDisposable
{
    private readonly ProfileLock _lock;
    public Process? Process { get; private set; }
    public BridgeClient? Client { get; private set; }
    public string Profile { get; }
    public string PipeName { get; }
    public string Token { get; private set; } = "";
    public string SessionId { get; } = Secrets.NewSessionId();
    public BotSession(string profile, ProfileLock profileLock) { Profile = profile; _lock = profileLock; PipeName = "oasis-manager-" + SessionId; }

    public async Task LaunchAsync(string runtimeRoot, string bridgePath, CancellationToken token)
    {
        if (Process != null) throw new InvalidOperationException("A process is already running for this profile.");
        Token = Secrets.NewToken();
        BotDistribution.InstallBridge(runtimeRoot, bridgePath);
        var start = new ProcessStartInfo(Path.Combine(runtimeRoot, "OasisBot.exe"))
        {
            WorkingDirectory = runtimeRoot,
            UseShellExecute = false,
            CreateNoWindow = false
        };
        // Profile is not a secret. Token/session/path are supplied only through the child environment, never argv.
#if NETSTANDARD2_0
        start.Arguments = "--profile \"" + Profile + "\"";
#else
        start.ArgumentList.Add("--profile");
        start.ArgumentList.Add(Profile);
#endif
        start.Environment["OASISBOT_USER_ROOT"] = AppPaths.ProfileRoot(Profile);
        start.Environment["OASISBOT_BRIDGE_PIPE"] = PipeName;
        start.Environment["OASISBOT_BRIDGE_TOKEN"] = Token;
        start.Environment["OASISBOT_BRIDGE_SESSION"] = SessionId;
        start.Environment["OASISBOT_BRIDGE_PROFILE"] = Profile;
        Process = Process.Start(start) ?? throw new InvalidOperationException("OasisBot could not be started.");
        Client = new BridgeClient(PipeName, Token, SessionId, Profile, new RotatingLog(Path.Combine(AppPaths.Logs, Profile + ".log")));
        Client.StatusChanged += status => StatusChanged?.Invoke(status);
        Client.EventReceived += e => EventReceived?.Invoke(e);
        Client.ConnectionChanged += connected => ConnectionChanged?.Invoke(connected);
        DateTime started = Process.StartTime.ToUniversalTime();
        Exception? last = null;
        for (int attempt = 0; attempt < 20 && !token.IsCancellationRequested; attempt++)
        {
            if (Process.HasExited) throw new InvalidOperationException("OasisBot exited before the Bridge connected. Select the Silkroad client folder correctly and try again.");
            try { await Client.ConnectAsync(Process.Id, started, token); return; }
            catch (Exception ex) when (ex is IOException or TimeoutException or ProtocolViolation) { last = ex; await Task.Delay(500, token); }
        }
        throw new InvalidOperationException("Bridge connection timed out. Check the profile log.", last);
    }

    public event Action<BridgeStatus>? StatusChanged;
    public event Action<Envelope>? EventReceived;
    public event Action<bool>? ConnectionChanged;

    public async Task ShutdownAsync(bool force, CancellationToken token)
    {
        var process = Process;
        if (process == null) return;
        if (!process.HasExited && Client?.Connected == true)
        {
            try { await Client.RequestAsync("system.shutdownProcess", null, 5000); } catch { /* bounded graceful fallback below */ }
        }
        if (!process.HasExited && process.CloseMainWindow())
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!process.HasExited && DateTime.UtcNow < deadline && !token.IsCancellationRequested)
                Thread.Sleep(100);
            token.ThrowIfCancellationRequested();
        }
        if (!process.HasExited && !force) throw new InvalidOperationException("The bot did not close gracefully. Use Force terminate only if necessary.");
        if (!process.HasExited)
        {
#if NETSTANDARD2_0
            process.Kill();
#else
            process.Kill(true);
#endif
        }
        await Task.Run(() => process.WaitForExit(15000), token);
        if (!process.HasExited) throw new TimeoutException("OasisBot did not exit.");
    }

    public void Dispose()
    {
        Client?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));
        Process?.Dispose();
        _lock.Dispose();
    }
}
