using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Who an Irish payroll payment goes to.</summary>
public enum IePayee { Revenue, Naersa, Pension }

/// <summary>One payment to one body: what a period's pay runs owe it, the day it is due, and once recorded, the payment that paid it.</summary>
/// <param name="Name">Revenue, NAERSA, or the pension provider as the employee's pension names it.</param>
/// <param name="PeriodStart">Revenue's month or quarter, NAERSA's pay date, or the month a pension was taken in.</param>
/// <param name="Paid">The payment recorded for it, or null while it is owed.</param>
public sealed record IeDue(IePayee Payee, string Name, DateTime PeriodStart, DateTime PeriodEnd, decimal Amount, DateTime DueOn, PayrollPayment? Paid)
{
    /// <summary>Names the body the same way each time: revenue, naersa, or pension: and the provider's name in lower case.</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>The agency ids on the pay run lines that the payment clears: Revenue's or NAERSA's, or each pension with this provider.</summary>
    public IReadOnlyList<string> AgencyIds { get; init; } = [];

    /// <summary>Each statutory code's part of the amount, such as income tax, USC, PRSI and LPT for Revenue.</summary>
    public IReadOnlyDictionary<string, decimal> ByCode { get; init; } = new Dictionary<string, decimal>();

    /// <summary>The pay runs whose amounts the payment clears.</summary>
    public IReadOnlyList<PayRun> Runs { get; init; } = [];

    public bool IsPaid => Paid != null;

    /// <summary>Revenue paid for a calendar quarter, as the Collector-General allows small employers.</summary>
    public bool IsQuarter => Payee == IePayee.Revenue && PeriodEnd.Date == PeriodStart.Date.AddMonths(3).AddDays(-1);
}

/// <summary>Revenue's interest on a payment made after its due date: the daily rate from the 14th of the month after the period to the day it was paid.</summary>
public sealed record IeLateInterest(DateTime From, int Days, decimal DailyPercent, decimal Amount);

/// <summary>One payment <see cref="IeRemittances.RecordPayment"/> made, with each run's link it replaced, so it can be undone.</summary>
/// <param name="Interest">The late payment interest's expense, or null when none was paid.</param>
public sealed record IeRemittanceRecorded(PayrollPayment Payment, Expense Expense, Expense? Interest, IReadOnlyList<(PayRun Run, string AgencyId, string? PreviousExpenseId)> Links)
{
    /// <summary>The payment's expense, then the interest's when there is one.</summary>
    public IReadOnlyList<Expense> Expenses => Interest is { } interest ? [Expense, interest] : [Expense];
}

/// <summary>What an Irish company owes Revenue (by month, or by quarter when setup says so), NAERSA (by pay date) and each pension provider (by month), and recording that it paid them (design 2 Books, 6.4, 7.4).</summary>
public static class IeRemittances
{
    /// <summary>The description of a payment's expense, in English as company data stays.</summary>
    public const string RemittanceDescription = "Payroll remittance - {0}";

    /// <summary>The description of the interest paid with a late payment, which is its own expense.</summary>
    public const string InterestDescription = "{0} late payment interest";

    /// <summary>{0} the due date, {1} the daily percent, {2} the day interest runs from, {3} the interest, {4} the days.</summary>
    public const string LateInterestSentence = "Revenue charges interest on a payment made after {0}: {1}% a day from {2}, €{3} for {4} days.";

    /// <summary>Revenue's and the Pensions Authority's days when no edition covers the period, as Revenue's guide to PAYE and the Pensions Act set them.</summary>
    private static readonly IePayrollRateTable Standing = new()
    {
        Deadlines = new IeDeadlines
        {
            StatementDay = 5,
            ReturnDay = 14,
            PaymentDay = 14,
            RosPaymentDay = 23,
            DirectDebitWorkingDayFromEnd = 3,
            LateInterestDailyPercent = 0.0274m,
            LateInterestFromDay = 14,
            EnhancedReportingDay = 14,
            PensionDay = 21,
        },
        MyFutureFund = new IeMyFutureFundRates { PayDateDeadline = new TimeSpan(18, 30, 0) },
    };

    /// <summary>One run's amounts for one agency id in one period.</summary>
    private sealed record Share(PayRun Run, IePayee Payee, string Key, string AgencyId, string Name, DateTime PeriodStart, DateTime PeriodEnd, decimal Amount,
        Dictionary<string, decimal> ByCode, Expense? PaidBy);

    /// <summary>Every payment whose period starts in the year, unpaid ones by body and period and paid ones by their payment: period by period, Revenue first, then NAERSA, then the providers by name.</summary>
    public static IReadOnlyList<IeDue> Dues(CompanyData data, int year, IePayrollRateService? rates = null) =>
        [.. All(data, rates ?? IePayrollRateService.Shared).Where(d => d.PeriodStart.Year == year)];

    /// <summary>Every payment still owed, whatever year, the earliest due first.</summary>
    public static IReadOnlyList<IeDue> Outstanding(CompanyData data, IePayrollRateService? rates = null) =>
        [.. All(data, rates ?? IePayrollRateService.Shared).Where(d => !d.IsPaid).OrderBy(d => d.DueOn).ThenBy(d => PayeeOrder(d.Payee)).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>What is still owed to Revenue for the month holding the day, or the quarter when setup pays quarterly; null when nothing is.</summary>
    public static IeDue? RevenueOwed(CompanyData data, DateTime day, IePayrollRateService? rates = null)
    {
        (DateTime start, _) = Period(IePayee.Revenue, day, HowPaid(data));
        return All(data, rates ?? IePayrollRateService.Shared).FirstOrDefault(d => d.Payee == IePayee.Revenue && !d.IsPaid && d.PeriodStart == start);
    }

    /// <summary>When Revenue is paid for the pay month as <paramref name="how"/> pays it, by the monthly statement's rule and the edition for the month the payment falls in.</summary>
    public static DateTime RevenueDue(DateTime month, IePayRevenue how, IePayrollRateService? rates = null)
    {
        DateTime first = FirstOf(month);
        DateTime after = how == IePayRevenue.Quarterly ? QuarterOf(first).AddMonths(3) : first.AddMonths(1);
        return IeMonthlyStatement.PaymentDue(first, how, EditionFor(rates ?? IePayrollRateService.Shared, after, first));
    }

    /// <summary>Revenue's interest for paying the due on <paramref name="paidOn"/>; nothing on or before the due date, and nothing for NAERSA or a pension provider.</summary>
    public static IeLateInterest LateInterest(IeDue due, DateTime paidOn, IePayrollRateService? rates = null)
    {
        DateTime after = FirstOf(due.PeriodEnd).AddMonths(1);
        IeDeadlines deadlines = EditionFor(rates ?? IePayrollRateService.Shared, after, due.PeriodStart).Deadlines;
        DateTime from = after.AddDays(Math.Clamp(deadlines.LateInterestFromDay, 1, DateTime.DaysInMonth(after.Year, after.Month)) - 1);
        if (due.Payee != IePayee.Revenue || paidOn.Date <= due.DueOn.Date || paidOn.Date <= from)
            return new IeLateInterest(from, 0, deadlines.LateInterestDailyPercent, 0m);

        int days = (paidOn.Date - from).Days;
        decimal amount = Math.Round(due.Amount * deadlines.LateInterestDailyPercent / 100m * days, 2, MidpointRounding.AwayFromZero);
        return new IeLateInterest(from, days, deadlines.LateInterestDailyPercent, Math.Max(0m, amount));
    }

    /// <summary>Records paying what is still owed for the due and returns the expenses written: the payment's, then the interest's when there is interest; none when nothing is owed.</summary>
    public static IReadOnlyList<Expense> Record(CompanyData data, IeDue due, DateTime paidOn, string? reference, decimal interest) =>
        RecordPayment(data, due, paidOn, reference, interest)?.Expenses ?? [];

    /// <summary>Records paying what is still owed for the due's body and period: an expense on the day it was paid, the interest as an expense of its own, the payment kept with the filings, and each run's link to it; null when nothing is owed.</summary>
    public static IeRemittanceRecorded? RecordPayment(CompanyData data, IeDue due, DateTime paidOn, string? reference, decimal interest)
    {
        List<Share> owed = [.. Shares(data).Where(s => s.PaidBy == null && s.Key == due.Key && s.PeriodStart == due.PeriodStart).OrderBy(s => s.AgencyId, StringComparer.Ordinal)];
        decimal amount = owed.Sum(s => s.Amount);
        if (amount <= 0m)
            return null;

        Share first = owed[0];
        string currency = string.IsNullOrWhiteSpace(data.Settings.Localization.Currency) ? "EUR" : data.Settings.Localization.Currency;
        DateTime paid = paidOn.Date;
        string? kept = Blank(reference);
        List<PayRun> runs = [.. owed.Select(s => s.Run).Distinct()];
        string period = PeriodText(first.Payee, first.PeriodStart, first.PeriodEnd);

        Expense expense = AddExpense(data, paid, string.Format(CultureInfo.InvariantCulture, RemittanceDescription, first.Name), amount,
            $"Deductions from pay and employer contributions for {period}, pay runs {string.Join(", ", runs.Select(r => r.Id))}.", kept, currency);
        Expense? interestExpense = interest > 0m
            ? AddExpense(data, paid, string.Format(CultureInfo.InvariantCulture, InterestDescription, first.Name), interest, $"Paid late with the payroll remittance for {period}.", kept, currency)
            : null;

        var payment = new PayrollPayment
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            AgencyId = first.AgencyId,
            PeriodStart = first.PeriodStart,
            PeriodEnd = first.PeriodEnd,
            PaidOn = paid,
            Amount = amount,
            Reference = kept,
            ExpenseId = expense.Id,
            Interest = interestExpense?.Total ?? 0m,
            InterestExpenseId = interestExpense?.Id,
        };
        (data.IePayrollFilings ??= new IePayrollFilingRecords()).Payments.Add(payment);

        var links = new List<(PayRun Run, string AgencyId, string? PreviousExpenseId)>();
        foreach (Share share in owed)
        {
            links.Add((share.Run, share.AgencyId, share.Run.IeRemittanceExpenseIds?.GetValueOrDefault(share.AgencyId)));
            (share.Run.IeRemittanceExpenseIds ??= [])[share.AgencyId] = expense.Id;
        }

        return new IeRemittanceRecorded(payment, expense, interestExpense, links);
    }

    /// <summary>Takes back what <see cref="RecordPayment"/> recorded.</summary>
    public static void Undo(CompanyData data, IeRemittanceRecorded recorded)
    {
        foreach (Expense expense in recorded.Expenses)
        {
            data.Expenses.RemoveRecord(expense);
            UsdConversion.Set(data, UsdConversion.KeyOf(expense), null);
        }

        data.IePayrollFilings?.Payments.RemoveAll(p => p.Id == recorded.Payment.Id);
        if (data.IePayrollFilings?.IsEmpty == true)
            data.IePayrollFilings = null;

        foreach ((PayRun run, string agencyId, string? previous) in recorded.Links)
        {
            if (run.IeRemittanceExpenseIds is not { } links)
                continue;

            if (previous != null)
                links[agencyId] = previous;
            else
                links.Remove(agencyId);

            if (links.Count == 0)
                run.IeRemittanceExpenseIds = null;
        }
    }

    /// <summary>Puts back what <see cref="Undo"/> took back.</summary>
    public static void Redo(CompanyData data, IeRemittanceRecorded recorded)
    {
        foreach (Expense expense in recorded.Expenses)
        {
            data.Expenses.RestoreRecord(expense);
            UsdConversion.Requeue(data, expense);
        }

        IePayrollFilingRecords records = data.IePayrollFilings ??= new IePayrollFilingRecords();
        if (!records.Payments.Contains(recorded.Payment))
            records.Payments.Add(recorded.Payment);

        foreach ((PayRun run, string agencyId, _) in recorded.Links)
            (run.IeRemittanceExpenseIds ??= [])[agencyId] = recorded.Expense.Id;
    }

    /// <summary>The edition whose days apply: the first of the days an edition covers, else Revenue's standing days.</summary>
    internal static IePayrollRateTable EditionFor(IePayrollRateService rates, params DateTime[] days)
    {
        foreach (DateTime day in days)
        {
            if (rates.GetForDate(day) is { } edition)
                return edition;
        }

        return Standing;
    }

    private static IEnumerable<IeDue> All(CompanyData data, IePayrollRateService rates)
    {
        IePayRevenue how = HowPaid(data);
        List<Share> shares = Shares(data);
        var result = new List<IeDue>();

        foreach (IGrouping<string, Share> paid in shares.Where(s => s.PaidBy != null).GroupBy(s => s.PaidBy!.Id, StringComparer.Ordinal))
            result.Add(Due(data, rates, how, [.. paid], paid.First().PaidBy));

        // A voided run's credit stays in its own period, since each period is paid on its own.
        foreach (IGrouping<(string Key, DateTime PeriodStart), Share> unpaid in shares.Where(s => s.PaidBy == null).GroupBy(s => (s.Key, s.PeriodStart)))
        {
            if (unpaid.Sum(s => s.Amount) > 0m)
                result.Add(Due(data, rates, how, [.. unpaid], null));
        }

        return result
            .OrderBy(d => d.PeriodStart)
            .ThenBy(d => PayeeOrder(d.Payee))
            .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.IsPaid ? 0 : 1);
    }

    private static IeDue Due(CompanyData data, IePayrollRateService rates, IePayRevenue how, List<Share> shares, Expense? paidBy)
    {
        List<Share> ordered = [.. shares.OrderBy(s => s.AgencyId, StringComparer.Ordinal)];
        Share first = ordered[0];
        PayrollPayment? payment = paidBy == null ? null : PaymentFor(data, first, paidBy);
        DateTime start = payment?.PeriodStart.Date ?? first.PeriodStart;
        DateTime end = payment?.PeriodEnd.Date ?? first.PeriodEnd;

        var byCode = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach ((string code, decimal amount) in ordered.SelectMany(s => s.ByCode))
            byCode[code] = byCode.GetValueOrDefault(code) + amount;

        return new IeDue(first.Payee, first.Name, start, end, ordered.Sum(s => s.Amount), DueOn(rates, how, first.Payee, start, end), payment)
        {
            Key = first.Key,
            AgencyIds = [.. ordered.Select(s => s.AgencyId).Distinct()],
            ByCode = byCode,
            Runs = [.. ordered.Select(s => s.Run).Distinct()],
        };
    }

    private static DateTime DueOn(IePayrollRateService rates, IePayRevenue how, IePayee payee, DateTime start, DateTime end)
    {
        switch (payee)
        {
            case IePayee.Naersa:
                IePayrollRateTable edition = EditionFor(rates, start);
                return IeEngineNotes.MyFutureFundDue(start, edition.MyFutureFund.PayDateDeadline > TimeSpan.Zero ? edition : Standing);
            case IePayee.Pension:
                return IePensions.DueBy(start, EditionFor(rates, start).Deadlines);
            default:
                // A month paid before the company moved to quarterly payments keeps the monthly date.
                bool quarter = end.Date == start.Date.AddMonths(3).AddDays(-1);
                IePayRevenue paying = quarter ? IePayRevenue.Quarterly : how == IePayRevenue.Quarterly ? IePayRevenue.RosDebitOrCard : how;
                return RevenueDue(start, paying, rates);
        }
    }

    /// <summary>The payment kept with the expense, or one read off the expense for a payment whose record is missing, so the runs never show as owed again.</summary>
    private static PayrollPayment PaymentFor(CompanyData data, Share share, Expense paidBy) =>
        data.IePayrollFilings?.Payments.FirstOrDefault(p => p.ExpenseId == paidBy.Id)
        ?? new PayrollPayment
        {
            AgencyId = share.AgencyId,
            PeriodStart = share.PeriodStart,
            PeriodEnd = share.PeriodEnd,
            PaidOn = paidBy.Date.Date,
            Amount = paidBy.Total,
            Reference = Blank(paidBy.ReferenceNumber),
            ExpenseId = paidBy.Id,
        };

    private static List<Share> Shares(CompanyData data)
    {
        IePayRevenue how = HowPaid(data);
        var shares = new List<Share>();
        foreach (PayRun run in data.PayRuns)
        {
            if (run.Status == PayRunStatus.Draft || !run.Lines.Any(l => l.Ie != null))
                continue;

            bool reversal = run.VoidsPayRunId is { Length: > 0 };
            PayRun? original = reversal ? data.PayRuns.FirstOrDefault(r => r.Id == run.VoidsPayRunId) : null;
            foreach (IGrouping<string, PayrollStatutoryLine> agency in run.Lines.Where(l => l.Ie != null).SelectMany(l => l.Ie!.Statutory).GroupBy(s => s.AgencyId, StringComparer.Ordinal))
            {
                if (PayeeOf(agency.Key) is not { } payee)
                    continue;

                Expense? paidBy = PaidBy(data, run, agency.Key);

                // A voided run's unpaid amounts cancel against its reversal's, so neither is owed unless the voided one is already paid.
                if (paidBy == null && (run.Status == PayRunStatus.Void || (reversal && (original == null || PaidBy(data, original, agency.Key) == null))))
                    continue;

                string name = agency.First().AgencyName is { Length: > 0 } stored ? stored.Trim() : IeAgencies.Name(agency.Key);
                string key = payee == IePayee.Pension ? IeAgencies.PensionPrefix + (name.Length > 0 ? name.ToLowerInvariant() : agency.Key) : agency.Key;
                (DateTime start, DateTime end) = Period(payee, run.PayDate, how);
                Dictionary<string, decimal> byCode = agency
                    .GroupBy(s => s.Code, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.Sum(s => s.Employee + s.Employer), StringComparer.Ordinal);
                shares.Add(new Share(run, payee, key, agency.Key, name, start, end, agency.Sum(s => s.Employee + s.Employer), byCode, paidBy));
            }
        }

        return shares;
    }

    private static (DateTime Start, DateTime End) Period(IePayee payee, DateTime payDate, IePayRevenue how)
    {
        DateTime month = FirstOf(payDate);
        return payee switch
        {
            IePayee.Naersa => (payDate.Date, payDate.Date),
            IePayee.Revenue when how == IePayRevenue.Quarterly => (QuarterOf(month), QuarterOf(month).AddMonths(3).AddDays(-1)),
            _ => (month, month.AddMonths(1).AddDays(-1)),
        };
    }

    private static string PeriodText(IePayee payee, DateTime start, DateTime end) =>
        payee == IePayee.Naersa ? "pay date " + start.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)
        : end.Month != start.Month ? $"{start.ToString("MMMM", CultureInfo.InvariantCulture)} to {end.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}"
        : start.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    private static IePayee? PayeeOf(string agencyId) =>
        agencyId == IeAgencies.Revenue ? IePayee.Revenue
        : agencyId == IeAgencies.Naersa ? IePayee.Naersa
        : IeAgencies.IsPension(agencyId) ? IePayee.Pension
        : null;

    private static int PayeeOrder(IePayee payee) => (int)payee;

    private static IePayRevenue HowPaid(CompanyData data) => data.Settings.Company.IePayroll?.PayRevenue ?? IePayRevenue.RosDebitOrCard;

    /// <summary>The expense recording that the run's share to the agency was paid, while it is still in the books.</summary>
    private static Expense? PaidBy(CompanyData data, PayRun run, string agencyId) =>
        run.IeRemittanceExpenseIds?.GetValueOrDefault(agencyId) is { Length: > 0 } id ? data.Expenses.FirstOrDefault(e => e.Id == id) : null;

    private static Expense AddExpense(CompanyData data, DateTime date, string description, decimal total, string notes, string? reference, string currency)
    {
        Expense expense = TransactionFactory.CreateExpense(data, new TransactionDraft(
            Date: date,
            Description: description,
            Total: total,
            CounterpartyId: null,
            Notes: notes,
            OriginalCurrency: currency));
        expense.ReferenceNumber = reference ?? string.Empty;
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, date));
        data.Expenses.Add(expense);
        return expense;
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static DateTime FirstOf(DateTime date) => new(date.Year, date.Month, 1);

    private static DateTime QuarterOf(DateTime month) => new(month.Year, (month.Month - 1) / 3 * 3 + 1, 1);
}
