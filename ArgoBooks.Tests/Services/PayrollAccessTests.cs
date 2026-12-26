using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class PayrollAccessTests
{
    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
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
}
