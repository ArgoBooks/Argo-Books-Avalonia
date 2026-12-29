using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>What the employer pays each month on top of a full month's salary.</summary>
/// <param name="ProvidentFund">The employer's PF and pension share, with EDLI and the admin charge on the member alone.</param>
public sealed record IndiaMonthlyEmployerCost(decimal ProvidentFund, decimal Esi)
{
    public decimal Total => ProvidentFund + Esi;
}

/// <summary>One month's Professional Tax and welfare fund for an employee, the employer's fund share included.</summary>
/// <param name="Month">The first day of the month.</param>
public sealed record IndiaLevyMonth(DateTime Month, decimal ProfessionalTax, decimal WelfareFund, decimal WelfareFundEmployer);

/// <summary>How a levy falls over the year, such as Maharashtra's 200 a month with 300 in February.</summary>
/// <param name="Months">The months anything is taken in, April first.</param>
/// <param name="Others">The months that take something other than the usual amount, April first.</param>
public sealed record IndiaLevyPattern(decimal Usual, IReadOnlyList<int> Months, IReadOnlyList<(int Month, decimal Amount)> Others)
{
    public bool EveryMonth => Months.Count == 12;

    /// <summary>The pattern of the amounts by month, or null when nothing is taken in any month.</summary>
    public static IndiaLevyPattern? Of(IEnumerable<(int Month, decimal Amount)> months)
    {
        var taken = months.Where(m => m.Amount != 0m).OrderBy(m => TaxYearIndex(m.Month)).ToList();
        if (taken.Count == 0)
            return null;

        decimal usual = taken.GroupBy(m => m.Amount)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => TaxYearIndex(g.First().Month))
            .First().Key;
        return new IndiaLevyPattern(usual, taken.Select(m => m.Month).ToList(), taken.Where(m => m.Amount != usual).ToList());
    }

    private static int TaxYearIndex(int month) => (month + 8) % 12;
}

/// <summary>The figures the employee window and the salary components window show between pay runs, worked out by the same rules as a pay run.</summary>
public static class IndiaEmployeeFigures
{
    /// <summary>The Code wages of a monthly salary, from the components the setup pays monthly.</summary>
    public static IndiaCodeWages CodeWages(IEnumerable<IndiaComponentAmount> salary, IndiaPayrollSetup setup, IndiaPayrollRateTable rates) =>
        IndiaCodeWages.Of(Monthly(salary, setup).Select(p => (p.Component.CodeWages, p.Amount)), rates.Wages.ExcludedShareLimit);

    /// <summary>The employer's PF, pension, EDLI and admin on a full month of the salary, and its ESI when the employee is covered.</summary>
    public static IndiaMonthlyEmployerCost EmployerCost(IndiaEmployee india, IEnumerable<IndiaComponentAmount> salary, IndiaPayrollSetup setup,
        IndiaPayrollRateTable rates, DateTime month, bool esiCovered)
    {
        var parts = Monthly(salary, setup).ToList();
        IndiaCodeWages wages = IndiaCodeWages.Of(parts.Select(p => (p.Component.CodeWages, p.Amount)), rates.Wages.ExcludedShareLimit);
        DateTime start = new(month.Year, month.Month, 1);
        DateTime end = start.AddMonths(1).AddDays(-1);

        decimal pf = 0m;
        if (setup.ProvidentFund && india.PfMember && rates.ProvidentFund.CeilingOn(start) != null)
        {
            decimal basicPay = parts.Where(p => p.Component.CodeWages.IsBasicPay()).Sum(p => p.Amount);
            IndiaPfMonth member = IndiaProvidentFund.For(india, wages.Wages, basicPay, start, end, rates.ProvidentFund);
            pf = member.EmployerPf + member.Pension + member.Edli + member.Admin;
        }

        decimal esi = setup.Esi && esiCovered ? Math.Ceiling(rates.Esi.EmployerRate * wages.Wages) : 0m;
        return new IndiaMonthlyEmployerCost(pf, esi);
    }

    /// <summary>Whether the employee is covered by ESI in the month, and the last day of the contribution period that cover runs to.</summary>
    public static (bool Covered, DateTime Until) Esi(CompanyData data, Employee employee, decimal monthlyCodeWages, IndiaPayrollRateTable rates, DateTime month)
    {
        DateTime wageMonth = new(month.Year, month.Month, 1);
        DateTime yearStart = IndiaTaxYear.Start(wageMonth);
        var earlier = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Id))
            .Where(l => l.India is { } india && india.WageMonth >= yearStart && india.WageMonth <= wageMonth)
            .ToList();
        DateTime periodStart = rates.Esi.PeriodStart(wageMonth);
        DateTime entered = employee.StartDate?.Date is { } joined && joined > periodStart ? joined : periodStart;
        decimal? atPeriodStart = employee.India?.SalaryOn(entered) is { } salary
            ? CodeWages(salary.Components, data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup(), rates).Wages
            : null;
        bool covered = IndiaEsi.IsCovered(employee.India ?? new IndiaEmployee(), monthlyCodeWages, wageMonth, earlier, rates.Esi, atPeriodStart);
        return (covered, IndiaEsi.CoveredUntil(wageMonth, rates.Esi));
    }

    /// <summary>Each month's Professional Tax and welfare fund over the tax year holding the date, on the salaries the person has.</summary>
    public static IReadOnlyList<IndiaLevyMonth> LevyYear(Employee employee, IndiaPayrollSetup setup, IndiaPayrollRateTable rates, DateTime date)
    {
        Employee allYear = AllYear(employee);
        DateTime yearStart = IndiaTaxYear.Start(date);
        var earlier = new List<PayRunLine>();
        var year = new List<IndiaLevyMonth>();
        for (int i = 0; i < 12; i++)
        {
            DateTime start = yearStart.AddMonths(i);
            DateTime end = start.AddMonths(1).AddDays(-1);
            PayRunLine line = IndiaPayrollService.NewLine(allYear);
            var input = new IndiaPayInput(allYear, line, end, start, end, rates, [.. earlier]) { Setup = setup };
            IndiaWageBreakdown wages = IndiaWages.For(input);
            IReadOnlyList<IndiaStatutoryLine> levies = IndiaStateLevies.Calculate(input, wages.Gross, IndiaStateLevies.ContextFor(input, wages));

            line.GrossPay = wages.Gross;
            line.India!.WageMonth = start;
            line.India.Statutory = [.. levies];
            earlier.Add(line);

            var pt = levies.Where(l => l.Code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal)).ToList();
            var lwf = levies.Where(l => l.Code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal)).ToList();
            year.Add(new IndiaLevyMonth(start, pt.Sum(l => l.Employee), lwf.Sum(l => l.Employee), lwf.Sum(l => l.Employer)));
        }

        return year;
    }

    /// <summary>The work state's band that charges the employee nothing at this monthly pay, for saying where the tax starts; null when their band charges something.</summary>
    public static IndiaPtBand? NilBand(Employee employee, decimal monthlyPay, IndiaPayrollSetup setup, IndiaPayrollRateTable rates, DateTime date)
    {
        string state = RegionCodes.Known("India", employee.Province) ?? employee.Province.Trim().ToUpperInvariant();
        var context = new IndiaStateLevyContext
        {
            LocalBodies = setup.StateLevies.ProfessionalTaxLocalBodies,
            CustomBands = setup.StateLevies.ProfessionalTaxCustomBands.ToDictionary(p => p.Key, p => (IReadOnlyList<IndiaPtBand>)p.Value, StringComparer.OrdinalIgnoreCase),
        };
        if (IndiaStateLevies.ProfessionalTaxRatesFor(rates, state, date, employee, context) is not { Levied: true, Shape: IndiaPtShape.MonthlyBands } pt)
            return null;

        IndiaPtBand? band = IndiaPtBand.For(pt.BandsFor(employee.India?.Gender ?? IndiaGender.Male), monthlyPay);
        return band is { Amount: 0m, Edge: not null } ? band : null;
    }

    private static IEnumerable<(IndiaSalaryComponent Component, decimal Amount)> Monthly(IEnumerable<IndiaComponentAmount> salary, IndiaPayrollSetup setup) =>
        salary.Select(a => (Component: setup.Component(a.ComponentId) ?? Default(a.ComponentId), a.Amount))
            .Where(p => p.Component.PaidAs == IndiaComponentPaidAs.Monthly);

    private static IndiaSalaryComponent Default(string id) =>
        IndiaSalaryComponent.Defaults().FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? new IndiaSalaryComponent { Id = id, Name = id };

    // A copy employed from before the year to after it, so short service in the year being described doesn't hide the usual amounts.
    private static Employee AllYear(Employee employee) => new()
    {
        Id = employee.Id,
        Name = employee.Name,
        Province = employee.Province,
        PayType = employee.PayType,
        PayRate = employee.PayRate,
        PayFrequency = employee.PayFrequency,
        Address = employee.Address,
        India = employee.India,
    };
}
