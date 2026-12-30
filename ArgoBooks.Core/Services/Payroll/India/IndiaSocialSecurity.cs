using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>The month's Provident Fund, pension, EDLI, PF admin charge and ESI, from the edition's central figures.</summary>
public static class IndiaSocialSecurity
{
    public const string PfName = "Provident Fund";
    public const string PensionName = "Pension (EPS)";
    public const string EdliName = "EDLI";
    public const string PfAdminName = "PF admin charge";
    public const string EsiName = "ESI";
    public const string EpfoName = "EPFO";
    public const string EsicName = "ESIC";

    public static IReadOnlyList<IndiaStatutoryLine> Calculate(IndiaPayInput input, IndiaWageBreakdown wages)
    {
        var lines = new List<IndiaStatutoryLine>();
        IndiaEmployee employee = input.Employee.India ?? new IndiaEmployee();
        if (wages.DaysEmployed == 0)
            return lines;

        if (input.Setup.ProvidentFund && employee.PfMember)
        {
            RequireProvidentFund(input.Rates);
            // The ceiling and pension age go by the days actually worked, so a September joiner after the 17th has only the new ceiling.
            (DateTime from, DateTime to) = IndiaWages.Employed(input);
            List<PayRunLine> sameMonth = IndiaWageMonthRuns.Earlier(input, wages.WageMonth);
            decimal codeWages = wages.CodeWages.Wages + sameMonth.Sum(l => l.India!.CodeWages);
            decimal basicPay = wages.BasicPay + sameMonth.Sum(l => l.India!.Earnings.Where(e => e.CodeWages.IsBasicPay()).Sum(e => e.Amount));
            IndiaPfMonth pf = IndiaProvidentFund.For(employee, codeWages, basicPay, from, to, input.Rates.ProvidentFund);
            List<IndiaStatutoryLine> month =
            [
                Line(IndiaStatutoryCodes.ProvidentFund, PfName, pf.Employee + pf.Voluntary, pf.EmployerPf, pf.PfWages),
                Line(IndiaStatutoryCodes.Pension, PensionName, 0m, pf.Pension, pf.PensionWages),
                Line(IndiaStatutoryCodes.Edli, EdliName, 0m, pf.Edli, pf.EdliWages),
                Line(IndiaStatutoryCodes.PfAdmin, PfAdminName, 0m, pf.Admin, pf.PfWages),
            ];

            // The ceiling is on the whole month's wages, so a second run in it takes only what the first left.
            lines.AddRange(sameMonth.Count == 0 ? month : IndiaWageMonthRuns.Less(month, sameMonth, keepWages: true));
        }

        if (input.Setup.Esi)
        {
            RequireEsi(input.Rates);
            DateTime periodStart = input.Rates.Esi.PeriodStart(wages.WageMonth);
            DateTime entered = input.Employee.StartDate?.Date is { } joined && joined > periodStart ? joined : periodStart;
            decimal atPeriodStart = IndiaWages.MonthlyCodeWagesOn(input, entered).Wages;
            if (IndiaEsi.IsCovered(employee, wages.MonthlyCodeWages.Wages, wages.WageMonth, input.EarlierInWageYear, input.Rates.Esi, atPeriodStart))
            {
                (decimal own, decimal employer) = IndiaEsi.Contributions(wages.CodeWages.Wages, wages.DaysPaid, input.Rates.Esi);
                lines.Add(Line(IndiaStatutoryCodes.Esi, EsiName, own, employer, wages.CodeWages.Wages));
            }
        }

        return lines;
    }

    /// <summary>
    /// Shares the month's EDLI and PF admin charge out over the run's members. Both are worked out on the whole wage month,
    /// rounded once and with the admin charge's minimum, less what earlier runs for the month already charged.
    /// </summary>
    public static void SettleRun(PayRun run, IReadOnlyList<PayRunLine> earlierThisWageMonth, IndiaPayrollRateTable rates)
    {
        IndiaProvidentFundRates pf = rates.ProvidentFund;
        Settle(run, earlierThisWageMonth, IndiaStatutoryCodes.Edli, pf.EdliRate, 0m);
        Settle(run, earlierThisWageMonth, IndiaStatutoryCodes.PfAdmin, pf.AdminRate, pf.AdminMinimum);
    }

    private static void Settle(PayRun run, IReadOnlyList<PayRunLine> earlier, string code, decimal rate, decimal minimum)
    {
        List<IndiaStatutoryLine> lines = [.. run.Lines.SelectMany(l => l.India?.Statutory ?? []).Where(s => s.Code == code)];
        if (lines.Count == 0)
            return;

        List<IndiaStatutoryLine> before = [.. earlier.SelectMany(l => l.India?.Statutory ?? []).Where(s => s.Code == code)];
        decimal runWages = lines.Sum(s => s.Wages);
        decimal monthWages = before.Sum(s => s.Wages) + runWages;
        decimal monthTotal = IndiaWages.Rupees(rate * monthWages);
        if (monthWages > 0m)
            monthTotal = Math.Max(monthTotal, minimum);

        Share(lines, Math.Max(0m, monthTotal - before.Sum(s => s.Employer)), runWages);
    }

    // Each member gets the whole rupees of their share of the wages, and the rupees left over go to the largest remainders, the earlier line first on a tie.
    private static void Share(List<IndiaStatutoryLine> lines, decimal total, decimal wages)
    {
        if (wages <= 0m)
        {
            for (int i = 0; i < lines.Count; i++)
                lines[i].Employer = i == 0 ? total : 0m;
            return;
        }

        var exact = lines.Select(s => total * s.Wages / wages).ToList();
        for (int i = 0; i < lines.Count; i++)
            lines[i].Employer = Math.Floor(exact[i]);

        int left = (int)(total - lines.Sum(s => s.Employer));
        foreach (int i in Enumerable.Range(0, lines.Count).OrderByDescending(i => exact[i] - Math.Floor(exact[i])).ThenBy(i => i).Take(left))
            lines[i].Employer += 1m;
    }

    private static void RequireProvidentFund(IndiaPayrollRateTable rates)
    {
        if (rates.ProvidentFund.EmployeeRate <= 0m || rates.ProvidentFund.WageCeilings.Count == 0)
            throw new IndiaPayrollNotSupportedException($"the {rates.EditionId} rates have no PF figures");
    }

    private static void RequireEsi(IndiaPayrollRateTable rates)
    {
        if (rates.Esi.EmployeeRate <= 0m || rates.Esi.WageCeiling <= 0m || rates.Esi.PeriodStartMonths.Count == 0)
            throw new IndiaPayrollNotSupportedException($"the {rates.EditionId} rates have no ESI figures");
    }

    /// <summary>What each central figure the pay run uses rests on, for every one not yet read on an official page, so the pay run can ask to confirm them before paying.</summary>
    public static IReadOnlyList<IndiaCentralSource> Unconfirmed(IndiaPayrollRateTable rates) =>
        [.. rates.ProvidentFund.Sources.Concat(rates.Esi.Sources).Concat(rates.Wages.Sources).Where(s => !s.Checked)];

    private static IndiaStatutoryLine Line(string code, string name, decimal employee, decimal employer, decimal wages) => new()
    {
        Code = code,
        Name = name,
        AgencyId = IndiaStatutoryCodes.AgencyFor(code),
        AgencyName = IndiaStatutoryCodes.AgencyFor(code) == IndiaStatutoryCodes.Epfo ? EpfoName : EsicName,
        Employee = employee,
        Employer = employer,
        Wages = wages,
    };
}
