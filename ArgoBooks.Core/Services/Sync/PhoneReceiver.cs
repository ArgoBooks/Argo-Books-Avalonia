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

    // Windows paths ignore case, so one file reached as C:\Books and c:\books stays one receiver.
    public static string NormalizePath(string path)
    {
        var full = Path.GetFullPath(path);
        return OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full;
    }

    private static string Hex(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}

/// <summary>The company file the server lets book phone items, as the server describes it.</summary>
public sealed record ReceiverInfo(string? SealedLabel, DateTime? ClaimedAt, DateTime? LastPullAt, bool? You);
