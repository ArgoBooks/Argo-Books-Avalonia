using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.DueDates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>One payment to a payroll body for one period: what the pay runs it covers owe, and once recorded, the expense that paid it.</summary>
public sealed record IndiaAgencyOwed
{
    /// <summary>Who is paid, as the statutory lines key it, such as "epfo" or "pt:MH"; "pt-own:MH" for the business's own Professional Tax.</summary>
    public required string AgencyId { get; init; }

    public required string AgencyName { get; init; }

    /// <summary>The first statutory code paid to the body, such as "pf", "tds" or "lwf:MH", which says what kind of levy it is.</summary>
    public required string Code { get; init; }

    public required DateTime PeriodStart { get; init; }

    public required DateTime PeriodEnd { get; init; }

    /// <summary>The day it must be paid by, or null when the rates give no date.</summary>
    public DateTime? Due { get; init; }

    /// <summary>False when the due date was not read on an official page.</summary>
    public bool DueChecked { get; init; } = true;

    /// <summary>What the payment is when the state's return goes with it, as Maharashtra's Professional Tax is paid with Form III.</summary>
    public IndiaDueTask Task { get; init; } = IndiaDueTask.Pay;

    public required decimal Amount { get; init; }

    /// <summary>The part taken from employees' pay.</summary>
    public decimal Employee { get; init; }

    /// <summary>The part the business pays on top of pay.</summary>
    public decimal Employer { get; init; }

    /// <summary>Each statutory code's part of the amount, such as PF, pension, EDLI and the admin charge for EPFO.</summary>
    public IReadOnlyDictionary<string, decimal> ByCode { get; init; } = new Dictionary<string, decimal>();

    /// <summary>The pay runs whose amounts the payment clears; empty for the business's own Professional Tax.</summary>
    public IReadOnlyList<PayRun> Runs { get; init; } = [];

    /// <summary>The expense that paid it, or null while it is owed.</summary>
    public Expense? PaidBy { get; init; }

    /// <summary>The receipt details recorded with the payment, when it was recorded in Argo Books.</summary>
    public IndiaStatutoryPayment? Payment { get; init; }

    /// <summary>For salary TDS, the challan recorded for the month, which Form 138 quotes.</summary>
    public IndiaSalaryTdsChallan? Challan { get; init; }

    public bool IsPaid => PaidBy != null;

    /// <summary>The state's code for Professional Tax and the Labour Welfare Fund, else null.</summary>
    public string? State =>
        Code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal) ? Code[IndiaStatutoryCodes.ProfessionalTaxPrefix.Length..]
        : Code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal) ? Code[IndiaStatutoryCodes.LabourWelfareFundPrefix.Length..]
        : Code.StartsWith(IndiaRemittances.OwnProfessionalTaxPrefix, StringComparison.Ordinal) ? Code[IndiaRemittances.OwnProfessionalTaxPrefix.Length..]
        : null;

    /// <summary>The kind of payment, which orders the Record what you paid window: PF, ESI, TDS, welfare fund, Professional Tax, then the business's own.</summary>
    public int KindOrder => IndiaRemittances.KindOrder(Code);
}

/// <summary>What a payment's receipt says, as typed in Record what you paid.</summary>
/// <param name="Reference">The TRRN, ESIC challan number or state receipt number; null when none was entered.</param>
/// <param name="BsrCode">For salary TDS, the bank branch's seven-digit BSR code.</param>
/// <param name="ChallanSerial">For salary TDS, the challan's serial number of up to five digits.</param>
public sealed record IndiaPaymentDetails(DateTime PaidOn, string? Reference, string? BsrCode = null, string? ChallanSerial = null);

/// <summary>One payment <see cref="IndiaRemittances.Record"/> made, with what it changed, so it can be undone.</summary>
/// <param name="Payment">The receipt kept for a payment to EPFO, ESIC or a state; null for salary TDS, whose challan is kept instead.</param>
/// <param name="ReplacedChallan">The month's challan recorded before, which the new one took the place of.</param>
public sealed record IndiaRemittanceRecorded(
    Expense Expense, IndiaStatutoryPayment? Payment, IndiaSalaryTdsChallan? Challan, IndiaSalaryTdsChallan? ReplacedChallan, string AgencyId, IReadOnlyList<PayRun> Runs);

/// <summary>What an Indian company owes EPFO, ESIC, the Income Tax Department and the states for its pay runs, and recording that it paid them.</summary>
public static class IndiaRemittances
{
    public const string OwnProfessionalTaxPrefix = "pt-own:";

    /// <summary>The id the business's own Professional Tax in a state is paid under, such as "pt-own:MH".</summary>
    public static string OwnProfessionalTax(string state) => OwnProfessionalTaxPrefix + state.Trim().ToUpperInvariant();

    public static int KindOrder(string code) => code switch
    {
        IndiaStatutoryCodes.ProvidentFund or IndiaStatutoryCodes.Pension or IndiaStatutoryCodes.Edli or IndiaStatutoryCodes.PfAdmin => 0,
        IndiaStatutoryCodes.Esi => 1,
        IndiaStatutoryCodes.Tds => 2,
        _ when code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal) => 3,
        _ when code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal) => 4,
        _ when code.StartsWith(OwnProfessionalTaxPrefix, StringComparison.Ordinal) => 5,
        _ => 6,
    };

    /// <summary>One run's amounts for one body.</summary>
    private sealed record Share(PayRun Run, IndiaRunDue Due, decimal Employee, decimal Employer, Dictionary<string, decimal> ByCode, Expense? PaidBy)
    {
        public decimal Amount => Employee + Employer;
    }

    /// <summary>Every payment the pay runs make up, unpaid ones grouped by body and due date and paid ones by their expense, in the window's order.</summary>
    /// <param name="tables">The rate edition for a pay date, which gives the states' due dates.</param>
    /// <param name="asOf">Only runs paid by this day; null takes every recorded run.</param>
    public static List<IndiaAgencyOwed> ForRuns(CompanyData data, Func<DateTime, IndiaPayrollRateTable?> tables, DateTime? asOf = null)
    {
        List<Share> shares = Shares(data, tables, asOf);
        var result = new List<IndiaAgencyOwed>();

        foreach (IGrouping<string, Share> paid in shares.Where(s => s.PaidBy != null).GroupBy(s => s.PaidBy!.Id))
        {
            result.Add(Owed(data, paid.ToList(), paid.First().PaidBy));
        }

        foreach (IGrouping<string, Share> agency in shares.Where(s => s.PaidBy == null).GroupBy(s => s.Due.AgencyId, StringComparer.OrdinalIgnoreCase))
        {
            // A credit from a voided run that was already paid comes off a state's next payment, and one larger than that payment carries on to the next.
            var held = new List<Share>();
            bool monthly = IsPaidByTheMonth(agency.Key);
            foreach (IGrouping<DateTime, Share> payment in agency.GroupBy(s => s.Due.Due ?? s.Due.PeriodEnd).OrderBy(g => g.Key))
            {
                // EPFO and ESIC make each month's challan from that month's upload, and Form 138 quotes each month's TDS challan, so a credit stays with its own month.
                if (monthly)
                {
                    held = [];
                }

                held.AddRange(payment);
                if (held.Sum(s => s.Amount) <= 0m)
                {
                    continue;
                }

                result.Add(Owed(data, held, null));
                held = [];
            }
        }

        return Sorted(result);
    }

    /// <summary>The business's own Professional Tax for each state it has staff in, for the tax year holding the day and last year's, with the payment that paid it.</summary>
    public static List<IndiaAgencyOwed> OwnProfessionalTax(CompanyData data, DateTime day, Func<DateTime, IndiaPayrollRateTable?> tables)
    {
        var result = new List<IndiaAgencyOwed>();
        IndiaStateLevySetup levies = data.Settings.Company.IndiaPayroll?.StateLevies ?? new IndiaStateLevySetup();
        Dictionary<string, int> staff = IndiaWorkStates.Staff(data);
        foreach (DateTime year in OwnTaxYears(data, day, day))
        {
            if (tables(year) is { } table)
            {
                result.AddRange(OwnProfessionalTax(data, year, table, levies, staff));
            }
        }

        return result;
    }

    /// <summary>The tax years whose own Professional Tax shows: last year's for a company that ran India payroll in it, so an unpaid one stays until paid, then this year's on.</summary>
    public static IEnumerable<DateTime> OwnTaxYears(CompanyData data, DateTime day, DateTime until)
    {
        DateTime year = IndiaFinancialYear.StartOf(day);
        DateTime last = year.AddYears(-1);
        if (data.PayRuns.Any(r => IndiaPayrollService.Stands(r) && r.Lines.Any(l => l.India != null) && IndiaFinancialYear.StartOf(r.PeriodEnd) == last))
        {
            yield return last;
        }

        for (; year <= until; year = year.AddYears(1))
        {
            yield return year;
        }
    }

    private static List<IndiaAgencyOwed> OwnProfessionalTax(CompanyData data, DateTime year, IndiaPayrollRateTable table, IndiaStateLevySetup levies,
        Dictionary<string, int> staff)
    {
        var result = new List<IndiaAgencyOwed>();
        foreach (string state in IndiaWorkStates.Of(data).Where(s => !levies.ProfessionalTaxOff.Contains(s, StringComparer.OrdinalIgnoreCase)))
        {
            if (table.ProfessionalTaxFor(state, year) is not { Levied: true, BusinessOwnTax: { } business })
            {
                continue;
            }

            IndiaStatutoryPayment? payment = OwnTaxPayment(data, state, year);
            decimal amount = payment?.Amount ?? business.AmountFor(staff.GetValueOrDefault(state), levies.BusinessKind, levies.Turnover);
            if (amount <= 0m)
            {
                continue;
            }

            string id = OwnProfessionalTax(state);
            result.Add(new IndiaAgencyOwed
            {
                AgencyId = id,
                AgencyName = $"{RegionCodes.NameOf("India", state)} {business.Name}",
                Code = id,
                PeriodStart = year,
                PeriodEnd = IndiaFinancialYear.EndOf(year),
                Due = business.DueDate(year),
                DueChecked = business.Due.Checked,
                Amount = amount,
                Employer = amount,
                PaidBy = payment == null ? null : data.Expenses.FirstOrDefault(e => e.Id == payment.ExpenseId),
                Payment = payment,
            });
        }

        return result;
    }

    /// <summary>The recorded payment of the business's own Professional Tax in a state for the tax year holding the day, while its expense is still in the books.</summary>
    public static IndiaStatutoryPayment? OwnTaxPayment(CompanyData data, string state, DateTime day)
    {
        string id = OwnProfessionalTax(state);
        DateTime year = IndiaFinancialYear.StartOf(day);
        return data.IndiaPayrollFilings?.Payments.FirstOrDefault(p =>
            string.Equals(p.AgencyId, id, StringComparison.OrdinalIgnoreCase) && p.PeriodStart.Date == year
            && data.Expenses.Any(e => e.Id == p.ExpenseId));
    }

    /// <summary>What a state's Professional Tax will still take from pay before its period ends, on each employee's salary now.</summary>
    public static decimal ProfessionalTaxStillToTake(CompanyData data, IndiaAgencyOwed owed, Func<DateTime, IndiaPayrollRateTable?> tables)
    {
        if (owed.IsPaid || owed.State is not { } state || !owed.Code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal)
            || owed.Runs.Count == 0)
        {
            return 0m;
        }

        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        DateTime last = owed.Runs.Max(r => r.PeriodEnd);
        var engine = new IndiaPayrollEngine();
        decimal total = 0m;
        for (DateTime month = new DateTime(last.Year, last.Month, 1).AddMonths(1); month <= owed.PeriodEnd; month = month.AddMonths(1))
        {
            DateTime end = month.AddMonths(1).AddDays(-1);
            if (tables(end) is not { } table)
            {
                break;
            }

            Dictionary<string, int> staff = IndiaStateLevyRun.StaffByState(data, end);
            foreach (Employee employee in data.Employees.Where(e => e.India != null && Employed(e, month, end)))
            {
                PayRunLine line = IndiaPayrollService.NewLine(employee);
                var input = new IndiaPayInput(employee, line, end, month, end, table, []) { Setup = setup, StaffByState = staff };
                if (!string.Equals(IndiaStateLevies.WorkState(input), state, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                total += engine.Calculate(input).Statutory
                    .Where(s => string.Equals(s.AgencyId, owed.AgencyId, StringComparison.OrdinalIgnoreCase))
                    .Sum(s => s.Employee + s.Employer);
            }
        }

        return total;
    }

    /// <summary>Whether the body is paid month by month, each month on its own challan: EPFO, ESIC and the Income Tax Department.</summary>
    public static bool IsPaidByTheMonth(string agencyId) =>
        agencyId is IndiaStatutoryCodes.Epfo or IndiaStatutoryCodes.Esic or IndiaStatutoryCodes.IncomeTax;

    private static bool Employed(Employee employee, DateTime start, DateTime end) =>
        (employee.StartDate is not { } joined || joined.Date <= end) && (employee.EndDate is not { } left || left.Date >= start);

    /// <summary>Records paying <paramref name="owed"/>: an expense on the day it was paid, the receipt or challan details, and each run's share marked as paid.</summary>
    public static IndiaRemittanceRecorded Record(CompanyData data, IndiaAgencyOwed owed, IndiaPaymentDetails details)
    {
        string currency = string.IsNullOrWhiteSpace(data.Settings.Localization.Currency) ? "INR" : data.Settings.Localization.Currency;
        bool own = owed.Code.StartsWith(OwnProfessionalTaxPrefix, StringComparison.Ordinal);
        string notes = own
            ? $"The business's own {owed.AgencyName} for {IndiaFinancialYear.NameOf(owed.PeriodStart)}."
            : $"Deductions from pay and employer contributions for pay runs {string.Join(", ", owed.Runs.Select(r => r.Id))}.";
        Expense expense = TransactionFactory.CreateExpense(data, new TransactionDraft(
            Date: details.PaidOn.Date,
            Description: own ? owed.AgencyName : $"Payroll remittance - {owed.AgencyName}",
            Total: owed.Amount,
            CounterpartyId: null,
            Notes: notes,
            OriginalCurrency: currency));
        expense.ReferenceNumber = ReferenceText(details);
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, details.PaidOn.Date));
        data.Expenses.Add(expense);

        IndiaStatutoryPayment? payment = null;
        IndiaSalaryTdsChallan? challan = null;
        IndiaSalaryTdsChallan? replaced = null;
        if (owed.AgencyId == IndiaStatutoryCodes.IncomeTax)
        {
            // A challan typed in before any of the month's tax was recorded as paid is this payment's, so the payment's challan takes its place.
            bool monthPaid = data.PayRuns.Any(r => MonthOf(r.PayDate) == MonthOf(owed.PeriodStart) && PaidBy(data, r, IndiaStatutoryCodes.IncomeTax) != null);
            replaced = monthPaid ? null : IndiaSalaryTdsReturns.EnteredChallan(data, owed.PeriodStart);
            if (replaced != null)
            {
                IndiaSalaryTdsReturns.RemoveChallan(data, replaced);
            }

            challan = IndiaSalaryTdsReturns.RecordChallan(data, new IndiaSalaryTdsChallan
            {
                Month = owed.PeriodStart,
                PaidOn = details.PaidOn.Date,
                BsrCode = details.BsrCode,
                ChallanNumber = details.ChallanSerial,
                Interest = replaced?.Interest ?? 0m,
                ExpenseId = expense.Id,
                Amount = owed.Amount,
            });
        }
        else
        {
            payment = new IndiaStatutoryPayment
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                AgencyId = owed.AgencyId,
                PeriodStart = owed.PeriodStart,
                PeriodEnd = owed.PeriodEnd,
                PaidOn = details.PaidOn.Date,
                Amount = owed.Amount,
                Reference = Blank(details.Reference),
                ExpenseId = expense.Id,
            };
            IndiaSalaryTdsReturns.Records(data).Payments.Add(payment);
        }

        foreach (PayRun run in owed.Runs)
        {
            (run.IndiaRemittanceExpenseIds ??= [])[owed.AgencyId] = expense.Id;
        }

        return new IndiaRemittanceRecorded(expense, payment, challan, replaced, owed.AgencyId, owed.Runs);
    }

    /// <summary>Takes back what <see cref="Record"/> recorded.</summary>
    public static void Undo(CompanyData data, IndiaRemittanceRecorded recorded)
    {
        data.Expenses.RemoveRecord(recorded.Expense);
        UsdConversion.Set(data, UsdConversion.KeyOf(recorded.Expense), null);
        if (recorded.Payment is { } payment)
        {
            data.IndiaPayrollFilings?.Payments.RemoveAll(p => p.Id == payment.Id);
        }

        if (recorded.Challan is { } challan)
        {
            IndiaSalaryTdsReturns.RemoveChallan(data, challan);
            if (recorded.ReplacedChallan is { } replaced)
            {
                IndiaSalaryTdsReturns.RecordChallan(data, replaced);
            }
        }

        IndiaSalaryTdsReturns.Tidy(data);

        foreach (PayRun run in recorded.Runs)
        {
            if (run.IndiaRemittanceExpenseIds?.GetValueOrDefault(recorded.AgencyId) == recorded.Expense.Id)
            {
                run.IndiaRemittanceExpenseIds.Remove(recorded.AgencyId);
            }

            if (run.IndiaRemittanceExpenseIds is { Count: 0 })
            {
                run.IndiaRemittanceExpenseIds = null;
            }
        }
    }

    /// <summary>Puts back what <see cref="Undo"/> took back.</summary>
    public static void Redo(CompanyData data, IndiaRemittanceRecorded recorded)
    {
        data.Expenses.RestoreRecord(recorded.Expense);
        UsdConversion.Requeue(data, recorded.Expense);
        if (recorded.Payment is { } payment)
        {
            IndiaSalaryTdsReturns.Records(data).Payments.Add(payment);
        }

        if (recorded.Challan is { } challan)
        {
            if (recorded.ReplacedChallan is { } replaced)
            {
                IndiaSalaryTdsReturns.RemoveChallan(data, replaced);
            }

            IndiaSalaryTdsReturns.RecordChallan(data, challan);
        }

        foreach (PayRun run in recorded.Runs)
        {
            (run.IndiaRemittanceExpenseIds ??= [])[recorded.AgencyId] = recorded.Expense.Id;
        }
    }

    /// <summary>The receipt details as the expense's reference shows them, such as "BSR 0510308 · Challan 00412".</summary>
    public static string ReferenceText(IndiaPaymentDetails details)
    {
        var parts = new List<string>();
        if (Blank(details.BsrCode) is { } bsr)
        {
            parts.Add($"BSR {bsr}");
        }

        if (Blank(details.ChallanSerial) is { } serial)
        {
            parts.Add($"Challan {serial}");
        }

        if (Blank(details.Reference) is { } reference)
        {
            parts.Add(reference);
        }

        return string.Join(" · ", parts);
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static DateTime MonthOf(DateTime date) => new(date.Year, date.Month, 1);

    /// <summary>The expense recording that the run's share to the body was paid, while it is still in the books.</summary>
    private static Expense? PaidBy(CompanyData data, PayRun run, string agencyId) =>
        run.IndiaRemittanceExpenseIds?.GetValueOrDefault(agencyId) is { Length: > 0 } id ? data.Expenses.FirstOrDefault(e => e.Id == id) : null;

    private static List<Share> Shares(CompanyData data, Func<DateTime, IndiaPayrollRateTable?> tables, DateTime? asOf)
    {
        var shares = new List<Share>();
        foreach (PayRun run in data.PayRuns)
        {
            if (run.Status == PayRunStatus.Draft || !run.Lines.Any(l => l.India != null) || (asOf is { } day && run.PayDate.Date > day.Date))
            {
                continue;
            }

            bool reversal = run.VoidsPayRunId is { Length: > 0 };
            PayRun? original = reversal ? data.PayRuns.FirstOrDefault(r => r.Id == run.VoidsPayRunId) : null;
            foreach (IndiaRunDue due in IndiaPayrollDues.For(data, run, tables(run.PayDate)))
            {
                Expense? paidBy = PaidBy(data, run, due.AgencyId);

                // A voided run's unpaid amounts cancel against its reversal's, so neither is owed until the voided one was paid.
                if (paidBy == null && (run.Status == PayRunStatus.Void || (reversal && (original == null || PaidBy(data, original, due.AgencyId) == null))))
                {
                    continue;
                }

                List<IndiaStatutoryLine> lines = run.Lines
                    .SelectMany(l => l.India?.Statutory ?? [])
                    .Where(s => string.Equals(s.AgencyId, due.AgencyId, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                Dictionary<string, decimal> byCode = lines.GroupBy(s => s.Code).ToDictionary(g => g.Key, g => g.Sum(s => s.Employee + s.Employer));
                shares.Add(new Share(run, due, lines.Sum(s => s.Employee), lines.Sum(s => s.Employer), byCode, paidBy));
            }
        }

        return shares;
    }

    private static IndiaAgencyOwed Owed(CompanyData data, IReadOnlyList<Share> shares, Expense? paidBy)
    {
        Share first = shares.Where(s => s.Amount > 0m).DefaultIfEmpty(shares[0]).First();
        var byCode = new Dictionary<string, decimal>();
        foreach ((string code, decimal amount) in shares.SelectMany(s => s.ByCode))
        {
            byCode[code] = byCode.GetValueOrDefault(code) + amount;
        }

        return new IndiaAgencyOwed
        {
            AgencyId = first.Due.AgencyId,
            AgencyName = first.Due.AgencyName,
            Code = first.Due.Code,
            PeriodStart = shares.Min(s => s.Due.PeriodStart),
            PeriodEnd = shares.Max(s => s.Due.PeriodEnd),
            Due = shares.Where(s => s.Amount > 0m).Select(s => s.Due.Due).Where(d => d != null).DefaultIfEmpty(first.Due.Due).Max(),
            DueChecked = shares.All(s => s.Due.Checked),
            Task = first.Due.Task,
            Amount = shares.Sum(s => s.Amount),
            Employee = shares.Sum(s => s.Employee),
            Employer = shares.Sum(s => s.Employer),
            ByCode = byCode,
            Runs = shares.Select(s => s.Run).Distinct().ToList(),
            PaidBy = paidBy,
            Payment = paidBy == null ? null : data.IndiaPayrollFilings?.Payments.FirstOrDefault(p => p.ExpenseId == paidBy.Id),
            Challan = first.Due.AgencyId != IndiaStatutoryCodes.IncomeTax ? null
                : paidBy == null ? IndiaSalaryTdsReturns.EnteredChallan(data, first.Due.PeriodStart)
                : IndiaSalaryTdsReturns.PaidWith(data, first.Due.PeriodStart, paidBy.Id),
        };
    }

    private static List<IndiaAgencyOwed> Sorted(IEnumerable<IndiaAgencyOwed> owed) =>
        owed.OrderBy(o => o.KindOrder)
            .ThenBy(o => o.State ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(o => o.AgencyId, StringComparer.Ordinal)
            .ThenBy(o => o.PeriodStart)
            .ThenBy(o => o.IsPaid ? 0 : 1)
            .ToList();
}
