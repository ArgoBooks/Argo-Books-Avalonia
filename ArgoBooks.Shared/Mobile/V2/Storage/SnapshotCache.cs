using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Shared.Mobile.V2.Storage;

// A copy of the books as the phone keeps it, with the server time that names it.
internal sealed class CachedBooks
{
    public required PhoneSnapshot Snapshot { get; init; }

    // The server's updated_at for this copy, exactly as it was written.
    public string? UpdatedAt { get; init; }

    public DateTime? UpdatedAtUtc { get; init; }

    // When the phone received it, by the phone's clock.
    public DateTime ReceivedAt { get; init; }
}

internal sealed class CacheHeader
{
    [JsonPropertyName("v")] public int Version { get; set; } = 1;
    [JsonPropertyName("updatedAt")] public string? UpdatedAt { get; set; }
    [JsonPropertyName("updatedAtUtc")] public DateTime? UpdatedAtUtc { get; set; }
    [JsonPropertyName("receivedAt")] public DateTime ReceivedAt { get; set; }
}

internal sealed class CacheUnreadableException(string message, Exception? inner = null) : Exception(message, inner);

// One company's books on disk, encrypted: the copy shown, the one before it as a fallback, and an older copy set aside.
internal sealed class SnapshotCache(string directory, LocalVault vault, string companyUid)
{
    private string CurrentPath => Path.Combine(directory, "snapshot.bin");

    private string PreviousPath => Path.Combine(directory, "snapshot.prev.bin");

    private string OlderPath => Path.Combine(directory, "snapshot.older.bin");

    private string Purpose => "snapshot|" + companyUid;

    // The copy shown, or the one before it when the shown copy is missing or can't be read; null when neither exists.
    public CachedBooks? LoadCurrent(out bool fellBack)
    {
        fellBack = false;
        Exception? failure = null;
        try
        {
            var current = Load(CurrentPath);
            if (current != null)
                return current;
        }
        catch (CacheUnreadableException ex)
        {
            failure = ex;
        }

        CachedBooks? previous;
        try
        {
            previous = Load(PreviousPath);
        }
        catch (CacheUnreadableException) when (failure != null)
        {
            throw new CacheUnreadableException("Neither saved copy of the books can be read.", failure);
        }
        catch (CacheUnreadableException)
        {
            previous = null;
        }

        if (previous == null && failure != null)
            throw new CacheUnreadableException("The saved books can't be read.", failure);
        fellBack = previous != null;
        return previous;
    }

    public CachedBooks? LoadOlder() => Load(OlderPath);

    public bool HasOlder => File.Exists(OlderPath);

    // Saves a new copy to show; the one it replaces becomes the fallback.
    public void SaveCurrent(ReadOnlySpan<byte> snapshotJson, CacheHeader header)
    {
        var sealedBytes = Seal(snapshotJson, header);
        Directory.CreateDirectory(directory);
        var temp = CurrentPath + AtomicFile.TempMarker + Guid.NewGuid().ToString("N")[..8];
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920))
            {
                stream.Write(sealedBytes);
                stream.Flush(flushToDisk: true);
            }

            AtomicFile.BeforeReplace.Value?.Invoke(CurrentPath);
            if (File.Exists(CurrentPath))
                File.Move(CurrentPath, PreviousPath, overwrite: true);
            File.Move(temp, CurrentPath, overwrite: true);
        }
        catch
        {
            AtomicFile.TryDelete(temp);
            throw;
        }
    }

    public void SaveOlder(ReadOnlySpan<byte> snapshotJson, CacheHeader header)
    {
        Directory.CreateDirectory(directory);
        AtomicFile.Write(OlderPath, Seal(snapshotJson, header));
    }

    // Makes the older copy the one shown, keeping the newer one as the fallback.
    public void PromoteOlder()
    {
        if (File.Exists(CurrentPath))
            File.Move(CurrentPath, PreviousPath, overwrite: true);
        File.Move(OlderPath, CurrentPath, overwrite: true);
    }

    public void DeleteOlder() => AtomicFile.TryDelete(OlderPath);

    public void DeleteAll()
    {
        AtomicFile.TryDelete(CurrentPath);
        AtomicFile.TryDelete(PreviousPath);
        AtomicFile.TryDelete(OlderPath);
    }

    private byte[] Seal(ReadOnlySpan<byte> snapshotJson, CacheHeader header)
    {
        var headerBytes = JsonSerializer.SerializeToUtf8Bytes(header);
        var plain = new byte[4 + headerBytes.Length + snapshotJson.Length];
        BinaryPrimitives.WriteInt32LittleEndian(plain, headerBytes.Length);
        headerBytes.CopyTo(plain, 4);
        snapshotJson.CopyTo(plain.AsSpan(4 + headerBytes.Length));
        return vault.Seal(plain, Purpose, gzip: true);
    }

    private CachedBooks? Load(string path)
    {
        var sealedBytes = AtomicFile.ReadOrNull(path);
        if (sealedBytes == null)
            return null;

        try
        {
            var plain = vault.Open(sealedBytes, Purpose);
            if (plain.Length < 4)
                throw new CacheUnreadableException("The saved books are cut short.");
            var headerLength = BinaryPrimitives.ReadInt32LittleEndian(plain);
            if (headerLength < 0 || headerLength > plain.Length - 4)
                throw new CacheUnreadableException("The saved books are cut short.");

            var header = JsonSerializer.Deserialize<CacheHeader>(plain.AsSpan(4, headerLength))
                ?? throw new CacheUnreadableException("The saved books have no header.");
            var snapshot = SyncJson.Deserialize<PhoneSnapshot>(plain.AsSpan(4 + headerLength));
            return new CachedBooks
            {
                Snapshot = snapshot,
                UpdatedAt = header.UpdatedAt,
                UpdatedAtUtc = header.UpdatedAtUtc,
                ReceivedAt = header.ReceivedAt
            };
        }
        catch (Exception ex) when (ex is LocalVaultException or JsonException or NotSupportedException)
        {
            throw new CacheUnreadableException("The saved books can't be read.", ex);
        }
    }
}
