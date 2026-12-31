using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.Accountant;

/// <summary>The client's side of a copy out with the accountant: which records it locks, and the fingerprint that finds a locked record changed anyway. It stands beside the lock a filed sales tax return puts on its records.</summary>
public static class AccountantLock
{
    /// <summary>The copy out with the accountant, or null.</summary>
    public static OutstandingCopy? CopyOut(CompanyData? data) => data?.Settings.AccountantBooks?.CopyOut;

    /// <summary>Whether <paramref name="data"/> is an accountant's copy rather than a company's own books.</summary>
    public static bool IsCopy(CompanyData? data) => data?.Settings.AccountantBooks?.Copy != null;

    /// <summary>The records a copy made now with this dividing date would let the accountant change, each as collection/key; the client's lock holds these.</summary>
    public static List<string> LockableKeys(CompanyData data, DateTime dividingDate)
    {
        var keys = new List<string>();
        foreach (var collection in BookCollections.All.Where(c => c.IsTracked && c.Policy is not (CopyPolicy.Shared or CopyPolicy.Company)))
        {
            foreach (var (key, record) in BooksSnapshot.Records(data, collection))
            {
                if (CopyRules.MayChange(collection, record, dividingDate))
                    keys.Add(BookCollections.RecordKey(collection.Name, key));
            }
        }
        return keys;
    }

    /// <summary>Whether the copy out with the accountant locks the record with this key.</summary>
    public static bool IsLocked(CompanyData? data, string collection, string key) =>
        CopyOut(data) is { } copy && copy.LockedRecords.Contains(BookCollections.RecordKey(collection, key));

    /// <summary>Whether the copy out with the accountant locks this record, found by its key in <paramref name="collection"/>.</summary>
    public static bool IsLocked(CompanyData? data, string collection, object record) =>
        CopyOut(data) != null && BookCollections.Find(collection) is { } book
        && JsonSerializer.SerializeToNode(record, book.ElementType, BooksSnapshot.Options) is JsonObject json
        && book.KeyOf(json) is { } key && IsLocked(data, collection, key);

    /// <summary>A hash of each locked record still in the books, keyed collection/key, leaving out what the client may still change, such as a bank line clearing it.</summary>
    public static Dictionary<string, string> Fingerprints(CompanyData data)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (CopyOut(data) is not { LockedRecords.Count: > 0 } copy)
            return result;

        foreach (var group in copy.LockedRecords.Select(BookCollections.SplitKey).GroupBy(k => k.Collection))
        {
            if (BookCollections.Find(group.Key) is not { } collection)
                continue;
            var records = BooksSnapshot.Records(data, collection);
            string[] ignore = [.. collection.Derived, .. BookCollections.ClientMayChangeWhileOut];
            foreach (var (_, key) in group)
            {
                if (records.TryGetValue(key, out var record))
                    result[BookCollections.RecordKey(group.Key, key)] = Hash(BooksSnapshot.Without(record, ignore)!.ToJsonString());
            }
        }
        return result;
    }

    /// <summary>The records added by the client while the books were out that fall on or before the dividing date, each as collection/key, which the review window lists so neither side forgets them.</summary>
    public static List<string> AddedWhileOut(CompanyData data)
    {
        if (CopyOut(data) is not { } copy)
            return [];
        var locked = copy.LockedRecords.ToHashSet(StringComparer.Ordinal);
        var added = new List<string>();
        foreach (var collection in BookCollections.All.Where(c => c.Policy is CopyPolicy.Dated or CopyPolicy.Invoice))
        {
            foreach (var (key, record) in BooksSnapshot.Records(data, collection))
            {
                var recordKey = BookCollections.RecordKey(collection.Name, key);
                if (!locked.Contains(recordKey) && collection.DateOf(record) is { } date && date <= copy.DividingDate.Date
                    && CreatedAt(record) >= copy.SentAt)
                    added.Add(recordKey);
            }
        }
        return added;
    }

    private static DateTime CreatedAt(JsonObject record) =>
        DateTime.TryParse(BookCollection.Text(record["createdAt"]), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var at)
            ? at
            : DateTime.MinValue;

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
