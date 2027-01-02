using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Core.Services.Sync;

/// <summary>Where a company file is: the desktop install, the file's path and the computer's name.</summary>
public sealed record PhoneReceiverPlace(string InstallId, string FilePath, string ComputerName);

/// <summary>What the server knows of a company file asking to receive: a key it compares and a label it can't read.</summary>
public sealed record PhoneReceiver(string Key, string SealedLabel)
{
    /// <summary>The receiver for the file at <paramref name="place"/>, labelled for the company's devices.</summary>
    public static PhoneReceiver For(PhoneReceiverPlace place, string? lineageId, string syncKeyBase64, string companyUid) =>
        new(KeyFor(place), Label(place, lineageId).Seal(syncKeyBase64, companyUid));

    /// <summary>The same file on the same install always gives the same key, and any other file or install a different one.</summary>
    public static string KeyFor(PhoneReceiverPlace place) =>
        Hex("argo-receiver|v1|" + place.InstallId + "|" + NormalizePath(place.FilePath));

    public static PhoneReceiverLabel Label(PhoneReceiverPlace place, string? lineageId) => new()
    {
        FileName = Path.GetFileName(place.FilePath),
        ComputerName = place.ComputerName,
        Path = Path.GetFullPath(place.FilePath),
        InstallHash = InstallHash(place.InstallId),
        LineageId = lineageId
    };

    public static string InstallHash(string installId) => Hex("argo-receiver-install|" + installId)[..16];

    // One file reached as Z:\Books, \\nas\share\Books or c:\books stays one receiver, since Windows paths ignore case and a mapped drive names a share.
    public static string NormalizePath(string path) => NormalizePath(path, OperatingSystem.IsWindows() ? WindowsDrives.ShareOf : null);

    public static string NormalizePath(string path, Func<string, string?>? shareOfDrive)
    {
        var full = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows())
            return full;
        if (shareOfDrive != null && full.Length >= 2 && full[1] == ':' && shareOfDrive(full[..2]) is { Length: > 0 } share)
            full = Path.GetFullPath(share.TrimEnd('\\') + full[2..]);
        return full.ToUpperInvariant();
    }

    private static string Hex(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}

/// <summary>The company file the server lets book phone items, as the server describes it.</summary>
public sealed record ReceiverInfo(string? SealedLabel, DateTime? ClaimedAt, DateTime? LastPullAt, bool? You);

/// <summary>A random id for this Windows user's Argo Books, made once and kept in the app's settings folder, so two computers or two users never share one.</summary>
public static class PhoneReceiverInstall
{
    private const string FileName = "receiver-install-id";

    public static string Load(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (Read(path) is { } known)
            return known;

        Directory.CreateDirectory(folder);
        var made = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            stream.Write(Encoding.ASCII.GetBytes(made));
            return made;
        }
        catch (IOException) when (File.Exists(path))
        {
            // Another window made it first, or what is there can't be read and is replaced.
            if (Read(path) is { } other)
                return other;
            File.WriteAllText(path, made);
            return made;
        }
    }

    private static string? Read(string path)
    {
        try
        {
            var text = File.Exists(path) ? File.ReadAllText(path).Trim() : null;
            return text is { Length: 32 } && text.All(Uri.IsHexDigit) ? text : null;
        }
        catch (IOException)
        {
            return null;
        }
    }
}

/// <summary>The network share behind a mapped drive letter.</summary>
internal static class WindowsDrives
{
    public static string? ShareOf(string drive)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            var length = 512;
            var buffer = new StringBuilder(length);
            return WNetGetConnection(drive, buffer, ref length) == 0 ? buffer.ToString() : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);
}
