using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>One month's payment to SARS or to one fund: what the pay runs dated in the month owe it, and once recorded, the payment that paid it.</summary>
/// <param name="AgencyId">"sars", or "fund:" and the fund's id.</param>
/// <param name="Month">The first day of the month of the runs' pay dates.</param>
/// <param name="ByCode">Each statutory code's part of the amount, such as PAYE, UIF, SDL and the negative ETI for SARS.</param>
/// <param name="Payment">The payment recorded for it, or null while it is owed.</param>
public sealed record ZaAgencyOwed(
    string AgencyId, string AgencyName, DateTime Month, DateTime Due, decimal Amount, IReadOnlyDictionary<string, decimal> ByCode,
    IReadOnlyList<PayRun> Runs, PayrollPayment? Payment)
{
    public bool IsPaid => Payment != null;
}

/// <summary>What the payment's receipt says, as typed in Record payments.</summary>
/// <param name="Reference">SARS's payment reference number (PRN), or the fund's reference; null when none was entered.</param>
/// <param name="PenaltyAndInterest">Charged for paying late, recorded as its own expense.</param>
public sealed record ZaPaymentDetails(DateTime PaidOn, string? Reference, decimal PenaltyAndInterest);

/// <summary>One payment <see cref="ZaRemittances.Record"/> made, with each run's link it replaced, so it can be undone.</summary>
/// <param name="Interest">The penalty and interest expense, or null when none was paid.</param>
public sealed record ZaRemittanceRecorded(PayrollPayment Payment, Expense Expense, Expense? Interest, IReadOnlyList<(PayRun Run, string? PreviousExpenseId)> Runs);

/// <summary>What a South African company owes SARS and its funds for its pay runs, month by month, and recording that it paid them.</summary>
public static class ZaRemittances
{
    /// <summary>The description of a payment's expense, in English as company data stays.</summary>
    public const string RemittanceDescription = "Payroll remittance - {0}";

    /// <summary>The description of the penalty and interest paid with a late payment.</summary>
    public const string PenaltyDescription = "{0} penalty and interest";

    /// <summary>The day of the next month SARS's payment and a fund's contributions are due when nothing else says, as the law sets both.</summary>
    private const int DefaultDueDay = 7;

    /// <summary>One run's amounts for one body.</summary>
    private sealed record Share(PayRun Run, string AgencyId, string AgencyName, DateTime Month, decimal Amount, Dictionary<string, decimal> ByCode, Expense? PaidBy);

    /// <summary>Every month's payment the pay runs make up for SARS and each fund, unpaid ones by body and month and paid ones by their payment, month by month with SARS first and then the funds in setup order.</summary>
    /// <param name="asOf">Only runs with a pay date on or before this day count.</param>
    public static IReadOnlyList<ZaAgencyOwed> Owed(CompanyData data, DateTime asOf, Func<DateTime, ZaPayrollRateTable?> editionFor)
    {
        ZaPayrollSetup setup = data.Settings.Company.ZaPayroll ?? new ZaPayrollSetup();
        List<Share> shares = Shares(data, asOf);
        var result = new List<ZaAgencyOwed>();

        foreach (IGrouping<string, Share> paid in shares.Where(s => s.PaidBy != null).GroupBy(s => s.PaidBy!.Id, StringComparer.Ordinal))
        {
            result.Add(Owed(data, setup, editionFor, paid.ToList(), paid.First().PaidBy));
        }

        // A voided run's credit stays in its own month, as a revised EMP201 for that month settles it with SARS.
        foreach (IGrouping<(string AgencyId, DateTime Month), Share> unpaid in shares.Where(s => s.PaidBy == null).GroupBy(s => (s.AgencyId, s.Month)))
        {
            if (unpaid.Sum(s => s.Amount) > 0m)
            {
                result.Add(Owed(data, setup, editionFor, unpaid.ToList(), null));
            }
        }

        return result
            .OrderBy(o => o.Month)
            .ThenBy(o => AgencyOrder(setup, o.AgencyId))
            .ThenBy(o => o.AgencyId, StringComparer.Ordinal)
            .ThenBy(o => o.IsPaid ? 0 : 1)
            .ToList();
    }

    /// <summary>The day the month's payment to the body is due: SARS on the edition's day of the next month, a fund on its own day, each moved to the working day before a weekend or public holiday.</summary>
    public static DateTime DueDate(string agencyId, DateTime month, ZaPayrollSetup setup, ZaPayrollRateTable edition) =>
        Due(agencyId, month, setup, edition.Due.MonthlyDay, edition.HolidayDates);

    /// <summary>Records paying <paramref name="owed"/>: an expense on the day it was paid, the penalty and interest as an expense of its own, the payment kept with the filings, and each run's share marked as paid.</summary>
    public static ZaRemittanceRecorded Record(CompanyData data, ZaAgencyOwed owed, ZaPaymentDetails details)
    {
        if (owed.IsPaid)
        {
            throw new InvalidOperationException($"{owed.AgencyName} for {owed.Month:yyyy-MM} is already paid.");
        }

        if (owed.Amount <= 0m)
        {
            throw new InvalidOperationException($"Nothing is owed to {owed.AgencyName} for {owed.Month:yyyy-MM}.");
        }

        string currency = string.IsNullOrWhiteSpace(data.Settings.Localization.Currency) ? "ZAR" : data.Settings.Localization.Currency;
        DateTime paidOn = details.PaidOn.Date;
        string? reference = Blank(details.Reference);

        Expense expense = AddExpense(data, paidOn, string.Format(RemittanceDescription, owed.AgencyName), owed.Amount,
            $"Deductions from pay and employer contributions for pay runs {string.Join(", ", owed.Runs.Select(r => r.Id))}.", reference, currency);
        Expense? interest = details.PenaltyAndInterest > 0m
            ? AddExpense(data, paidOn, string.Format(PenaltyDescription, owed.AgencyName), details.PenaltyAndInterest,
                $"Paid late with the payroll remittance for {owed.Month:yyyy-MM}.", reference, currency)
            : null;

        var payment = new PayrollPayment
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            AgencyId = owed.AgencyId,
            PeriodStart = owed.Month,
            PeriodEnd = owed.Month.AddMonths(1).AddDays(-1),
            PaidOn = paidOn,
            Amount = owed.Amount,
            Reference = reference,
            ExpenseId = expense.Id,
            Interest = interest?.Total ?? 0m,
            InterestExpenseId = interest?.Id,
        };
        (data.ZaPayrollFilings ??= new ZaPayrollFilingRecords()).Payments.Add(payment);

        var runs = new List<(PayRun Run, string? PreviousExpenseId)>();
        foreach (PayRun run in owed.Runs)
        {
            runs.Add((run, run.ZaRemittanceExpenseIds?.GetValueOrDefault(owed.AgencyId)));
            (run.ZaRemittanceExpenseIds ??= [])[owed.AgencyId] = expense.Id;
        }

        return new ZaRemittanceRecorded(payment, expense, interest, runs);
    }

    /// <summary>Takes back what <see cref="Record"/> recorded.</summary>
    public static void Undo(CompanyData data, ZaRemittanceRecorded recorded)
    {
        foreach (Expense expense in Expenses(recorded))
        {
            data.Expenses.RemoveRecord(expense);
            UsdConversion.Set(data, UsdConversion.KeyOf(expense), null);
        }

        data.ZaPayrollFilings?.Payments.RemoveAll(p => p.Id == recorded.Payment.Id);
        if (data.ZaPayrollFilings?.IsEmpty == true)
        {
            data.ZaPayrollFilings = null;
        }

        foreach ((PayRun run, string? previous) in recorded.Runs)
        {
            if (run.ZaRemittanceExpenseIds is not { } links)
            {
                continue;
            }

            if (previous != null)
            {
                links[recorded.Payment.AgencyId] = previous;
            }
            else
            {
                links.Remove(recorded.Payment.AgencyId);
            }

            if (links.Count == 0)
            {
                run.ZaRemittanceExpenseIds = null;
            }
        }
    }

    /// <summary>Puts back what <see cref="Undo"/> took back.</summary>
    public static void Redo(CompanyData data, ZaRemittanceRecorded recorded)
    {
        foreach (Expense expense in Expenses(recorded))
        {
            data.Expenses.RestoreRecord(expense);
            UsdConversion.Requeue(data, expense);
        }

        ZaPayrollFilingRecords records = data.ZaPayrollFilings ??= new ZaPayrollFilingRecords();
        if (!records.Payments.Contains(recorded.Payment))
        {
            records.Payments.Add(recorded.Payment);
        }

        foreach ((PayRun run, _) in recorded.Runs)
        {
            (run.ZaRemittanceExpenseIds ??= [])[recorded.Payment.AgencyId] = recorded.Expense.Id;
        }
    }

    private static IEnumerable<Expense> Expenses(ZaRemittanceRecorded recorded) =>
        recorded.Interest is { } interest ? [recorded.Expense, interest] : [recorded.Expense];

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

    private static DateTime Due(string agencyId, DateTime month, ZaPayrollSetup setup, int sarsDay, IReadOnlyCollection<DateTime> holidays)
    {
        DateTime next = FirstOf(month).AddMonths(1);
        int day = agencyId == ZaStatutoryCodes.SarsAgency ? (sarsDay > 0 ? sarsDay : DefaultDueDay) : FundOf(setup, agencyId)?.DueDay ?? DefaultDueDay;
        DateTime nominal = new(next.Year, next.Month, Math.Clamp(day, 1, DateTime.DaysInMonth(next.Year, next.Month)));
        return ZaPayDays.Move(nominal, holidays, ZaPayDayMove.WorkingDayBefore);
    }

    private static ZaFund? FundOf(ZaPayrollSetup setup, string agencyId) =>
        agencyId.StartsWith(ZaStatutoryCodes.FundAgencyPrefix, StringComparison.Ordinal) ? setup.Fund(agencyId[ZaStatutoryCodes.FundAgencyPrefix.Length..]) : null;

    private static int AgencyOrder(ZaPayrollSetup setup, string agencyId)
    {
        if (agencyId == ZaStatutoryCodes.SarsAgency)
        {
            return 0;
        }

        int index = FundOf(setup, agencyId) is { } fund ? setup.Funds.IndexOf(fund) : -1;
        return index >= 0 ? 1 + index : int.MaxValue;
    }

    private static ZaAgencyOwed Owed(CompanyData data, ZaPayrollSetup setup, Func<DateTime, ZaPayrollRateTable?> editionFor, List<Share> shares, Expense? paidBy)
    {
        Share latest = shares.OrderBy(s => s.Run.PayDate).Last();
        var byCode = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach ((string code, decimal amount) in shares.SelectMany(s => s.ByCode))
        {
            byCode[code] = byCode.GetValueOrDefault(code) + amount;
        }

        PayrollPayment? payment = paidBy == null ? null : PaymentFor(data, latest, paidBy);
        DateTime month = payment?.PeriodStart is { } period && period != default ? FirstOf(period) : latest.Month;

        // The due day falls in the month after the pay dates, which in February belongs to the next tax year's edition.
        DateTime next = month.AddMonths(1);
        ZaPayrollRateTable? edition = editionFor(new DateTime(next.Year, next.Month, DefaultDueDay)) ?? editionFor(next.AddDays(-1));
        DateTime due = Due(latest.AgencyId, month, setup, edition?.Due.MonthlyDay ?? DefaultDueDay, edition?.HolidayDates ?? []);

        return new ZaAgencyOwed(latest.AgencyId, latest.AgencyName, month, due, shares.Sum(s => s.Amount), byCode,
            shares.Select(s => s.Run).Distinct().ToList(), payment);
    }

    /// <summary>The payment kept with the expense, or one read off the expense for a payment whose record is missing, so the runs never show as owed again.</summary>
    private static PayrollPayment PaymentFor(CompanyData data, Share share, Expense paidBy) =>
        data.ZaPayrollFilings?.Payments.FirstOrDefault(p => p.ExpenseId == paidBy.Id)
        ?? new PayrollPayment
        {
            AgencyId = share.AgencyId,
            PeriodStart = share.Month,
            PeriodEnd = share.Month.AddMonths(1).AddDays(-1),
            PaidOn = paidBy.Date.Date,
            Amount = paidBy.Total,
            Reference = Blank(paidBy.ReferenceNumber),
            ExpenseId = paidBy.Id,
        };

    private static List<Share> Shares(CompanyData data, DateTime asOf)
    {
        var shares = new List<Share>();
        foreach (PayRun run in data.PayRuns)
        {
            if (run.Status == PayRunStatus.Draft || run.PayDate.Date > asOf.Date || !run.Lines.Any(l => l.Za != null))
            {
                continue;
            }

            bool reversal = run.VoidsPayRunId is { Length: > 0 };
            PayRun? original = reversal ? data.PayRuns.FirstOrDefault(r => r.Id == run.VoidsPayRunId) : null;
            foreach (IGrouping<string, PayrollStatutoryLine> agency in run.Lines.SelectMany(l => l.Za?.Statutory ?? []).GroupBy(s => s.AgencyId, StringComparer.Ordinal))
            {
                Expense? paidBy = PaidBy(data, run, agency.Key);

                // A voided run's unpaid amounts cancel against its reversal's, so neither is owed until the voided one was paid.
                if (paidBy == null && (run.Status == PayRunStatus.Void || (reversal && (original == null || PaidBy(data, original, agency.Key) == null))))
                {
                    continue;
                }

                Dictionary<string, decimal> byCode = agency.GroupBy(s => s.Code, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(s => s.Employee + s.Employer));
                shares.Add(new Share(run, agency.Key, agency.First().AgencyName, FirstOf(run.PayDate), agency.Sum(s => s.Employee + s.Employer), byCode, paidBy));
            }
        }

        return shares;
    }

    /// <summary>The expense recording that the run's share to the body was paid, while it is still in the books.</summary>
    private static Expense? PaidBy(CompanyData data, PayRun run, string agencyId) =>
        run.ZaRemittanceExpenseIds?.GetValueOrDefault(agencyId) is { Length: > 0 } id ? data.Expenses.FirstOrDefault(e => e.Id == id) : null;

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static DateTime FirstOf(DateTime date) => new(date.Year, date.Month, 1);
}
