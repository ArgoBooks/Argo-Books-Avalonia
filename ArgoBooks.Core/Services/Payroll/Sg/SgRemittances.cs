using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>One wage month's payment to one body: what the month's pay runs owe it, each payment code's part, the day it is due, and once recorded, the payment that paid it.</summary>
/// <param name="AgencyId">One of the <see cref="SgAgencies"/> ids.</param>
/// <param name="WageMonth">The first day of the month the pay was for.</param>
/// <param name="ByPaymentCode">Each CPF payment code's part of the amount, such as "01" for CPF, "02" for MBMF and "11" for SDL.</param>
/// <param name="Paid">The payment recorded for it, or null while it is owed.</param>
public sealed record SgDue(string AgencyId, string AgencyName, DateTime WageMonth, decimal Amount, IReadOnlyDictionary<string, decimal> ByPaymentCode,
    DateTime DueOn, PayrollPayment? Paid)
{
    /// <summary>The pay runs whose amounts the payment clears.</summary>
    public IReadOnlyList<PayRun> Runs { get; init; } = [];

    public bool IsPaid => Paid != null;
}

/// <summary>One payment <see cref="SgRemittances.RecordPayment"/> made, with each run's link it replaced, so it can be undone.</summary>
/// <param name="Interest">The late payment interest's expense, or null when none was paid.</param>
public sealed record SgRemittanceRecorded(PayrollPayment Payment, Expense Expense, Expense? Interest, IReadOnlyList<(PayRun Run, string? PreviousExpenseId)> Runs)
{
    /// <summary>The payment's expense, then the interest's when there is one.</summary>
    public IReadOnlyList<Expense> Expenses => Interest is { } interest ? [Expense, interest] : [Expense];
}

/// <summary>What a Singapore company owes CPF Board, MUIS, SINDA and the Skills and Workforce Development Agency for each wage month, and recording that it paid them.</summary>
public static class SgRemittances
{
    /// <summary>The description of a payment's expense, in English as company data stays.</summary>
    public const string RemittanceDescription = "Payroll remittance - {0}";

    /// <summary>The description of the interest paid with a late payment, which is its own expense.</summary>
    public const string InterestDescription = "{0} late payment interest";

    /// <summary>The day of the next month the payments are due when no edition covers the month, as the CPF Act sets it.</summary>
    private const int DefaultDueDay = 14;

    /// <summary>One run's amounts for one body in one wage month.</summary>
    private sealed record Share(PayRun Run, string AgencyId, string AgencyName, DateTime WageMonth, decimal Amount, Dictionary<string, decimal> ByCode, Expense? PaidBy);

    /// <summary>Every payment the year's wage months make up, unpaid ones by body and month and paid ones by their payment, month by month with CPF Board first.</summary>
    public static IReadOnlyList<SgDue> Dues(CompanyData data, int year, SgPayrollRateService? rates = null)
    {
        SgPayrollRateService service = rates ?? SgPayrollRateService.Shared;
        List<Share> shares = Shares(data).Where(s => s.WageMonth.Year == year).ToList();
        var result = new List<SgDue>();

        foreach (IGrouping<string, Share> paid in shares.Where(s => s.PaidBy != null).GroupBy(s => s.PaidBy!.Id, StringComparer.Ordinal))
        {
            result.Add(Due(data, service, paid.ToList(), paid.First().PaidBy));
        }

        // A voided run's credit stays in its own month, since each month's CPF is submitted and paid on its own.
        foreach (IGrouping<(string AgencyId, DateTime WageMonth), Share> unpaid in shares.Where(s => s.PaidBy == null).GroupBy(s => (s.AgencyId, s.WageMonth)))
        {
            if (unpaid.Sum(s => s.Amount) > 0m)
            {
                result.Add(Due(data, service, unpaid.ToList(), null));
            }
        }

        return result
            .OrderBy(d => d.WageMonth)
            .ThenBy(d => AgencyOrder(d.AgencyId))
            .ThenBy(d => d.AgencyId, StringComparer.Ordinal)
            .ThenBy(d => d.IsPaid ? 0 : 1)
            .ToList();
    }

    /// <summary>The 14th of the month after the wage month, moved to the next working day, by the wage month's edition and the public holidays of the month it falls in.</summary>
    public static DateTime DueOn(DateTime wageMonth, SgPayrollRateService? rates = null)
    {
        (SgCpfRates cpf, List<SgPublicHoliday> holidays) = CpfRules(wageMonth, rates ?? SgPayrollRateService.Shared);
        return SgDueDays.CpfDue(cpf, FirstOf(wageMonth), holidays);
    }

    /// <summary>CPF Board's interest for paying the due on <paramref name="paidOn"/>, on its CPF (code 01) alone; 0 for the other bodies and for a payment on time.</summary>
    public static decimal LateInterest(SgDue due, DateTime paidOn, SgPayrollRateService? rates = null)
    {
        if (due.AgencyId != SgAgencies.Cpf)
        {
            return 0m;
        }

        (SgCpfRates cpf, List<SgPublicHoliday> holidays) = CpfRules(due.WageMonth, rates ?? SgPayrollRateService.Shared);
        return SgDueDays.LateInterest(cpf, due.ByPaymentCode.GetValueOrDefault("01"), due.WageMonth, paidOn, holidays);
    }

    /// <summary>Records paying what the wage month still owes the body and returns the expenses written: the payment's, then the interest's when there is interest; none when nothing is owed.</summary>
    public static IReadOnlyList<Expense> Record(CompanyData data, string agencyId, DateTime wageMonth, DateTime paidOn, string? reference, decimal interest) =>
        RecordPayment(data, agencyId, wageMonth, paidOn, reference, interest)?.Expenses ?? [];

    /// <summary>Records paying what the wage month still owes the body: an expense on the day it was paid, the interest as an expense of its own, the payment kept with the filings, and every run of the month marked as paid; null when nothing is owed.</summary>
    public static SgRemittanceRecorded? RecordPayment(CompanyData data, string agencyId, DateTime wageMonth, DateTime paidOn, string? reference, decimal interest)
    {
        DateTime month = FirstOf(wageMonth);
        List<Share> owed = Shares(data).Where(s => s.PaidBy == null && s.AgencyId == agencyId && s.WageMonth == month).ToList();
        decimal amount = owed.Sum(s => s.Amount);
        if (amount <= 0m)
        {
            return null;
        }

        string currency = string.IsNullOrWhiteSpace(data.Settings.Localization.Currency) ? "SGD" : data.Settings.Localization.Currency;
        string name = owed[0].AgencyName;
        DateTime paid = paidOn.Date;
        string? kept = Blank(reference);
        List<PayRun> runs = owed.Select(s => s.Run).Distinct().ToList();
        string monthName = month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

        Expense expense = AddExpense(data, paid, string.Format(RemittanceDescription, name), amount,
            $"Deductions from pay and employer contributions for {monthName}, pay runs {string.Join(", ", runs.Select(r => r.Id))}.", kept, currency);
        Expense? interestExpense = interest > 0m
            ? AddExpense(data, paid, string.Format(InterestDescription, name), interest, $"Paid late with the payroll remittance for {monthName}.", kept, currency)
            : null;

        var payment = new PayrollPayment
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            AgencyId = agencyId,
            PeriodStart = month,
            PeriodEnd = month.AddMonths(1).AddDays(-1),
            PaidOn = paid,
            Amount = amount,
            Reference = kept,
            ExpenseId = expense.Id,
            Interest = interestExpense?.Total ?? 0m,
            InterestExpenseId = interestExpense?.Id,
        };
        (data.SgPayrollFilings ??= new SgPayrollFilingRecords()).Payments.Add(payment);

        var links = new List<(PayRun Run, string? PreviousExpenseId)>();
        foreach (PayRun run in runs)
        {
            links.Add((run, run.SgRemittanceExpenseIds?.GetValueOrDefault(agencyId)));
            (run.SgRemittanceExpenseIds ??= [])[agencyId] = expense.Id;
        }

        return new SgRemittanceRecorded(payment, expense, interestExpense, links);
    }

    /// <summary>Takes back what <see cref="RecordPayment"/> recorded.</summary>
    public static void Undo(CompanyData data, SgRemittanceRecorded recorded)
    {
        foreach (Expense expense in recorded.Expenses)
        {
            data.Expenses.RemoveRecord(expense);
            UsdConversion.Set(data, UsdConversion.KeyOf(expense), null);
        }

        data.SgPayrollFilings?.Payments.RemoveAll(p => p.Id == recorded.Payment.Id);
        if (data.SgPayrollFilings?.IsEmpty == true)
        {
            data.SgPayrollFilings = null;
        }

        foreach ((PayRun run, string? previous) in recorded.Runs)
        {
            if (run.SgRemittanceExpenseIds is not { } links)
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
                run.SgRemittanceExpenseIds = null;
            }
        }
    }

    /// <summary>Puts back what <see cref="Undo"/> took back.</summary>
    public static void Redo(CompanyData data, SgRemittanceRecorded recorded)
    {
        foreach (Expense expense in recorded.Expenses)
        {
            data.Expenses.RestoreRecord(expense);
            UsdConversion.Requeue(data, expense);
        }

        SgPayrollFilingRecords records = data.SgPayrollFilings ??= new SgPayrollFilingRecords();
        if (!records.Payments.Contains(recorded.Payment))
        {
            records.Payments.Add(recorded.Payment);
        }

        foreach ((PayRun run, _) in recorded.Runs)
        {
            (run.SgRemittanceExpenseIds ??= [])[recorded.Payment.AgencyId] = recorded.Expense.Id;
        }
    }

    /// <summary>The wage month of a Singapore line, from its own figures or else the run's period.</summary>
    public static DateTime WageMonthOf(PayRun run, PayRunLine line) =>
        line.Sg is { WageMonth: var month } && month != default ? FirstOf(month) : FirstOf(run.PeriodEnd);

    private static int AgencyOrder(string agencyId) => agencyId switch
    {
        SgAgencies.Cpf => 0,
        SgAgencies.Muis => 1,
        SgAgencies.Sinda => 2,
        SgAgencies.Swda => 3,
        _ => 4,
    };

    // The due day falls in the month after the wage month, so December's comes under the next year's edition and its holidays.
    private static (SgCpfRates Cpf, List<SgPublicHoliday> Holidays) CpfRules(DateTime wageMonth, SgPayrollRateService service)
    {
        DateTime month = FirstOf(wageMonth);
        SgPayrollRateTable? edition = service.GetForDate(month);
        SgPayrollRateTable? dueEdition = service.GetForDate(month.AddMonths(1));
        SgCpfRates? cpf = edition?.Cpf ?? dueEdition?.Cpf;
        List<SgPublicHoliday> holidays = [.. (edition?.Holidays ?? []).Concat(dueEdition?.Holidays ?? [])];
        return (cpf is { DueDayOfNextMonth: > 0 } ? cpf : new SgCpfRates { DueDayOfNextMonth = DefaultDueDay }, holidays);
    }

    private static SgDue Due(CompanyData data, SgPayrollRateService service, List<Share> shares, Expense? paidBy)
    {
        Share first = shares[0];
        var byCode = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach ((string code, decimal amount) in shares.SelectMany(s => s.ByCode))
        {
            byCode[code] = byCode.GetValueOrDefault(code) + amount;
        }

        return new SgDue(first.AgencyId, first.AgencyName, first.WageMonth, shares.Sum(s => s.Amount), byCode, DueOn(first.WageMonth, service),
            paidBy == null ? null : PaymentFor(data, first, paidBy))
        {
            Runs = shares.Select(s => s.Run).Distinct().ToList(),
        };
    }

    /// <summary>The payment kept with the expense, or one read off the expense for a payment whose record is missing, so the runs never show as owed again.</summary>
    private static PayrollPayment PaymentFor(CompanyData data, Share share, Expense paidBy) =>
        data.SgPayrollFilings?.Payments.FirstOrDefault(p => p.ExpenseId == paidBy.Id)
        ?? new PayrollPayment
        {
            AgencyId = share.AgencyId,
            PeriodStart = share.WageMonth,
            PeriodEnd = share.WageMonth.AddMonths(1).AddDays(-1),
            PaidOn = paidBy.Date.Date,
            Amount = paidBy.Total,
            Reference = Blank(paidBy.ReferenceNumber),
            ExpenseId = paidBy.Id,
        };

    private static List<Share> Shares(CompanyData data)
    {
        var shares = new List<Share>();
        foreach (PayRun run in data.PayRuns)
        {
            if (run.Status == PayRunStatus.Draft || !run.Lines.Any(l => l.Sg != null))
            {
                continue;
            }

            bool reversal = run.VoidsPayRunId is { Length: > 0 };
            PayRun? original = reversal ? data.PayRuns.FirstOrDefault(r => r.Id == run.VoidsPayRunId) : null;
            var groups = run.Lines
                .Where(l => l.Sg != null)
                .SelectMany(l => l.Sg!.Statutory.Select(s => (Month: WageMonthOf(run, l), Line: s)))
                .GroupBy(x => (x.Month, x.Line.AgencyId));
            foreach (var agency in groups)
            {
                Expense? paidBy = PaidBy(data, run, agency.Key.AgencyId);

                // A voided run's unpaid amounts cancel against its reversal's, so neither is owed until the voided one was paid.
                if (paidBy == null && (run.Status == PayRunStatus.Void || (reversal && (original == null || PaidBy(data, original, agency.Key.AgencyId) == null))))
                {
                    continue;
                }

                Dictionary<string, decimal> byCode = agency
                    .GroupBy(x => SgStatutoryCodes.PaymentCode(x.Line.Code) ?? x.Line.Code, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.Sum(x => x.Line.Employee + x.Line.Employer), StringComparer.Ordinal);
                string name = agency.First().Line.AgencyName is { Length: > 0 } stored ? stored : SgAgencies.Name(agency.Key.AgencyId);
                shares.Add(new Share(run, agency.Key.AgencyId, name, agency.Key.Month, agency.Sum(x => x.Line.Employee + x.Line.Employer), byCode, paidBy));
            }
        }

        return shares;
    }

    /// <summary>The expense recording that the run's share to the body was paid, while it is still in the books.</summary>
    private static Expense? PaidBy(CompanyData data, PayRun run, string agencyId) =>
        run.SgRemittanceExpenseIds?.GetValueOrDefault(agencyId) is { Length: > 0 } id ? data.Expenses.FirstOrDefault(e => e.Id == id) : null;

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
}
