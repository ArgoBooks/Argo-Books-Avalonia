using System.Runtime.CompilerServices;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>An employee's pay the engine refused, with their name kept apart from the refusal so the window can translate the refusal as a whole.</summary>
public sealed class ZaEmployeePayRefusedException(string employeeName, string refusal)
    : ZaPayrollNotSupportedException($"{employeeName} ({refusal.TrimEnd('.')})")
{
    public string EmployeeName { get; } = employeeName;

    /// <summary>The engine's whole message, one of <see cref="ZaPayRefusals"/> or another worded refusal.</summary>
    public string Refusal { get; } = refusal;
}

/// <summary>Puts a South African pay run together on the edition covering its pay date, puts the Employment Tax Incentive on it as it is approved, and records or voids it like the Canadian one.</summary>
public sealed class ZaPayrollService(IZaPayrollCalculator? calculator = null, ZaPayrollRateService? rates = null)
{
    private static readonly ConditionalWeakTable<PayRunLine, IReadOnlyList<ZaPayNote>> LineNotes = new();

    private static readonly ConditionalWeakTable<PayRun, FinalPayMark> FinalPays = new();

    private readonly IZaPayrollCalculator _calculator = calculator ?? new ZaPayrollEngine();
    private readonly PayrollService _shared = new();

    /// <summary>The instance the app shares, on the shared rates.</summary>
    public static ZaPayrollService Shared { get; } = new();

    private ZaPayrollRateService Rates => rates ?? ZaPayrollRateService.Shared;

    private sealed record FinalPayMark(string EmployeeId, DateTime LastDay);

    #region Periods

    /// <summary>The period after the last one paid to the frequency's staff, and its pay date moved off a weekend or public holiday; with nothing paid yet, the period paid on or after today.</summary>
    public (DateTime Start, DateTime End, DateTime PayDate) NextPeriod(CompanyData data, PayFrequency frequency)
    {
        ZaPayrollSetup setup = Setup(data);
        DateTime today = DateTime.Today;
        DateTime after = LastPeriodEnd(data, frequency)
                         ?? (frequency == PayFrequency.Monthly ? new DateTime(today.Year, today.Month, 1).AddDays(-1) : today.AddDays(-1));
        return PeriodFor(ZaPayDays.NextNominalPayDay(after, frequency, setup), frequency, setup);
    }

    /// <summary>The period that closes on a pay day setup names, before any move, and the pay date it moves to.</summary>
    public (DateTime Start, DateTime End, DateTime PayDate) PeriodFor(DateTime nominalPayDay, PayFrequency frequency, ZaPayrollSetup setup)
    {
        IReadOnlyCollection<DateTime> holidays = Rates.GetForDate(nominalPayDay)?.HolidayDates ?? [];
        DateTime nominal = nominalPayDay.Date;
        switch (frequency)
        {
            case PayFrequency.Monthly:
                DateTime first = new(nominal.Year, nominal.Month, 1);
                return (first, first.AddMonths(1).AddDays(-1),
                    ZaPayDays.MonthlyPayDate(nominal.Year, nominal.Month, setup.MonthlyPayDay, holidays, setup.PayDayMoves));
            case PayFrequency.Weekly:
                (DateTime weekStart, DateTime weekEnd) = ZaPayDays.WeekEnding(nominal);
                return (weekStart, weekEnd, ZaPayDays.Move(nominal, holidays, setup.PayDayMoves));
            case PayFrequency.Biweekly:
                (DateTime fortnightStart, DateTime fortnightEnd) = ZaPayDays.FortnightEnding(nominal);
                return (fortnightStart, fortnightEnd, ZaPayDays.Move(nominal, holidays, setup.PayDayMoves));
            default:
                throw new ZaPayrollNotSupportedException(ZaPayRefusals.TwiceMonthly);
        }
    }

    /// <summary>The pay frequencies that have staff, monthly first, then weekly and fortnightly.</summary>
    public IReadOnlyList<PayFrequency> FrequenciesWithStaff(CompanyData data)
    {
        HashSet<PayFrequency> used = data.Employees.Where(e => !e.IsArchived && e.Za?.Leaving == null).Select(e => e.PayFrequency).ToHashSet();
        return new[] { PayFrequency.Monthly, PayFrequency.Weekly, PayFrequency.Biweekly }.Where(used.Contains).ToList();
    }

    // A final pay covers the leaver's whole period, so it says nothing about where the other staff's pay has reached.
    private static DateTime? LastPeriodEnd(CompanyData data, PayFrequency frequency) =>
        data.PayRuns
            .Where(r => Stands(r) && r.Lines.Any(l => l.Za?.Frequency == frequency && !LeftBy(data, l.EmployeeId, r.PeriodEnd)))
            .Select(r => (DateTime?)r.PeriodEnd.Date)
            .Max();

    private static bool LeftBy(CompanyData data, string employeeId, DateTime day) =>
        data.Employees.FirstOrDefault(e => e.Id == employeeId) is { } employee && LastDayOf(employee) is { } last && last.Date <= day.Date;

    #endregion

    #region Drafts

    /// <summary>A draft with a line for each employee of the frequency employed in the period, worked out on the edition covering the pay date.</summary>
    public PayRun CreateDraft(CompanyData data, PayFrequency frequency, DateTime periodStart, DateTime periodEnd, DateTime payDate)
    {
        ZaPayrollRateTable edition = EditionFor(payDate);
        var run = new PayRun
        {
            Id = new IdGenerator(data).NextPayRunId(),
            PayDate = payDate.Date,
            PeriodStart = periodStart.Date,
            PeriodEnd = periodEnd.Date,
            RateEditionId = edition.EditionId,
            Status = PayRunStatus.Draft,
        };

        foreach (Employee employee in data.Employees.Where(e => !e.IsArchived && e.PayFrequency == frequency && EmployedIn(e, periodStart, periodEnd) && !FinalPayApproved(data, e)))
        {
            run.Lines.Add(NewLine(employee, frequency));
        }

        Recalculate(data, run);
        return run;
    }

    /// <summary>A line with nothing typed yet; hourly staff start with their usual hours for the period.</summary>
    public static PayRunLine NewLine(Employee employee, PayFrequency frequency)
    {
        int periods = ZaTaxYear.PeriodsInYear(frequency);
        var za = new ZaPayLine { Frequency = frequency, PeriodsInYear = periods };
        if (employee.PayType == PayType.Hourly && employee.StandardHoursPerWeek is decimal hours && hours > 0m)
            za.Entries.OrdinaryHours = Math.Round(hours * 52m / periods, 2, MidpointRounding.AwayFromZero);

        return new PayRunLine
        {
            EmployeeId = employee.Id,
            EmployeeName = employee.Name,
            Province = string.Empty,
            PayPeriodsPerYear = periods,
            Za = za,
        };
    }

    /// <summary>Works every line of a draft out again from what was typed on it. Only a draft changes.</summary>
    public void Recalculate(CompanyData data, PayRun run)
    {
        if (run.Status != PayRunStatus.Draft)
            return;

        ZaPayrollRateTable edition = EditionFor(run.PayDate);
        run.RateEditionId = edition.EditionId;
        try
        {
            Recalculate(data, run, edition);
        }
        catch (Exception ex) when (ex is not ZaPayrollNotSupportedException)
        {
            // A downloaded or cached edition the engine can't use falls back to the copy built into the app, so a damaged download can't stop a pay run.
            if (Rates.GetEmbedded(edition.EditionId) is not { } embedded || ReferenceEquals(embedded, edition))
                throw;

            Recalculate(data, run, embedded);
            Rates.FallBackToEmbedded(edition);
        }
    }

    private void Recalculate(CompanyData data, PayRun run, ZaPayrollRateTable edition)
    {
        ZaPayrollSetup setup = Setup(data);
        FinalPays.TryGetValue(run, out FinalPayMark? mark);
        foreach (PayRunLine line in run.Lines)
        {
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            if (employee == null)
                continue;

            ZaPayLine za = line.Za ??= new ZaPayLine { Frequency = employee.PayFrequency, PeriodsInYear = ZaTaxYear.PeriodsInYear(employee.PayFrequency) };
            MileagePayback.FillLine(data, run, line);

            // The engine pro-rates a leaver's pay to their last day, which a final pay being drafted hasn't written on the employee yet.
            DateTime? endDate = employee.EndDate;
            bool marked = mark != null && mark.EmployeeId == employee.Id;
            if (marked)
                employee.EndDate = mark!.LastDay;

            ZaPayResult result;
            try
            {
                List<PayRunLine> earlier = EarlierThisTaxYear(data, employee.Id, run);
                var input = new ZaPayInput(
                    employee, setup, za.Frequency, run.PeriodStart, run.PeriodEnd, run.PayDate, za.Entries,
                    earlier, EarlierThisMonth(data, employee.Id, run), Kilometres(data, line), line.Mileage,
                    LastDayOf(employee) is { } last && last.Date <= run.PeriodEnd.Date, edition, EditionsOf(data, run, earlier))
                {
                    LoanBalances = LoanBalances(data, employee, run),
                };
                result = _calculator.Calculate(input);
            }
            catch (ZaPayrollNotSupportedException ex) when (ex is not ZaEmployeePayRefusedException)
            {
                throw new ZaEmployeePayRefusedException(employee.Name, ex.Message);
            }
            finally
            {
                if (marked)
                    employee.EndDate = endDate;
            }

            line.Za = result.Line;
            line.GrossPay = result.GrossPay;
            line.NetPay = result.NetPay;
            line.BasePay = result.Line.Items.Where(i => i.Kind is ZaPayItemKind.Salary or ZaPayItemKind.Wages).Sum(i => i.Amount);
            line.HoursWorked = employee.PayType == PayType.Hourly ? result.Line.OrdinaryHours : 0m;
            LineNotes.AddOrUpdate(line, result.Notes);
        }
    }

    /// <summary>The "Worth knowing" sentences the line's pay gave when it was last worked out.</summary>
    public static IReadOnlyList<ZaPayNote> NotesFor(PayRunLine line) => LineNotes.TryGetValue(line, out IReadOnlyList<ZaPayNote>? notes) ? notes : [];

    /// <summary>Marks a draft as the employee's final pay ending on the day, so working it out again keeps the whole tax period's calculation.</summary>
    internal static void MarkFinalPay(PayRun run, string employeeId, DateTime lastDay) => FinalPays.AddOrUpdate(run, new FinalPayMark(employeeId, lastDay.Date));

    /// <summary>The employee's lines from the other runs that still stand, paid in the same tax year on or before this run's pay date.</summary>
    public static List<PayRunLine> EarlierThisTaxYear(CompanyData data, string employeeId, PayRun run)
    {
        int taxYear = ZaTaxYear.For(run.PayDate);
        return RecordedBefore(data, employeeId, run, r => ZaTaxYear.For(r.PayDate) == taxYear);
    }

    /// <summary>The employee's lines from the other runs that still stand, paid in the same calendar month on or before this run's pay date, which share UIF's monthly ceiling.</summary>
    public static List<PayRunLine> EarlierThisMonth(CompanyData data, string employeeId, PayRun run) =>
        RecordedBefore(data, employeeId, run, r => r.PayDate.Year == run.PayDate.Year && r.PayDate.Month == run.PayDate.Month);

    private static List<PayRunLine> RecordedBefore(CompanyData data, string employeeId, PayRun run, Func<PayRun, bool> also) =>
        RecordedRunsBefore(data, run)
            .Where(also)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employeeId && l.Za != null))
            .ToList();

    // A voided run and its reversal share a pay date and cancel each other, so leaving both out keeps the count of pays right.
    private static IEnumerable<PayRun> RecordedRunsBefore(CompanyData data, PayRun run) =>
        data.PayRuns
            .Where(r => r != run && Stands(r) && r.PayDate.Date <= run.PayDate.Date)
            .OrderBy(r => r.PayDate);

    /// <summary>Each of the employee's staff loans owing at the start of the run's period: what was lent less every repayment recorded before it, in any tax year.</summary>
    public static Dictionary<string, decimal> LoanBalances(CompanyData data, Employee employee, PayRun run)
    {
        List<ZaRecovery> repaid = RecordedRunsBefore(data, run)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Id && l.Za != null))
            .SelectMany(l => l.Za!.Recoveries)
            .Where(r => r.Code == ZaRecovery.LoanCode)
            .ToList();
        return (employee.Za?.Loans ?? [])
            .GroupBy(l => l.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => Math.Max(0m, g.Sum(l => l.Amount) - repaid.Where(r => r.LoanId == g.Key).Sum(r => r.Amount)), StringComparer.Ordinal);
    }

    private List<ZaPayrollRateTable> EditionsOf(CompanyData data, PayRun run, List<PayRunLine> earlier)
    {
        HashSet<PayRunLine> lines = [.. earlier];
        return data.PayRuns
            .Where(r => r != run && r.Lines.Any(lines.Contains))
            .Select(r => r.RateEditionId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(Rates.GetEdition)
            .OfType<ZaPayrollRateTable>()
            .ToList();
    }

    // Trips are logged in the company's own unit, and SARS's rate is per kilometre.
    private static decimal Kilometres(CompanyData data, PayRunLine line)
    {
        decimal distance = line.MileageTrips
            .Select(p => data.Trips.FirstOrDefault(t => t.Id == p.TripId)?.Distance ?? 0m)
            .Sum();
        return MileageLog.Convert(distance, MileageLog.UnitFor(data), DistanceUnit.Kilometres);
    }

    #endregion

    #region Recording

    /// <summary>Puts the month's Employment Tax Incentive on the draft, then locks it and records one wage expense per employee; the run is added to the company first when it isn't there yet.</summary>
    public IReadOnlyList<Expense> ApproveAndRecord(CompanyData data, PayRun run)
    {
        if (run.Status != PayRunStatus.Draft)
            return [];

        if (!data.PayRuns.Contains(run))
            data.PayRuns.Add(run);

        ZaEtiOnRuns.Apply(data, run, Rates.GetForDate);
        return _shared.ApproveAndRecord(data, run);
    }

    /// <summary>Voids an approved run with a reversal whose South African figures are the run's own negated, its ETI line settling the month's incentive and a final pay's leaving taken back, or null when the run isn't approved.</summary>
    public PayRun? Void(CompanyData data, PayRun run)
    {
        PayRun? reversal = _shared.Void(data, run);
        if (reversal == null)
            return null;

        // The reversal copies the lines in order, so each one takes the negated South African part of its original.
        for (int i = 0; i < run.Lines.Count; i++)
        {
            if (run.Lines[i].Za is { } za)
                reversal.Lines[i].Za = Negate(za);
        }

        // The ETI line settles the month's incentive on the line that held the run's own, so each reversed line still mirrors its original.
        decimal eti = ZaEtiOnRuns.AmountFor(data, reversal, Rates.GetForDate);
        PayrollStatutoryLine? own = reversal.Lines.SelectMany(l => l.Za?.Statutory ?? []).FirstOrDefault(s => s.Code == ZaStatutoryCodes.Eti);
        if (own == null || eti == 0m)
            ZaEtiOnRuns.Apply(data, reversal, Rates.GetForDate);
        else
            own.Employer = eti;

        ZaFinalPay.TakeBackLeaving(data, run);
        return reversal;
    }

    private static ZaPayLine Negate(ZaPayLine za) => new()
    {
        Statutory = za.Statutory.Select(s => s.Negated()).ToList(),
        Frequency = za.Frequency,
        PeriodsInYear = za.PeriodsInYear,
        TaxYear = za.TaxYear,
        Period = za.Period,
        Items = za.Items.Select(i => new ZaPayItem
        {
            Code = i.Code,
            Kind = i.Kind,
            Name = i.Name,
            Hours = -i.Hours,
            Rate = i.Rate,
            Amount = -i.Amount,
            Taxable = -i.Taxable,
            InGross = i.InGross,
            CoversPeriods = i.CoversPeriods,
        }).ToList(),
        Recoveries = za.Recoveries.Select(r => new ZaRecovery { Code = r.Code, LoanId = r.LoanId, Name = r.Name, Amount = -r.Amount }).ToList(),
        Tax = za.Tax with
        {
            Remuneration = -za.Tax.Remuneration,
            Irregular = -za.Tax.Irregular,
            RetirementContributions = -za.Tax.RetirementContributions,
            RetirementDeduction = -za.Tax.RetirementDeduction,
            Balance = -za.Tax.Balance,
            AnnualEquivalent = -za.Tax.AnnualEquivalent,
            AnnualTax = -za.Tax.AnnualTax,
            PeriodTax = -za.Tax.PeriodTax,
            IrregularTax = -za.Tax.IrregularTax,
            TaxBeforeCredits = -za.Tax.TaxBeforeCredits,
            MedicalCredit = -za.Tax.MedicalCredit,
            AdditionalMedicalCredit = -za.Tax.AdditionalMedicalCredit,
            MedicalCreditUsed = -za.Tax.MedicalCreditUsed,
            AdditionalMedicalCreditUsed = -za.Tax.AdditionalMedicalCreditUsed,
            Adjustment = -za.Tax.Adjustment,
            Paye = -za.Tax.Paye,
        },
        UifBase = -za.UifBase,
        UifCapped = -za.UifCapped,
        SdlBase = -za.SdlBase,
        OrdinaryHours = -za.OrdinaryHours,
        OvertimeHours = -za.OvertimeHours,
        SundayHours = -za.SundayHours,
        HolidayHours = -za.HolidayHours,
        LeaveTaken = -za.LeaveTaken,
        LeaveBuilt = -za.LeaveBuilt,
        LeavePaidOut = -za.LeavePaidOut,
        CoidaEarnings = -za.CoidaEarnings,
        Severance = Negate(za.Severance),
        BelowMinimumWage = za.BelowMinimumWage,
        Entries = new ZaPayEntries
        {
            DaysWithoutPay = -za.Entries.DaysWithoutPay,
            OrdinaryHours = -za.Entries.OrdinaryHours,
            OvertimeHours = -za.Entries.OvertimeHours,
            SundayHours = -za.Entries.SundayHours,
            HolidayHours = -za.Entries.HolidayHours,
            LeaveDays = -za.Entries.LeaveDays,
            OneOffs = za.Entries.OneOffs.Select(o => new ZaOneOff { Kind = o.Kind, Amount = -o.Amount, CoversPeriods = o.CoversPeriods }).ToList(),
            CasualExempt = za.Entries.CasualExempt,
            LeavePayoutDays = -za.Entries.LeavePayoutDays,
            RecoverLoan = za.Entries.RecoverLoan,
            Severance = Negate(za.Entries.Severance),
        },
    };

    private static ZaSeverance? Negate(ZaSeverance? severance) =>
        severance == null ? null : new ZaSeverance { DirectiveNumber = severance.DirectiveNumber, DirectiveIssuedOn = severance.DirectiveIssuedOn, Amount = -severance.Amount, Tax = -severance.Tax };

    #endregion

    /// <summary>The edition in force on the pay date.</summary>
    public ZaPayrollRateTable EditionFor(DateTime payDate) =>
        Rates.GetForDate(payDate) ?? throw new ZaPayrollNotSupportedException(ZaPayRefusals.NoRates);

    /// <summary>Whether a recorded run stands, rather than being a voided run or the reversal that cancels it.</summary>
    public static bool Stands(PayRun run) => run.Status == PayRunStatus.Approved && string.IsNullOrEmpty(run.VoidsPayRunId);

    /// <summary>The employee's last day, from a final pay or the employee window.</summary>
    internal static DateTime? LastDayOf(Employee employee) => employee.EndDate ?? employee.Za?.Leaving?.LastDay;

    private static bool EmployedIn(Employee employee, DateTime periodStart, DateTime periodEnd) =>
        (employee.StartDate is not { } joined || joined.Date <= periodEnd.Date)
        && (LastDayOf(employee) is not { } left || left.Date >= periodStart.Date);

    // A leaver paid through their last day has nothing more to come from a regular run.
    private static bool FinalPayApproved(CompanyData data, Employee employee) =>
        LastDayOf(employee) is { } left && employee.Za?.Leaving != null && ZaFinalPay.PaidThrough(data, employee.Id) is { } paid && paid >= left.Date;

    private static ZaPayrollSetup Setup(CompanyData data) => data.Settings.Company.ZaPayroll ?? new ZaPayrollSetup();
}
