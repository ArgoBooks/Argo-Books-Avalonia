using ArgoBooks.Core.Models;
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
}
