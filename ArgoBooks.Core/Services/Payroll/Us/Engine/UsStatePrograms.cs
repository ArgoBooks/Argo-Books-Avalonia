using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>The work state's disability and paid leave programs, such as California SDI or Washington PFML.</summary>
public static class UsStatePrograms
{
    /// <summary>One line per program the employee isn't exempt from, coded <c>program:ST:{code}</c> and paid to the agency the state file names.</summary>
    /// <param name="account">The company's setup row for the state: the per-pay amounts for programs a private plan sets, employer rates the state assigned the company, and the employees' chosen share of programs that allow one.</param>
    /// <param name="companyEmployeeCount">The company's employee count; a program's employer share is waived below its <c>EmployerExemptUnder</c>.</param>
    /// <param name="tips">The tips this pay taxes, which <paramref name="wages"/> includes and a program with <c>ExcludesTips</c> leaves out.</param>
    public static List<UsTaxLine> Calculate(UsStateRates state, decimal wages, int payPeriodsPerYear, UsYearToDate yearToDate,
        UsEmployee us, UsStateAccount? account, int companyEmployeeCount, decimal tips = 0m)
    {
        var lines = new List<UsTaxLine>();
        foreach (UsProgramRates program in state.Programs)
        {
            if (us.ProgramExemptions.Any(c => string.Equals(c?.Trim(), program.Code, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            string code = UsTaxCodes.Program(state.State, program.Code);
            decimal charged = program.ExcludesTips ? Math.Max(0m, wages - tips) : wages;
            decimal taxable = program.WageBase is { } wageBase
                ? UsUnemployment.UnderLimit(charged, yearToDate.WagesFor(code), wageBase)
                : Math.Max(0m, charged);

            if (program.WeeklyWageCap is { } weeklyCap)
            {
                taxable = Math.Min(taxable, weeklyCap * 52m / Math.Max(1, payPeriodsPerYear));
            }

            taxable = Round(taxable);

            bool smallEmployer = program.EmployerExemptUnder is { } exemptUnder && companyEmployeeCount < exemptUnder;
            decimal employerRate = program.EmployerRateByCompany && Lookup(account?.ProgramEmployerRates, program.Code) is { } assigned
                ? assigned
                : program.ReducedRateUnder is { } reducedUnder && companyEmployeeCount < reducedUnder && program.ReducedRate is { } reduced
                    ? reduced
                    : program.EmployerRate;

            decimal employee;
            decimal employer;
            if (program.EmployeeMaxShare is { } maxShare)
            {
                // The whole cost is the employer rate; the owner's chosen part of it, up to the state's limit, comes from the employee's wages.
                decimal share = Math.Clamp(Lookup(account?.ProgramEmployeeShares, program.Code) ?? program.EmployeeDefaultShare ?? 0m, 0m, maxShare);
                decimal total = smallEmployer ? 0m : Round(taxable * employerRate);
                employee = smallEmployer ? 0m : Round(taxable * employerRate * share);
                employer = total - employee;
            }
            else
            {
                employee = program.OwnerTyped
                    ? Math.Clamp(Round(Lookup(account?.ProgramAmounts, program.Code) ?? 0m), 0m, Math.Max(0m, charged))
                    : Round(taxable * program.EmployeeRate);
                if (program.EmployeeMaxPerYear is { } yearlyMax)
                {
                    employee = Math.Min(employee, Math.Max(0m, yearlyMax - yearToDate.EmployeeFor(code)));
                }

                employer = smallEmployer ? 0m : Round(taxable * employerRate);
            }

            lines.Add(new UsTaxLine
            {
                Code = code,
                Name = program.Name,
                AgencyId = program.Agency.Id,
                AgencyName = program.Agency.Name,
                Employee = employee,
                Employer = employer,
                TaxableWages = taxable,
            });
        }

        return lines;
    }

    /// <summary>The setup row's figure for a program, matching its code without regard to case, or null when there is none.</summary>
    private static decimal? Lookup(Dictionary<string, decimal>? byCode, string programCode)
    {
        foreach ((string key, decimal amount) in byCode ?? [])
        {
            if (string.Equals(key.Trim(), programCode, StringComparison.OrdinalIgnoreCase))
            {
                return amount;
            }
        }

        return null;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
