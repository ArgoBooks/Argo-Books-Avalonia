using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services;

/// <summary>What a filed sales tax return locks, a record with tax parts once a return of a registration they are owed to is filed, and the fingerprint that finds a locked record changed anyway (docs/Calculations.md §17).</summary>
public static class FiledPeriodLock
{
    private static bool Covers(SalesTaxFiling filing, DateTime date) =>
        filing.PeriodStart.Date <= date.Date && date.Date <= filing.PeriodEnd.Date;

    /// <summary>A locked filing, which records' parts it locks, and whether it counted sales and purchases by when they were paid.</summary>
    private sealed record Locker(SalesTaxFiling Filing, Func<IReadOnlyList<RecordedTaxPart>, bool> Locks, bool CashBasis)
    {
        public bool Covers(DateTime date) => FiledPeriodLock.Covers(Filing, date);
    }

    private static Locker LockerOf(CompanyData data, SalesTaxFiling filing, SalesTaxRulesService? rules)
    {
        rules ??= SalesTaxRulesService.Shared;
        // A return with no parts and no owed figure reported every record's tax as one figure, whichever registrations it names.
        if (filing.Parts.Count == 0 && filing.Owed == null || SalesTaxPeriods.RegistrationsOf(data, filing) is not { } registrations)
            return new Locker(filing, _ => true, false);

        var owedTo = registrations.Select(r => SalesTaxReturns.OwedTo(data, r, rules)).ToList();
        return new Locker(filing, parts => parts.Count == 0 || parts.Any(part => owedTo.Any(owed => owed(part))),
            registrations.Any(r => SalesTaxReturns.UsesCashBasis(r, rules)));
    }

    private static IEnumerable<Locker> Lockers(CompanyData data, SalesTaxRulesService? rules) =>
        data.SalesTaxFilings.Where(f => !f.Unlocked && !f.PaidAhead).Select(f => LockerOf(data, f, rules));

    /// <summary>Whether the filing locks the sale or purchase: by its own date, or on cash basis by the day a bill was paid or a payment on the sale's invoice was made.</summary>
    private static bool Locks(Locker locker, Transaction txn, Func<string, IEnumerable<Payment>> paymentsOn)
    {
        if (!locker.Locks(txn.TaxParts))
            return false;
        if (locker.Covers(txn.Date))
            return true;
        if (!locker.CashBasis)
            return false;
        return txn switch
        {
            Expense e => e.CashDate is { } paid && locker.Covers(paid),
            Revenue { InvoiceId: { Length: > 0 } invoiceId } => paymentsOn(invoiceId).Any(p => !p.IsRefund && locker.Covers(p.Date)),
            _ => false
        };
    }

    /// <summary>Whether the filing locks the payment: a refund or credit note by its date, and an ordinary payment only when the filing counted sales by when they were paid.</summary>
    private static bool Locks(Locker locker, Payment payment, IReadOnlyList<RecordedTaxPart> saleParts) =>
        (payment.IsRefund || locker.CashBasis) && locker.Covers(payment.Date) && locker.Locks(saleParts);

    /// <summary>Whether the filing locks the loss: one whose taken-back claim it counted, on the day the return counts it.</summary>
    private static bool Locks(Locker locker, LostDamaged loss, Func<string?, Expense?> purchaseOf) =>
        loss.ReversedTax is { Count: > 0 } parts && locker.Locks(parts) && purchaseOf(loss.InventoryItemId) is { } purchase
        && SalesTaxReturns.LossCountsOn(loss, purchase, locker.CashBasis ? e => e.CashDate : e => e.Date) is { } day && locker.Covers(day);

    private static Func<string?, Expense?> PurchaseOf(CompanyData data)
    {
        var byId = data.Expenses.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        return id => id == null ? null : byId.GetValueOrDefault(id);
    }

    private static Func<string, IEnumerable<Payment>> PaymentsOn(CompanyData data)
    {
        var byInvoice = data.Payments.Where(p => !string.IsNullOrEmpty(p.InvoiceId)).ToLookup(p => p.InvoiceId);
        return invoiceId => byInvoice[invoiceId];
    }

    private static SalesTaxFiling? Latest(IEnumerable<Locker> lockers) =>
        lockers.OrderByDescending(l => l.Filing.PeriodEnd).Select(l => l.Filing).FirstOrDefault();

    /// <summary>The locked filing of any registration covering <paramref name="date"/> with the latest period end, or null; for callers with no record at hand.</summary>
    public static SalesTaxFiling? LockingFiling(CompanyData data, DateTime date) =>
        Latest(Lockers(data, null).Where(l => l.Covers(date)));

    /// <summary>The locked filing that locks the sale or purchase with the latest period end, or null.</summary>
    public static SalesTaxFiling? LockingFiling(CompanyData data, Transaction txn, SalesTaxRulesService? rules = null)
    {
        var paymentsOn = PaymentsOn(data);
        return Latest(Lockers(data, rules).Where(l => Locks(l, txn, paymentsOn)));
    }

    /// <summary>The locked filing that locks the payment, refund or credit note with the latest period end, or null; it carries the parts of the sale it is for.</summary>
    public static SalesTaxFiling? LockingFiling(CompanyData data, Payment payment, SalesTaxRulesService? rules = null)
    {
        var parts = SalesTaxReturns.SaleOf(data, payment, ProfitCalculator.BuildInvoiceLookup(data.Invoices)).Parts;
        return Latest(Lockers(data, rules).Where(l => Locks(l, payment, parts)));
    }

    /// <summary>The locked filing that counted the claim the loss takes back with the latest period end, or null.</summary>
    public static SalesTaxFiling? LossLockingFiling(CompanyData data, LostDamaged loss, SalesTaxRulesService? rules = null)
    {
        if (loss.ReversedTax is not { Count: > 0 })
            return null;
        var purchaseOf = PurchaseOf(data);
        return Latest(Lockers(data, rules).Where(l => Locks(l, loss, purchaseOf)));
    }

    /// <summary>The locked filing that counted the claim any loss of the purchase takes back with the latest period end, or null.</summary>
    public static SalesTaxFiling? PurchaseLossesLockingFiling(CompanyData data, string purchaseId) =>
        Latest(data.LostDamagedFor(purchaseId, isExpense: true).Select(l => LossLockingFiling(data, l)));

    /// <summary>The last day of the run of locked filings that starts with <paramref name="filing"/> and carries on from one to the next with no gap.</summary>
    public static DateTime LockedRunEnd(CompanyData data, SalesTaxFiling filing)
    {
        var end = filing.PeriodEnd.Date;
        var extended = true;
        while (extended)
        {
            extended = false;
            foreach (var next in data.SalesTaxFilings.Where(f => !f.Unlocked && !f.PaidAhead && f.PeriodStart.Date <= end.AddDays(1) && f.PeriodEnd.Date > end))
            {
                end = next.PeriodEnd.Date;
                extended = true;
            }
        }
        return end;
    }

    public static bool IsLocked(CompanyData data, DateTime date) => LockingFiling(data, date) != null;

    public static bool IsLocked(CompanyData data, Transaction txn) => LockingFiling(data, txn) != null;

    public static bool IsLocked(CompanyData data, Payment payment) => LockingFiling(data, payment) != null;

    /// <summary>Whether a filed return locks the sale the invoice made.</summary>
    public static bool IsInvoiceLocked(CompanyData data, Invoice invoice, SalesTaxRulesService? rules = null) => InvoiceLockingFiling(data, invoice, rules) != null;

    /// <summary>The locked filing locking the invoice's sale with the latest period end, or null; on cash basis a payment on the invoice in a filed period locks it.</summary>
    public static SalesTaxFiling? InvoiceLockingFiling(CompanyData data, Invoice invoice, SalesTaxRulesService? rules = null) =>
        Latest(data.Revenues.Where(r => r.InvoiceId == invoice.Id).Select(r => LockingFiling(data, r, rules)));

    /// <summary>The locked filing keeping an invoice from being deleted: its sale, or any refund, credit note or write-off deleting it would take away.</summary>
    public static SalesTaxFiling? InvoiceDeleteLockingFiling(CompanyData data, Invoice invoice) =>
        Latest(data.Payments.Where(p => p.IsRefund && p.InvoiceId == invoice.Id).Select(p => LockingFiling(data, p))
            .Append(InvoiceLockingFiling(data, invoice)));

    /// <summary>Whether a filed return locks the return's refund, credit note or supplier credit.</summary>
    public static bool IsReturnLocked(CompanyData data, Return ret) => ReturnLockingFiling(data, ret) != null;

    /// <summary>The locked filing locking the return's refund, credit note or supplier credit with the latest period end, or null.</summary>
    public static SalesTaxFiling? ReturnLockingFiling(CompanyData data, Return ret)
    {
        var refund = ReturnRefunds.Find(data, ret);
        return Latest(
        [
            refund?.Payment is { } payment ? LockingFiling(data, payment) : null,
            refund?.CreditNote is { } creditNote ? LockingFiling(data, creditNote) : null,
            refund?.Expense is { } credit ? LockingFiling(data, credit) : null
        ]);
    }

    /// <summary>The locked filing locking the entry's interest expense, or null when it has none or no filed return locks it.</summary>
    public static SalesTaxFiling? LoanEntryLockingFiling(CompanyData data, LoanEntry entry) =>
        data.Expenses.FirstOrDefault(e => e.Id == entry.InterestExpenseId) is { } expense ? LockingFiling(data, expense) : null;

    /// <summary>The locked filing covering any of the loan's interest expenses with the latest period end, or null.</summary>
    public static SalesTaxFiling? LoanLockingFiling(CompanyData data, Loan loan) =>
        Latest(data.LoanEntries.Where(e => e.LoanId == loan.Id).Select(e => LoanEntryLockingFiling(data, e)));

    /// <summary>The locked filing covering a refund, credit note or supplier credit of any return of the transaction, or null.</summary>
    public static SalesTaxFiling? TransactionReturnsLockingFiling(CompanyData data, string transactionId) =>
        Latest(data.Returns.Where(r => r.OriginalTransactionId == transactionId).Select(r => ReturnLockingFiling(data, r)));

    private static SalesTaxFiling? Latest(IEnumerable<SalesTaxFiling?> filings) =>
        filings.OfType<SalesTaxFiling>().OrderByDescending(f => f.PeriodEnd).FirstOrDefault();

    /// <summary>A hash of what each locked filing reports for the records it locks, their tax parts included, keyed by the filing's id.</summary>
    public static Dictionary<string, string> Fingerprints(CompanyData data, SalesTaxRulesService? rules = null)
    {
        var locked = Lockers(data, rules).ToList();
        var result = new Dictionary<string, string>();
        if (locked.Count == 0)
            return result;

        var lines = locked.ToDictionary(l => l.Filing.Id, _ => new List<string>());
        var paymentsOn = PaymentsOn(data);
        var saleParts = SalePartsLookup(data);
        var purchaseOf = PurchaseOf(data);

        foreach (var locker in locked)
        {
            var into = lines[locker.Filing.Id];
            foreach (var r in data.Revenues.Where(r => Locks(locker, r, paymentsOn)))
                into.Add(Line("R", r.Id, r.Date, r.OriginalCurrency, r.Total, r.TaxAmount, PartsText(r.TaxParts)));
            foreach (var e in data.Expenses.Where(e => Locks(locker, e, paymentsOn)))
                into.Add(Line("E", e.Id, e.Date, e.OriginalCurrency, e.Total, e.TaxAmount, locker.CashBasis ? e.PaidDate : null, PartsText(e.TaxParts)));
            foreach (var p in data.Payments.Where(p => Locks(locker, p, saleParts(p))))
                into.Add(Line("P", p.Id, p.Date, p.OriginalCurrency, p.Amount, p.RefundTaxAmount, p.ProcessingFee, p.IsRefund, p.IsCreditNote, p.IsBadDebt, p.InvoiceId));
            foreach (var l in data.LostDamaged.Where(l => Locks(locker, l, purchaseOf)))
                into.Add(Line("L", l.Id, l.DateDiscovered, purchaseOf(l.InventoryItemId)!.OriginalCurrency, l.InventoryItemId, l.LineIndex, PartsText(l.ReversedTax!)));
            if (!locker.CashBasis)
                continue;
            // On cash basis a payment counts a share of its invoice's tax, so the invoices those payments pay are part of the return too.
            foreach (var i in data.Invoices.Where(i => paymentsOn(i.Id).Any(p => Locks(locker, p, saleParts(p)))))
                into.Add(Line("I", i.Id, i.IssueDate, i.OriginalCurrency, i.Total, i.TaxAmount, i.SecurityDeposit, PartsText(i.TaxParts)));
        }

        foreach (var locker in locked)
        {
            var text = string.Join('\n', lines[locker.Filing.Id].Order(StringComparer.Ordinal));
            result[locker.Filing.Id] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        }
        return result;
    }

    /// <summary>The tax parts of the sale each payment is for, found as SalesTaxReturns.SaleOf finds them, with its lookups built once.</summary>
    private static Func<Payment, IReadOnlyList<RecordedTaxPart>> SalePartsLookup(CompanyData data)
    {
        var invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        var byInvoice = data.Revenues.Where(r => !string.IsNullOrEmpty(r.InvoiceId)).GroupBy(r => r.InvoiceId!).ToDictionary(g => g.Key, g => g.First());
        var byId = data.Revenues.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        // A refund made by returning a sale with no invoice names neither, so the return that recorded it says which sale it gives back.
        var returnedSale = new Dictionary<string, string>();
        foreach (var returned in data.Returns)
        {
            if (string.IsNullOrEmpty(returned.OriginalTransactionId))
                continue;
            if (!string.IsNullOrEmpty(returned.RefundRecordId))
                returnedSale.TryAdd(returned.RefundRecordId, returned.OriginalTransactionId);
            if (!string.IsNullOrEmpty(returned.CreditNoteId))
                returnedSale.TryAdd(returned.CreditNoteId, returned.OriginalTransactionId);
        }
        return p =>
        {
            if (!string.IsNullOrEmpty(p.InvoiceId))
                return invoices.GetValueOrDefault(p.InvoiceId) is { TaxParts.Count: > 0 } invoice
                    ? invoice.TaxParts
                    : byInvoice.GetValueOrDefault(p.InvoiceId)?.TaxParts ?? [];
            if (!string.IsNullOrEmpty(p.RevenueId))
                return byId.GetValueOrDefault(p.RevenueId)?.TaxParts ?? [];
            return returnedSale.TryGetValue(p.Id, out var saleId) ? byId.GetValueOrDefault(saleId)?.TaxParts ?? [] : [];
        };
    }

    private static string PartsText(IEnumerable<RecordedTaxPart> parts) =>
        string.Join(';', parts.Select(p => string.Join(':', p.AgencyId, p.PartId,
            p.Amount.ToString("G29", CultureInfo.InvariantCulture), p.Taxable.ToString("G29", CultureInfo.InvariantCulture),
            p.ClaimableShare.ToString("G29", CultureInfo.InvariantCulture), p.ReverseCharge)));

    private static string Line(string kind, string id, DateTime date, string currency, params object?[] values) =>
        string.Join('|', new object?[] { kind, id, date.Date.ToString("yyyy-MM-dd"), currency }.Concat(values)
            .Select(v => v is decimal d ? d.ToString("G29", CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture)));
}
