using System.Security.Cryptography;
using System.Text.Json;

namespace ArgoBooks.Mobile.UI.Features.Capture.Model;

/// <summary>Keeps each draft's read and edits in a small file of its own, written whole so a closed app never leaves half a file.</summary>
public sealed class CaptureStore
{
    private const string SeenFilesName = "files.json";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly TimeSpan SeenFor = TimeSpan.FromDays(365);

    private readonly string _root;

    public CaptureStore(string root)
    {
        _root = root;
    }

    /// <summary>The store in the app's own data folder.</summary>
    public static CaptureStore ForApp() => new(Path.Combine(MobileApp.Storage.DataPath, "capture"));

    public Task<CaptureRecord?> LoadAsync(string companyUid, string draftId) => Task.Run(() =>
    {
        var path = RecordPath(companyUid, draftId);
        return File.Exists(path) ? Read(path) : null;
    });

    /// <summary>Every record kept for the company, by draft id.</summary>
    public Task<Dictionary<string, CaptureRecord>> LoadAllAsync(string companyUid) => Task.Run(() =>
    {
        var folder = Folder(companyUid);
        var records = new Dictionary<string, CaptureRecord>(StringComparer.Ordinal);
        if (!Directory.Exists(folder))
            return records;
        foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
        {
            if (Path.GetFileName(path) == SeenFilesName)
                continue;
            if (Read(path) is { } record)
                records[record.DraftId] = record;
        }
        return records;
    });

    public async Task SaveAsync(CaptureRecord record)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(record, CaptureJson.Default.CaptureRecord);
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() => WriteWhole(RecordPath(record.CompanyUid, record.DraftId), bytes)).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task DeleteAsync(string companyUid, string draftId)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                var path = RecordPath(companyUid, draftId);
                if (File.Exists(path))
                    File.Delete(path);
            }).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Deletes every read kept for the company, as when it is removed from the phone.</summary>
    public async Task DeleteCompanyAsync(string companyUid)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                var folder = Folder(companyUid);
                if (Directory.Exists(folder))
                    Directory.Delete(folder, recursive: true);
            }).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Moves a record to a new draft id, as when pages are added and the engine saves a new draft.</summary>
    public async Task MoveAsync(CaptureRecord record, string newDraftId)
    {
        var oldId = record.DraftId;
        record.DraftId = newDraftId;
        await SaveAsync(record).ConfigureAwait(false);
        if (oldId != newDraftId)
            await DeleteAsync(record.CompanyUid, oldId).ConfigureAwait(false);
    }

    /// <summary>The first of these files added in the last year, or null.</summary>
    public Task<SeenFile?> FindSeenAsync(string companyUid, IReadOnlyCollection<string> hashes, DateTime utcNow) => Task.Run(() =>
    {
        if (hashes.Count == 0)
            return null;
        return ReadSeen(companyUid)
            .Where(s => utcNow - s.AddedAt <= SeenFor && hashes.Contains(s.Hash))
            .OrderBy(s => s.AddedAt)
            .FirstOrDefault();
    });

    public async Task RememberAsync(string companyUid, string itemId, IEnumerable<string> hashes, DateTime utcNow)
    {
        var added = hashes.Where(h => h.Length > 0).Distinct().ToList();
        if (added.Count == 0)
            return;
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                var seen = ReadSeen(companyUid).Where(s => utcNow - s.AddedAt <= SeenFor && !added.Contains(s.Hash)).ToList();
                seen.AddRange(added.Select(h => new SeenFile { Hash = h, ItemId = itemId, AddedAt = utcNow }));
                WriteWhole(Path.Combine(Folder(companyUid), SeenFilesName), JsonSerializer.SerializeToUtf8Bytes(seen, CaptureJson.Default.ListSeenFile));
            }).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>The SHA-256 of each file, in lowercase hex; a file that can't be read gives an empty string.</summary>
    public static Task<List<string>> HashAsync(IEnumerable<string> paths) => Task.Run(async () =>
    {
        var hashes = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                await using var stream = File.OpenRead(path);
                hashes.Add(Convert.ToHexStringLower(await SHA256.HashDataAsync(stream).ConfigureAwait(false)));
            }
            catch (IOException)
            {
                hashes.Add(string.Empty);
            }
            catch (UnauthorizedAccessException)
            {
                hashes.Add(string.Empty);
            }
        }
        return hashes;
    });

    private string Folder(string companyUid) => Path.Combine(_root, Safe(companyUid));

    private string RecordPath(string companyUid, string draftId) => Path.Combine(Folder(companyUid), Safe(draftId) + ".json");

    private static string Safe(string name) => string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));

    private List<SeenFile> ReadSeen(string companyUid)
    {
        var path = Path.Combine(Folder(companyUid), SeenFilesName);
        if (!File.Exists(path))
            return [];
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(path), CaptureJson.Default.ListSeenFile) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static CaptureRecord? Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(path), CaptureJson.Default.CaptureRecord);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static void WriteWhole(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }
}
