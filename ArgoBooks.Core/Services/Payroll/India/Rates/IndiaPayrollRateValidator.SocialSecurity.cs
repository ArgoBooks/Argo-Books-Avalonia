using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India.Rates;

public static partial class IndiaPayrollRateValidator
{
    // The PF, ESI and Code wages figures, which every pay run uses, so a missing or misplaced figure stops the edition.
    private static void CheckSocialSecurity(IndiaPayrollRateTable table, List<string> problems)
    {
        IndiaProvidentFundRates pf = table.ProvidentFund;
        Rate("providentFund.employeeRate", pf.EmployeeRate, problems);
        Rate("providentFund.employerRate", pf.EmployerRate, problems);
        Rate("providentFund.pensionRate", pf.PensionRate, problems);
        Rate("providentFund.edliRate", pf.EdliRate, problems);
        Rate("providentFund.adminRate", pf.AdminRate, problems);
        if (pf.PensionRate > pf.EmployerRate)
            problems.Add("providentFund.pensionRate must not be more than employerRate, since the pension share comes out of it.");
        if (pf.PensionEndAge is < 50 or > 70)
            problems.Add("providentFund.pensionEndAge must be an age from 50 to 70, such as 58.");
        if (pf.AdminMinimum < 0m)
            problems.Add("providentFund.adminMinimum must not be negative.");

        if (pf.WageCeilings.Count == 0)
        {
            problems.Add("providentFund.wageCeilings is empty.");
        }
        else
        {
            if (pf.WageCeilings[0].From.Date > table.EffectiveFrom.Date)
                problems.Add($"providentFund.wageCeilings must start on or before {table.EffectiveFrom:yyyy-MM-dd}, so every pay date has a ceiling.");
            for (int i = 0; i < pf.WageCeilings.Count; i++)
            {
                if (pf.WageCeilings[i].Amount <= 0m)
                    problems.Add($"providentFund.wageCeilings entry {i + 1} must be more than zero.");
                if (i > 0 && pf.WageCeilings[i].From.Date <= pf.WageCeilings[i - 1].From.Date)
                    problems.Add($"providentFund.wageCeilings must be in date order; entry {i + 1} starts on {pf.WageCeilings[i].From:yyyy-MM-dd}.");
                if (i > 0 && !table.Covers(pf.WageCeilings[i].From))
                    problems.Add($"providentFund.wageCeilings entry {i + 1} starts on {pf.WageCeilings[i].From:yyyy-MM-dd}, outside {table.EditionId}.");
            }
        }

        IndiaEsiRates esi = table.Esi;
        Rate("esi.employeeRate", esi.EmployeeRate, problems);
        Rate("esi.employerRate", esi.EmployerRate, problems);
        if (esi.WageCeiling <= 0m)
            problems.Add("esi.wageCeiling must be more than zero.");
        if (esi.DisabilityWageCeiling < esi.WageCeiling)
            problems.Add("esi.disabilityWageCeiling must be at least wageCeiling.");
        if (esi.NoEmployeeShareDailyWage < 0m)
            problems.Add("esi.noEmployeeShareDailyWage must not be negative.");
        if (esi.PeriodStartMonths.Count == 0 || esi.PeriodStartMonths.Any(m => m is < 1 or > 12) || esi.PeriodStartMonths.Distinct().Count() != esi.PeriodStartMonths.Count)
            problems.Add("esi.periodStartMonths must list distinct months from 1 to 12.");

        IndiaWageRules wages = table.Wages;
        if (wages.ExcludedShareLimit is <= 0m or > 1m)
            problems.Add("wages.excludedShareLimit must be more than 0 and at most 1.");
        if (wages.OvertimeMultiplier < 1m)
            problems.Add("wages.overtimeMultiplier must be at least 1.");
        if (wages.OvertimeDaysPerMonth <= 0m || wages.OvertimeHoursPerDay <= 0m)
            problems.Add("wages.overtimeDaysPerMonth and overtimeHoursPerDay must be more than zero.");

        foreach (IndiaCentralSource source in pf.Sources.Concat(esi.Sources).Concat(wages.Sources))
        {
            if (string.IsNullOrWhiteSpace(source.Covers) || string.IsNullOrWhiteSpace(source.Url))
                problems.Add("Every source needs what it covers and its url.");
        }
    }

    private static void Rate(string name, decimal rate, List<string> problems)
    {
        if (rate is <= 0m or >= 1m)
            problems.Add($"{name} must be a fraction more than 0 and less than 1, such as 0.12 for 12%.");
    }
}
