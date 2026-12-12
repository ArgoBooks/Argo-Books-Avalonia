using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>What the business owes on its loans and how much cash they moved. Interest is never counted here, only in its expense.</summary>
public static class LoanBalances
{
    /// <summary>What is owed on one loan on a date, in the loan's own currency, optionally leaving one entry out.</summary>
    public static decimal OwedOn(CompanyData data, string loanId, DateTime date, string? exceptEntryId = null) =>
        data.LoanEntries
            .Where(e => e.LoanId == loanId && e.Id != exceptEntryId && e.Date.Date <= date.Date)
            .Sum(e => e.OwedChange);

    /// <summary>The lowest balance at the end of any day from <paramref name="from"/> onwards, for the entries of one loan.</summary>
    public static decimal LowestOwedFrom(IEnumerable<LoanEntry> entries, DateTime from)
    {
        var list = entries.ToList();
        var running = list.Where(e => e.Date.Date <= from.Date).Sum(e => e.OwedChange);
        var lowest = running;
        foreach (var day in list.Where(e => e.Date.Date > from.Date).GroupBy(e => e.Date.Date).OrderBy(g => g.Key))
        {
            running += day.Sum(e => e.OwedChange);
            lowest = Math.Min(lowest, running);
        }
        return lowest;
    }

    /// <summary>Whether the balance of one loan's entries is at or above zero at the end of every day.</summary>
    public static bool NeverOwesLessThanZero(IEnumerable<LoanEntry> entries)
    {
        var running = 0m;
        foreach (var day in entries.GroupBy(e => e.Date.Date).OrderBy(g => g.Key))
        {
            running += day.Sum(e => e.OwedChange);
            if (running < 0m) return false;
        }
        return true;
    }

    /// <summary>Whether the loan has had a payment and nothing is owed any more.</summary>
    public static bool IsPaidOff(CompanyData data, Loan loan) =>
        data.LoanEntries.Any(e => e.LoanId == loan.Id && e.Kind == LoanEntryKind.Payment)
        && OwedOn(data, loan.Id, DateTime.MaxValue) <= 0m;

    /// <summary>What is owed on every loan on a date in <paramref name="displayCode"/>. Pending is true when a rate is missing, and that entry is left out.</summary>
    public static (decimal Owed, bool Pending) OwedAt(CompanyData data, DateTime date, string displayCode)
    {
        var owed = 0m;
        var pending = false;
        foreach (var (loan, entry) in EntriesWithLoans(data).Where(p => p.Entry.Date.Date <= date.Date))
        {
            if (DisplayCurrency.FromNative(entry.OwedChange, loan.Currency, displayCode, entry.Date.Date) is { } converted)
                owed += converted;
            else
                pending = true;
        }
        return (owed, pending);
    }

    /// <summary>Money borrowed and principal repaid between two dates, both positive. Opening balances and interest are left out.</summary>
    public static (decimal Borrowed, decimal PrincipalRepaid, bool Pending) CashBetween(CompanyData data, DateTime start, DateTime end, string displayCode)
    {
        decimal borrowed = 0m, repaid = 0m;
        var pending = false;
        foreach (var (loan, entry) in InRange(data, start, end).Where(p => p.Entry.Kind != LoanEntryKind.Opening))
        {
            var amount = entry.Kind == LoanEntryKind.Borrowed ? entry.Amount : entry.Principal;
            if (DisplayCurrency.FromNative(amount, loan.Currency, displayCode, entry.Date.Date) is not { } converted)
                pending = true;
            else if (entry.Kind == LoanEntryKind.Borrowed)
                borrowed += converted;
            else
                repaid += converted;
        }
        return (borrowed, repaid, pending);
    }

    /// <summary>What was paid in total and how much of it was interest between two dates.</summary>
    public static (decimal Paid, decimal Interest, bool Pending) PaymentsBetween(CompanyData data, DateTime start, DateTime end, string displayCode)
    {
        decimal paid = 0m, interest = 0m;
        var pending = false;
        foreach (var (loan, entry) in InRange(data, start, end).Where(p => p.Entry.Kind == LoanEntryKind.Payment))
        {
            if (DisplayCurrency.FromNative(entry.Amount, loan.Currency, displayCode, entry.Date.Date) is not { } convertedPaid
                || DisplayCurrency.FromNative(entry.Interest, loan.Currency, displayCode, entry.Date.Date) is not { } convertedInterest)
            {
                pending = true;
                continue;
            }
            paid += convertedPaid;
            interest += convertedInterest;
        }
        return (paid, interest, pending);
    }

    /// <summary>The interest to suggest on a payment: what is owed times the yearly rate for the days since the last entry, or null with no rate or no earlier entry.</summary>
    public static decimal? SuggestInterest(CompanyData data, Loan loan, DateTime paymentDate, string? exceptEntryId = null)
    {
        if (loan.AnnualRatePercent is not { } rate) return null;

        var earlier = data.LoanEntries
            .Where(e => e.LoanId == loan.Id && e.Id != exceptEntryId && e.Date.Date <= paymentDate.Date)
            .ToList();
        if (earlier.Count == 0) return null;

        var days = (paymentDate.Date - earlier.Max(e => e.Date.Date)).Days;
        var owed = OwedOn(data, loan.Id, paymentDate, exceptEntryId);
        if (days <= 0 || owed <= 0m) return 0m;

        return Math.Round(owed * rate / 100m * days / 365m, 2, MidpointRounding.AwayFromZero);
    }

    private static IEnumerable<(Loan Loan, LoanEntry Entry)> EntriesWithLoans(CompanyData data)
    {
        var loans = data.Loans.ToDictionary(l => l.Id);
        foreach (var entry in data.LoanEntries)
            if (loans.TryGetValue(entry.LoanId, out var loan))
                yield return (loan, entry);
    }

    private static IEnumerable<(Loan Loan, LoanEntry Entry)> InRange(CompanyData data, DateTime start, DateTime end) =>
        EntriesWithLoans(data).Where(p => p.Entry.Date.Date >= start.Date && p.Entry.Date.Date <= end.Date);
}
