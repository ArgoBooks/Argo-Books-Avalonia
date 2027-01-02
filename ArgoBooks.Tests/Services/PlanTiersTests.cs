using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class PlanTiersTests
{
    [Theory]
    [InlineData("premium", PlanTier.Premium)]
    [InlineData("premium_payroll", PlanTier.PremiumPayroll)]
    [InlineData("premium-payroll", PlanTier.PremiumPayroll)]
    [InlineData("premium_payroll_ca", PlanTier.PremiumPayrollCanada)]
    [InlineData("accountant", PlanTier.Accountant)]
    [InlineData("unknown_plan", PlanTier.Premium)]
    // Callers never save the Shopify "free" handle, since it comes with no licence key.
    [InlineData("free", PlanTier.Premium)]
    [InlineData(null, PlanTier.Premium)]
    public void FromServer_MapsEveryPlan(string? plan, PlanTier expected)
    {
        Assert.Equal(expected, PlanTiers.FromServer(plan));
    }

    [Theory]
    [InlineData(PlanTier.Premium)]
    [InlineData(PlanTier.PremiumPayroll)]
    [InlineData(PlanTier.PremiumPayrollCanada)]
    [InlineData(PlanTier.Accountant)]
    public void ToServer_RoundTrips(PlanTier tier)
    {
        Assert.Equal(tier, PlanTiers.FromServer(PlanTiers.ToServer(tier)));
        Assert.Null(PlanTiers.ToServer(PlanTier.Free));
    }

    [Theory]
    [InlineData(PlanTier.Free, 0)]
    [InlineData(PlanTier.Premium, 1)]
    [InlineData(PlanTier.PremiumPayroll, 1)]
    [InlineData(PlanTier.PremiumPayrollCanada, 1)]
    [InlineData(PlanTier.Accountant, 3)]
    public void ComputerLimit_IsThreeForTheAccountantLicence_AndOneForEveryPaidPlan(PlanTier tier, int expected)
    {
        Assert.Equal(expected, PlanTiers.ComputerLimit(tier));
    }
}
