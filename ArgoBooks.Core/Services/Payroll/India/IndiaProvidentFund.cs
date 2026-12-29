using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>One member's PF month: the wages each part is worked out on and the whole-rupee amounts.</summary>
/// <param name="Employee">The employee's 12%, with any voluntary PF in <paramref name="Voluntary"/> on top.</param>
/// <param name="EmployerPf">The employer's 12% less the pension share.</param>
/// <param name="Edli">EDLI on this member alone; a run settles EDLI and the admin charge on the whole month.</param>
public sealed record IndiaPfMonth(
    decimal PfWages, decimal PensionWages, decimal EdliWages,
    decimal Employee, decimal Voluntary, decimal EmployerPf, decimal Pension, decimal Edli, decimal Admin);

/// <summary>Works out the Provident Fund, pension, EDLI and admin charge on one member's month.</summary>
public static class IndiaProvidentFund
{
    /// <param name="codeWages">The month's Code wages.</param>
    /// <param name="basicPay">The month's basic pay, dearness allowance and retaining allowance, for a member whose PF is on basic only.</param>
    public static IndiaPfMonth For(IndiaEmployee member, decimal codeWages, decimal basicPay, DateTime periodStart, DateTime periodEnd,
        IndiaProvidentFundRates rates)
    {
        decimal basis = member.PfWageBasis == IndiaPfWageBasis.BasicUpToCeiling ? basicPay : codeWages;
        decimal capped = UpToCeiling(basis, periodStart, periodEnd, rates);
        decimal pfWages = member.PfWageBasis == IndiaPfWageBasis.AllCodeWages ? codeWages : capped;
        decimal pensionWages = member.InPensionScheme ? capped * PensionShare(member, periodStart, periodEnd, rates) : 0m;

        decimal employee = IndiaWages.Rupees(rates.EmployeeRate * pfWages);
        decimal employer = IndiaWages.Rupees(rates.EmployerRate * pfWages);
        decimal pension = Math.Min(employer, IndiaWages.Rupees(rates.PensionRate * pensionWages));
        return new IndiaPfMonth(
            IndiaWages.Rupees(pfWages), IndiaWages.Rupees(pensionWages), IndiaWages.Rupees(capped),
            employee,
            IndiaWages.Rupees(member.VoluntaryPfPercent / 100m * pfWages),
            employer - pension,
            pension,
            IndiaWages.Rupees(rates.EdliRate * capped),
            IndiaWages.Rupees(rates.AdminRate * pfWages));
    }

    /// <summary>The share of the period before the member reaches the pension scheme's end age: all of it, none, or the days before the birthday.</summary>
    public static decimal PensionShare(IndiaEmployee member, DateTime periodStart, DateTime periodEnd, IndiaProvidentFundRates rates)
    {
        if (member.DateOfBirth is not { } born || rates.PensionEndAge <= 0)
            return 1m;

        DateTime ends = born.Date.AddYears(rates.PensionEndAge);
        DateTime start = periodStart.Date, end = periodEnd.Date;
        if (ends <= start)
            return 0m;
        if (ends > end)
            return 1m;
        return (decimal)(ends - start).Days / ((end - start).Days + 1);
    }

    /// <summary>
    /// The wages up to the ceiling. When the ceiling changes inside the period, as on 17 September 2026,
    /// each part of the period is capped at its own ceiling and counted for its share of the days.
    /// </summary>
    public static decimal UpToCeiling(decimal wages, DateTime periodStart, DateTime periodEnd, IndiaProvidentFundRates rates)
    {
        DateTime start = periodStart.Date, end = periodEnd.Date;
        int days = (end - start).Days + 1;
        decimal ceilingAtStart = rates.CeilingOn(start)
                                 ?? throw new IndiaPayrollNotSupportedException($"the PF figures have no wage ceiling for {start:d MMMM yyyy}");

        var changes = rates.WageCeilings.Where(c => c.From.Date > start && c.From.Date <= end).OrderBy(c => c.From).ToList();
        if (changes.Count == 0 || days < 1)
            return Math.Min(wages, ceilingAtStart);

        decimal total = 0m;
        DateTime from = start;
        decimal ceiling = ceilingAtStart;
        foreach (IndiaDatedAmount change in changes)
        {
            total += Math.Min(wages, ceiling) * (change.From.Date - from).Days / days;
            from = change.From.Date;
            ceiling = change.Amount;
        }

        return total + Math.Min(wages, ceiling) * ((end - from).Days + 1) / days;
    }

    /// <summary>
    /// Whether someone joining on the day with these monthly Code wages goes into the pension scheme: only those whose wages are
    /// within the ceiling when they join are. A day before the edition's first ceiling goes by that first ceiling.
    /// </summary>
    public static bool JoinsPensionScheme(decimal monthlyCodeWages, DateTime joined, IndiaProvidentFundRates rates) =>
        (rates.CeilingOn(joined) ?? rates.WageCeilings.MinBy(c => c.From)?.Amount) is { } ceiling && monthlyCodeWages <= ceiling;
}
