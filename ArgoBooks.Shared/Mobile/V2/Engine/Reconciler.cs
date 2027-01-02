using ArgoBooks.Shared.Mobile.V2.Storage;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Shared.Mobile.V2.Engine;

// Matches the phone's items against a copy of the books: the computer's results first, then the phone ids on its rows.
internal static class Reconciler
{
    // Moves each item the books have news of, in place, and returns the ones that changed.
    public static List<OpRecord> Apply(IEnumerable<OpRecord> records, PhoneSnapshot books, DateTime now)
    {
        var results = new Dictionary<string, PhoneOpResult>(StringComparer.Ordinal);
        foreach (var result in books.AppliedOps)
        {
            // The list is newest last, so a later result for the same op replaces an earlier one.
            if (!string.IsNullOrEmpty(result.OpId))
                results[result.OpId] = result;
        }

        var onRows = PhoneUidsOf(books);
        var changed = new List<OpRecord>();
        foreach (var record in records)
        {
            if (record.Unreadable || record.State is PendingState.Draft or PendingState.Booked or PendingState.Sending)
                continue;

            results.TryGetValue(record.Id, out var result);
            if (onRows.Contains(record.Id) || result?.Status == PhoneOpStatus.Booked)
            {
                MarkBooked(record, result?.Status == PhoneOpStatus.Booked ? result : null, now);
                changed.Add(record);
                continue;
            }

            if (result is not { Status: PhoneOpStatus.Rejected or PhoneOpStatus.Held })
                continue;

            // A result from before the user sent it again answers the old version, which the computer has already set aside.
            if (record.SupersededResultAt is { } superseded && result.At <= superseded)
                continue;

            var state = result.Status == PhoneOpStatus.Rejected ? PendingState.Rejected : PendingState.Held;
            if (record.State == state && SameResult(record.Result, result))
                continue;

            record.State = state;
            record.Result = Copy(result);
            record.Code = result.Code;
            record.Error = string.IsNullOrWhiteSpace(result.Message)
                ? state == PendingState.Rejected ? EngineText.DefaultRejected : EngineText.DefaultHeld
                : result.Message;
            record.StillWaiting = false;
            record.WaitUntil = null;
            record.UpdatedAt = now;
            changed.Add(record);
        }

        return changed;
    }

    public static void MarkBooked(OpRecord record, PhoneOpResult? result, DateTime now)
    {
        record.State = PendingState.Booked;
        record.BookedAt = now;
        record.Result = result == null ? null : Copy(result);
        record.Code = null;
        record.Error = null;
        record.StillWaiting = false;
        record.WaitUntil = null;
        record.UpdatedAt = now;
    }

    public static HashSet<string> PhoneUidsOf(PhoneSnapshot books)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in books.Lists.Transactions)
            Add(ids, row.PhoneUid);
        foreach (var invoice in books.Lists.Invoices)
        {
            Add(ids, invoice.PhoneUid);
            foreach (var payment in invoice.Payments)
                Add(ids, payment.PhoneUid);
        }
        foreach (var trip in books.Lists.Trips)
            Add(ids, trip.PhoneUid);
        return ids;
    }

    public static PhoneOpResult Copy(PhoneOpResult result) => new()
    {
        OpId = result.OpId,
        Status = result.Status,
        Code = result.Code,
        Message = result.Message,
        RecordKind = result.RecordKind,
        RecordId = result.RecordId,
        RecordLabel = result.RecordLabel,
        At = result.At
    };

    private static bool SameResult(PhoneOpResult? a, PhoneOpResult b) =>
        a != null && a.Status == b.Status && a.At == b.At && a.Code == b.Code;

    private static void Add(HashSet<string> ids, string? id)
    {
        if (!string.IsNullOrEmpty(id))
            ids.Add(id);
    }
}
