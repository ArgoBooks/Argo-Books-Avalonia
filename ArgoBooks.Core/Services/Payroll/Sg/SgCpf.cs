using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Works out one employee-month's CPF as CPF Board's rate tables say: the total rounded to the nearest dollar, the employee's share rounded down, and the employer's share the rest.</summary>
public static class SgCpf
{
    /// <param name="ow">The month's ordinary wages, before the OW ceiling.</param>
    /// <param name="aw">The month's additional wages, before the AW ceiling.</param>
    /// <param name="awCeilingLeft">The part of the year's AW ceiling this month's additional wages may still use, from <see cref="SgAwCeiling"/>.</param>
    public static SgCpfAmount Contribution(SgCpfRates cpf, SgCpfRate rate, decimal ow, decimal aw, decimal awCeilingLeft)
    {
        decimal owSubject = Math.Min(ow, cpf.OwCeiling);
        decimal awSubject = Math.Min(aw, Math.Max(awCeilingLeft, 0m));
        (decimal total, decimal employee) = Exact(cpf, rate, ow + aw, owSubject + awSubject);
        return new SgCpfAmount(owSubject, awSubject, Dollars(total), Math.Floor(employee));
    }

    /// <summary>The month's CPF before rounding.</summary>
    /// <param name="bandWages">The month's ordinary and additional wages before any ceiling, which pick the wage band, as CPF's AW Example 16 shows.</param>
    /// <param name="subjectWages">The wages within the OW and AW ceilings, which the rates apply to.</param>
    internal static (decimal Total, decimal Employee) Exact(SgCpfRates cpf, SgCpfRate rate, decimal bandWages, decimal subjectWages)
    {
        decimal employer = rate.Employer / 100m, employee = rate.Employee / 100m;
        if (bandWages <= cpf.NoCpfUpTo)
            return (0m, 0m);
        if (bandWages <= cpf.EmployeeShareFrom)
            return (employer * subjectWages, 0m);
        if (bandWages <= cpf.FullRateFrom)
        {
            decimal phasedIn = rate.PhaseIn / 100m * Math.Max(subjectWages - cpf.EmployeeShareFrom, 0m);
            return (employer * subjectWages + phasedIn, phasedIn);
        }

        return ((employer + employee) * subjectWages, employee * subjectWages);
    }

    /// <summary>To the nearest dollar, with 50 cents going up, as CPF rounds the total.</summary>
    internal static decimal Dollars(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero);
}
