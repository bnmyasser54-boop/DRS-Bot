using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace OasisManager.Infrastructure;

public static class AppPaths
{
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OasisManager");
    public static string Profiles => Path.Combine(Root, "Profiles");
    public static string Settings => Path.Combine(Root, "manager-settings.json");
    public static string Logs => Path.Combine(Root, "Logs");
    public static string ProfileRoot(string profile) => Path.Combine(Profiles, profile, "User");
    public static string ProfileLock(string profile) => Path.Combine(Profiles, profile, "profile.lock");
    public static string RuntimeRoot(string fingerprint) => Path.Combine(Root, "BotRuntimes", fingerprint);
    public static string Updates => Path.Combine(Root, "Updates");
}

public static class ProfileName
{
    public static bool IsValid(string name) => !string.IsNullOrWhiteSpace(name) && name.Length is >= 1 and <= 48 &&
        name.All(c => (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9') || c is '-' or '_' or ' ') &&
        !name.Any(c => c is '.' or '/' or '\\' or ':') &&
        name.Trim() == name && !name.Equals("Default", StringComparison.OrdinalIgnoreCase);
    public static string SafeOrThrow(string name)
    {
        if (!IsValid(name)) throw new ArgumentException("Use 1–48 letters, numbers, spaces, hyphens or underscores. Path characters and 'Default' are reserved.");
        return name;
    }
}

public sealed class ProfileLock : IDisposable
{
    private FileStream? _stream;
    private ProfileLock() { }
    public static ProfileLock Acquire(string profile)
    {
        ProfileName.SafeOrThrow(profile);
        Directory.CreateDirectory(Path.GetDirectoryName(AppPaths.ProfileLock(profile))!);
        var result = new ProfileLock();
        try
        {
            result._stream = new FileStream(AppPaths.ProfileLock(profile), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            result._stream.SetLength(0);
            var data = Encoding.UTF8.GetBytes($"{Process.GetCurrentProcess().Id}\n{DateTime.UtcNow:O}\n");
            result._stream.Write(data, 0, data.Length);
            result._stream.Flush(true);
            return result;
        }
        catch (IOException) { result.Dispose(); throw new InvalidOperationException("This profile is already running or its lock is held by another process."); }
    }
    public void Dispose() { _stream?.Dispose(); _stream = null; }
}

public sealed record ManagerSettings(string BotFolder, string GameFolder, string Theme, bool KeepBotsOnExit, bool AutoUpdate, bool FirstRunCompleted, int BridgeProtocol = 1);

public static class SettingsStore
{
    public static ManagerSettings Load()
    {
        try
        {
            if (!File.Exists(AppPaths.Settings)) return new("", "", "Dark", true, false, false);
            var result = JsonSerializer.Deserialize<ManagerSettings>(File.ReadAllText(AppPaths.Settings));
            return result ?? new("", "", "Dark", true, false, false);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            if (File.Exists(AppPaths.Settings)) File.Copy(AppPaths.Settings, AppPaths.Settings + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
            return new("", "", "Dark", true, false, false);
        }
    }
    public static void Save(ManagerSettings settings) => Atomic.WriteJson(AppPaths.Settings, settings);
}

public static class Atomic
{
    public static void WriteAllText(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                File.Copy(path, path + ".bak", true);
                File.Delete(path);
            }
            File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static void WriteJson<T>(string path, T value) => WriteAllText(path, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
    public static void BackupThenWrite(string path, string content)
    {
        if (File.Exists(path)) File.Copy(path, path + ".bak-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"), false);
        WriteAllText(path, content);
    }
}

public static class Secrets
{
    public static string NewToken() => Hashes.Hex(RandomBytes(32));
    public static string NewSessionId() => Hashes.Hex(RandomBytes(16));
    private static byte[] RandomBytes(int size)
    {
        var data = new byte[size];
        using var rng = System.Security.Cryptography.RandomNumberGenerator.Create();
        rng.GetBytes(data);
        return data;
    }
    public static bool FixedEquals(string? a, string? b)
    {
        if (a is null || b is null || a.Length != b.Length) return false;
        byte[] left = Encoding.UTF8.GetBytes(a), right = Encoding.UTF8.GetBytes(b);
        int difference = 0;
        for (int i = 0; i < left.Length; i++) difference |= left[i] ^ right[i];
        return difference == 0;
    }
    public static string Redact(string? text) => System.Text.RegularExpressions.Regex.Replace(text ?? "",
        "(?i)(token|password|authorization|cookie|secret)([\"']?\\s*[:=]\\s*[\"']?)([^\\s\"',}]+)", "$1$2[redacted]");
}

public sealed class RotatingLog : IDisposable
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly int _maxBytes;
    public RotatingLog(string path, int maxBytes = 2 * 1024 * 1024) { _path = path; _maxBytes = maxBytes; Directory.CreateDirectory(Path.GetDirectoryName(path)!); }
    public void Write(string severity, string component, string message)
    {
        lock (_gate)
        {
            var file = new FileInfo(_path);
            if (file.Exists && file.Length > _maxBytes)
            {
                if (File.Exists(_path + ".1")) File.Delete(_path + ".1");
                File.Move(_path, _path + ".1");
            }
            File.AppendAllText(_path, $"{DateTime.UtcNow:O}\t{severity}\t{component}\t{Secrets.Redact(message).Replace("\n", " ").Replace("\r", " ")}{Environment.NewLine}");
        }
    }
    public void Dispose() { }
}
