using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Capture.Logic;

/// <summary>What is being added, for comparing with the books and with what waits on the phone.</summary>
public sealed record CaptureCandidate(bool Expense, decimal Total, DateOnly Date, string? CounterpartyId, string? CounterpartyName, string? Currency, string? ReceiptNumber);

/// <summary>An item already in the books or on its way there that looks like the same purchase or sale.</summary>
public sealed record DuplicateHit(string Label, decimal Amount, string Currency, DateOnly Date, string? TransactionId, string? PendingId);

public static class DuplicateFinder
{
    public const int DayWindow = 3;

    /// <summary>A booked or waiting item with the same total and currency, from the same counterparty or with the same receipt number, dated within 3 days.</summary>
    public static DuplicateHit? Find(PhoneSnapshot? books, IReadOnlyList<PendingItem> pending, CaptureCandidate candidate, string? ownId)
    {
        if (books is null || candidate.Total <= 0)
            return null;
        var companyCurrency = books.Company.Currency.Code;
        var currency = candidate.Currency ?? companyCurrency;
        var kind = candidate.Expense ? SnapTransactionKind.Expense : SnapTransactionKind.Revenue;

        foreach (var item in pending)
        {
            if (item.Id == ownId || item.State == PendingState.Draft || item.Op is not { } op)
                continue;
            if (op.Kind != (candidate.Expense ? PhoneOpKinds.ExpenseAdd : PhoneOpKinds.RevenueAdd))
                continue;
            TransactionAddData? data;
            try
            {
                data = op.DataAs<TransactionAddData>();
            }
            catch (System.Text.Json.JsonException)
            {
                continue;
            }
            if (data is null || !SameMoney(data.Total, data.Currency ?? companyCurrency, candidate.Total, currency) || !Within(data.Date, candidate.Date, DayWindow))
                continue;
            var sameNumber = candidate.ReceiptNumber is { Length: > 0 } number && string.Equals(number, data.ReceiptNumber, StringComparison.OrdinalIgnoreCase);
            if (sameNumber || SameCounterparty(candidate, data.CounterpartyId, data.CounterpartyName))
                return new DuplicateHit(data.CounterpartyName ?? item.Title, data.Total, data.Currency ?? companyCurrency, data.Date, null, item.Id);
        }

        foreach (var t in books.Lists.Transactions)
        {
            if (t.Kind != kind || t.Total <= 0 || !Within(t.Date, candidate.Date, DayWindow))
                continue;
            var sameMoney = SameMoney(t.Total, t.Currency, candidate.Total, currency)
                            || (!string.Equals(currency, companyCurrency, StringComparison.OrdinalIgnoreCase) && t.OriginalTotal == candidate.Total);
            if (sameMoney && SameCounterparty(candidate, t.CounterpartyId, t.CounterpartyName))
                return new DuplicateHit(t.CounterpartyName ?? t.Description, t.Total, t.Currency, t.Date, t.Id, null);
        }
        return null;
    }

    /// <summary>An expense with no receipt yet that this receipt likely belongs to: the same total (within 5% in another currency), dated 3 days before to 10 days after the receipt.</summary>
    public static SnapTransaction? FindAttachTarget(PhoneSnapshot? books, IReadOnlyList<PendingItem> pending, CaptureCandidate candidate)
    {
        if (books is null || !candidate.Expense || candidate.Total <= 0)
            return null;
        var companyCurrency = books.Company.Currency.Code;
        var currency = candidate.Currency ?? companyCurrency;
        var foreign = !string.Equals(currency, companyCurrency, StringComparison.OrdinalIgnoreCase);
        var claimed = pending
            .Where(p => p.Op?.Kind == PhoneOpKinds.ReceiptAttach && p.State != PendingState.Draft)
            .Select(p => TryAttachTarget(p.Op!))
            .Where(id => id is not null)
            .ToHashSet(StringComparer.Ordinal);

        return books.Lists.Transactions
            .Where(t => t.Kind == SnapTransactionKind.Expense && !t.HasReceipt && t.Total > 0 && !claimed.Contains(t.Id))
            .Where(t => t.Date >= candidate.Date.AddDays(-3) && t.Date <= candidate.Date.AddDays(10))
            .Where(t => foreign
                ? Math.Abs(t.Total - candidate.Total) <= candidate.Total * 0.05m || t.OriginalTotal == candidate.Total
                : t.Total == candidate.Total)
            .OrderBy(t => Math.Abs(t.Date.DayNumber - candidate.Date.DayNumber))
            .ThenByDescending(t => SameCounterparty(candidate, t.CounterpartyId, t.CounterpartyName))
            .FirstOrDefault();
    }

    private static string? TryAttachTarget(PhoneOp op)
    {
        try
        {
            return op.DataAs<ReceiptAttachData>()?.TransactionId;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static bool SameCounterparty(CaptureCandidate candidate, string? id, string? name) =>
        (candidate.CounterpartyId is { Length: > 0 } wanted && string.Equals(wanted, id, StringComparison.Ordinal))
        || CounterpartyMatcher.SameName(candidate.CounterpartyName, name);

    private static bool SameMoney(decimal a, string currencyA, decimal b, string currencyB) =>
        a == b && string.Equals(currencyA, currencyB, StringComparison.OrdinalIgnoreCase);

    private static bool Within(DateOnly a, DateOnly b, int days) => Math.Abs(a.DayNumber - b.DayNumber) <= days;
}
