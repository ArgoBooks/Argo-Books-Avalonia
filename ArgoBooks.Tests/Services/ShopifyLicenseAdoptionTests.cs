using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class ShopifyLicenseAdoptionTests
{
    private const string ShopifyKey = "SHOP-KEY-1234";

    private sealed class Licence(string? stored, string? storedPlan, LicenseValidationStatus status)
    {
        public string? Stored { get; private set; } = stored;
        public string? StoredPlan { get; private set; } = storedPlan;
        public int Validations { get; private set; }
        public int Adopted { get; private set; }
        public PlanTier? Applied { get; private set; }

        // A key saved without a plan reads as Canadian payroll, as LicenseService.LoadPlanTier does.
        private PlanTier Tier() => Stored == null ? PlanTier.Free
            : StoredPlan == null ? PlanTier.PremiumPayrollCanada
            : PlanTiers.FromServer(StoredPlan);

        public ShopifyLicenseAdoption Adoption() => new(
            () => Stored,
            Tier,
            () =>
            {
                Validations++;
                return Task.FromResult(status);
            },
            (key, plan) =>
            {
                Stored = key;
                StoredPlan = plan;
                return Task.CompletedTask;
            },
            (tier, _) =>
            {
                Adopted++;
                Applied = tier;
            });
    }

    [Fact]
    public async Task NoStoredKey_Adopts()
    {
        var licence = new Licence(null, null, LicenseValidationStatus.InvalidKey);

        Assert.True(await licence.Adoption().AdoptAsync(ShopifyKey, "premium"));

        Assert.Equal(ShopifyKey, licence.Stored);
        Assert.Equal("premium", licence.StoredPlan);
        Assert.Equal(PlanTier.Premium, licence.Applied);
        Assert.Equal(1, licence.Adopted);
        Assert.Equal(0, licence.Validations);
    }

    [Fact]
    public async Task ValidStripeKey_IsKept()
    {
        var licence = new Licence("STRIPE-KEY", "premium", LicenseValidationStatus.Valid);

        Assert.False(await licence.Adoption().AdoptAsync(ShopifyKey, "premium"));

        Assert.Equal("STRIPE-KEY", licence.Stored);
        Assert.Equal(0, licence.Adopted);
    }

    [Fact]
    public async Task ExpiredStoredKey_IsReplaced()
    {
        var licence = new Licence("OLD-KEY", "premium", LicenseValidationStatus.ExpiredSubscription);

        Assert.True(await licence.Adoption().AdoptAsync(ShopifyKey, "premium"));

        Assert.Equal(ShopifyKey, licence.Stored);
        Assert.Equal(1, licence.Adopted);
    }

    [Fact]
    public async Task SameKey_NothingToDo()
    {
        var licence = new Licence(ShopifyKey, "premium_payroll", LicenseValidationStatus.Valid);

        Assert.False(await licence.Adoption().AdoptAsync(ShopifyKey, "premium-payroll"));
        Assert.False(await licence.Adoption().AdoptAsync(null, "premium-payroll"));

        Assert.Equal(0, licence.Validations);
        Assert.Equal(0, licence.Adopted);
    }

    [Fact]
    public async Task SamePlanDifferentTier_IsStored()
    {
        var licence = new Licence(ShopifyKey, "premium", LicenseValidationStatus.Valid);

        Assert.True(await licence.Adoption().AdoptAsync(ShopifyKey, "premium-payroll"));

        Assert.Equal(ShopifyKey, licence.Stored);
        Assert.Equal("premium_payroll", licence.StoredPlan);
        Assert.Equal(PlanTier.PremiumPayroll, licence.Applied);
        Assert.Equal(0, licence.Validations);
    }

    [Theory]
    [InlineData("premium")]
    [InlineData("premium_payroll_ca")]
    public async Task ShopifyGrantsPayroll_ReplacesStoredPremiumKey(string storedPlan)
    {
        var licence = new Licence("STRIPE-KEY", storedPlan, LicenseValidationStatus.Valid);

        Assert.True(await licence.Adoption().AdoptAsync(ShopifyKey, "premium-payroll"));

        Assert.Equal(ShopifyKey, licence.Stored);
        Assert.Equal("premium_payroll", licence.StoredPlan);
        Assert.Equal(PlanTier.PremiumPayroll, licence.Applied);
    }

    [Fact]
    public async Task FreeHandle_SavesNothing()
    {
        var licence = new Licence(null, null, LicenseValidationStatus.InvalidKey);

        Assert.False(await licence.Adoption().AdoptAsync(null, "free"));
        Assert.False(await licence.Adoption().AdoptAsync(ShopifyKey, "free"));

        Assert.Null(licence.Stored);
        Assert.Null(licence.StoredPlan);
        Assert.Equal(0, licence.Adopted);
        Assert.Equal(0, licence.Validations);
    }

    [Theory]
    [InlineData(LicenseValidationStatus.NetworkError)]
    [InlineData(LicenseValidationStatus.RateLimited)]
    public async Task OfflineCheck_KeepsStored(LicenseValidationStatus status)
    {
        var licence = new Licence("STRIPE-KEY", "premium", status);

        Assert.False(await licence.Adoption().AdoptAsync(ShopifyKey, "premium"));

        Assert.Equal("STRIPE-KEY", licence.Stored);
        Assert.Equal(0, licence.Adopted);
    }
}
