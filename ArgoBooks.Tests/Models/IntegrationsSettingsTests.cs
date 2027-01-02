using System.Text.Json;
using ArgoBooks.Core.Models;
using Xunit;

namespace ArgoBooks.Tests.Models;

public class IntegrationsSettingsTests
{
    [Fact]
    public void CompanySettings_RoundTrips_StripeIntegration()
    {
        var settings = new CompanySettings();
        settings.Integrations.Stripe.ApiKey = "rk_test_abc";
        settings.Integrations.Stripe.Connected = true;
        settings.Integrations.Stripe.AccountLabel = "Acme Inc";
        settings.Integrations.Stripe.LastSyncCursor = "txn_123";

        var json = JsonSerializer.Serialize(settings);
        var restored = JsonSerializer.Deserialize<CompanySettings>(json)!;

        Assert.Equal("rk_test_abc", restored.Integrations.Stripe.ApiKey);
        Assert.True(restored.Integrations.Stripe.Connected);
        Assert.Equal("Acme Inc", restored.Integrations.Stripe.AccountLabel);
        Assert.Equal("txn_123", restored.Integrations.Stripe.LastSyncCursor);
    }

    [Fact]
    public void CompanySettings_RoundTrips_SteamIntegration()
    {
        var settings = new CompanySettings();
        var steam = settings.Integrations.Steam;
        steam.ApiKey = "ABCDEF0123456789";
        steam.Connected = true;
        steam.AccountLabel = "Slow Pine Games";
        steam.Highwatermark = "1841518117865";
        steam.ImportFrom = new DateTime(2026, 1, 1);
        steam.LastSyncTime = new DateTime(2026, 12, 21, 9, 30, 0);

        var json = JsonSerializer.Serialize(settings);
        var restored = JsonSerializer.Deserialize<CompanySettings>(json)!.Integrations.Steam;

        Assert.Contains("\"steam\":{", json);
        Assert.Contains("\"highwatermark\":\"1841518117865\"", json);
        Assert.Equal("ABCDEF0123456789", restored.ApiKey);
        Assert.True(restored.Connected);
        Assert.Equal("Slow Pine Games", restored.AccountLabel);
        Assert.Equal("1841518117865", restored.Highwatermark);
        Assert.Equal(new DateTime(2026, 1, 1), restored.ImportFrom);
        Assert.Equal(new DateTime(2026, 12, 21, 9, 30, 0), restored.LastSyncTime);
    }

    [Fact]
    public void Integrations_DefaultsToDisconnectedStripe()
    {
        var settings = new CompanySettings();
        Assert.NotNull(settings.Integrations);
        Assert.NotNull(settings.Integrations.Stripe);
        Assert.False(settings.Integrations.Stripe.Connected);
        Assert.Null(settings.Integrations.Stripe.ApiKey);
    }
}
