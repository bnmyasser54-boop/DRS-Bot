using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OasisManager.Infrastructure;

public sealed record UpdateManifest(string Version, string Commit, string PackageName, string DownloadUrl, string Sha256, long PackageSize, string MinimumCompatibleManagerVersion, string RequiredBridgeVersion, int ProtocolVersion, string ReleaseNotesUrl);

public static class UpdateVerifier
{
    public static void VerifyManifest(string json, string signatureBase64, string publicKeyPem)
    {
        using RSA rsa = RSA.Create();
#if NETSTANDARD2_0
        throw new PlatformNotSupportedException("Signed updates require the net8.0 Manager runtime. The net48 Manager has automatic updates disabled.");
#else
        rsa.ImportFromPem(publicKeyPem);
#endif
#if NETSTANDARD2_0
        throw new PlatformNotSupportedException("Signed updates require the net8.0 Manager runtime. The net48 Manager has automatic updates disabled.");
#else
        byte[] data = Encoding.UTF8.GetBytes(json);
        byte[] signature = Convert.FromBase64String(signatureBase64);
        if (!rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new CryptographicException("Update manifest signature is invalid.");
        _ = JsonSerializer.Deserialize<UpdateManifest>(json) ?? throw new CryptographicException("Empty manifest.");
#endif
    }

    public static UpdateManifest VerifyPackage(UpdateManifest manifest, string packagePath, string publicKeyPem)
    {
        if (!Uri.TryCreate(manifest.DownloadUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("Update URL must use HTTPS.");
        if (manifest.PackageName != "OasisManager-AutoUpdate.zip" || manifest.PackageSize <= 0 || manifest.PackageSize > 128L * 1024 * 1024)
            throw new InvalidDataException("Invalid update package metadata.");
        var file = new FileInfo(packagePath);
        if (file.Length != manifest.PackageSize) throw new InvalidDataException("Update size mismatch.");
        string actual = Hashes.Sha256File(packagePath).ToLowerInvariant();
        if (!actual.Equals(manifest.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Update hash mismatch.");
        return manifest;
    }
}

public static class SafeArchive
{
    public static void ExtractPackage(string zipPath, string stagingRoot, IReadOnlyCollection<string> allowedFiles)
    {
        Directory.CreateDirectory(stagingRoot);
        using var zip = System.IO.Compression.ZipFile.OpenRead(zipPath);
        var root = Path.GetFullPath(stagingRoot) + Path.DirectorySeparatorChar;
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            string full = Path.GetFullPath(Path.Combine(stagingRoot, entry.FullName));
            if (!full.StartsWith(root, StringComparison.Ordinal) || entry.FullName.Contains("\\") || entry.FullName.StartsWith("/"))
                throw new InvalidDataException("Unsafe archive entry.");
            if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
            if (!allowedFiles.Contains(entry.FullName)) throw new InvalidDataException("Unexpected update file: " + entry.FullName);
            total += entry.Length;
            if (total > 256L * 1024 * 1024 || entry.Length > 64L * 1024 * 1024) throw new InvalidDataException("Expanded archive is too large.");
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            using var source = entry.Open();
            using var target = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            source.CopyTo(target);
        }
    }

    public static void ApplyStagedUpdate(string stagingRoot, string installRoot)
    {
        string backup = installRoot + ".previous-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
        Directory.Move(installRoot, backup);
        try { Directory.Move(stagingRoot, installRoot); }
        catch
        {
            if (Directory.Exists(installRoot)) Directory.Delete(installRoot, true);
            Directory.Move(backup, installRoot);
            throw;
        }
    }
}
