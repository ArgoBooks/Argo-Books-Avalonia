using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// The upgrade window shows Premium in the buyer's own currency when the server sends it: exact
/// rupees in India, an estimate marked with "≈" elsewhere, and Canadian dollars when it sends none.
/// </summary>
public class UpgradeModalLocalPricingTests
{
    private static UpgradeModalViewModel Loaded(string fixture)
    {
        var vm = new UpgradeModalViewModel();
        vm.ApplyPlansJson(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Plans", fixture)));
        return vm;
    }

    [Fact]
    public void NoLocalPrices_ShowsCanadianDollarsAsBefore()
    {
        var vm = Loaded("plans.json");

        Assert.False(vm.IsApproximatePrice);
        Assert.Equal("$", vm.FreeCurrencyDisplay);
        Assert.Equal("$", vm.PaidCurrencyDisplay);
        Assert.Equal("CAD/month", vm.PremiumBillingPeriod);
        Assert.Equal("15", vm.PremiumAmountDisplay);
        Assert.Equal("$15/month", vm.PremiumStrikeText);
        Assert.Equal("Billed monthly", vm.PremiumBilledText);
        Assert.Equal("Save up to $60", vm.YearlySavingsDisplay);
        Assert.Equal("", vm.PremiumPriceNote);

        vm.IsYearlyBilling = true;
        Assert.Equal("12.50", vm.PremiumAmountDisplay);
        Assert.Equal("Billed annually at $150 CAD", vm.PremiumBilledText);
        Assert.Equal("", vm.PayrollPriceNote);
    }

    [Fact]
    public void Rupees_AreExact()
    {
        var vm = Loaded("plans-inr.json");

        Assert.False(vm.IsApproximatePrice);
        Assert.Equal("₹", vm.FreeCurrencyDisplay);
        Assert.Equal("₹", vm.PaidCurrencyDisplay);
        Assert.Equal("INR/month", vm.PremiumBillingPeriod);
        Assert.Equal("399", vm.PremiumAmountDisplay);
        Assert.Equal("799", vm.PayrollAmountDisplay);
        Assert.Equal("₹399/month", vm.PremiumStrikeText);
        Assert.Equal("₹799/month", vm.PayrollStrikeText);
        Assert.Equal("Save up to ₹1,589", vm.YearlySavingsDisplay);

        vm.IsYearlyBilling = true;
        Assert.Equal("333.25", vm.PremiumAmountDisplay);
        Assert.Equal("Billed annually at ₹3,999 INR", vm.PremiumBilledText);
        Assert.Equal("666.58", vm.PayrollAmountDisplay);
        Assert.Equal("Billed annually at ₹7,999 INR", vm.PayrollBilledText);
    }

    [Fact]
    public void Rupees_SayGstIsIncluded_InBothCycles()
    {
        var vm = Loaded("plans-inr.json");

        Assert.Equal("GST included", vm.PremiumPriceNote);
        Assert.Equal("GST included", vm.PayrollPriceNote);

        vm.IsYearlyBilling = true;
        Assert.Equal("GST included", vm.PremiumPriceNote);
        Assert.Equal("GST included", vm.PayrollPriceNote);
    }

    /// <summary>The website rounds an estimate of ¥1,000 or more to three figures, so the app shows its per-month figure rather than dividing the yearly price itself.</summary>
    [Fact]
    public void AnnualPerMonthFigure_IsTheServers()
    {
        var vm = Loaded("plans-jpy.json");

        Assert.Equal("1,690", vm.PremiumAmountDisplay);

        vm.IsYearlyBilling = true;
        Assert.Equal("1,410", vm.PremiumAmountDisplay);
        Assert.Equal("2,820", vm.PayrollAmountDisplay);
        Assert.Equal("Billed annually at ≈ ¥16,900 JPY", vm.PremiumBilledText);
    }

    [Fact]
    public void ConvertedDollars_AreMarkedApproximate_AndNameTheCanadianCharge()
    {
        var vm = Loaded("plans-usd.json");

        Assert.True(vm.IsApproximatePrice);
        Assert.Equal("$", vm.FreeCurrencyDisplay);
        Assert.Equal("≈ $", vm.PaidCurrencyDisplay);
        Assert.Equal("USD/month", vm.PremiumBillingPeriod);
        Assert.Equal("11", vm.PremiumAmountDisplay);
        Assert.Equal("≈ $11/month", vm.PremiumStrikeText);
        Assert.Equal("Billed monthly", vm.PremiumBilledText);
        Assert.Equal("Save up to ≈ $45", vm.YearlySavingsDisplay);
        Assert.Equal("CA$15 a month, charged in your currency at Stripe's rate, plus any sales tax", vm.PremiumPriceNote);
        Assert.Equal("CA$30 a month, charged in your currency at Stripe's rate, plus any sales tax", vm.PayrollPriceNote);

        vm.IsYearlyBilling = true;
        Assert.Equal("9", vm.PremiumAmountDisplay);
        Assert.Equal("Billed annually at ≈ $113 USD", vm.PremiumBilledText);
        Assert.Equal("CA$150 a year, charged in your currency at Stripe's rate, plus any sales tax", vm.PremiumPriceNote);
        Assert.Equal("CA$300 a year, charged in your currency at Stripe's rate, plus any sales tax", vm.PayrollPriceNote);
    }

    [Fact]
    public void IncompleteLocalPrices_FallBackToCanadianDollars()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Plans", "plans-usd.json"))
            .Replace("\"premium_payroll_yearly_price\": 226,", "");
        var vm = new UpgradeModalViewModel();

        vm.ApplyPlansJson(json);

        Assert.False(vm.IsApproximatePrice);
        Assert.Equal("CAD/month", vm.PremiumBillingPeriod);
        Assert.Equal("15", vm.PremiumAmountDisplay);
    }
}
