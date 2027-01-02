using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>State unemployment tax for the work state: the employer's share and, in the few states that have one, the employee's.</summary>
public static class UsUnemployment
{
    /// <summary>One line holding both shares, each charged only on the part of this pay under its wage base; the line's wages are the employer's.</summary>
    /// <param name="account">The company's setup row for the state, whose rate the state assigned; without one the state's new employer rate applies.</param>
    public static UsTaxLine Calculate(UsStateRates state, decimal wages, UsYearToDate yearToDate, UsStateAccount? account)
    {
        string code = UsTaxCodes.Unemployment(state.State);
        UsUnemploymentRates rates = state.Unemployment;
        decimal before = yearToDate.WagesFor(code);

        decimal taxable = UnderLimit(wages, before, rates.WageBase);
        decimal employerRate = account?.UnemploymentRate ?? rates.NewEmployerRate;

        decimal employee = 0m;
        if (rates.EmployeeRate > 0m)
        {
            decimal employeeTaxable = rates.EmployeeWageBase > 0m ? UnderLimit(wages, before, rates.EmployeeWageBase) : Math.Max(0m, wages);
            employee = Round(employeeTaxable * rates.EmployeeRate);
        }

        string name = StateName(state);
        return new UsTaxLine
        {
            Code = code,
            Name = $"{name} unemployment",
            AgencyId = code,
            AgencyName = string.IsNullOrWhiteSpace(state.UnemploymentAgency.Name) ? $"{name} unemployment agency" : state.UnemploymentAgency.Name,
            Employee = employee,
            Employer = Round(taxable * employerRate),
            TaxableWages = taxable,
        };
    }

    internal static string StateName(UsStateRates state) =>
        string.IsNullOrWhiteSpace(state.Name) ? UsStates.Name(state.State) : state.Name;

    internal static decimal UnderLimit(decimal wages, decimal wagesBefore, decimal limit) =>
        Math.Clamp(limit - Math.Max(0m, wagesBefore), 0m, Math.Max(0m, wages));

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
