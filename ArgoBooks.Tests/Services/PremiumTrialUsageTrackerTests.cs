using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using ArgoBooks.Shared.Telemetry;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class PremiumTrialUsageTrackerTests
{
    [Fact]
    public void UseFor_MapsOnlyTheCountedFeatures()
    {
        Assert.Equal(PremiumTrialUse.PayrollRun, PremiumTrialUsageTracker.UseFor(FeatureName.PayRunApproved));
        Assert.Equal(PremiumTrialUse.ReceiptScanned, PremiumTrialUsageTracker.UseFor(FeatureName.ReceiptScanSaved));
        Assert.Null(PremiumTrialUsageTracker.UseFor(FeatureName.PayRunDrafted));
        Assert.Null(PremiumTrialUsageTracker.UseFor(FeatureName.ReceiptScanned));
        Assert.Null(PremiumTrialUsageTracker.UseFor(FeatureName.InvoiceCreated));
    }

    [Fact]
    public void UseForPage_CountsOnlyInsights()
    {
        Assert.Equal(PremiumTrialUse.InsightsOpened, PremiumTrialUsageTracker.UseForPage("Insights"));
        Assert.Null(PremiumTrialUsageTracker.UseForPage("Dashboard"));
        Assert.Null(PremiumTrialUsageTracker.UseForPage(null));
    }

    [Fact]
    public void Record_AddsToEachCount()
    {
        var usage = new PremiumTrialUsage();
        PremiumTrialUsageTracker.Record(usage, PremiumTrialUse.PayrollRun);
        PremiumTrialUsageTracker.Record(usage, PremiumTrialUse.PayrollRun);
        PremiumTrialUsageTracker.Record(usage, PremiumTrialUse.InsightsOpened);
        PremiumTrialUsageTracker.Record(usage, PremiumTrialUse.ApiKeyCreated);
        PremiumTrialUsageTracker.Record(usage, PremiumTrialUse.ReceiptScanned);
        PremiumTrialUsageTracker.Record(usage, PremiumTrialUse.BiometricSignInTurnedOn);
        PremiumTrialUsageTracker.Record(usage, PremiumTrialUse.BiometricSignInTurnedOn);

        Assert.Equal(2, usage.PayrollRuns);
        Assert.Equal(1, usage.InsightsOpens);
        Assert.Equal(1, usage.ApiKeysCreated);
        Assert.Equal(1, usage.ReceiptsScanned);
        Assert.True(usage.BiometricSignInTurnedOn);
    }

    [Fact]
    public void Named_TakesThePremiumOnlyUsesFirstAndStopsAtThree()
    {
        var usage = new PremiumTrialUsage
        {
            PayrollRuns = 2, InsightsOpens = 6, ApiKeysCreated = 1, BiometricSignInTurnedOn = true, ReceiptsScanned = 23
        };

        var named = PremiumTrialUsageTracker.Named(usage);

        Assert.Equal(
            [PremiumTrialUse.PayrollRun, PremiumTrialUse.InsightsOpened, PremiumTrialUse.ApiKeyCreated],
            named.Select(n => n.Use));
    }

    [Fact]
    public void Named_SkipsUnusedAndIncludesScansBesidePremiumUse()
    {
        var named = PremiumTrialUsageTracker.Named(new PremiumTrialUsage { InsightsOpens = 6, ReceiptsScanned = 23 });

        Assert.Equal(
            [new PremiumTrialUseCount(PremiumTrialUse.InsightsOpened, 6), new PremiumTrialUseCount(PremiumTrialUse.ReceiptScanned, 23)],
            named);
    }

    [Fact]
    public void Named_ScansAloneAreNotPremiumUse()
    {
        var usage = new PremiumTrialUsage { ReceiptsScanned = 9 };

        Assert.False(PremiumTrialUsageTracker.UsedPremium(usage));
        Assert.Empty(PremiumTrialUsageTracker.Named(usage));
        Assert.Empty(PremiumTrialUsageTracker.Named(new PremiumTrialUsage()));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(14, false)]
    public void IsEndingSoon_IsTheLastThreeDays(int daysLeft, bool expected) =>
        Assert.Equal(expected, PremiumTrialUsageTracker.IsEndingSoon(daysLeft));

    [Theory]
    [InlineData("Canada", true)]
    [InlineData("United States", true)]
    [InlineData("United Kingdom", false)]
    [InlineData(null, false)]
    public void CoversCountry_IsCanadaAndTheUs(string? country, bool expected) =>
        Assert.Equal(expected, PayrollAccess.CoversCountry(country));
}
