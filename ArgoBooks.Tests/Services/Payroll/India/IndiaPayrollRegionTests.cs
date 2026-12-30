using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

public class IndiaPayrollRegionTests
{
    [Theory]
    [InlineData("India", PayrollRegion.India)]
    [InlineData("United States", PayrollRegion.UnitedStates)]
    [InlineData("Canada", PayrollRegion.Canada)]
    [InlineData("Germany", PayrollRegion.Canada)]
    [InlineData(null, PayrollRegion.Canada)]
    public void EachCountryGetsItsOwnPayrollAndTheRestGetCanadas(string? country, PayrollRegion expected) =>
        Assert.Equal(expected, PayrollRegions.For(country));

    [Fact]
    public void TheRegionComesFromTheCompanysCountry()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";

        Assert.Equal(PayrollRegion.India, PayrollRegions.For(data));
        Assert.True(CraFormat.IsIndia("India"));
        Assert.False(CraFormat.IsIndia("Indonesia"));
    }

    [Fact]
    public void PayrollCoversIndia()
    {
        Assert.True(PayrollAccess.CoversCountry("India"));
        Assert.True(PayrollAccess.Allows(PlanTier.PremiumPayroll, false, "India"));
        Assert.False(PayrollAccess.Allows(PlanTier.PremiumPayrollCanada, false, "India"));
        Assert.False(PayrollAccess.Allows(PlanTier.Premium, false, "India"));
    }

    [Fact]
    public void IndianEmployeesOrRunsWithNoCountryDoNotCountAsCanadian()
    {
        var withEmployee = new CompanyData();
        withEmployee.Employees.Add(new Employee { Id = "EMP-001", Name = "Sneha", India = new IndiaEmployee() });
        var withRun = new CompanyData();
        withRun.PayRuns.Add(new PayRun { Id = "PR-0001", Lines = [new PayRunLine { EmployeeId = "EMP-001", India = new IndiaPayLine() }] });

        Assert.Null(PayrollAccess.CountryFor(withEmployee));
        Assert.Null(PayrollAccess.CountryFor(withRun));
    }
}
