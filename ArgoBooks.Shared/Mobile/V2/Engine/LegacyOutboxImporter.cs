using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Mobile.V2.Storage;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Shared.Mobile.V2.Engine;

// Carries the previous app's pending scans into the op store, so the update never drops a receipt that was still waiting.
internal static class LegacyOutboxImporter
{
    public const string PendingScansFolder = "pending-scans";

    // The old sidecar was written with default settings, so its names are PascalCase and its enum a number.
    private static readonly JsonSerializerOptions LegacyJson = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed class LegacyMetadata
    {
        public string? CompanyUid { get; set; }
        public CapturedTransaction? Transaction { get; set; }
    }

    // Returns how many were carried over; an entry for a company that isn't paired stays put until that company is paired again.
    public static int Import(string legacyDirectory, IReadOnlyCollection<string> pairedUids, string? activeUid,
        Func<string, OpStore> storeFor, DateTime now, string deviceId, string appVersion)
    {
        DeletePlaintextCaches(legacyDirectory);

        var folder = Path.Combine(legacyDirectory, PendingScansFolder);
        if (!Directory.Exists(folder))
            return 0;

        var ids = Directory.EnumerateFiles(folder)
            .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => !string.IsNullOrEmpty(name))
            .Select(name => name!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var carried = 0;
        foreach (var id in ids)
        {
            var jpgPath = Path.Combine(folder, id + ".jpg");
            var jsonPath = Path.Combine(folder, id + ".json");
            var metadata = ReadMetadata(jsonPath);
            var company = metadata?.CompanyUid ?? DefaultCompany(pairedUids, activeUid);
            if (company == null || !pairedUids.Contains(company))
                continue;

            var transaction = metadata?.Transaction;
            var opId = OpStore.IsValidId(transaction?.ScanUid) ? transaction!.ScanUid
                : OpStore.IsValidId(id) ? id
                : Guid.NewGuid().ToString("N");
            var store = storeFor(company);
            if (!store.Exists(opId))
            {
                var createdAt = CreatedAtOf(jpgPath, jsonPath, now);
                var entry = transaction != null
                    ? Reviewed(opId, company, transaction, jpgPath, createdAt, deviceId, appVersion)
                    : Unreviewed(opId, company, jpgPath, createdAt);
                if (entry is { } made)
                {
                    store.Create(made.Record, made.Files);
                    carried++;
                }
            }

            // Removed only once its item is safely in the op store, so a crash here repeats the import and the id check skips it.
            AtomicFile.TryDelete(jpgPath);
            AtomicFile.TryDelete(jsonPath);
        }

        try
        {
            if (!Directory.EnumerateFileSystemEntries(folder).Any())
                Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return carried;
    }

    private static (OpRecord Record, List<(string Name, Action<string> Write)> Files)? Reviewed(string opId, string company,
        CapturedTransaction transaction, string jpgPath, DateTime createdAt, string deviceId, string appVersion)
    {
        string kind;
        object data;
        if (transaction.Trip is { } trip)
        {
            kind = PhoneOpKinds.TripAdd;
            data = new TripAddData
            {
                Date = DateOnly.FromDateTime(trip.Date),
                WhereTo = trip.WhereTo,
                Purpose = trip.Purpose,
                Distance = trip.Distance
            };
        }
        else
        {
            kind = transaction.Type == CapturedTransactionType.Revenue ? PhoneOpKinds.RevenueAdd : PhoneOpKinds.ExpenseAdd;
            data = new TransactionAddData
            {
                Date = DateOnly.FromDateTime(transaction.Date),
                CounterpartyName = string.IsNullOrWhiteSpace(transaction.SupplierOrCustomer) ? null : transaction.SupplierOrCustomer.Trim(),
                Description = transaction.LineItems.Select(l => FirstText(l.Description, l.ProductName)).FirstOrDefault(d => d.Length > 0) ?? string.Empty,
                Lines = transaction.LineItems.Select(ToLine).ToList(),
                Subtotal = transaction.Total - transaction.Tax,
                Tax = transaction.Tax,
                Total = transaction.Total,
                TaxLines = transaction.TaxLines ?? [],
                // The previous app booked every phone receipt as cash, so the carried-over ones keep that.
                PaymentMethod = "Cash",
                Source = PhoneOpSources.Scan
            };
        }

        var op = new PhoneOp
        {
            OpId = opId,
            Kind = kind,
            CreatedAt = createdAt,
            DeviceId = deviceId,
            AppVersion = appVersion,
            Data = kind == PhoneOpKinds.TripAdd
                ? JsonSerializer.SerializeToElement((TripAddData)data, SyncJson.Options)
                : JsonSerializer.SerializeToElement((TransactionAddData)data, SyncJson.Options)
        };

        var files = new List<(string Name, Action<string> Write)>();
        var attachments = new List<OpAttachment>();
        if (kind != PhoneOpKinds.TripAdd)
        {
            var image = DecodeImage(transaction.ImageBase64);
            if (image != null)
            {
                files.Add(("att-legacy.jpg", target => AtomicFile.Write(target, image)));
                attachments.Add(new OpAttachment { File = "att-legacy.jpg", MimeType = "image/jpeg" });
            }
            else if (File.Exists(jpgPath) && new FileInfo(jpgPath).Length > 0)
            {
                files.Add(("att-legacy.jpg", target => AtomicFile.Copy(jpgPath, target)));
                attachments.Add(new OpAttachment { File = "att-legacy.jpg", MimeType = "image/jpeg" });
            }
        }

        var (title, amount, date) = PendingDescriber.Describe(kind, op, null);
        var record = new OpRecord
        {
            Id = opId,
            CompanyUid = company,
            Kind = kind,
            State = PendingState.Ready,
            CreatedAt = createdAt,
            UpdatedAt = createdAt,
            Op = op,
            Attachments = attachments,
            Title = title,
            Amount = amount,
            Date = date,
            Source = kind == PhoneOpKinds.TripAdd ? null : PhoneOpSources.Scan
        };
        return (record, files);
    }

    private static (OpRecord Record, List<(string Name, Action<string> Write)> Files)? Unreviewed(string opId, string company, string jpgPath,
        DateTime createdAt)
    {
        if (!File.Exists(jpgPath) || new FileInfo(jpgPath).Length == 0)
            return null;

        var record = new OpRecord
        {
            Id = opId,
            CompanyUid = company,
            Kind = PhoneOpKinds.ExpenseAdd,
            State = PendingState.Draft,
            CreatedAt = createdAt,
            UpdatedAt = createdAt,
            Title = PendingDescriber.DraftTitle,
            Source = PhoneOpSources.Scan,
            Attachments = [new OpAttachment { File = "att-legacy.jpg", MimeType = "image/jpeg" }]
        };
        return (record, [("att-legacy.jpg", target => AtomicFile.Copy(jpgPath, target))]);
    }

    private static PhoneLine ToLine(CapturedLineItem item)
    {
        var quantity = item.Quantity > 0 ? item.Quantity : 1;
        var unitPrice = item.UnitPrice != 0 ? item.UnitPrice : Math.Round(item.Total / quantity, 4);
        return new PhoneLine { Description = FirstText(item.Description, item.ProductName), Quantity = quantity, UnitPrice = unitPrice };
    }

    private static string FirstText(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? string.Empty;

    private static LegacyMetadata? ReadMetadata(string path)
    {
        try
        {
            var json = File.ReadAllText(path);
            return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<LegacyMetadata>(json, LegacyJson);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            // An unreadable sidecar must not strand its photo, so the entry is treated as not reviewed yet.
            return null;
        }
    }

    private static byte[]? DecodeImage(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
            return null;
        try
        {
            var bytes = Convert.FromBase64String(base64);
            return bytes.Length > 0 ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string? DefaultCompany(IReadOnlyCollection<string> pairedUids, string? activeUid)
    {
        if (activeUid != null && pairedUids.Contains(activeUid))
            return activeUid;
        return pairedUids.Count == 1 ? pairedUids.First() : null;
    }

    private static DateTime CreatedAtOf(string jpgPath, string jsonPath, DateTime now)
    {
        var times = new[] { jpgPath, jsonPath }.Where(File.Exists).Select(File.GetLastWriteTimeUtc).ToList();
        return times.Count == 0 ? now : times.Min();
    }

    // The previous app kept each company's books as plain JSON, which the encrypted cache replaces.
    private static void DeletePlaintextCaches(string legacyDirectory)
    {
        if (!Directory.Exists(legacyDirectory))
            return;
        foreach (var file in Directory.EnumerateFiles(legacyDirectory, "snapshot-*.json"))
            AtomicFile.TryDelete(file);
    }
}
