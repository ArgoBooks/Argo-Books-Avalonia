using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>The work state's disability and paid leave programs, such as California SDI or Washington PFML.</summary>
public static class UsStatePrograms
{
    /// <summary>One line per program the employee isn't exempt from, coded <c>program:ST:{code}</c> and paid to the agency the state file names.</summary>
    /// <param name="account">The company's setup row for the state, which holds the per-pay amounts the owner types for programs a private plan sets.</param>
    /// <param name="companyEmployeeCount">The company's employee count; a program's employer share is waived below its <c>EmployerExemptUnder</c>.</param>
    public static List<UsTaxLine> Calculate(UsStateRates state, decimal wages, int payPeriodsPerYear, UsYearToDate yearToDate,
        UsEmployee us, UsStateAccount? account, int companyEmployeeCount)
    {
        var lines = new List<UsTaxLine>();
        foreach (UsProgramRates program in state.Programs)
        {
            if (us.ProgramExemptions.Any(c => string.Equals(c?.Trim(), program.Code, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            string code = UsTaxCodes.Program(state.State, program.Code);
            decimal taxable = program.WageBase is { } wageBase
                ? UsUnemployment.UnderLimit(wages, yearToDate.WagesFor(code), wageBase)
                : Math.Max(0m, wages);

            if (program.WeeklyWageCap is { } weeklyCap)
            {
                taxable = Math.Min(taxable, weeklyCap * 52m / Math.Max(1, payPeriodsPerYear));
            }

            taxable = Round(taxable);

            decimal employee = program.OwnerTyped
                ? Math.Clamp(Typed(account, program.Code), 0m, Math.Max(0m, wages))
                : Round(taxable * program.EmployeeRate);
            if (program.EmployeeMaxPerYear is { } yearlyMax)
            {
                employee = Math.Min(employee, Math.Max(0m, yearlyMax - yearToDate.EmployeeFor(code)));
            }

            bool smallEmployer = program.EmployerExemptUnder is { } exemptUnder && companyEmployeeCount < exemptUnder;
            lines.Add(new UsTaxLine
            {
                Code = code,
                Name = program.Name,
                AgencyId = program.Agency.Id,
                AgencyName = program.Agency.Name,
                Employee = employee,
                Employer = smallEmployer ? 0m : Round(taxable * program.EmployerRate),
                TaxableWages = taxable,
            });
        }

        return lines;
    }

    private static decimal Typed(UsStateAccount? account, string programCode)
    {
        if (account == null)
        {
            return 0m;
        }

        foreach ((string key, decimal amount) in account.ProgramAmounts)
        {
            if (string.Equals(key.Trim(), programCode, StringComparison.OrdinalIgnoreCase))
            {
                return Round(amount);
            }
        }

        return 0m;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
