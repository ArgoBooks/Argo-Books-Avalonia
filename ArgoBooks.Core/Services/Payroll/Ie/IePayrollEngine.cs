using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Works out one employee's Irish pay for a period: pay, benefits, pensions, income tax, USC, PRSI, LPT and MyFutureFund.</summary>
public class IePayrollEngine : IIePayrollCalculator
{
    public const string IncomeTaxName = "Income tax";
    public const string UscName = "USC";
    public const string PrsiName = "PRSI";
    public const string LptName = "Local Property Tax";
    public const string MyFutureFundName = "MyFutureFund";
    public const string OccupationalPensionName = "Occupational pension";
    public const string AvcName = "AVC";
    public const string PrsaName = "PRSA";
    public const string RacName = "RAC";
    public const string PeppName = "PEPP";
    public const string IncomeContinuanceName = "Income continuance";

    public IePayResult Calculate(IePayInput input)
    {
        Employee employee = input.Employee;
        IeEmployee ie = employee.Ie ?? new IeEmployee();
        IePayrollRateTable rates = input.Rates;
        IePayLine entered = input.Line.Ie ?? new IePayLine();
        PayFrequency frequency = input.Frequency;
        DateTime payDate = input.PayDate.Date;
        bool isFinal = entered.IsFinal;
        DateTime? lastDay = IeWorkCalendar.LastDay(employee);

        IePayPeriod period = IePeriods.For(frequency, payDate, input.Setup.PayDaysFor(frequency), employee.StartDate ?? DateTime.MinValue, input.PayDayChanged);
        int taxYear = period.TaxYear;
        IeEarlierThisYear? before = ie.EarlierIn(taxYear);
        List<IePayLine> thisYear = [.. input.EarlierThisYear.Select(l => l.Ie).OfType<IePayLine>().Where(l => l.TaxYear == taxYear)];
        List<IePayLine> samePeriod = [.. thisYear.Where(l => l.Frequency == frequency && l.PeriodNumber == period.PeriodNumber)];
        IeRpn? rpn = input.Rpn is { } given && given.TaxYear == taxYear ? given : null;
        bool hasPpsn = IeIds.IsPpsn(ie.Ppsn);

        IePayFigures pay = IePay.Work(IePayRequest.For(input) with { EarlierLines = input.EarlierLines });

        IeBenefitsResult benefits = IeBenefits.Calculate(new IeBenefitInput(employee, period, rates)
        {
            EarlierThisYear = thisYear,
            OwedAtLastYearEnd = IeNetPay.OwedBalance(input.EarlierLines.Where(d => d.Line.TaxYear == taxYear - 1).Select(d => d.Line)),
            YearlyPay = IeBenefits.ExpectedYearlyPay(thisYear.Sum(l => l.CashPay) + (before?.PayForUsc ?? 0m), pay.CashPay, IeLpt.PeriodsLeft(period)),
        });
        List<IeBenefitLine> benefitLines = [.. benefits.Lines];
        pay = pay.WithBenefits(benefitLines);

        IePensionResult pensions = IePensions.Calculate(new IePensionInput(employee, payDate, pay.CashPay, pay.PayForUsc, rates)
        {
            HasOccupationalScheme = input.Setup.HasOccupationalScheme,
            EarlierThisYear = thisYear,
        });
        if (pensions.EmployerPrsaExcess is { } excess)
        {
            benefitLines.Add(excess);
            pay = pay.WithBenefits(benefitLines);
        }

        pay = pay.WithPensionRelief(pensions.Relief);

        var yearToDate = new IeYearToDate(
            thisYear.Sum(l => l.PayForIncomeTax),
            thisYear.Sum(l => l.Tax.Tax),
            thisYear.Sum(l => l.PayForUsc),
            thisYear.Sum(l => l.Usc.Usc),
            samePeriod.Sum(l => l.PayForIncomeTax),
            samePeriod.Sum(l => l.Tax.Tax),
            samePeriod.Sum(l => l.PayForUsc),
            samePeriod.Sum(l => l.Usc.Usc),
            thisYear.Where(l => l.Frequency == frequency).Select(IePeriods.UnitsUsed).DefaultIfEmpty(0).Max());
        IeIncomeTaxResult tax = IeIncomeTax.Calculate(new IeIncomeTaxInput(period, pay.PayForIncomeTax, rpn, hasPpsn)
        {
            YearToDate = yearToDate,
            EarlierThisYear = before,
            AdvanceWeeks = pay.HolidayWeeks,
            IsFinal = isFinal,
        }, rates);
        IeUscResult usc = IeUsc.Calculate(new IeUscInput(period, pay.PayForUsc, rpn)
        {
            YearToDate = yearToDate,
            EarlierThisYear = before,
            AdvanceWeeks = pay.HolidayWeeks,
            IsFinal = isFinal,
        }, rates);

        IePrsiInput prsiInput = PrsiInput(input, ie, entered, pay, rpn, lastDay);
        decimal periodPrsiPay = prsiInput.Pay - prsiInput.HolidayPayInAdvance.Sum(h => h.Amount) - (prsiInput.UntakenLeave?.Amount ?? 0m);
        IePrsiResult prsi = samePeriod.Count > 0 ? SecondRunPrsi(prsiInput, samePeriod, rates.Prsi) : IePrsi.Calculate(prsiInput, rates.Prsi);

        IeLptResult lpt = IeLpt.Calculate(new IeLptInput(period, rpn)
        {
            DeductedThisYear = IeLpt.DeductedThisYear(thisYear, before),
            DeductedThisPeriod = samePeriod.Sum(l => l.Lpt),
            IsFinal = isFinal,
        });

        IeMffContribution mff = IeMyFutureFund.Calculate(new IeMffInput(input.Aepn, payDate, pay.GrossPay, rates.MyFutureFund)
        {
            GrossEarlierThisYear = IeMyFutureFund.GrossEarlierThisYear(thisYear, before),
            IsFinal = isFinal,
            LastDay = lastDay,
            // A shortfall last December is still taken back in January, so every recorded pay counts.
            EarlierLines = input.EarlierLines.Count > 0 ? [.. input.EarlierLines.Select(d => d.Line)] : thisYear,
        });

        IeNetPayResult net = IeNetPay.Calculate(IeNetPayInput.From(employee.Id, pay) with
        {
            IncomeTax = tax.Tax,
            Usc = usc.Usc,
            EmployeePrsi = prsi.Employee,
            Lpt = lpt.Lpt,
            Pensions = pensions.Employee,
            MyFutureFund = mff.EmployeeDue,
            OwedFromEarlier = IeNetPay.OwedBalance(thisYear),
        });

        var line = new IePayLine
        {
            DaysPaid = entered.DaysPaid,
            Hours = entered.Hours,
            OvertimeHours = entered.OvertimeHours,
            OtherPay = [.. entered.OtherPay],
            SickDays = entered.SickDays,
            UntakenLeaveDays = entered.UntakenLeaveDays,
            UntakenLeavePay = entered.UntakenLeavePay,
            IsFinal = isFinal,
            Frequency = frequency,
            TaxYear = taxYear,
            PeriodNumber = period.PeriodNumber,
            PeriodsInYear = period.PeriodsInYear,
            WeekNumber = period.WeekNumber,
            IsWeek53 = period.IsWeek53,
            PayrollRunReference = entered.PayrollRunReference,
            RunSequence = entered.RunSequence,
            LineItemId = entered.LineItemId,
            SubmissionCount = entered.SubmissionCount,
            PreviousLineItemId = entered.PreviousLineItemId,
            MffLineItemId = entered.MffLineItemId,
            Rpn = rpn?.Copy(),
            Basis = tax.Basis,
            EmergencyReason = tax.Basis == IeTaxBasis.Emergency ? EmergencyReason(employee, rpn, hasPpsn, taxYear) : null,
            Tax = tax.ToWorking(),
            Usc = usc.ToWorking(),
            Prsi = prsi.Working,
            Lpt = lpt.Lpt,
            Pensions = [.. pensions.Lines],
            MyFutureFund = mff.ToLine(net.MyFutureFundTaken),
            Benefits = benefitLines,
        };
        pay.ApplyTo(line);
        line.PayForPrsi = prsi.PayForPrsi;
        net.ApplyTo(line);
        line.Statutory = Statutory(line, pensions);

        DateTime? previousPayDate = input.EarlierLines.Where(d => d.PayDate.Date <= payDate).Select(d => (DateTime?)d.PayDate).Max();
        var notes = new List<IeNote>();
        notes.AddRange(IeEngineNotes.ForLine(employee, line, input.Rpn, prsi, periodPrsiPay, samePeriod.Count > 0, input.Aepn, previousPayDate, input.Run.PeriodStart, payDate, rates));
        notes.AddRange(pay.Notes);
        notes.AddRange(benefits.Notes);
        notes.AddRange(pensions.Notes);
        if (IeLpt.Note(employee.Id, rpn, thisYear, lpt.Lpt) is { } lptNote)
            notes.Add(lptNote);
        notes.AddRange(net.Notes);

        return new IePayResult(line.GrossPay, line.NetPay, line, notes);
    }

    /// <summary>The English name of a pension's statutory line.</summary>
    public static string PensionName(IePensionType type) => type switch
    {
        IePensionType.Occupational => OccupationalPensionName,
        IePensionType.Avc => AvcName,
        IePensionType.Prsa => PrsaName,
        IePensionType.Rac => RacName,
        IePensionType.Pepp => PeppName,
        _ => IncomeContinuanceName,
    };

    private static IePrsiInput PrsiInput(IePayInput input, IeEmployee ie, IePayLine entered, IePayFigures pay, IeRpn? rpn, DateTime? lastDay)
    {
        Employee employee = input.Employee;
        List<IePrsiHolidayPay> holidays = entered.IsFinal
            ? []
            : [.. entered.OtherPay.Where(o => o.Kind == IeOtherPayKind.HolidayPayInAdvance && o.Weeks > 0m)
                .Select(o => new IePrsiHolidayPay(o.Amount != 0m ? o.Amount : Cents(o.Weeks * pay.WeekPay), o.Weeks))];
        IePrsiUntakenLeave? leave = pay.UntakenLeavePay != 0m ? new IePrsiUntakenLeave(pay.UntakenLeavePay, pay.UntakenLeaveDays, IePay.DaysAWeek(ie)) : null;

        // A pay for a period the employee wasn't employed in, or of back pay alone, adds no insurable weeks, as the PRSI Employer Guide says.
        bool employed = IeWorkCalendar.Employed(input.Run.PeriodStart, input.Run.PeriodEnd, employee.StartDate, lastDay) != null;
        bool backPayOnly = pay.Items.Where(i => !i.IsNotional).All(i => i.Kind == IePayItemKind.BackPay) && pay.Items.Any(i => i.Kind == IePayItemKind.BackPay);
        int weeks = employed && !backPayOnly ? IePrsiWeeks.InPeriod(input.Rates.Prsi, input.Frequency, input.PayDate, employee.StartDate, lastDay) : 0;

        return new IePrsiInput(ie.PrsiClass, input.Frequency, input.PayDate.Date, pay.PayForPrsi, weeks)
        {
            HolidayPayInAdvance = holidays,
            UntakenLeave = leave,
            DateOfBirth = ie.DateOfBirth,
            Exempt = ie.PrsiExempt || rpn?.PrsiExempt == true,
            ExemptReason = ie.PrsiExemptReason,
        };
    }

    // DSP charges PRSI on a week's pay together, so a second run in the period charges the combined pay less what the earlier runs charged, and reports none of the period's weeks again.
    private static IePrsiResult SecondRunPrsi(IePrsiInput input, List<IePayLine> samePeriod, IePrsiRates rates)
    {
        decimal earlierPay = samePeriod.Sum(l => l.Prsi.Weeks.Sum(w => w.Pay));
        IePrsiResult combined = IePrsi.Calculate(input with { Pay = earlierPay + input.Pay }, rates);
        IePrsiWorking working = combined.Working;
        if (working.Weeks.Count > 0)
        {
            IePrsiWeekLine own = working.Weeks[0];
            own.Weeks -= input.Weeks;
            own.Pay -= earlierPay;
            own.Employee -= samePeriod.Sum(l => l.Prsi.Employee);
            own.Employer -= samePeriod.Sum(l => l.Prsi.Employer);
            own.Credit -= samePeriod.Sum(l => l.Prsi.Weeks.Sum(w => w.Credit));
            working.Weeks.RemoveAll(w => w is { Weeks: 0, Pay: 0m, Employee: 0m, Employer: 0m });
        }

        working.Employee = working.Weeks.Sum(w => w.Employee);
        working.Employer = working.Weeks.Sum(w => w.Employer);
        return combined with { PayForPrsi = combined.PayForPrsi == 0m ? 0m : input.Pay };
    }

    private static IeEmergencyReason EmergencyReason(Employee employee, IeRpn? rpn, bool hasPpsn, int taxYear)
    {
        if (!hasPpsn)
            return IeEmergencyReason.NoPpsn;
        if (rpn != null)
            return IeEmergencyReason.EmergencyRpn;
        // Revenue issues no RPN for someone's first job in Ireland until they register it, which is the likely case for a starter this year.
        return employee.StartDate?.Year == taxYear ? IeEmergencyReason.FirstJobNotRegistered : IeEmergencyReason.NoRpnReturned;
    }

    private static List<PayrollStatutoryLine> Statutory(IePayLine line, IePensionResult pensions)
    {
        var lines = new List<PayrollStatutoryLine>();
        Add(lines, IeStatutoryCodes.IncomeTax, IncomeTaxName, IeAgencies.Revenue, IeAgencies.Name(IeAgencies.Revenue), line.Tax.Tax, 0m, line.PayForIncomeTax);
        Add(lines, IeStatutoryCodes.Usc, UscName, IeAgencies.Revenue, IeAgencies.Name(IeAgencies.Revenue), line.Usc.Usc, 0m, line.PayForUsc);
        Add(lines, IeStatutoryCodes.Prsi, PrsiName, IeAgencies.Revenue, IeAgencies.Name(IeAgencies.Revenue), line.Prsi.Employee, line.Prsi.Employer, line.PayForPrsi);
        Add(lines, IeStatutoryCodes.Lpt, LptName, IeAgencies.Revenue, IeAgencies.Name(IeAgencies.Revenue), line.Lpt, 0m, 0m);
        if (line.MyFutureFund is { } mff)
            Add(lines, IeStatutoryCodes.MyFutureFund, MyFutureFundName, IeAgencies.Naersa, IeAgencies.Name(IeAgencies.Naersa), mff.Employee, mff.Employer, mff.Gross);
        foreach (IePensionContribution contribution in pensions.Contributions)
        {
            IePension pension = contribution.Pension;
            string name = PensionName(pension.Type);
            Add(lines, IeStatutoryCodes.Pension, name, IeAgencies.Pension(pension.Id), string.IsNullOrWhiteSpace(pension.Provider) ? name : pension.Provider,
                contribution.Employee, contribution.Employer, line.CashPay);
        }

        return lines;
    }

    private static void Add(List<PayrollStatutoryLine> lines, string code, string name, string agencyId, string agencyName, decimal employee, decimal employer, decimal wages)
    {
        if (employee == 0m && employer == 0m)
            return;
        lines.Add(new PayrollStatutoryLine { Code = code, Name = name, AgencyId = agencyId, AgencyName = agencyName, Employee = employee, Employer = employer, Wages = wages });
    }

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
