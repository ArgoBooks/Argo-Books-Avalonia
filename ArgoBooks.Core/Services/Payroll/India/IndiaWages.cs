using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>A month's pay split into Code wages and the items the Labour Codes leave out of them.</summary>
/// <param name="Total">All pay counted in the half-of-pay test: everything but gratuity.</param>
/// <param name="Included">Basic, dearness allowance, retaining allowance and every other part that counts as wages.</param>
/// <param name="LeftOut">The left-out items the test counts, such as HRA, conveyance, overtime, bonus and commission.</param>
/// <param name="AddedBack">The part of the left-out items above the limit share of all pay, which counts as wages anyway.</param>
public sealed record IndiaCodeWages(decimal Total, decimal Included, decimal LeftOut, decimal AddedBack)
{
    /// <summary>The wages PF, ESI, gratuity and bonus are worked out on.</summary>
    public decimal Wages => Included + AddedBack;

    /// <summary>The left-out items as a share of all pay, such as 0.2 for 20%.</summary>
    public decimal LeftOutShare => Total == 0m ? 0m : LeftOut / Total;

    public static IndiaCodeWages Of(IEnumerable<(IndiaCodeWagesTreatment Treatment, decimal Amount)> parts, decimal limit)
    {
        decimal included = 0m, leftOut = 0m;
        foreach ((IndiaCodeWagesTreatment treatment, decimal amount) in parts)
        {
            if (treatment.IsIncluded())
                included += amount;
            else if (treatment.CountsTowardsHalf())
                leftOut += amount;
        }

        decimal total = included + leftOut;
        decimal addedBack = Math.Max(0m, IndiaWages.Rupees(leftOut - limit * total));
        return new IndiaCodeWages(total, included, leftOut, addedBack);
    }
}

/// <summary>One employee's pay for the month, by component, with the days it covers and its Code wages.</summary>
/// <param name="WageMonth">The first day of the month the wages are for.</param>
/// <param name="DaysEmployed">Days of the period between the employee's joining and leaving dates.</param>
/// <param name="DaysPaid">Days employed less days without pay.</param>
/// <param name="CodeWages">The month's Code wages, from what is actually paid.</param>
/// <param name="MonthlyCodeWages">Code wages on the full monthly salary in force at the end of the period, which ESI coverage and the overtime rate go by.</param>
public sealed record IndiaWageBreakdown(
    DateTime WageMonth,
    int DaysInMonth,
    int DaysEmployed,
    decimal DaysPaid,
    IReadOnlyList<IndiaEarning> Earnings,
    IndiaCodeWages CodeWages,
    IndiaCodeWages MonthlyCodeWages)
{
    public decimal Gross => Earnings.Sum(e => e.Amount);

    /// <summary>Basic pay, dearness allowance and retaining allowance paid this month.</summary>
    public decimal BasicPay => Earnings.Where(e => e.CodeWages.IsBasicPay()).Sum(e => e.Amount);
}

/// <summary>Works out a month's pay from the employee's salary: days employed and without pay, overtime, one-off pay and Code wages.</summary>
public static class IndiaWages
{
    /// <summary>The component an employee without salary components is paid under, from the pay run line's base pay.</summary>
    public const string SalaryId = "salary";

    /// <summary>Rounds to whole rupees, half a rupee up, as payroll amounts are paid.</summary>
    public static decimal Rupees(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    public static IndiaWageBreakdown For(IndiaPayInput input)
    {
        IndiaWageRules rules = input.Rates.Wages;
        if (rules.ExcludedShareLimit <= 0m || rules.OvertimeDaysPerMonth <= 0m || rules.OvertimeHoursPerDay <= 0m)
            throw new IndiaPayrollNotSupportedException($"The {input.Rates.EditionId} rates have no Code wages or overtime figures.");

        DateTime start = input.PeriodStart.Date;
        DateTime end = input.PeriodEnd.Date;
        if (end < start)
            throw new IndiaPayrollNotSupportedException("the pay period ends before it starts");

        // A period inside one month, such as a final settlement for 1 to 15 January, pays its days out of the whole month's.
        int daysInMonth = start.Year == end.Year && start.Month == end.Month
            ? DateTime.DaysInMonth(end.Year, end.Month)
            : (end - start).Days + 1;

        (DateTime from, DateTime to) = Employed(input);
        int employed = Math.Max(0, (to - from).Days + 1);

        IndiaPayLine india = input.Line.India ?? new IndiaPayLine();
        decimal unpaid = Math.Clamp(india.DaysWithoutPay, 0m, employed);
        IndiaPayrollSetup setup = input.Setup;

        var earnings = new List<IndiaEarning>();
        IReadOnlyList<IndiaComponentAmount> salaryAtEnd = SalaryOn(input, employed > 0 ? to : end);
        if (employed > 0)
        {
            AddMonthlyEarnings(input, setup, earnings, salaryAtEnd, from, employed, daysInMonth, unpaid);
        }

        IndiaCodeWages monthly = IndiaCodeWages.Of(
            salaryAtEnd.Select(a => (Component(setup, a.ComponentId).CodeWages, a.Amount)), rules.ExcludedShareLimit);

        if (india.OvertimeHours != 0m)
        {
            IndiaSalaryComponent overtime = setup.Components.FirstOrDefault(c => c.PaidAs == IndiaComponentPaidAs.OvertimeHours)
                                            ?? Default(IndiaSalaryComponent.OvertimeId)!;
            decimal hourly = monthly.Wages / rules.OvertimeDaysPerMonth / rules.OvertimeHoursPerDay * rules.OvertimeMultiplier;
            earnings.Add(Earning(overtime, 0m, Rupees(hourly * india.OvertimeHours)));
        }

        if (input.Line.Bonus != 0m)
        {
            earnings.Add(Earning(setup.Component(IndiaSalaryComponent.BonusId) ?? Default(IndiaSalaryComponent.BonusId)!, 0m, input.Line.Bonus));
        }

        foreach (IndiaComponentAmount oneOff in india.OneOffs.Where(o => o.Amount != 0m))
        {
            earnings.Add(Earning(Component(setup, oneOff.ComponentId), 0m, oneOff.Amount, oneOff.TaxExempt));
        }

        IndiaCodeWages codeWages = IndiaCodeWages.Of(earnings.Select(e => (e.CodeWages, e.Amount)), rules.ExcludedShareLimit);
        return new IndiaWageBreakdown(new DateTime(end.Year, end.Month, 1), daysInMonth, employed, employed - unpaid, earnings, codeWages, monthly);
    }

    /// <summary>Code wages on the full monthly salary in force on the day.</summary>
    public static IndiaCodeWages MonthlyCodeWagesOn(IndiaPayInput input, DateTime day) =>
        IndiaCodeWages.Of(SalaryOn(input, day).Select(a => (Component(input.Setup, a.ComponentId).CodeWages, a.Amount)),
            input.Rates.Wages.ExcludedShareLimit);

    /// <summary>The days of the period the employee is on the payroll, from joining to leaving.</summary>
    public static (DateTime From, DateTime To) Employed(IndiaPayInput input)
    {
        DateTime start = input.PeriodStart.Date, end = input.PeriodEnd.Date;
        DateTime from = input.Employee.StartDate?.Date is { } joined && joined > start ? joined : start;
        DateTime to = input.Employee.EndDate?.Date is { } left && left < end ? left : end;
        return (from, to);
    }

    // A salary change inside the period pays each day at the salary in force that day.
    private static void AddMonthlyEarnings(IndiaPayInput input, IndiaPayrollSetup setup, List<IndiaEarning> earnings,
        IReadOnlyList<IndiaComponentAmount> salaryAtEnd, DateTime from, int employed, int daysInMonth, decimal unpaid)
    {
        var dayTotals = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var order = salaryAtEnd.Select(a => a.ComponentId).ToList();
        for (int day = 0; day < employed; day++)
        {
            foreach (IndiaComponentAmount amount in SalaryOn(input, from.AddDays(day)))
            {
                if (!dayTotals.ContainsKey(amount.ComponentId) && !order.Contains(amount.ComponentId, StringComparer.OrdinalIgnoreCase))
                    order.Add(amount.ComponentId);
                dayTotals[amount.ComponentId] = dayTotals.GetValueOrDefault(amount.ComponentId) + amount.Amount;
            }
        }

        decimal divisor = setup.UnpaidDayBasis switch
        {
            IndiaUnpaidDayBasis.Thirty => 30m,
            IndiaUnpaidDayBasis.TwentySix => 26m,
            _ => daysInMonth,
        };

        foreach (string id in order)
        {
            decimal dayTotal = dayTotals.GetValueOrDefault(id);
            decimal earned = dayTotal / daysInMonth - dayTotal / employed * unpaid / divisor;
            decimal rate = salaryAtEnd.Where(a => string.Equals(a.ComponentId, id, StringComparison.OrdinalIgnoreCase)).Sum(a => a.Amount);
            earnings.Add(Earning(Component(setup, id), rate, Rupees(Math.Max(0m, earned))));
        }
    }

    private static IReadOnlyList<IndiaComponentAmount> SalaryOn(IndiaPayInput input, DateTime day)
    {
        if (input.Employee.India?.SalaryOn(day) is { } salary)
            return salary.Components;

        // Without salary components the line's base pay is the monthly salary, all of it wages.
        return input.Line.BasePay == 0m ? [] : [new IndiaComponentAmount { ComponentId = SalaryId, Amount = input.Line.BasePay }];
    }

    private static IndiaSalaryComponent Component(IndiaPayrollSetup setup, string id)
    {
        if (setup.Component(id) is { } component)
            return component;
        if (string.Equals(id, SalaryId, StringComparison.OrdinalIgnoreCase))
            return new IndiaSalaryComponent { Id = SalaryId, Name = "Salary" };
        return Default(id) ?? throw new IndiaPayrollNotSupportedException($"the salary component '{id}' is no longer in payroll setup");
    }

    private static IndiaSalaryComponent? Default(string id) =>
        IndiaSalaryComponent.Defaults().Concat(IndiaSalaryComponent.Leaving()).FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    private static IndiaEarning Earning(IndiaSalaryComponent component, decimal rate, decimal amount, decimal taxExempt = 0m) => new()
    {
        ComponentId = component.Id,
        Name = component.Name,
        CodeWages = component.CodeWages,
        Taxable = component.Taxable,
        PaidAs = component.PaidAs,
        MonthlyRate = rate,
        Amount = amount,
        TaxExempt = taxExempt,
    };
}
