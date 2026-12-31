using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>What one pay's pension contributions are worked out from.</summary>
/// <param name="PayDate">The pay date, which decides the pensions in force and the employee's age for the relief limit.</param>
/// <param name="PensionablePay">The pay a percent contribution is taken from: the period's cash pay, benefits left out.</param>
/// <param name="PayForLimit">This pay's gross pay less salary sacrifice, which the age-related limit and the employer PRSA limit are shares of.</param>
public sealed record IePensionInput(Employee Employee, DateTime PayDate, decimal PensionablePay, decimal PayForLimit, IePayrollRateTable Rates)
{
    /// <summary>The company runs an occupational pension scheme, so an RAC gets no relief through payroll.</summary>
    public bool HasOccupationalScheme { get; init; }

    /// <summary>This employment's recorded lines earlier in the tax year, voids included, for the limits worked to date.</summary>
    public IReadOnlyList<IePayLine> EarlierThisYear { get; init; } = [];

    /// <summary>The employee's expected pay for the year, which the employer PRSA limit goes by; null uses the pay to date.</summary>
    public decimal? YearlyPay { get; init; }
}

/// <summary>One pension's contributions this pay.</summary>
/// <param name="ReliefAllowed">The part of the employee's contribution that comes off pay for income tax.</param>
public sealed record IePensionContribution(IePension Pension, decimal Employee, decimal Employer, decimal ReliefAllowed)
{
    /// <summary>What the provider is owed for this pay, by the 21st of the next month.</summary>
    public decimal ProviderOwed => Employee + Employer;

    public IePensionLine ToLine() => new()
    {
        PensionId = Pension.Id,
        Type = Pension.Type,
        Provider = Pension.Provider,
        TracingNumber = Pension.TracingNumber,
        Employee = Employee,
        Employer = Employer,
        ReliefAllowed = ReliefAllowed,
    };
}

/// <summary>One pay's pension contributions, the relief under the net pay arrangement and any employer PRSA contributions that are a benefit.</summary>
public sealed record IePensionResult(IReadOnlyList<IePensionContribution> Contributions, IReadOnlyList<IeNote> Notes)
{
    /// <summary>The age-related limit for the employee in percent, 15 meaning 15%.</summary>
    public decimal LimitPercent { get; init; }

    /// <summary>The part of this pay's contributions that could have reduced pay for income tax but is over the limit.</summary>
    public decimal OverLimit { get; init; }

    /// <summary>Employer PRSA contributions over the employer limit, as a benefit for <see cref="IePayFigures.WithBenefits"/>; null when there are none.</summary>
    public IeBenefitLine? EmployerPrsaExcess { get; init; }

    /// <summary>What comes off pay for income tax, for <see cref="IePayFigures.WithPensionRelief"/>.</summary>
    public decimal Relief => Contributions.Sum(c => c.ReliefAllowed);

    /// <summary>The employee's contributions, which come off net pay.</summary>
    public decimal Employee => Contributions.Sum(c => c.Employee);

    /// <summary>The employer's contributions, which are a cost and not pay.</summary>
    public decimal Employer => Contributions.Sum(c => c.Employer);

    public IReadOnlyList<IePensionLine> Lines => [.. Contributions.Select(c => c.ToLine())];
}

/// <summary>Pensions through payroll: contributions, relief under the net pay arrangement within the age-related limits, and the employer PRSA limit.</summary>
public static class IePensions
{
    public const string EmployerPrsaExcessName = "Employer PRSA contributions over the limit";

    /// <summary>The employee's name and the contributions over the limit this pay.</summary>
    public const string OverLimitSentence = "{0}'s pension contributions are over the age-related limit, so €{1} of them doesn't reduce pay for income tax.";

    public static IePensionResult Calculate(IePensionInput input)
    {
        IePensionRates rates = input.Rates.Pensions;
        Employee employee = input.Employee;
        bool racRelieved = !input.HasOccupationalScheme;
        IReadOnlyList<IePensionLine> earlier = [.. input.EarlierThisYear.SelectMany(l => l.Pensions)];

        var made = new List<(IePension Pension, decimal Employee, decimal Employer)>();
        if (input.PensionablePay > 0m)
        {
            foreach (IePension pension in (employee.Ie?.Pensions ?? []).Where(p => InForce(p, input.PayDate)))
                made.Add((pension, Amount(pension.EmployeeKind, pension.EmployeeAmount, input.PensionablePay), Amount(pension.EmployerKind, pension.EmployerAmount, input.PensionablePay)));
        }

        decimal payToDate = input.EarlierThisYear.Sum(l => l.PayForUsc) + input.PayForLimit;
        int? age = employee.Ie?.DateOfBirth is { } born ? IeMinimumWage.Age(born, input.PayDate) : null;
        // Without a date of birth the youngest band's limit applies, which never gives more relief than is due.
        decimal limitPercent = rates.LimitPercentFor(age ?? 0);

        decimal ageLimitToDate = Cents(Math.Clamp(payToDate, 0m, rates.EarningsCap) * limitPercent / 100m);
        decimal ageRelief = Relief(made.Where(m => InAgePool(m.Pension.Type, racRelieved)).Sum(m => m.Employee),
            earlier.Where(p => InAgePool(p.Type, racRelieved)).ToList(), ageLimitToDate);
        decimal continuanceLimitToDate = Cents(Math.Max(0m, payToDate) * rates.IncomeContinuancePercent / 100m);
        decimal continuanceRelief = Relief(made.Where(m => m.Pension.Type == IePensionType.IncomeContinuance).Sum(m => m.Employee),
            earlier.Where(p => p.Type == IePensionType.IncomeContinuance).ToList(), continuanceLimitToDate);

        var contributions = new List<IePensionContribution>();
        foreach ((IePension pension, decimal own, decimal employer) in made)
        {
            decimal relief = 0m;
            if (InAgePool(pension.Type, racRelieved))
                relief = Take(ref ageRelief, own);
            else if (pension.Type == IePensionType.IncomeContinuance)
                relief = Take(ref continuanceRelief, own);
            contributions.Add(new IePensionContribution(pension, own, employer, relief));
        }

        decimal relievable = contributions.Where(c => InAgePool(c.Pension.Type, racRelieved) || c.Pension.Type == IePensionType.IncomeContinuance).Sum(c => c.Employee);
        decimal overLimit = relievable - contributions.Sum(c => c.ReliefAllowed);
        List<IeNote> notes = overLimit > 0m ? [new IeNote(IeNoteKind.PensionOverReliefLimit, employee.Id, Blocks: false, Amount: overLimit)] : [];

        return new IePensionResult(contributions, notes)
        {
            LimitPercent = limitPercent,
            OverLimit = overLimit,
            EmployerPrsaExcess = EmployerPrsaExcess(input, contributions, earlier, payToDate, rates),
        };
    }

    /// <summary>The day a pay's contributions are due to the provider: the edition's day of the month after the pay month, the 21st in 2027.</summary>
    public static DateTime DueBy(DateTime payDate, IeDeadlines deadlines)
    {
        DateTime nextMonth = new DateTime(payDate.Year, payDate.Month, 1).AddMonths(1);
        return nextMonth.AddDays(Math.Clamp(deadlines.PensionDay, 1, DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month)) - 1);
    }

    /// <summary>An occupational scheme, AVC, PRSA and PEPP share the age-related limit, and so does an RAC when the company has no occupational scheme.</summary>
    public static bool InAgePool(IePensionType type, bool racRelieved) => type switch
    {
        IePensionType.Occupational or IePensionType.Avc or IePensionType.Prsa or IePensionType.Pepp => true,
        IePensionType.Rac => racRelieved,
        _ => false,
    };

    private static bool InForce(IePension pension, DateTime payDate) =>
        (pension.From is not { } from || from.Date <= payDate.Date) && (pension.To is not { } to || to.Date >= payDate.Date);

    private static decimal Amount(IeAmountKind kind, decimal amount, decimal pensionablePay) =>
        kind == IeAmountKind.Percent ? Cents(pensionablePay * amount / 100m) : amount;

    // The limit is a share of the year's pay so far, so relief held back earlier comes back as pay to date grows, never more than this pay's contributions.
    private static decimal Relief(decimal contributedNow, List<IePensionLine> earlier, decimal limitToDate)
    {
        decimal contributedToDate = earlier.Sum(p => p.Employee) + contributedNow;
        decimal allowedToDate = Math.Min(contributedToDate, limitToDate);
        return Math.Clamp(allowedToDate - earlier.Sum(p => p.ReliefAllowed), 0m, Math.Max(0m, contributedNow));
    }

    private static decimal Take(ref decimal pool, decimal amount)
    {
        decimal taken = Math.Clamp(pool, 0m, Math.Max(0m, amount));
        pool -= taken;
        return taken;
    }

    private static IeBenefitLine? EmployerPrsaExcess(IePensionInput input, List<IePensionContribution> contributions, IReadOnlyList<IePensionLine> earlier,
        decimal payToDate, IePensionRates rates)
    {
        decimal paidToDate = earlier.Where(p => p.Type == IePensionType.Prsa).Sum(p => p.Employer)
            + contributions.Where(c => c.Pension.Type == IePensionType.Prsa).Sum(c => c.Employer);
        decimal limit = Cents(Math.Max(payToDate, input.YearlyPay ?? payToDate) * rates.EmployerPrsaLimitPercent / 100m);
        decimal charged = input.EarlierThisYear.SelectMany(l => l.Benefits).Where(b => b.Kind == IeBenefitKind.EmployerPrsaExcess).Sum(b => b.Amount);
        decimal excess = Math.Max(0m, paidToDate - limit) - charged;
        return excess > 0m ? new IeBenefitLine { Kind = IeBenefitKind.EmployerPrsaExcess, Name = EmployerPrsaExcessName, Amount = excess } : null;
    }

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
