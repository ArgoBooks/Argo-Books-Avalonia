using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>What the state levies need from beyond the pay line, filled from the employer's payroll setup and the month's pay by component.</summary>
public record IndiaStateLevyContext
{
    /// <summary>The month's pay by kind, for states that leave some kinds out of the wage they band; empty bands all of gross pay.</summary>
    public IReadOnlyDictionary<IndiaPayKind, decimal> PayByKind { get; init; } = new Dictionary<IndiaPayKind, decimal>();

    /// <summary>The full monthly salary in force at the end of the period, without overtime or one-off pay, for states that band the yearly rate of salary; null when only the month's pay is known.</summary>
    public decimal? MonthlySalary { get; init; }

    /// <summary>The monthly salary by kind, as in <see cref="PayByKind"/>, so the kinds a state leaves out of its wage come out of the salary too.</summary>
    public IReadOnlyDictionary<IndiaPayKind, decimal> MonthlySalaryByKind { get; init; } = new Dictionary<IndiaPayKind, decimal>();

    /// <summary>The states whose Professional Tax the employer chose to pay as the yearly lump sum.</summary>
    public IReadOnlyCollection<string> LumpSumStates { get; init; } = [];

    /// <summary>The states whose Professional Tax payroll setup has switched off.</summary>
    public IReadOnlyCollection<string> ProfessionalTaxOff { get; init; } = [];

    /// <summary>The states whose welfare fund payroll setup has switched off.</summary>
    public IReadOnlyCollection<string> WelfareFundOff { get; init; } = [];

    /// <summary>The employer's own Professional Tax bands by state, typed in from its local body's assessment order.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<IndiaPtBand>> CustomBands { get; init; } = new Dictionary<string, IReadOnlyList<IndiaPtBand>>();

    /// <summary>The local body or collecting authority the business chose by state, such as one of Meghalaya's district councils, for employees with none of their own.</summary>
    public IReadOnlyDictionary<string, string> LocalBodies { get; init; } = new Dictionary<string, string>();

    /// <summary>The welfare fund the business is in by state, for a state with more than one, such as Kerala's shops fund.</summary>
    public IReadOnlyDictionary<string, string> WelfareFunds { get; init; } = new Dictionary<string, string>();

    /// <summary>The persons the business employs in each state, for the welfare funds' headcount tests; a state missing here counts as covered.</summary>
    public IReadOnlyDictionary<string, int> StaffByState { get; init; } = new Dictionary<string, int>();

    public IndiaEstablishmentKind EstablishmentKind { get; init; }

    public bool MicroEnterprise { get; init; }

    /// <summary>The kind of business, for its own Professional Tax; null when payroll setup doesn't say.</summary>
    public IndiaBusinessKind? BusinessKind { get; init; }

    /// <summary>The business's yearly turnover, for its own Professional Tax; null when payroll setup doesn't say.</summary>
    public decimal? Turnover { get; init; }
}

/// <summary>A part of a levy's figures that can be left unread on an official page while the rest was read.</summary>
public enum IndiaUncheckedPart
{
    /// <summary>The version's own amounts.</summary>
    Figures,

    /// <summary>The figures of the local body the employee works in.</summary>
    LocalBody,

    /// <summary>A payment or return date.</summary>
    Due,

    DeductionMonths,

    /// <summary>The income-tax test that decides who pays, as Punjab's.</summary>
    IncomeTest,

    /// <summary>The yearly lump sum the employer chose, or its dates.</summary>
    LumpSum,

    /// <summary>The exemption reason that leaves the employee out.</summary>
    ExemptionReason,

    /// <summary>The business's own yearly tax, its entry or its dates.</summary>
    BusinessOwnTax,

    /// <summary>A change passed into law and waiting for a start date, which may already have started.</summary>
    PendingVersion,
}

/// <summary>A levy in force whose figures, or a part of them that decides or schedules its amounts, nobody has read on an official page.</summary>
/// <param name="Rates">The figures in force, narrowed to the employee's local body.</param>
/// <param name="Parts">What was not read, for the "confirm before you pay" warning to name.</param>
public sealed record IndiaUncheckedLevy(IndiaStateRates Rates, IReadOnlyList<IndiaUncheckedPart> Parts);

/// <summary>The month's Professional Tax and Labour Welfare Fund for the employee's work state, from the edition's state figures.</summary>
public static class IndiaStateLevies
{
    public static IReadOnlyList<IndiaStatutoryLine> Calculate(IndiaPayInput input, decimal grossPay, IndiaStateLevyContext? context = null)
    {
        context ??= new IndiaStateLevyContext();
        string state = WorkState(input);
        var lines = new List<IndiaStatutoryLine>();

        // The figures in force are the ones for the wage period, so September's pay paid in October stays on September's rates.
        if (!context.ProfessionalTaxOff.Contains(state, StringComparer.OrdinalIgnoreCase)
            && ProfessionalTaxRatesFor(input.Rates, state, input.PeriodEnd, input.Employee, context) is { Levied: true } pt)
        {
            decimal wage = ProfessionalTaxWage(pt, grossPay, context);
            decimal tax = ProfessionalTax(pt, input, grossPay, context);
            if (tax > 0)
            {
                IndiaStatutoryLine line = Line(IndiaStatutoryCodes.ProfessionalTax(state), pt, tax, 0m, wage);

                // Where a city corporation collects the tax, its employees' amounts are paid to it, apart from the rest of the state's.
                if (pt.CollectingBodyId is { } body)
                {
                    line.AgencyId = $"{line.Code}/{body.ToLowerInvariant()}";
                }

                lines.Add(line);
            }
        }

        if (!context.WelfareFundOff.Contains(state, StringComparer.OrdinalIgnoreCase)
            && input.Rates.LabourWelfareFundFor(state, input.PeriodEnd, context.WelfareFunds.GetValueOrDefault(state)) is { Levied: true } lwf
            && Covered(lwf, state, context)
            && LabourWelfareFund(lwf, input, grossPay) is var (employee, employer) && employee + employer > 0)
        {
            IndiaStatutoryLine line = Line(IndiaStatutoryCodes.LabourWelfareFund(state), lwf, employee, employer, grossPay);

            // A state's other funds are paid to their own boards, apart from the first.
            if (!string.IsNullOrWhiteSpace(lwf.Fund))
            {
                line.AgencyId = $"{line.Code}/{lwf.Fund.ToLowerInvariant()}";
            }

            lines.Add(line);
        }

        return lines;
    }

    /// <summary>The month's levies on all its pay so far, less what the employee's earlier runs for the wage month took.</summary>
    public static IReadOnlyList<IndiaStatutoryLine> ForWageMonth(IndiaPayInput input, IndiaWageBreakdown wages)
    {
        // Both levies are charged for a month of employment, so leaving pay paid in a month the employee never worked takes neither.
        if (MonthsEmployed(input.Employee, wages.WageMonth, wages.WageMonth) == 0)
            return [];

        List<PayRunLine> earlier = IndiaWageMonthRuns.Earlier(input, wages.WageMonth);
        if (earlier.Count == 0)
            return Calculate(input, wages.Gross, ContextFor(input, wages));

        // The earlier runs join this month's pay rather than counting as earlier months of the year.
        IndiaWageBreakdown month = wages with { Earnings = [.. wages.Earnings, .. IndiaWageMonthRuns.EarningsOf(earlier)] };
        IndiaPayInput rest = input with { EarlierThisWageYear = [.. input.EarlierInWageYear.Except(earlier)] };
        return IndiaWageMonthRuns.Less(Calculate(rest, month.Gross, ContextFor(rest, month)), earlier, keepWages: false);
    }

    /// <summary>The context for a month from the business's payroll setup and the month's pay by component.</summary>
    public static IndiaStateLevyContext ContextFor(IndiaPayInput input, IndiaWageBreakdown? wages)
    {
        IndiaStateLevySetup setup = input.Setup.StateLevies;
        var payByKind = new Dictionary<IndiaPayKind, decimal>();
        var salaryByKind = new Dictionary<IndiaPayKind, decimal>();
        foreach (IndiaEarning earning in wages?.Earnings ?? [])
        {
            if (PayKindOf(earning.CodeWages) is { } kind)
            {
                payByKind[kind] = payByKind.GetValueOrDefault(kind) + earning.Amount;
                salaryByKind[kind] = salaryByKind.GetValueOrDefault(kind) + earning.MonthlyRate;
            }
        }

        return new IndiaStateLevyContext
        {
            PayByKind = payByKind,
            MonthlySalary = wages?.Earnings.Sum(e => e.MonthlyRate),
            MonthlySalaryByKind = salaryByKind,
            ProfessionalTaxOff = setup.ProfessionalTaxOff,
            WelfareFundOff = setup.WelfareFundOff,
            LumpSumStates = setup.ProfessionalTaxLumpSumStates,
            CustomBands = setup.ProfessionalTaxCustomBands.ToDictionary(p => p.Key, p => (IReadOnlyList<IndiaPtBand>)p.Value, StringComparer.OrdinalIgnoreCase),
            LocalBodies = setup.ProfessionalTaxLocalBodies,
            WelfareFunds = setup.WelfareFunds,
            StaffByState = input.StaffByState,
            EstablishmentKind = setup.EstablishmentKind,
            MicroEnterprise = setup.MicroEnterprise,
            BusinessKind = setup.BusinessKind,
            Turnover = setup.Turnover,
        };
    }

    /// <summary>The kind of pay a state can leave out of its Professional Tax wage, from how the salary component counts under the Labour Codes; null for pay every state bands.</summary>
    public static IndiaPayKind? PayKindOf(IndiaCodeWagesTreatment treatment) => treatment switch
    {
        IndiaCodeWagesTreatment.HouseRentAllowance => IndiaPayKind.HouseRentAllowance,
        IndiaCodeWagesTreatment.Conveyance => IndiaPayKind.Conveyance,
        IndiaCodeWagesTreatment.TravellingAllowance => IndiaPayKind.Travelling,
        IndiaCodeWagesTreatment.MedicalAllowance => IndiaPayKind.Medical,
        IndiaCodeWagesTreatment.Overtime => IndiaPayKind.Overtime,
        IndiaCodeWagesTreatment.Bonus => IndiaPayKind.Bonus,
        IndiaCodeWagesTreatment.Commission => IndiaPayKind.Commission,
        IndiaCodeWagesTreatment.Gratuity => IndiaPayKind.Gratuity,
        _ => null,
    };

    /// <summary>The work state's code from the pay run line, or the employee's when the line has none.</summary>
    public static string WorkState(IndiaPayInput input)
    {
        string region = string.IsNullOrWhiteSpace(input.Line.Province) ? input.Employee.Province : input.Line.Province;
        return RegionCodes.Known("India", region) ?? region.Trim().ToUpperInvariant();
    }

    /// <summary>The state's Professional Tax for the wage period where the employee works, or with no employee at the local body the business picked.</summary>
    public static IndiaProfessionalTaxRates? ProfessionalTaxRatesFor(IndiaPayrollRateTable table, string state, DateTime wageDate, Employee? employee, IndiaStateLevyContext? context = null)
    {
        if (table.ProfessionalTaxFor(state, wageDate) is not { } version)
        {
            return null;
        }

        string? body = LocalBody(employee, state, context);
        string? employerBody = context?.LocalBodies.GetValueOrDefault(state);
        IReadOnlyList<IndiaPtBand>? custom = context?.CustomBands.GetValueOrDefault(state);

        // The employer's own table comes from the assessment order of the local body it picked, so employees working there are charged on it too.
        if (version.CustomBandsAllowed && custom is { Count: > 0 } && body != null && string.Equals(body, employerBody, StringComparison.OrdinalIgnoreCase))
        {
            body = IndiaProfessionalTaxRates.CustomLocalBodyId;
        }

        return version.ForLocalBody(body, custom, employerBody);
    }

    /// <summary>True when the business is inside the fund: big enough for its kind of establishment, and not a micro enterprise the fund leaves out.</summary>
    public static bool Covered(IndiaLabourWelfareFundRates lwf, string state, IndiaStateLevyContext context)
    {
        if (lwf.ExcludesMicroEnterprises && context.MicroEnterprise)
        {
            return false;
        }

        return lwf.MinimumEmployeesFor(context.EstablishmentKind) is not { } minimum
               || !context.StaffByState.TryGetValue(state, out int staff) || staff >= minimum;
    }

    /// <summary>The pay the state bands: gross pay less the kinds of pay it leaves out.</summary>
    public static decimal ProfessionalTaxWage(IndiaProfessionalTaxRates pt, decimal grossPay, IndiaStateLevyContext? context = null) =>
        Math.Max(0m, grossPay - pt.WageExcludes.Distinct().Sum(kind => context?.PayByKind.GetValueOrDefault(kind) ?? 0m));

    /// <summary>The Professional Tax to take from this month's pay, from figures already narrowed to the employee's local body.</summary>
    public static decimal ProfessionalTax(IndiaProfessionalTaxRates pt, IndiaPayInput input, decimal grossPay, IndiaStateLevyContext? context = null)
    {
        context ??= new IndiaStateLevyContext();
        IndiaEmployee india = input.Employee.India ?? new IndiaEmployee();
        if (grossPay <= 0 || Exempt(pt, india, input, grossPay) || ExemptByAge(pt, india, input, grossPay)
            || (pt.IncomeTaxPayersOnly is { } test && !test.Liable(ProjectedYearly(input, grossPay, l => l.GrossPay), india.TaxRegime, AgeAtTaxYearEnd(india, input))))
        {
            return 0m;
        }

        string code = IndiaStatutoryCodes.ProfessionalTax(WorkState(input));
        decimal taken = Taken(input, code);
        decimal tax = Due(pt, input, india, grossPay, context, code, taken);

        // No person pays more than the Constitution allows in a year, whatever the bands add up to.
        return Math.Min(tax, Math.Max(0m, IndiaProfessionalTaxRates.ConstitutionalYearlyLimit - taken));
    }

    /// <summary>The employee's and the employer's Labour Welfare Fund from this month's pay, to the paisa, since Delhi's 0.75 and Haryana's 0.2% are not rounded.</summary>
    public static (decimal Employee, decimal Employer) LabourWelfareFund(IndiaLabourWelfareFundRates lwf, IndiaPayInput input, decimal grossPay)
    {
        DateTime registerDay = new DateTime(input.PeriodEnd.Year, input.PeriodEnd.Month, 1).AddMonths(1).AddDays(-1);
        if ((lwf.DeductionMonths.Count > 0 && !lwf.DeductionMonths.Contains(registerDay.Month)) || !OnRegister(lwf, input.Employee, registerDay)
            || !MemberByAge(lwf, input.Employee.India?.DateOfBirth, registerDay))
        {
            return (0m, 0m);
        }

        IndiaStateLevyChoices choices = input.Employee.India?.StateLevies ?? new IndiaStateLevyChoices();
        if (choices.LabourWelfareFundExempt)
        {
            return (0m, 0m);
        }

        // Service is counted up to the register day, as Goa's 30 days and Telangana's 30 days are.
        if (lwf.MinimumDaysEmployed is { } days && input.Employee.StartDate is { } start && (registerDay - start.Date).Days + 1 < days)
        {
            return (0m, 0m);
        }

        if ((choices.Role == IndiaLwfRole.Manager && lwf.ExcludesManagers)
            || (choices.Role == IndiaLwfRole.Supervisor && lwf.ExcludesSupervisors && (lwf.SupervisorWageLimit is not { } limit || grossPay > limit)))
        {
            return (0m, 0m);
        }

        (decimal employee, decimal employer) = Contributions(lwf, grossPay);

        // A month with no pay leaves nothing to take the employee's share from, though the employer still owes its own.
        if (grossPay <= 0)
        {
            return (0m, employer);
        }

        return (lwf.MissedTakenFromNextPay ? employee + MissedShares(lwf, input) : employee, employer);
    }

    /// <summary>
    /// What earlier months of the same calendar year under-took when a version that sets <see cref="IndiaLabourWelfareFundRates.CatchUpWhenRaised"/>
    /// raised the amounts after those months were paid, as Haryana announces each year's cap months late; the next pay run adds it,
    /// and a catch-up already added to a later month's line counts against what is owed.
    /// </summary>
    /// <param name="earlier">Each earlier welfare fund line of the employee's, with the last day of its wage period.</param>
    /// <param name="ratesFor">The state's figures in force for a wage period ending on a date, from whichever edition covers it.</param>
    public static (decimal Employee, decimal Employer) LabourWelfareFundCatchUp(
        IEnumerable<(DateTime WageDate, IndiaStatutoryLine Line)> earlier,
        Func<DateTime, IndiaLabourWelfareFundRates?> ratesFor,
        DateTime wageDate)
    {
        decimal employee = 0m, employer = 0m;
        DateTime monthStart = new(wageDate.Year, wageDate.Month, 1);
        foreach (var month in earlier.Where(e => e.WageDate.Year == wageDate.Year && e.WageDate.Date < monthStart)
                     .GroupBy(e => new DateTime(e.WageDate.Year, e.WageDate.Month, 1)))
        {
            if (ratesFor(month.Max(e => e.WageDate)) is not { Levied: true, CatchUpWhenRaised: true } rates)
            {
                continue;
            }

            (decimal owedEmployee, decimal owedEmployer) = Contributions(rates, month.Sum(e => e.Line.Wages));
            employee += owedEmployee - month.Sum(e => e.Line.Employee);
            employer += owedEmployer - month.Sum(e => e.Line.Employer);
        }

        return (Math.Max(0m, employee), Math.Max(0m, employer));
    }

    /// <summary>What the employer adds for the establishment when the run's employer contributions fall short of the state's minimum, as in Madhya Pradesh and Chhattisgarh.</summary>
    public static decimal EmployerTopUp(IndiaLabourWelfareFundRates lwf, decimal employerTotal) =>
        lwf.EmployerMinimum is { } minimum && employerTotal > 0 ? Math.Max(0m, minimum - employerTotal) : 0m;

    /// <summary>The work state's levies in force with any part that decides or schedules the line not read on an official page, for the "confirm before you pay" warning.</summary>
    public static IReadOnlyList<IndiaUncheckedLevy> Unchecked(IndiaPayrollRateTable table, string state, DateTime wageDate, Employee? employee = null, IndiaStateLevyContext? context = null)
    {
        context ??= new IndiaStateLevyContext();
        var notChecked = new List<IndiaUncheckedLevy>();
        int? staff = context.StaffByState.TryGetValue(state, out int count) ? count : null;
        if (table.ProfessionalTaxFor(state, wageDate) is { Levied: true } version && ProfessionalTaxRatesFor(table, state, wageDate, employee, context) is { } pt)
        {
            var parts = new List<IndiaUncheckedPart>();
            Add(parts, IndiaUncheckedPart.Figures, !version.Checked);
            Add(parts, IndiaUncheckedPart.LocalBody, version.Checked && !pt.Checked);
            Add(parts, IndiaUncheckedPart.Due, pt.Dues.Any(d => !d.Checked && d.AppliesTo(staff: staff)));
            Add(parts, IndiaUncheckedPart.DeductionMonths, pt.DeductionMonthsChecked == false);
            Add(parts, IndiaUncheckedPart.IncomeTest, pt.IncomeTaxPayersOnly is { Checked: false });
            Add(parts, IndiaUncheckedPart.LumpSum, context.LumpSumStates.Contains(state, StringComparer.OrdinalIgnoreCase)
                                                    && pt.LumpSum is { } lump && (!lump.Checked || lump.Dues.Any(d => !d.Checked)));
            if (employee?.India is { } india && ExemptReason(pt, india) is { } reason)
            {
                Add(parts, IndiaUncheckedPart.ExemptionReason, pt.ReasonUnchecked(reason));
                Add(parts, IndiaUncheckedPart.IncomeTest, pt.ReasonsNeedNoIncomeTax.Contains(reason) && pt.NoIncomeTaxTest is { Checked: false });
            }

            if (employee == null && pt.BusinessOwnTax is { } business)
            {
                Add(parts, IndiaUncheckedPart.BusinessOwnTax, !business.Checked || !business.Due.Checked || business.LateEnrolment is { Checked: false }
                                                              || business.EntryFor(staff ?? 0, context.BusinessKind, context.Turnover) is { Checked: false });
            }

            Add(parts, IndiaUncheckedPart.PendingVersion, table.ProfessionalTax.GetValueOrDefault(state)?.Any(v => v is { Pending: true, Checked: false }) == true);
            if (parts.Count > 0)
            {
                notChecked.Add(new IndiaUncheckedLevy(pt, parts));
            }
        }

        string? fund = context.WelfareFunds.GetValueOrDefault(state);
        if (table.LabourWelfareFundFor(state, wageDate, fund) is { Levied: true } lwf)
        {
            var parts = new List<IndiaUncheckedPart>();
            Add(parts, IndiaUncheckedPart.Figures, !lwf.Checked);
            Add(parts, IndiaUncheckedPart.Due, lwf.Dues.Any(d => !d.Checked && d.AppliesTo(staff: staff)));
            Add(parts, IndiaUncheckedPart.DeductionMonths, lwf.DeductionMonthsChecked == false);
            Add(parts, IndiaUncheckedPart.PendingVersion, table.LabourWelfareFund.GetValueOrDefault(state)?
                .Any(v => v is { Pending: true, Checked: false } && string.Equals(v.Fund, lwf.Fund, StringComparison.OrdinalIgnoreCase)) == true);
            if (parts.Count > 0)
            {
                notChecked.Add(new IndiaUncheckedLevy(lwf, parts));
            }
        }

        return notChecked;
    }

    private static void Add(List<IndiaUncheckedPart> parts, IndiaUncheckedPart part, bool applies)
    {
        if (applies && !parts.Contains(part))
        {
            parts.Add(part);
        }
    }

    private static decimal Due(IndiaProfessionalTaxRates pt, IndiaPayInput input, IndiaEmployee india, decimal grossPay, IndiaStateLevyContext context, string code, decimal taken)
    {
        DateTime month = MonthOf(input.PeriodEnd);
        DateTime yearStart = IndiaTaxYear.Start(month);
        decimal wage = ProfessionalTaxWage(pt, grossPay, context);
        List<IndiaPtBand> bands = pt.BandsFor(india.Gender);

        if (pt.LumpSum is { } lump && context.LumpSumStates.Contains(WorkState(input), StringComparer.OrdinalIgnoreCase)
            && LumpSumDue(pt, lump, input, bands, wage, grossPay, context, code, yearStart, month, taken) is { } lumpDue)
        {
            return lumpDue;
        }

        switch (pt.Shape)
        {
            case IndiaPtShape.MonthlyBands:
                return EmployedLongEnough(pt, input.Employee, yearStart, yearStart.AddYears(1).AddDays(-1))
                    ? MonthlyBandsDue(pt, input, bands, wage, context, code, month)
                    : 0m;

            case IndiaPtShape.HalfYearlyByLocalBody:
                return HalfYearDue(pt, input, bands, wage, grossPay, context, code, month);

            case IndiaPtShape.YearlyBandsTakenMonthly:
                if (!EmployedLongEnough(pt, input.Employee, yearStart, yearStart.AddYears(1).AddDays(-1)))
                {
                    return 0m;
                }

                IndiaPtBand? yearBand = IndiaPtBand.For(bands, Banded(pt, YearlyPay(pt, input, wage, grossPay, context, code)));
                if (pt.YearlyPay == IndiaPtYearlyPay.MonthlyRate)
                {
                    return yearBand == null ? 0m : Instalment(pt, yearBand, input.Employee, month);
                }

                return Spread(pt, input, bands, yearBand?.Amount ?? 0m, taken, code);

            case IndiaPtShape.MonthlyFlatWithExemption:
                if (!EmployedLongEnough(pt, input.Employee, yearStart, yearStart.AddYears(1).AddDays(-1))
                    || (pt.ExemptUpToYearlyPay is { } exempt && Banded(pt, ProjectedYearly(input, wage, l => EarlierWage(l, pt, code))) <= exempt))
                {
                    return 0m;
                }

                // From the catch-up month each pay takes everything owed for the months employed so far, so a late rise into the tax is made good.
                if (pt.CatchUpMonth is { } catchUp && MonthIndex(month.Month) >= MonthIndex(catchUp))
                {
                    decimal owed = pt.MonthlyAmount * MonthsEmployed(input.Employee, yearStart, month);
                    return Math.Max(pt.MonthlyAmount, owed - taken);
                }

                return pt.MonthlyAmount;

            default:
                return 0m;
        }
    }

    private static decimal MonthlyBandsDue(IndiaProfessionalTaxRates pt, IndiaPayInput input, List<IndiaPtBand> bands, decimal wage, IndiaStateLevyContext context, string code, DateTime month)
    {
        decimal banded = wage, catchUp = 0m;
        if (pt.BonusSpreadOverYear)
        {
            SortedDictionary<DateTime, List<PayRunLine>> earlier = EarlierMonths(input);
            decimal bonus = context.PayByKind.GetValueOrDefault(IndiaPayKind.Bonus);
            decimal spread = (bonus + earlier.Values.Sum(lines => lines.Sum(BonusOf))) / 12;
            banded = wage - bonus + spread;

            // The months already paid now owe their band on their own pay plus the bonus's twelfth, so this pay makes good what they took short.
            decimal owed = 0m, paid = 0m;
            foreach ((DateTime paidMonth, List<PayRunLine> lines) in earlier)
            {
                if (lines.Sum(l => l.GrossPay) > 0)
                {
                    owed += MonthAmount(IndiaPtBand.For(bands, Banded(pt, lines.Sum(l => EarlierWage(l, pt, code) - BonusOf(l)) + spread)), paidMonth);
                    paid += lines.Sum(l => TakenOn(l, code));
                }
            }

            catchUp = Math.Max(0m, owed - paid);
        }

        decimal amount = MonthAmount(IndiaPtBand.For(bands, Banded(pt, banded)), month);
        if (pt.LeaverLastMonthByDays && input.Employee.EndDate is { } left && MonthOf(left) == month)
        {
            int daysInMonth = DateTime.DaysInMonth(month.Year, month.Month);
            DateTime from = input.Employee.StartDate is { } start && start.Date > month ? start.Date : month;
            int days = (left.Date - from).Days + 1;

            // The band is the one a full month's pay falls in, cut to the days employed, as Gujarat's Explanation II reduces the month's tax in proportion.
            if (days > 0 && days < daysInMonth)
            {
                decimal fullMonth = MonthAmount(IndiaPtBand.For(bands, Banded(pt, banded * daysInMonth / days)), month);
                amount = Math.Round(fullMonth * days / daysInMonth, 0, MidpointRounding.AwayFromZero);
            }
        }

        return amount + catchUp;
    }

    private static decimal HalfYearDue(IndiaProfessionalTaxRates pt, IndiaPayInput input, List<IndiaPtBand> bands, decimal wage, decimal grossPay, IndiaStateLevyContext context, string code, DateTime month)
    {
        DateTime halfStart = month.Month is >= 4 and <= 9 ? IndiaTaxYear.Start(month) : IndiaTaxYear.Start(month).AddMonths(6);
        DateTime deduction = Enumerable.Range(0, 6).Select(i => halfStart.AddMonths(i)).FirstOrDefault(m => pt.DeductionMonths.Contains(m.Month));
        if (deduction == default || !EmployedLongEnough(pt, input.Employee, halfStart, halfStart.AddMonths(6).AddDays(-1)))
        {
            return 0m;
        }

        // The half-year's pay is what its months paid, with the regular pay for months not paid here yet, less what the half has already taken.
        SortedDictionary<DateTime, List<PayRunLine>> earlier = EarlierMonths(input);
        decimal regular = RegularWage(pt, grossPay, context);
        decimal halfPay = wage, takenInHalf = 0m;
        for (DateTime m = halfStart; m < halfStart.AddMonths(6); m = m.AddMonths(1))
        {
            if (m == month)
            {
                continue;
            }

            if (earlier.TryGetValue(m, out List<PayRunLine>? lines))
            {
                halfPay += lines.Sum(l => EarlierWage(l, pt, code));
                takenInHalf += lines.Sum(l => TakenOn(l, code));
            }
            else if (MonthsEmployed(input.Employee, m, m) > 0)
            {
                halfPay += regular;
            }
        }

        decimal due = Math.Max(0m, (IndiaPtBand.For(bands, Banded(pt, halfPay))?.Amount ?? 0m) - takenInHalf);
        if (month == deduction)
        {
            return due;
        }

        if (month < deduction)
        {
            return pt.LeaverPaysFromFinalPay && input.Employee.EndDate is { } left && MonthOf(left) == month ? due : 0m;
        }

        if (input.Employee.StartDate is { } joined && joined.Date >= deduction.AddMonths(1))
        {
            return pt.JoinerPaysFromNextPay ? due : 0m;
        }

        // After the deduction month a later pay takes a rise in the half-year's band, and the whole tax when the deduction month paid nothing where the state moves it on.
        if (!earlier.TryGetValue(deduction, out List<PayRunLine>? deductionLines))
        {
            return 0m;
        }

        return deductionLines.Sum(l => l.GrossPay) > 0 || pt.NilPayTakenFromNextPay ? due : 0m;
    }

    // Null when the lump sum doesn't settle this month and the usual amount applies, as for someone first liable after the lump-sum month.
    private static decimal? LumpSumDue(IndiaProfessionalTaxRates pt, IndiaPtLumpSum lump, IndiaPayInput input, List<IndiaPtBand> bands, decimal wage, decimal grossPay,
        IndiaStateLevyContext context, string code, DateTime yearStart, DateTime month, decimal taken)
    {
        DateTime lumpMonth = yearStart.AddMonths(MonthIndex(lump.Month));
        if (month < lumpMonth)
        {
            return input.Employee.EndDate is { } end && end.Date < lumpMonth ? null : 0m;
        }

        if (month == lumpMonth)
        {
            decimal sum;
            if (pt.Shape == IndiaPtShape.YearlyBandsTakenMonthly)
            {
                // A body that bands the year's pay, as Mizoram's Lai council does, has its year's amount as the lump sum.
                IndiaPtBand? yearBand = IndiaPtBand.For(bands, Banded(pt, YearlyPay(pt, input, wage, grossPay, context, code)));
                sum = lump.Amount ?? yearBand?.LumpSum ?? yearBand?.Amount ?? 0m;
            }
            else
            {
                IndiaPtBand? band = IndiaPtBand.For(bands, Banded(pt, wage));
                decimal monthly = pt.Shape == IndiaPtShape.MonthlyFlatWithExemption ? pt.MonthlyAmount : band?.Amount ?? 0m;
                sum = monthly <= 0 ? 0m : lump.Amount ?? band?.LumpSum ?? monthly * 12;
            }

            return sum <= 0 ? null : Math.Max(0m, sum - taken);
        }

        decimal smallestLump = lump.Amount ?? bands.Where(b => b.LumpSum > 0).Select(b => b.LumpSum!.Value).DefaultIfEmpty(decimal.MaxValue).Min();
        bool paidLump = input.EarlierInWageYear.SelectMany(l => l.India?.Statutory ?? [])
            .Any(s => s.Code == IndiaStatutoryCodes.ProfessionalTax(pt.State) && s.Employee >= smallestLump);
        return paidLump ? 0m : null;
    }

    // The pay a yearly band is chosen on: a year of the month's regular salary, or the year's pay so far with this month's for each month left.
    private static decimal YearlyPay(IndiaProfessionalTaxRates pt, IndiaPayInput input, decimal wage, decimal grossPay, IndiaStateLevyContext context, string code) =>
        pt.YearlyPay == IndiaPtYearlyPay.MonthlyRate ? RegularWage(pt, grossPay, context) * 12 : ProjectedYearly(input, wage, l => EarlierWage(l, pt, code));

    // A month employed takes a twelfth of the year's tax in whole rupees and March what the year leaves, or a quarter's last month what its months employed leave of the quarter.
    private static decimal Instalment(IndiaProfessionalTaxRates pt, IndiaPtBand band, Employee employee, DateTime month)
    {
        if (pt.Spread == IndiaPtSpread.FixedMonthly)
        {
            return month.Month == 2 && band.February is { } february ? february : band.Monthly ?? 0m;
        }

        decimal yearly = band.Amount, share = Math.Floor(yearly / 12);
        int index = MonthIndex(month.Month);
        if (pt.Spread == IndiaPtSpread.EvenOverEachQuarter && index % 3 == 2)
        {
            int quarter = index / 3;
            decimal quarterTax = Math.Floor(yearly * (quarter + 1) / 4) - Math.Floor(yearly * quarter / 4);
            int employed = Math.Max(1, MonthsEmployed(employee, month.AddMonths(-2), month));
            return Math.Floor(quarterTax * employed / 3) - share * (employed - 1);
        }

        return index == 11 ? yearly - share * 11 : share;
    }

    // An even share in whole rupees of the year's tax, or the quarter's, over the deduction months employed in it, the last one taking what is left.
    private static decimal Spread(IndiaProfessionalTaxRates pt, IndiaPayInput input, List<IndiaPtBand> bands, decimal yearly, decimal taken, string code)
    {
        DateTime month = MonthOf(input.PeriodEnd);
        if (pt.DeductionMonths.Count > 0 && !pt.DeductionMonths.Contains(month.Month))
        {
            return 0m;
        }

        DateTime yearStart = IndiaTaxYear.Start(month);
        DateTime first = yearStart, last = yearStart.AddMonths(11);
        decimal target = yearly, before = 0m;
        if (pt.Spread == IndiaPtSpread.EvenOverEachQuarter)
        {
            int quarter = MonthIndex(month.Month) / 3 + 1;
            target = quarter == 4 ? yearly : Math.Floor(yearly * quarter / 4);
            before = Math.Floor(yearly * (quarter - 1) / 4);
            first = yearStart.AddMonths(quarter * 3 - 3);
            last = yearStart.AddMonths(quarter * 3 - 1);
        }

        if (input.Employee.StartDate is { } start && new DateTime(start.Year, start.Month, 1) is var joined && joined > first)
        {
            first = joined > month ? month : joined;
        }

        if (input.Employee.EndDate is { } end && new DateTime(end.Year, end.Month, 1) is var leaving && leaving < last)
        {
            last = leaving < month ? month : leaving;
        }

        decimal due = Math.Max(0m, target - taken);
        if (pt.Spread == IndiaPtSpread.AllOwedEachDeductionMonth || month >= last || !DeductionMonthsBetween(pt, month.AddMonths(1), last).Any())
        {
            return due;
        }

        // The quarter's share is fixed from its figures rather than from what is left, so its last month takes the rounding.
        if (pt.Spread == IndiaPtSpread.EvenOverEachQuarter)
        {
            return Math.Min(due, Math.Floor(Math.Max(0m, target - before) / Math.Max(1, DeductionMonthsBetween(pt, first, last).Count())));
        }

        // The share is what the year's tax leaves from the month it last changed over the months from then, so 2,500 is 208 a month and 212 in March, and a rise is spread over the months left.
        DateTime from = SinceYearlyTaxChanged(pt, input, bands, yearly, code, first);
        decimal takenBefore = EarlierMonths(input).Where(e => e.Key < from).Sum(e => e.Value.Sum(l => TakenOn(l, code)));
        int months = Math.Max(1, DeductionMonthsBetween(pt, from, last).Count());
        return Math.Min(due, Math.Floor(Math.Max(0m, yearly - takenBefore) / months));
    }

    // The first month from which the year's tax has stood at this figure, going back through the months already paid.
    private static DateTime SinceYearlyTaxChanged(IndiaProfessionalTaxRates pt, IndiaPayInput input, List<IndiaPtBand> bands, decimal yearly, string code, DateTime first)
    {
        SortedDictionary<DateTime, List<PayRunLine>> earlier = EarlierMonths(input);
        foreach (DateTime paid in earlier.Keys.Reverse().Where(m => m >= first))
        {
            decimal before = earlier.Where(e => e.Key < paid).Sum(e => e.Value.Sum(l => EarlierWage(l, pt, code)));
            decimal own = earlier[paid].Sum(l => EarlierWage(l, pt, code));
            int left = Math.Max(1, MonthsEmployed(input.Employee, paid, IndiaTaxYear.Start(paid).AddMonths(11)));
            if ((IndiaPtBand.For(bands, Banded(pt, before + own * left))?.Amount ?? 0m) != yearly)
            {
                return paid.AddMonths(1);
            }
        }

        return first;
    }

    private static IEnumerable<DateTime> DeductionMonthsBetween(IndiaProfessionalTaxRates pt, DateTime first, DateTime last)
    {
        for (DateTime m = first; m <= last; m = m.AddMonths(1))
        {
            if (pt.DeductionMonths.Count == 0 || pt.DeductionMonths.Contains(m.Month))
            {
                yield return m;
            }
        }
    }

    private static (decimal Employee, decimal Employer) Contributions(IndiaLabourWelfareFundRates lwf, decimal pay)
    {
        if (lwf.Shape != IndiaLwfShape.MonthlyPercentageWithCap)
        {
            return (lwf.Employee, lwf.Employer);
        }

        decimal employee = Share(pay, lwf.EmployeeRate, lwf.EmployeeCap);
        decimal employer = lwf.EmployerMultiple is { } multiple ? employee * multiple : Share(pay, lwf.EmployerRate, lwf.EmployerCap);
        return (employee, employer);
    }

    private static decimal Share(decimal pay, decimal? rate, decimal? cap) =>
        Math.Min(cap ?? decimal.MaxValue, Math.Round(pay * (rate ?? 0m), 2, MidpointRounding.AwayFromZero));

    private static string? LocalBody(Employee? employee, string state, IndiaStateLevyContext? context) =>
        employee?.India?.StateLevies.ProfessionalTaxLocalBody is { Length: > 0 } own ? own : context?.LocalBodies.GetValueOrDefault(state);

    private static decimal Banded(IndiaProfessionalTaxRates pt, decimal pay) =>
        pt.RoundPay ? Math.Round(pay, 0, MidpointRounding.AwayFromZero) : pay;

    // April is 0 and March is 11.
    private static int MonthIndex(int month) => (month + 8) % 12;

    // A ticked reason exempts only if the version in force accepts it, and some only while the employee owes no income tax.
    private static bool Exempt(IndiaProfessionalTaxRates pt, IndiaEmployee india, IndiaPayInput input, decimal grossPay)
    {
        IndiaPtExemptReason? given = ExemptReason(pt, india);
        if (!india.StateLevies.ProfessionalTaxExempt && given == null)
        {
            return false;
        }

        if (given is not { } reason)
        {
            return true;
        }

        if (pt.ExemptionReasons.Count > 0 && !pt.ExemptionReasons.Contains(reason))
        {
            return false;
        }

        return !pt.ReasonsNeedNoIncomeTax.Contains(reason) || pt.NoIncomeTaxTest is not { } test
               || !test.Liable(ProjectedYearly(input, grossPay, l => l.GrossPay), india.TaxRegime, AgeAtTaxYearEnd(india, input));
    }

    // The reason ticked, else a disability recorded for ESI where the state lists disability as a reason read on an official page, so an unread one needs the tick.
    private static IndiaPtExemptReason? ExemptReason(IndiaProfessionalTaxRates pt, IndiaEmployee india) =>
        india.StateLevies.ProfessionalTaxExempt ? india.StateLevies.ProfessionalTaxExemptReason
        : india.HasDisability && pt.ExemptionReasons.Contains(IndiaPtExemptReason.Disability) && !pt.ReasonUnchecked(IndiaPtExemptReason.Disability)
            ? IndiaPtExemptReason.Disability : null;

    private static bool ExemptByAge(IndiaProfessionalTaxRates pt, IndiaEmployee india, IndiaPayInput input, decimal grossPay)
    {
        if (pt.ExemptFromAge is not { } age || india.DateOfBirth is not { } born || born.Date.AddYears(age) > input.PeriodEnd.Date)
        {
            return false;
        }

        return pt.ExemptFromAgeUpToYearlyPay is not { } limit || ProjectedYearly(input, grossPay, l => l.GrossPay) <= limit;
    }

    // Income tax counts a senior by their age at any time in the tax year, so on its last day.
    private static int? AgeAtTaxYearEnd(IndiaEmployee india, IndiaPayInput input)
    {
        if (india.DateOfBirth is not { } born)
        {
            return null;
        }

        DateTime yearEnd = IndiaTaxYear.End(input.PeriodEnd);
        int age = yearEnd.Year - born.Year;
        return born.Date.AddYears(age) > yearEnd ? age - 1 : age;
    }

    // Days employed in the period from the start and leaving dates, since short stints are exempt in some states and Tamil Nadu charges only those there on the first day.
    private static bool EmployedLongEnough(IndiaProfessionalTaxRates pt, Employee employee, DateTime first, DateTime last)
    {
        if (pt.EmployedOnPeriodStart && employee.StartDate is { } joined && joined.Date > first)
        {
            return false;
        }

        // A casual engagement shows as joining and leaving dates no further apart than the state's limit, so a permanent hire late in the year still pays.
        if (pt.ShortEngagementDays is { } spell && employee.StartDate is { } began && employee.EndDate is { } ended && (ended.Date - began.Date).Days + 1 <= spell)
        {
            return false;
        }

        if (pt.MinimumDaysEmployed is not { } minimum)
        {
            return true;
        }

        DateTime from = employee.StartDate is { } start && start.Date > first ? start.Date : first;
        DateTime to = employee.EndDate is { } end && end.Date < last ? end.Date : last;
        return (to - from).Days + 1 >= minimum;
    }

    // Pay already made this tax year plus this month's pay for every month left in it that the employee is employed.
    private static decimal ProjectedYearly(IndiaPayInput input, decimal monthPay, Func<PayRunLine, decimal> earlierPay)
    {
        DateTime month = new(input.PeriodEnd.Year, input.PeriodEnd.Month, 1);
        int monthsLeft = Math.Max(1, MonthsEmployed(input.Employee, month, IndiaTaxYear.Start(month).AddMonths(11)));
        return input.EarlierInWageYear.Sum(earlierPay) + monthPay * monthsLeft;
    }

    // An earlier month's banded wage is on its Professional Tax line; a month with no tax taken falls back to its gross pay less the kinds the state leaves out.
    private static decimal EarlierWage(PayRunLine line, IndiaProfessionalTaxRates pt, string code)
    {
        if (line.India?.Statutory.FirstOrDefault(s => s.Code == code) is { } taken)
        {
            return taken.Wages;
        }

        return line.GrossPay - (line.India?.Earnings.Where(e => PayKindOf(e.CodeWages) is { } kind && pt.WageExcludes.Contains(kind)).Sum(e => e.Amount) ?? 0m);
    }

    // A line keeps its bonus as an earning, or in the line's own bonus when it has no earnings.
    private static decimal BonusOf(PayRunLine line) =>
        line.India?.Earnings is { Count: > 0 } earnings ? earnings.Where(e => e.CodeWages == IndiaCodeWagesTreatment.Bonus).Sum(e => e.Amount) : line.Bonus;

    private static decimal TakenOn(PayRunLine line, string code) =>
        line.India?.Statutory.Where(s => s.Code == code).Sum(s => s.Employee) ?? 0m;

    // The earlier lines of this tax year by the month their wages are for, so a void and its reversal fall in the same month.
    private static SortedDictionary<DateTime, List<PayRunLine>> EarlierMonths(IndiaPayInput input)
    {
        DateTime month = MonthOf(input.PeriodEnd);
        DateTime yearStart = IndiaTaxYear.Start(month);
        var months = new SortedDictionary<DateTime, List<PayRunLine>>();
        foreach (PayRunLine line in input.EarlierInWageYear)
        {
            if (line.India is not { } india || india.WageMonth == default)
            {
                continue;
            }

            DateTime paid = MonthOf(india.WageMonth);
            if (paid < yearStart || paid >= month)
            {
                continue;
            }

            if (!months.TryGetValue(paid, out List<PayRunLine>? lines))
            {
                months[paid] = lines = [];
            }

            lines.Add(line);
        }

        return months;
    }

    // The month's regular pay: the salary in force without the kinds the state leaves out, or without one the month's banded pay less its one-off pay.
    private static decimal RegularWage(IndiaProfessionalTaxRates pt, decimal grossPay, IndiaStateLevyContext context)
    {
        if (context.MonthlySalary is { } salary && salary > 0)
        {
            return Math.Max(0m, salary - pt.WageExcludes.Distinct().Sum(kind => context.MonthlySalaryByKind.GetValueOrDefault(kind)));
        }

        decimal oneOffs = OneOffKinds.Except(pt.WageExcludes).Sum(kind => context.PayByKind.GetValueOrDefault(kind));
        return Math.Max(0m, ProfessionalTaxWage(pt, grossPay, context) - oneOffs);
    }

    private static readonly IndiaPayKind[] OneOffKinds = [IndiaPayKind.Bonus, IndiaPayKind.Commission, IndiaPayKind.Gratuity, IndiaPayKind.Overtime];

    private static decimal MonthAmount(IndiaPtBand? band, DateTime month) =>
        band == null ? 0m : month.Month == 2 && band.February is { } february ? february : band.Amount;

    private static DateTime MonthOf(DateTime day) => new(day.Year, day.Month, 1);

    // Chandigarh takes a share missed in a month with no pay from the next pay, so each earlier month the employer paid for owes the employee's share too.
    private static decimal MissedShares(IndiaLabourWelfareFundRates lwf, IndiaPayInput input)
    {
        string code = IndiaStatutoryCodes.LabourWelfareFund(WorkState(input));
        decimal missed = 0m;
        foreach ((DateTime paid, List<PayRunLine> lines) in EarlierMonths(input))
        {
            List<IndiaStatutoryLine> charged = lines.SelectMany(l => l.India?.Statutory ?? []).Where(s => s.Code == code).ToList();
            if (charged.Sum(s => s.Employer) > 0 && input.Rates.LabourWelfareFundFor(lwf.State, paid.AddMonths(1).AddDays(-1), lwf.Fund) is { } rates)
            {
                missed += rates.Employee - charged.Sum(s => s.Employee);
            }
        }

        return Math.Max(0m, missed);
    }

    private static decimal Taken(IndiaPayInput input, string code) =>
        input.EarlierInWageYear.SelectMany(l => l.India?.Statutory ?? []).Where(s => s.Code == code).Sum(s => s.Employee);

    private static int MonthsEmployed(Employee employee, DateTime firstMonth, DateTime lastMonth)
    {
        int months = 0;
        for (DateTime m = firstMonth; m <= lastMonth; m = m.AddMonths(1))
        {
            DateTime end = m.AddMonths(1).AddDays(-1);
            if ((employee.StartDate is not { } start || start.Date <= end) && (employee.EndDate is not { } left || left.Date >= m))
            {
                months++;
            }
        }

        return months;
    }

    // The funds charge whoever is on the register on the fund's day of the deduction month, or at any time in it where the Act says "in the month".
    private static bool OnRegister(IndiaLabourWelfareFundRates lwf, Employee employee, DateTime monthEnd)
    {
        DateTime from = lwf.RegisterDay == IndiaLwfRegisterDay.AnyDayInMonth ? new DateTime(monthEnd.Year, monthEnd.Month, 1) : monthEnd;
        DateTime to = monthEnd;
        if (lwf.RegisterDay == IndiaLwfRegisterDay.LastWorkingDay)
        {
            from = to = monthEnd.DayOfWeek == DayOfWeek.Sunday ? monthEnd.AddDays(-1) : monthEnd;
        }

        return (employee.StartDate is not { } start || start.Date <= to) && (employee.EndDate is not { } end || end.Date >= from);
    }

    private static bool MemberByAge(IndiaLabourWelfareFundRates lwf, DateTime? born, DateTime registerDay)
    {
        if (born is not { } birthday || (lwf.FromAge == null && lwf.BelowAge == null))
        {
            return true;
        }

        int age = registerDay.Year - birthday.Year - (birthday.Date.AddYears(registerDay.Year - birthday.Year) > registerDay ? 1 : 0);
        return age >= (lwf.FromAge ?? 0) && (lwf.BelowAge is not { } below || age < below);
    }

    private static IndiaStatutoryLine Line(string code, IndiaStateRates rates, decimal employee, decimal employer, decimal wages) => new()
    {
        Code = code,
        Name = rates.Name,
        AgencyId = IndiaStatutoryCodes.AgencyFor(code),
        AgencyName = rates.AgencyNameOrDefault(),
        Employee = employee,
        Employer = employer,
        Wages = wages,
    };
}
