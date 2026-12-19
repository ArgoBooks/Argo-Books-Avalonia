using ArgoBooks.Core.Models.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Rates;

public class UsProgramExemptionDataTests
{
    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void TheEditionsMarkTheProgramsAnEmployeeCanBeExemptFrom(string edition)
    {
        UsPayrollRateTable table = UsTestEditions.Load(edition);
        List<string> exemptible = table.States.Values
            .SelectMany(versions => versions)
            .SelectMany(state => state.Programs.Where(p => p.EmployeeExemption).Select(p => $"{state.State}:{p.Code}"))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(4, exemptible.Count);

        // California DE 44 (2026), "Who pays for State Disability Insurance": individuals claiming a religious exemption are excluded.
        Assert.Contains("CA:SDI", exemptible);

        // NY WCB disability benefits page: an employee entitled to Social Security old age benefits is exempt on filing Form DB-130.
        Assert.Contains("NY:DBL", exemptible);

        // NY Paid Family Leave cost page: the employer offers the PFL waiver to employees who won't work 26 consecutive weeks or 175 days.
        Assert.Contains("NY:PFL", exemptible);

        // Washington Cares employer role page: employees may apply for an exemption and give the employer ESD's approval letter.
        Assert.Contains("WA:WACARES", exemptible);
    }
}
