using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Shared.Localization;

namespace ArgoBooks.Shared.Mobile.V2.Storage;

internal sealed class OpAttachment
{
    // The file's name inside the op's folder.
    [JsonPropertyName("file")] public string File { get; set; } = string.Empty;
    [JsonPropertyName("mimeType")] public string MimeType { get; set; } = string.Empty;
}

// One item made on this phone as it is kept on disk, sealed in its folder's op.bin.
internal sealed class OpRecord
{
    [JsonPropertyName("v")] public int Version { get; set; } = 1;
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("companyUid")] public string CompanyUid { get; set; } = string.Empty;
    [JsonPropertyName("kind")] public string Kind { get; set; } = string.Empty;
    [JsonPropertyName("state")] public PendingState State { get; set; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; }
    [JsonPropertyName("lastAttemptAt")] public DateTime? LastAttemptAt { get; set; }
    [JsonPropertyName("attempts")] public int Attempts { get; set; }

    // Tries that stopped on a page this phone can't open, which no wait fixes.
    [JsonPropertyName("unreadablePageTries")] public int UnreadablePageTries { get; set; }
    [JsonPropertyName("sentAt")] public DateTime? SentAt { get; set; }
    [JsonPropertyName("bookedAt")] public DateTime? BookedAt { get; set; }
    [JsonPropertyName("code")] public string? Code { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("op")] public PhoneOp? Op { get; set; }
    [JsonPropertyName("attachments")] public List<OpAttachment> Attachments { get; set; } = [];
    [JsonPropertyName("result")] public PhoneOpResult? Result { get; set; }

    // After a resend, a rejected or held result from at or before this time is the old answer and is passed over.
    [JsonPropertyName("supersededResultAt")] public DateTime? SupersededResultAt { get; set; }

    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;
    [JsonPropertyName("amount")] public decimal? Amount { get; set; }
    [JsonPropertyName("date")] public DateOnly? Date { get; set; }
    [JsonPropertyName("source")] public string? Source { get; set; }
    [JsonPropertyName("stillWaiting")] public bool StillWaiting { get; set; }

    // The server refused this item alone, so it waits until then while the items behind it go ahead.
    [JsonPropertyName("waitUntil")] public DateTime? WaitUntil { get; set; }

    // The resized photo or combined PDF sent with the op, made once and kept beside the originals.
    [JsonPropertyName("preparedFile")] public string? PreparedFile { get; set; }
    [JsonPropertyName("preparedMimeType")] public string? PreparedMimeType { get; set; }
    [JsonPropertyName("preparedFrom")] public string? PreparedFrom { get; set; }

    // Set for a folder whose op.bin can't be opened; never written.
    [JsonIgnore] public bool Unreadable { get; set; }

    [JsonIgnore] public string Folder { get; set; } = string.Empty;

    public OpRecord Clone()
    {
        var copy = (OpRecord)MemberwiseClone();
        copy.Attachments = Attachments.Select(a => new OpAttachment { File = a.File, MimeType = a.MimeType }).ToList();
        return copy;
    }
}

// The items of one company, one folder each: op.bin sealed with the local key plus the photos, every write atomic.
internal sealed partial class OpStore(string opsDirectory, LocalVault vault, string companyUid)
{
    public const string RecordFile = "op.bin";
    private const string IncomingPrefix = ".incoming-";
    private const string TrashPrefix = ".trash-";

    public string Root => opsDirectory;

    public string FolderOf(string id) => Path.Combine(opsDirectory, id);

    public static bool IsValidId(string? id) => id != null && IdPattern().IsMatch(id);

    // Every item on disk; a folder whose record can't be opened comes back marked unreadable with its photos, never dropped.
    public List<OpRecord> LoadAll(DateTime now)
    {
        if (!System.IO.Directory.Exists(opsDirectory))
            return [];

        var records = new List<OpRecord>();
        // Listed up front, since recovering a save renames a folder into this directory while it is being read.
        foreach (var dir in System.IO.Directory.GetDirectories(opsDirectory))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith(TrashPrefix, StringComparison.Ordinal))
            {
                TryDeleteDirectory(dir);
                continue;
            }

            if (name.StartsWith(IncomingPrefix, StringComparison.Ordinal))
            {
                var recovered = RecoverIncoming(dir, name[IncomingPrefix.Length..], now);
                if (recovered != null)
                    records.Add(recovered);
                continue;
            }

            if (!IsValidId(name))
                continue;

            AtomicFile.DeleteTemps(dir);
            var record = Read(dir, name);
            if (record != null)
                records.Add(record);
        }

        return records;
    }

    // Writes a new item's folder under a temporary name and renames it into place, so it appears whole or not at all.
    public void Create(OpRecord record, IReadOnlyList<(string Name, Action<string> Write)> files)
    {
        var target = FolderOf(record.Id);
        if (System.IO.Directory.Exists(target))
            throw new IOException($"An item with id {record.Id} already exists.");

        var incoming = Path.Combine(opsDirectory, IncomingPrefix + record.Id);
        if (System.IO.Directory.Exists(incoming))
            System.IO.Directory.Delete(incoming, recursive: true);
        System.IO.Directory.CreateDirectory(incoming);

        try
        {
            foreach (var (fileName, write) in files)
                write(Path.Combine(incoming, fileName));

            record.Folder = target;
            AtomicFile.Write(Path.Combine(incoming, RecordFile), Seal(record));
            MoveIntoPlace(incoming, target);
        }
        catch
        {
            // The caller still has its own files and is told the save didn't happen, so the partial copy goes.
            TryDeleteDirectory(incoming);
            throw;
        }
    }

    public bool Exists(string id) => System.IO.Directory.Exists(FolderOf(id));

    public void Write(OpRecord record)
    {
        if (record.Unreadable)
            throw new InvalidOperationException("An item that can't be opened is never rewritten.");
        AtomicFile.Write(Path.Combine(record.Folder, RecordFile), Seal(record));
    }

    // Renames the folder out of the way first, so a crash part way through a delete never leaves half an item behind.
    public void Delete(string id)
    {
        var folder = FolderOf(id);
        if (!System.IO.Directory.Exists(folder))
            return;
        var trash = Path.Combine(opsDirectory, TrashPrefix + id + "-" + Guid.NewGuid().ToString("N")[..6]);
        AtomicFile.MoveDirectory(folder, trash);
        TryDeleteDirectory(trash);
    }

    public static string NewAttachmentName(string sourcePath)
    {
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (extension.Length is < 2 or > 6 || !extension.Skip(1).All(char.IsLetterOrDigit))
            extension = ".jpg";
        return "att-" + Guid.NewGuid().ToString("N")[..10] + extension;
    }

    public static string MimeTypeOf(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".heic" => "image/heic",
        ".heif" => "image/heif",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".pdf" => "application/pdf",
        _ => "application/octet-stream"
    };

    private OpRecord? Read(string dir, string id)
    {
        var bytes = AtomicFile.ReadOrNull(Path.Combine(dir, RecordFile));
        if (bytes != null)
        {
            try
            {
                var record = SyncJson.Deserialize<OpRecord>(vault.Open(bytes, Purpose(id)));
                if (record.Id == id && record.CompanyUid == companyUid)
                {
                    record.Folder = dir;
                    return record;
                }
            }
            catch (Exception ex) when (ex is LocalVaultException or JsonException or NotSupportedException)
            {
            }
        }

        var files = UserFiles(dir);
        if (files.Count == 0 && bytes == null)
        {
            TryDeleteDirectory(dir);
            return null;
        }

        return new OpRecord
        {
            Id = id,
            CompanyUid = companyUid,
            Kind = "unknown",
            State = PendingState.Rejected,
            Code = PendingCodes.Unreadable,
            Error = SharedText.Translate("This item can't be opened on this phone. Its photos are kept."),
            Title = SharedText.Translate("Item that can't be opened"),
            Attachments = files.Select(f => new OpAttachment { File = f, MimeType = MimeTypeOf(f) }).ToList(),
            CreatedAt = System.IO.Directory.GetCreationTimeUtc(dir),
            UpdatedAt = System.IO.Directory.GetLastWriteTimeUtc(dir),
            Unreadable = true,
            Folder = dir
        };
    }

    // A save that stopped part way: a complete record is moved into place, photos alone become a draft, and nothing else is kept.
    private OpRecord? RecoverIncoming(string dir, string id, DateTime now)
    {
        var target = FolderOf(id);
        if (!IsValidId(id) || System.IO.Directory.Exists(target))
        {
            TryDeleteDirectory(dir);
            return null;
        }

        AtomicFile.DeleteTemps(dir);
        OpRecord? record = null;
        var bytes = AtomicFile.ReadOrNull(Path.Combine(dir, RecordFile));
        if (bytes != null)
        {
            try
            {
                record = SyncJson.Deserialize<OpRecord>(vault.Open(bytes, Purpose(id)));
                if (record.Id != id || record.CompanyUid != companyUid)
                    record = null;
            }
            catch (Exception ex) when (ex is LocalVaultException or JsonException or NotSupportedException)
            {
                record = null;
            }
        }

        if (record == null)
        {
            var photos = UserFiles(dir);
            if (photos.Count == 0)
            {
                TryDeleteDirectory(dir);
                return null;
            }

            record = new OpRecord
            {
                Id = id,
                CompanyUid = companyUid,
                Kind = PhoneOpKinds.ExpenseAdd,
                State = PendingState.Draft,
                CreatedAt = now,
                UpdatedAt = now,
                Title = PendingDescriber.DraftTitle,
                Source = PhoneOpSources.Scan,
                Attachments = photos.Select(f => new OpAttachment { File = f, MimeType = MimeTypeOf(f) }).ToList()
            };
            AtomicFile.Write(Path.Combine(dir, RecordFile), Seal(record));
        }

        AtomicFile.MoveDirectory(dir, target);
        record.Folder = target;
        return record;
    }

    private static List<string> UserFiles(string dir) =>
        System.IO.Directory.EnumerateFiles(dir)
            .Select(Path.GetFileName)
            .Where(f => f != null && f != RecordFile && !AtomicFile.IsTemp(f) && !f.StartsWith("send.", StringComparison.Ordinal))
            .Select(f => f!)
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();

    private byte[] Seal(OpRecord record) => vault.Seal(SyncJson.Serialize(record), Purpose(record.Id));

    private string Purpose(string id) => "op|" + companyUid + "|" + id;

    // A virus scanner or indexer can hold a just-written file open for a moment, which refuses the rename until it lets go.
    private static void MoveIntoPlace(string source, string target)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                System.IO.Directory.Move(source, target);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 10 && !System.IO.Directory.Exists(target))
            {
                Thread.Sleep(50 * attempt);
            }
        }
    }

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            System.IO.Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    [GeneratedRegex("^[A-Za-z0-9-]{1,64}$")]
    private static partial Regex IdPattern();
}
