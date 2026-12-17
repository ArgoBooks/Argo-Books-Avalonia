using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Which dates a filed sales tax return locks. A date is locked while any filing that covers it has not been
/// unlocked; the sales, purchases and refunds dated in it are then not to be changed. The fingerprint is
/// what the return reports of those records, so a change made anyway (a sync, an import) can be found and put back.
/// </summary>
public static class FiledPeriodLock
{
    private static bool Covers(SalesTaxFiling filing, DateTime date) =>
        filing.PeriodStart.Date <= date.Date && date.Date <= filing.PeriodEnd.Date;

    /// <summary>The locked filing covering <paramref name="date"/> with the latest period end, or null.</summary>
    public static SalesTaxFiling? LockingFiling(CompanyData data, DateTime date) =>
        data.SalesTaxFilings
            .Where(f => !f.Unlocked && Covers(f, date))
            .OrderByDescending(f => f.PeriodEnd)
            .FirstOrDefault();

    /// <summary>The last day of the run of locked filings that starts with <paramref name="filing"/> and carries on from one to the next with no gap.</summary>
    public static DateTime LockedRunEnd(CompanyData data, SalesTaxFiling filing)
    {
        var end = filing.PeriodEnd.Date;
        var extended = true;
        while (extended)
        {
            extended = false;
            foreach (var next in data.SalesTaxFilings.Where(f => !f.Unlocked && f.PeriodStart.Date <= end.AddDays(1) && f.PeriodEnd.Date > end))
            {
                end = next.PeriodEnd.Date;
                extended = true;
            }
        }
        return end;
    }

    public static bool IsLocked(CompanyData data, DateTime date) => LockingFiling(data, date) != null;

    /// <summary>Whether the sale the invoice made is dated in a locked period.</summary>
    public static bool IsInvoiceLocked(CompanyData data, Invoice invoice) => InvoiceLockingFiling(data, invoice) != null;

    /// <summary>The locked filing covering the invoice's sale with the latest period end, or null.</summary>
    public static SalesTaxFiling? InvoiceLockingFiling(CompanyData data, Invoice invoice) =>
        Latest(data.Revenues.Where(r => r.InvoiceId == invoice.Id).Select(r => LockingFiling(data, r.Date)));

    /// <summary>The locked filing keeping an invoice from being deleted: its sale, or any refund, credit note or write-off deleting it would take away.</summary>
    public static SalesTaxFiling? InvoiceDeleteLockingFiling(CompanyData data, Invoice invoice) =>
        Latest(data.Payments.Where(p => p.IsRefund && p.InvoiceId == invoice.Id).Select(p => LockingFiling(data, p.Date))
            .Append(InvoiceLockingFiling(data, invoice)));

    /// <summary>Whether the return's refund, credit note or supplier credit is dated in a locked period.</summary>
    public static bool IsReturnLocked(CompanyData data, Return ret) => ReturnLockingFiling(data, ret) != null;

    /// <summary>The locked filing covering the return's refund, credit note or supplier credit with the latest period end, or null.</summary>
    public static SalesTaxFiling? ReturnLockingFiling(CompanyData data, Return ret)
    {
        var refund = ReturnRefunds.Find(data, ret);
        return Latest(
        [
            refund?.Payment is { } payment ? LockingFiling(data, payment.Date) : null,
            refund?.CreditNote is { } creditNote ? LockingFiling(data, creditNote.Date) : null,
            refund?.Expense is { } credit ? LockingFiling(data, credit.Date) : null
        ]);
    }

    /// <summary>The locked filing covering the entry's interest expense, or null when it has none or it is in an open period.</summary>
    public static SalesTaxFiling? LoanEntryLockingFiling(CompanyData data, LoanEntry entry) =>
        data.Expenses.FirstOrDefault(e => e.Id == entry.InterestExpenseId) is { } expense ? LockingFiling(data, expense.Date) : null;

    /// <summary>The locked filing covering any of the loan's interest expenses with the latest period end, or null.</summary>
    public static SalesTaxFiling? LoanLockingFiling(CompanyData data, Loan loan) =>
        Latest(data.LoanEntries.Where(e => e.LoanId == loan.Id).Select(e => LoanEntryLockingFiling(data, e)));

    /// <summary>The locked filing covering a refund, credit note or supplier credit of any return of the transaction, or null.</summary>
    public static SalesTaxFiling? TransactionReturnsLockingFiling(CompanyData data, string transactionId) =>
        Latest(data.Returns.Where(r => r.OriginalTransactionId == transactionId).Select(r => ReturnLockingFiling(data, r)));

    private static SalesTaxFiling? Latest(IEnumerable<SalesTaxFiling?> filings) =>
        filings.OfType<SalesTaxFiling>().OrderByDescending(f => f.PeriodEnd).FirstOrDefault();

    /// <summary>A hash of what the return reports for the locked records dated in each locked filing's period, keyed by the filing's id.</summary>
    public static Dictionary<string, string> Fingerprints(CompanyData data)
    {
        var locked = data.SalesTaxFilings.Where(f => !f.Unlocked).ToList();
        var result = new Dictionary<string, string>();
        if (locked.Count == 0)
            return result;

        var lines = locked.ToDictionary(f => f.Id, _ => new List<string>());

        void Add(DateTime date, string line)
        {
            foreach (var filing in locked)
                if (Covers(filing, date))
                    lines[filing.Id].Add(line);
        }

        foreach (var r in data.Revenues)
            Add(r.Date, Line("R", r.Id, r.Date, r.OriginalCurrency, r.Total, r.TaxAmount));
        foreach (var e in data.Expenses)
            Add(e.Date, Line("E", e.Id, e.Date, e.OriginalCurrency, e.Total, e.TaxAmount));
        foreach (var p in data.Payments.Where(p => p.IsRefund))
            Add(p.Date, Line("P", p.Id, p.Date, p.OriginalCurrency, p.Amount, p.RefundTaxAmount, p.IsCreditNote, p.IsBadDebt, p.InvoiceId));

        foreach (var filing in locked)
        {
            var text = string.Join('\n', lines[filing.Id].Order(StringComparer.Ordinal));
            result[filing.Id] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        }
        return result;
    }

    private static string Line(string kind, string id, DateTime date, string currency, params object?[] values) =>
        string.Join('|', new object?[] { kind, id, date.Date.ToString("yyyy-MM-dd"), currency }.Concat(values)
            .Select(v => v is decimal d ? d.ToString("G29", CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture)));
}
