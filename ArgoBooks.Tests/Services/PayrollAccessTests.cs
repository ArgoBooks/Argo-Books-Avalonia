using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services.Payroll;
using Xunit;

namespace ArgoBooks.Tests.Services;

[Collection(PayrollReleaseSwitchesCollection.Name)]
public class PayrollAccessTests
{
    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    [InlineData("Ireland")]
    public void PremiumOnly_NeverHasPayroll(string country)
    {
        Assert.False(PayrollAccess.Allows(PlanTier.Premium, false, country));
        Assert.False(PayrollAccess.Allows(PlanTier.Free, false, country));
    }

    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    public void Payroll_BothCountries(string country)
    {
        Assert.True(PayrollAccess.Allows(PlanTier.PremiumPayroll, false, country));
    }

    [Fact]
    public void CanadianPayroll_OnlyCanada()
    {
        Assert.True(PayrollAccess.Allows(PlanTier.PremiumPayrollCanada, false, "Canada"));
        Assert.False(PayrollAccess.Allows(PlanTier.PremiumPayrollCanada, false, "United States"));
        Assert.False(PayrollAccess.Allows(PlanTier.PremiumPayrollCanada, false, null));
    }

    [Fact]
    public void Trial_HasPayrollEverywhere()
    {
        Assert.True(PayrollAccess.Allows(PlanTier.Free, true, "United States"));
        Assert.True(PayrollAccess.Allows(PlanTier.Premium, true, null));
    }

    [Fact]
    public void NoCountry_WithCanadianEmployeesOrRuns_KeepsCanadianPayroll()
    {
        var withEmployee = new CompanyData();
        withEmployee.Employees.Add(new Employee { Id = "EMP-001", Name = "Sam" });
        var withRun = new CompanyData();
        withRun.PayRuns.Add(new PayRun { Id = "PR-0001", Lines = [new PayRunLine { EmployeeId = "EMP-001" }] });

        Assert.True(PayrollAccess.Allows(PlanTier.PremiumPayrollCanada, false, PayrollAccess.CountryFor(withEmployee)));
        Assert.True(PayrollAccess.Allows(PlanTier.PremiumPayrollCanada, false, PayrollAccess.CountryFor(withRun)));
    }

    [Fact]
    public void NoCountry_WithNoCanadianPayroll_StaysLocked()
    {
        var empty = new CompanyData();
        var usOnly = new CompanyData();
        usOnly.Employees.Add(new Employee { Id = "EMP-001", Name = "Pat", Us = new ArgoBooks.Core.Models.Payroll.Us.UsEmployee() });

        Assert.False(PayrollAccess.Allows(PlanTier.PremiumPayrollCanada, false, PayrollAccess.CountryFor(empty)));
        Assert.False(PayrollAccess.Allows(PlanTier.PremiumPayrollCanada, false, PayrollAccess.CountryFor(usOnly)));
    }

    [Fact]
    public void NoCountry_WithOnlySouthAfricanOrSingaporePayroll_IsNotCanadian()
    {
        var staff = new CompanyData();
        staff.Employees.Add(new Employee { Id = "EMP-001", Name = "Wei", Sg = new ArgoBooks.Core.Models.Payroll.Sg.SgEmployee() });
        staff.Employees.Add(new Employee { Id = "EMP-002", Name = "Thandi", Za = new ArgoBooks.Core.Models.Payroll.Za.ZaEmployee() });
        var runs = new CompanyData();
        runs.PayRuns.Add(new PayRun
        {
            Id = "PR-0001",
            Lines =
            [
                new PayRunLine { EmployeeId = "EMP-001", Sg = new ArgoBooks.Core.Models.Payroll.Sg.SgPayLine() },
                new PayRunLine { EmployeeId = "EMP-002", Za = new ArgoBooks.Core.Models.Payroll.Za.ZaPayLine() },
            ]
        });

        Assert.Null(PayrollAccess.CountryFor(staff));
        Assert.Null(PayrollAccess.CountryFor(runs));

        staff.Employees.Add(new Employee { Id = "EMP-003", Name = "Sam" });
        Assert.Equal("Canada", PayrollAccess.CountryFor(staff));
    }

    [Fact]
    public void NoCountry_WithOnlyIrishPayroll_IsNotCanadian()
    {
        var staff = new CompanyData();
        staff.Employees.Add(new Employee { Id = "EMP-001", Name = "Aoife", Ie = new ArgoBooks.Core.Models.Payroll.Ie.IeEmployee() });
        var runs = new CompanyData();
        runs.PayRuns.Add(new PayRun { Id = "PR-0001", Lines = [new PayRunLine { EmployeeId = "EMP-001", Ie = new ArgoBooks.Core.Models.Payroll.Ie.IePayLine() }] });

        Assert.Null(PayrollAccess.CountryFor(staff));
        Assert.Null(PayrollAccess.CountryFor(runs));

        staff.Employees.Add(new Employee { Id = "EMP-002", Name = "Sam" });
        Assert.Equal("Canada", PayrollAccess.CountryFor(staff));
    }

    [Fact]
    public void Ireland_IsCoveredOnlyOnceItsSwitchIsOn()
    {
        using (new PayrollReleaseScope(ireland: false))
        {
            Assert.False(PayrollAccess.CoversCountry("Ireland"));
            Assert.False(PayrollAccess.CoversCanadaOnly(PlanTier.PremiumPayrollCanada, false, "Ireland"));
        }

        using (new PayrollReleaseScope(southAfrica: false, singapore: false, ireland: true))
        {
            Assert.True(PayrollAccess.CoversCountry("Ireland"));
            Assert.True(PayrollAccess.CoversCountry("IRL"));
            Assert.False(PayrollAccess.CoversCountry("Northern Ireland"));
            Assert.False(PayrollAccess.CoversCountry("Singapore"));
            Assert.True(PayrollAccess.Allows(PlanTier.PremiumPayroll, false, "Ireland"));
            Assert.True(PayrollAccess.CoversCanadaOnly(PlanTier.PremiumPayrollCanada, false, "Ireland"));
        }
    }

    [Fact]
    public void ASetCountry_IsKept()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Employees.Add(new Employee { Id = "EMP-001", Name = "Sam" });

        Assert.Equal("United States", PayrollAccess.CountryFor(data));
    }

    [Fact]
    public void CanadianPayrollInAUsCompany_CoversCanadaOnly()
    {
        Assert.True(PayrollAccess.CoversCanadaOnly(PlanTier.PremiumPayrollCanada, false, "United States"));
        Assert.False(PayrollAccess.CoversCanadaOnly(PlanTier.PremiumPayrollCanada, false, "Canada"));
        Assert.False(PayrollAccess.CoversCanadaOnly(PlanTier.PremiumPayrollCanada, true, "United States"));
        Assert.False(PayrollAccess.CoversCanadaOnly(PlanTier.Premium, false, "United States"));
    }

    [Fact]
    public void SouthAfricaAndSingapore_AreCoveredOnlyOnceTheirSwitchIsOn()
    {
        using (new PayrollReleaseScope(southAfrica: false, singapore: false))
        {
            Assert.False(PayrollAccess.CoversCountry("South Africa"));
            Assert.False(PayrollAccess.CoversCountry("Singapore"));
        }

        using (new PayrollReleaseScope(southAfrica: true, singapore: false))
        {
            Assert.True(PayrollAccess.CoversCountry("South Africa"));
            Assert.False(PayrollAccess.CoversCountry("Singapore"));
        }

        using (new PayrollReleaseScope(southAfrica: false, singapore: true))
        {
            Assert.False(PayrollAccess.CoversCountry("South Africa"));
            Assert.True(PayrollAccess.CoversCountry("Singapore"));
        }
    }

    [Fact]
    public void CanadianPayrollInAnyOtherCoveredCountry_CoversCanadaOnly()
    {
        Assert.True(PayrollAccess.CoversCanadaOnly(PlanTier.PremiumPayrollCanada, false, "India"));
        Assert.False(PayrollAccess.CoversCanadaOnly(PlanTier.PremiumPayrollCanada, false, "Canada"));
        Assert.False(PayrollAccess.CoversCanadaOnly(PlanTier.PremiumPayroll, false, "India"));
        Assert.False(PayrollAccess.CoversCanadaOnly(PlanTier.PremiumPayroll, false, "United States"));
        Assert.False(PayrollAccess.CoversCanadaOnly(PlanTier.PremiumPayrollCanada, false, "Germany"));
    }

    [Theory]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    [InlineData("Ireland")]
    public void CanadianPayrollInANewCountry_CoversCanadaOnlyOnceThatCountryIsReleased(string country)
    {
        using (new PayrollReleaseScope(southAfrica: false, singapore: false, ireland: false))
        {
            Assert.False(PayrollAccess.CoversCanadaOnly(PlanTier.PremiumPayrollCanada, false, country));
        }

        using (new PayrollReleaseScope(southAfrica: true, singapore: true, ireland: true))
        {
            Assert.True(PayrollAccess.CoversCanadaOnly(PlanTier.PremiumPayrollCanada, false, country));
            Assert.False(PayrollAccess.CoversCanadaOnly(PlanTier.PremiumPayrollCanada, true, country));
        }
    }
}
