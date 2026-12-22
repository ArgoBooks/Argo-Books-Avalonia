using ArgoBooks.Core.Services;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class ShopifyLicenseAdoptionTests
{
    private const string ShopifyKey = "SHOP-KEY-1234";

    private sealed class Licence(string? stored, LicenseValidationStatus status)
    {
        public string? Stored { get; private set; } = stored;
        public int Validations { get; private set; }
        public int Adopted { get; private set; }

        public ShopifyLicenseAdoption Adoption() => new(
            () => Stored,
            () =>
            {
                Validations++;
                return Task.FromResult(status);
            },
            key =>
            {
                Stored = key;
                return Task.CompletedTask;
            },
            () => Adopted++);
    }

    [Fact]
    public async Task NoStoredKey_Adopts()
    {
        var licence = new Licence(null, LicenseValidationStatus.InvalidKey);

        Assert.True(await licence.Adoption().AdoptAsync(ShopifyKey));

        Assert.Equal(ShopifyKey, licence.Stored);
        Assert.Equal(1, licence.Adopted);
        Assert.Equal(0, licence.Validations);
    }

    [Fact]
    public async Task ValidStripeKey_IsKept()
    {
        var licence = new Licence("STRIPE-KEY", LicenseValidationStatus.Valid);

        Assert.False(await licence.Adoption().AdoptAsync(ShopifyKey));

        Assert.Equal("STRIPE-KEY", licence.Stored);
        Assert.Equal(0, licence.Adopted);
    }

    [Fact]
    public async Task ExpiredStoredKey_IsReplaced()
    {
        var licence = new Licence("OLD-KEY", LicenseValidationStatus.ExpiredSubscription);

        Assert.True(await licence.Adoption().AdoptAsync(ShopifyKey));

        Assert.Equal(ShopifyKey, licence.Stored);
        Assert.Equal(1, licence.Adopted);
    }

    [Fact]
    public async Task SameKey_NothingToDo()
    {
        var licence = new Licence(ShopifyKey, LicenseValidationStatus.Valid);

        Assert.False(await licence.Adoption().AdoptAsync(ShopifyKey));
        Assert.False(await licence.Adoption().AdoptAsync(null));

        Assert.Equal(0, licence.Validations);
        Assert.Equal(0, licence.Adopted);
    }

    [Theory]
    [InlineData(LicenseValidationStatus.NetworkError)]
    [InlineData(LicenseValidationStatus.RateLimited)]
    public async Task OfflineCheck_KeepsStored(LicenseValidationStatus status)
    {
        var licence = new Licence("STRIPE-KEY", status);

        Assert.False(await licence.Adoption().AdoptAsync(ShopifyKey));

        Assert.Equal("STRIPE-KEY", licence.Stored);
        Assert.Equal(0, licence.Adopted);
    }
}
