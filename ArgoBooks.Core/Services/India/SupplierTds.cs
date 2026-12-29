using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>A bill from a supplier as the TDS rules see it: its date, when it was entered, its amount before GST and its total, in rupees.</summary>
public sealed record TdsBill(string? Id, DateTime Date, DateTime EnteredAt, decimal Base, decimal Total, SupplierTdsDeduction? Deduction = null);

/// <summary>Where a bill stands with TDS for a supplier the business deducts TDS from.</summary>
public enum SupplierTdsState
{
    /// <summary>The bill and the supplier's total are both within their limits, so no TDS is taken yet.</summary>
    UnderLimits,

    TakesTds,

    /// <summary>Goods are bought from the supplier, but last year's turnover wasn't over ₹10 crore, so the business isn't a buyer that deducts.</summary>
    NotAGoodsBuyer
}

/// <summary>The TDS on one bill and why: the rate, the limits it was checked against, and what is taken on it and on earlier bills.</summary>
public sealed record SupplierTdsWorking
{
    public required TdsPayment Payment { get; init; }

    public required SupplierTdsState State { get; init; }

    public required string SectionCode { get; init; }

    /// <summary>The supplier's PAN, or null when they haven't given a valid one.</summary>
    public string? Pan { get; init; }

    public bool NoPan => Pan == null;

    /// <summary>The rate in percent that applies to a bill on this date.</summary>
    public required decimal Rate { get; init; }

    /// <summary>The lower-rate certificate the rate comes from, or null.</summary>
    public string? Certificate { get; init; }

    /// <summary>This bill before GST.</summary>
    public required decimal Base { get; init; }

    /// <summary>This bill with GST.</summary>
    public required decimal Total { get; init; }

    /// <summary>The most one bill can be before it takes TDS on its own, or null when only the total counts.</summary>
    public decimal? BillLimit { get; init; }

    public required decimal PeriodLimit { get; init; }

    /// <summary>True for rent, whose limit is counted each month rather than each financial year.</summary>
    public bool IsMonthly { get; init; }

    /// <summary>What the supplier has billed in the year, or the month for rent, including this bill.</summary>
    public required decimal PeriodTotal { get; init; }

    public bool OverBillLimit => BillLimit is { } limit && Base > limit;

    public bool OverPeriodLimit => PeriodTotal > PeriodLimit;

    public IReadOnlyList<SupplierTdsRow> Rows { get; init; } = [];

    public decimal OnThisBill => Rows.Where(r => r.EarlierBillId == null).Sum(r => r.Tds);

    /// <summary>The part of this bill TDS was taken on: all of it, or only the part over ₹50 lakh for goods.</summary>
    public decimal TaxedOnThisBill => Rows.Where(r => r.EarlierBillId == null).Sum(r => r.Base);

    public IReadOnlyList<SupplierTdsRow> EarlierBills => Rows.Where(r => r.EarlierBillId != null).ToList();

    public decimal OnEarlierBills => Rows.Where(r => r.EarlierBillId != null).Sum(r => r.Tds);

    public decimal ToTake => Rows.Sum(r => r.Tds);

    /// <summary>What the supplier is paid: the bill's total less the TDS, which goes to the government instead.</summary>
    public decimal PayTheSupplier => Total - ToTake;

    /// <summary>The day the TDS taken on this bill must reach the government.</summary>
    public required DateTime DepositDue { get; init; }

    /// <summary>True when a payer under the turnover line takes it under item 6(ii), paid with Form 141 and needing no TAN.</summary>
    public bool Form141 { get; init; }

    /// <summary>The TDS later bills already took on this one when they passed the limit.</summary>
    public decimal TakenOnLaterBills { get; init; }

    /// <summary>The date of the later bill that took this one's TDS, or null when none did.</summary>
    public DateTime? LaterBillDate { get; init; }

    /// <summary>What the bill keeps, or null when the business doesn't deduct from it.</summary>
    public SupplierTdsDeduction? ToDeduction() => State == SupplierTdsState.NotAGoodsBuyer
        ? null
        : new SupplierTdsDeduction { Payment = Payment, SectionCode = SectionCode, Base = Base, NoPan = NoPan, Form141 = Form141, Rows = Rows.Select(r => r with { }).ToList() };
}

/// <summary>Works out a supplier bill's TDS when it is entered, with the earlier bills of the year, or month for rent, that a passed limit now makes taxable.</summary>
public static class SupplierTds
{
    public const string Rupees = "INR";

    /// <summary>The TDS on a saved or about-to-be-saved expense, or null when its supplier isn't one the company deducts TDS from.</summary>
    public static SupplierTdsWorking? ForExpense(CompanyData data, Expense expense) =>
        Work(data, expense.SupplierId, BillOf(expense, expense.Total), expense.OriginalCurrency);

    /// <summary>What an expense keeps of its TDS, worked out from its own supplier, date and amounts.</summary>
    public static SupplierTdsDeduction? DeductionFor(CompanyData data, Expense expense) => ForExpense(data, expense)?.ToDeduction();

    /// <summary>The TDS on a bill to the supplier in rupees, or null when there is none to work out: not an Indian company, another currency, or a supplier it doesn't deduct from.</summary>
    public static SupplierTdsWorking? Work(CompanyData data, string? supplierId, TdsBill bill, string currency = Rupees)
    {
        if (!IndiaCompany.Is(data) || string.IsNullOrEmpty(supplierId) || !string.Equals(currency, Rupees, StringComparison.OrdinalIgnoreCase))
            return null;
        var supplier = data.GetSupplier(supplierId);
        if (supplier?.India == null)
            return null;

        var others = data.Expenses
            .Where(e => e.SupplierId == supplierId && (bill.Id == null || e.Id != bill.Id))
            .Select(e => BillOf(e, InRupees(e, e.Total)));
        return Work(data.Settings.Company, supplier.India, bill, others);
    }

    /// <summary>The TDS on <paramref name="bill"/>, given the supplier's other bills in any order and year, or null when the company doesn't deduct from this supplier.</summary>
    public static SupplierTdsWorking? Work(CompanyInfo company, SupplierIndia? supplier, TdsBill bill, IEnumerable<TdsBill> others)
    {
        if (supplier is not { DeductTds: true, TdsPayment: { } payment } || bill.Base <= 0)
            return null;
        var form141 = false;
        if (payment != TdsPayment.BuyingGoods && !IndiaTds.MustDeduct(company))
        {
            if (!IndiaTds.IsSmallPayerPayment(payment))
                return null;
            form141 = true;
        }

        var all = others.Where(o => bill.Id == null || o.Id != bill.Id).ToList();
        var monthly = IndiaTds.IsMonthly(payment);
        var start = monthly ? new DateTime(bill.Date.Year, bill.Date.Month, 1) : new DateTime(DocumentNumbering.FinancialYearOf(bill.Date), 4, 1);
        var end = monthly ? start.AddMonths(1) : start.AddYears(1);
        var before = all
            .Where(o => o.Date.Date >= start && o.Date.Date < end && IsBefore(o, bill))
            .OrderBy(o => o.Date.Date).ThenBy(o => o.EnteredAt)
            .ToList();

        // TDS a later bill already took on this one when it caught it up is never taken again, even after this bill is edited.
        var takenLater = bill.Id == null
            ? []
            : all.SelectMany(o => (o.Deduction?.Rows ?? []).Where(r => r.EarlierBillId == bill.Id).Select(r => (Bill: o, Row: r))).ToList();
        var coveredLater = takenLater.Sum(t => t.Row.Base);

        var pan = IndianIds.IsPan(supplier.Pan) ? IndianIds.Clean(supplier.Pan) : null;
        var rates = new Rates(payment, pan, supplier.LowerRate, all, form141);
        var (rate, certificate) = rates.On(bill.Date);
        var periodTotal = before.Sum(o => o.Base) + bill.Base;
        var billLimit = IndiaTds.BillLimit(payment, form141);
        var periodLimit = IndiaTds.PeriodLimit(payment, form141);
        var rows = new List<SupplierTdsRow>();
        var state = SupplierTdsState.UnderLimits;

        if (payment == TdsPayment.BuyingGoods && !IndiaTds.IsGoodsBuyer(company))
        {
            state = SupplierTdsState.NotAGoodsBuyer;
        }
        else if (payment == TdsPayment.BuyingGoods)
        {
            // Goods take TDS only on what the year's purchases pass ₹50 lakh by, so earlier bills are never caught up.
            var over = Math.Min(bill.Base, periodTotal - IndiaTds.GoodsYearLimit);
            if (over > 0)
                rows.AddRange(rates.Take(null, over, bill.Date));
        }
        else if (coveredLater > 0 || (billLimit is { } limit && bill.Base > limit) || periodTotal > periodLimit)
        {
            if (periodTotal > periodLimit)
            {
                var caughtUp = all.SelectMany(o => o.Deduction?.Rows ?? []).Select(r => r.EarlierBillId).OfType<string>().ToHashSet(StringComparer.Ordinal);
                foreach (var earlier in before.Where(o => o.Id != null && o.Base > 0 && o.Deduction?.TookTds != true && !caughtUp.Contains(o.Id)))
                    rows.AddRange(rates.Take(earlier, earlier.Base, earlier.Date));
            }
            if (bill.Base > coveredLater)
                rows.AddRange(rates.Take(null, bill.Base - coveredLater, bill.Date));
        }

        if (rows.Count > 0 || coveredLater > 0)
            state = SupplierTdsState.TakesTds;
        return new SupplierTdsWorking
        {
            Payment = payment,
            State = state,
            SectionCode = form141 ? "" : IndiaTds.SectionCode(payment, pan),
            Pan = pan,
            Rate = rate,
            Certificate = certificate,
            Base = bill.Base,
            Total = bill.Total,
            BillLimit = billLimit,
            PeriodLimit = periodLimit,
            IsMonthly = monthly,
            PeriodTotal = periodTotal,
            Rows = rows,
            DepositDue = IndiaTds.DepositDue(bill.Date, form141),
            Form141 = form141,
            TakenOnLaterBills = takenLater.Sum(t => t.Row.Tds),
            LaterBillDate = takenLater.Select(t => (DateTime?)t.Bill.Date.Date).Min()
        };
    }

    /// <summary>What the supplier is paid for an expense: its total less the TDS taken from it.</summary>
    public static decimal PaidToSupplier(Expense expense) => expense.Total - (expense.Tds?.Total ?? 0m);

    /// <summary>A saved expense as the TDS rules see it, its amounts in rupees.</summary>
    public static TdsBill BillOf(Expense expense, decimal total) =>
        new(expense.Id, expense.Date, expense.CreatedAt, InRupees(expense, expense.Total - expense.TaxAmount), total, expense.Tds);

    private static decimal InRupees(Expense expense, decimal amount) =>
        DisplayCurrency.FromNative(amount, expense.OriginalCurrency, Rupees, expense.Date) ?? amount;

    private static bool IsBefore(TdsBill other, TdsBill bill) =>
        other.Date.Date < bill.Date.Date || (other.Date.Date == bill.Date.Date && other.EnteredAt < bill.EnteredAt);

    /// <summary>The rate for each amount taken: the usual one, the no-PAN rate, or a lower-rate certificate's while it is valid and has room left.</summary>
    private sealed class Rates
    {
        private readonly TdsPayment _payment;
        private readonly string? _pan;
        private readonly bool _form141;
        private readonly LowerTdsCertificate? _certificate;
        private decimal? _certificateLeft;

        public Rates(TdsPayment payment, string? pan, LowerTdsCertificate? certificate, IReadOnlyList<TdsBill> others, bool form141)
        {
            _payment = payment;
            _pan = pan;
            _form141 = form141;
            // A certificate is granted only to a supplier with a PAN.
            _certificate = pan != null && !string.IsNullOrWhiteSpace(certificate?.Number) ? certificate : null;
            if (_certificate?.UpTo is { } upTo)
            {
                var used = others.SelectMany(o => o.Deduction?.Rows ?? []).Where(r => r.Certificate == _certificate.Number).Sum(r => r.Base);
                _certificateLeft = Math.Max(0, upTo - used);
            }
        }

        private decimal Usual => _pan == null ? IndiaTds.NoPanRateFor(_payment, _form141) : IndiaTds.RateFor(_payment, _pan, _form141);

        private bool CertificateCovers(DateTime date) =>
            _certificate != null
            && (_certificate.ValidFrom == null || date.Date >= _certificate.ValidFrom.Value.Date)
            && (_certificate.ValidTo == null || date.Date <= _certificate.ValidTo.Value.Date)
            && _certificateLeft is null or > 0;

        /// <summary>The rate a bill on the date takes, and the certificate it comes from.</summary>
        public (decimal Rate, string? Certificate) On(DateTime date) =>
            CertificateCovers(date) ? (_certificate!.Rate, _certificate.Number) : (Usual, null);

        /// <summary>The rows for TDS on an amount: one, or two when it runs past what the certificate has left.</summary>
        public IEnumerable<SupplierTdsRow> Take(TdsBill? earlier, decimal amount, DateTime date)
        {
            if (CertificateCovers(date))
            {
                var covered = _certificateLeft is { } left ? Math.Min(left, amount) : amount;
                if (_certificateLeft != null)
                    _certificateLeft -= covered;
                yield return Row(earlier, covered, _certificate!.Rate, _certificate.Number);
                amount -= covered;
                if (amount <= 0)
                    yield break;
            }
            yield return Row(earlier, amount, Usual, null);
        }

        // TDS is taken in whole rupees, as the challan that pays it is.
        private static SupplierTdsRow Row(TdsBill? earlier, decimal amount, decimal rate, string? certificate) => new()
        {
            EarlierBillId = earlier?.Id,
            EarlierBillDate = earlier?.Date.Date,
            Base = amount,
            Rate = rate,
            Tds = Math.Round(amount * rate / 100m, 0, MidpointRounding.AwayFromZero),
            Certificate = certificate
        };
    }
}
