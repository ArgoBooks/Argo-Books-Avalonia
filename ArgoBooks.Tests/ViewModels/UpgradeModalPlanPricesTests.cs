using System.Text.Json.Nodes;
using ArgoBooks.Core.Models;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Each plan's own price, read from the website's answers for a set of countries, which its own code worked out from fixed exchange rates.</summary>
public class UpgradeModalPlanPricesTests
{
    private const string PayrollMonthlyEstimateNote = "CA$30 a month, charged in your currency at Stripe's rate, plus any sales tax";

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Plans", name));

    private static UpgradeModalViewModel LoadedFor(string country, Action<JsonObject>? change = null)
    {
        var local = JsonNode.Parse(Fixture("local-prices.json"))![country]!.DeepClone().AsObject();
        change?.Invoke(local);
        var response = JsonNode.Parse(Fixture("plans.json"))!.AsObject();
        response["pricing"]!["local"] = local;
        var vm = new UpgradeModalViewModel();
        vm.ApplyPlansJson(response.ToJsonString());
        return vm;
    }

    // The website offers payroll only where it runs payroll, so this switches it on to show how payroll's own price would read elsewhere.
    private static UpgradeModalViewModel LoadedWithPayrollFor(string country) =>
        LoadedFor(country, local => local["payroll_offered"] = true);

    private static JsonObject Plan(JsonObject local, string plan) => local["plans"]![plan]!.AsObject();

    [Fact]
    public void Germany_ShowsExactEuroPremium_WithoutThePayrollCard()
    {
        var vm = LoadedFor("DE");

        Assert.False(vm.IsApproximatePrice);
        Assert.Equal("€", vm.PaidCurrencyDisplay);
        Assert.Equal("9", vm.PremiumAmountDisplay);
        Assert.Equal("EUR/month", vm.PremiumBillingPeriod);
        Assert.Equal("VAT included", vm.PremiumPriceNote);
        Assert.Equal("Save up to €18", vm.YearlySavingsDisplay);
        Assert.False(vm.IsPayrollOffered);
        Assert.False(vm.ShowPayrollCard);
        Assert.False(vm.ShowSelectPayroll);
        Assert.Equal(780, vm.ModalWidth);

        vm.IsYearlyBilling = true;
        Assert.Equal("7.50", vm.PremiumAmountDisplay);
        Assert.Equal("Billed annually at €90 EUR", vm.PremiumBilledText);
    }

    [Fact]
    public void PayrollSubscriber_KeepsThePayrollCard_WherePayrollIsNotOffered()
    {
        var vm = LoadedFor("DE");

        vm.Plan = PlanTier.PremiumPayroll;

        Assert.True(vm.ShowPayrollCard);
        Assert.True(vm.ShowPayrollActive);
        Assert.True(vm.ShowCancelPayroll);
        Assert.False(vm.ShowSelectPayroll);
    }

    [Fact]
    public void ACanadianCompany_KeepsThePayrollCard_WhereTheServerOffersNoPayroll()
    {
        var vm = LoadedFor("DE");

        vm.CompanyCountry = "Canada";

        Assert.False(vm.IsPayrollOffered);
        Assert.True(vm.ShowPayrollCard);
        Assert.True(vm.ShowSelectPayroll);
        Assert.Equal(1120, vm.ModalWidth);
        Assert.Equal("Save up to ≈ €42", vm.YearlySavingsDisplay);
    }

    [Fact]
    public void ACompanyPayrollDoesNotCover_HasNoPayrollCard_WhereTheServerOffersNoPayroll()
    {
        var vm = LoadedFor("DE");

        vm.CompanyCountry = "Germany";

        Assert.False(vm.ShowPayrollCard);
        Assert.False(vm.ShowSelectPayroll);
        Assert.Equal(780, vm.ModalWidth);
    }

    [Fact]
    public void ACompanyPayrollDoesNotCover_HasNoPayrollCard_EvenWhereTheServerOffersPayroll()
    {
        var vm = LoadedFor("US");

        vm.CompanyCountry = "Germany";

        Assert.True(vm.IsPayrollOffered);
        Assert.False(vm.ShowPayrollCard);
        Assert.False(vm.ShowSelectPayroll);
        Assert.Equal(780, vm.ModalWidth);
    }

    [Theory]
    [InlineData("DE", "Germany", "Payroll isn't available for companies in Germany.")]
    [InlineData("DE", "Canada", "Payroll is part of Premium with payroll.")]
    [InlineData("US", "Germany", "Payroll isn't available for companies in Germany.")]
    [InlineData("US", "", "Payroll is part of Premium with payroll.")]
    public void ThePayrollPrompt_OnlyPointsToThePayrollPlanWhereItsCardShows(string server, string company, string expected)
    {
        var vm = LoadedFor(server);
        vm.CompanyCountry = company;

        vm.ShowPayrollNotice();

        Assert.Equal(expected, vm.Notice);
    }

    [Fact]
    public void ThePayrollPrompt_FollowsThePricesWhenTheyArriveAfterIt()
    {
        var vm = new UpgradeModalViewModel();
        vm.ShowPayrollNotice();
        Assert.Equal("Payroll is part of Premium with payroll.", vm.Notice);

        var response = JsonNode.Parse(Fixture("plans.json"))!.AsObject();
        response["pricing"]!["local"] = JsonNode.Parse(Fixture("local-prices.json"))!["DE"]!.DeepClone();
        vm.ApplyPlansJson(response.ToJsonString());

        Assert.Equal("Premium with payroll isn't available to buy in your region.", vm.Notice);
        vm.CloseCommand.Execute(null);
        Assert.Null(vm.Notice);
    }

    [Fact]
    public void PayrollEstimate_BesideExactPremium_IsMarked_AndNamesTheCanadianCharge()
    {
        var vm = LoadedWithPayrollFor("DE");

        Assert.Equal("€", vm.PaidCurrencyDisplay);
        Assert.Equal("VAT included", vm.PremiumPriceNote);
        Assert.Equal("≈ €", vm.PayrollCurrencyDisplay);
        Assert.Equal("21", vm.PayrollAmountDisplay);
        Assert.Equal("EUR/month", vm.PayrollBillingPeriod);
        Assert.Equal("≈ €21/month", vm.PayrollStrikeText);
        Assert.Equal(PayrollMonthlyEstimateNote, vm.PayrollPriceNote);
        Assert.Equal("Save up to ≈ €42", vm.YearlySavingsDisplay);

        vm.IsYearlyBilling = true;
        Assert.Equal("17", vm.PayrollAmountDisplay);
        Assert.Equal("Billed annually at ≈ €208 EUR", vm.PayrollBilledText);
        Assert.Equal("CA$300 a year, charged in your currency at Stripe's rate, plus any sales tax", vm.PayrollPriceNote);
    }

    [Fact]
    public void Australia_SaysGstIsIncludedOnlyUnderPremium()
    {
        var vm = LoadedWithPayrollFor("AU");

        Assert.Equal("GST included", vm.PremiumPriceNote);
        Assert.Equal("≈ $", vm.PayrollCurrencyDisplay);
        Assert.Equal(PayrollMonthlyEstimateNote, vm.PayrollPriceNote);
    }

    [Fact]
    public void Nigeria_ShowsPayrollInCanadianDollars_BesideNairaPremium()
    {
        var vm = LoadedWithPayrollFor("NG");

        Assert.Equal("₦", vm.PaidCurrencyDisplay);
        Assert.Equal("4,900", vm.PremiumAmountDisplay);
        Assert.Equal("NGN/month", vm.PremiumBillingPeriod);
        Assert.Equal("VAT included", vm.PremiumPriceNote);

        Assert.Equal("$", vm.PayrollCurrencyDisplay);
        Assert.Equal("30", vm.PayrollAmountDisplay);
        Assert.Equal("CAD/month", vm.PayrollBillingPeriod);
        Assert.Equal("VAT added at checkout", vm.PayrollPriceNote);
        Assert.Equal("Save up to ₦9,800", vm.YearlySavingsDisplay);

        vm.IsYearlyBilling = true;
        Assert.Equal("4,083", vm.PremiumAmountDisplay);
        Assert.Equal("Billed annually at ₦49,000 NGN", vm.PremiumBilledText);
        Assert.Equal("25", vm.PayrollAmountDisplay);
        Assert.Equal("Billed annually at $300 CAD", vm.PayrollBilledText);
    }

    [Fact]
    public void Poland_WritesTheSymbolAfterTheNumber()
    {
        var vm = LoadedFor("PL");

        Assert.Equal("", vm.FreeCurrencyDisplay);
        Assert.Equal("zł", vm.FreeCurrencyAfterDisplay);
        Assert.Equal("", vm.PaidCurrencyDisplay);
        Assert.Equal("zł", vm.PaidCurrencyAfterDisplay);
        Assert.Equal("19", vm.PremiumAmountDisplay);
        Assert.Equal("/month", vm.PremiumBillingPeriod);
        Assert.Equal("19 zł/month", vm.PremiumStrikeText);
        Assert.Equal("≈ ", vm.PayrollCurrencyDisplay);
        Assert.Equal("zł", vm.PayrollCurrencyAfterDisplay);
        Assert.Equal("≈ 90 zł/month", vm.PayrollStrikeText);

        vm.IsYearlyBilling = true;
        Assert.Equal("15.83", vm.PremiumAmountDisplay);
        Assert.Equal("Billed annually at 190 zł", vm.PremiumBilledText);
    }

    [Fact]
    public void Japan_ShowsWholeYenPerMonth()
    {
        var vm = LoadedFor("JP");

        Assert.Equal("Consumption tax included", vm.PremiumPriceNote);

        vm.IsYearlyBilling = true;
        Assert.Equal("817", vm.PremiumAmountDisplay);
        Assert.Equal("Billed annually at ¥9,800 JPY", vm.PremiumBilledText);
    }

    [Fact]
    public void Switzerland_DoesNotRepeatTheCode()
    {
        var vm = LoadedFor("CH");

        Assert.Equal("CHF", vm.PaidCurrencyDisplay);
        Assert.Equal("/month", vm.PremiumBillingPeriod);
        Assert.Equal("CHF 12/month", vm.PremiumStrikeText);

        vm.IsYearlyBilling = true;
        Assert.Equal("10", vm.PremiumAmountDisplay);
        Assert.Equal("Billed annually at CHF 120", vm.PremiumBilledText);
    }

    [Fact]
    public void UnitedStates_SaysSalesTaxIsAddedUnderBothPlans()
    {
        var vm = LoadedFor("US");

        Assert.True(vm.ShowPayrollCard);
        Assert.Equal(1120, vm.ModalWidth);
        Assert.Equal("Sales tax added at checkout", vm.PremiumPriceNote);
        Assert.Equal("Sales tax added at checkout", vm.PayrollPriceNote);
        Assert.Equal("Save up to $48", vm.YearlySavingsDisplay);

        vm.IsYearlyBilling = true;
        Assert.Equal("10", vm.PremiumAmountDisplay);
        Assert.Equal("20", vm.PayrollAmountDisplay);
    }

    [Fact]
    public void Ghana_GivesEachPlanItsOwnNote()
    {
        var vm = LoadedWithPayrollFor("GH");

        Assert.Equal("Tax included", vm.PremiumPriceNote);
        Assert.Equal("Tax added at checkout", vm.PayrollPriceNote);
    }

    [Fact]
    public void WherePremiumIsNotSold_TheBuyButtonsGiveWayToALine()
    {
        var vm = LoadedFor("CN");

        Assert.False(vm.IsSellable);
        Assert.False(vm.ShowSelectPremium);
        Assert.True(vm.ShowPremiumNotSold);
        Assert.False(vm.ShowPayrollCard);
        Assert.Equal("15", vm.PremiumAmountDisplay);

        vm.Plan = PlanTier.Premium;
        Assert.True(vm.ShowCancelPremium);
        Assert.False(vm.ShowPremiumNotSold);
    }

    [Fact]
    public void WhereNothingIsSold_ThePayrollButtonGivesWayToALineToo()
    {
        var vm = LoadedWithPayrollFor("CN");

        Assert.False(vm.ShowSelectPayroll);
        Assert.True(vm.ShowPayrollNotSold);
    }

    [Fact]
    public void WherePremiumIsSold_TheBuyButtonsShow()
    {
        var vm = LoadedFor("IN");

        Assert.True(vm.ShowSelectPremium);
        Assert.False(vm.ShowPremiumNotSold);
        Assert.True(vm.ShowSelectPayroll);
        Assert.False(vm.ShowPayrollNotSold);
    }

    [Fact]
    public void AnEntryWithoutItsOwnNote_BorrowsTheSharedOneOnlyForAnExactPriceInTheSameCurrency()
    {
        var india = LoadedFor("IN", local => Plan(local, "premium_payroll").Remove("tax_note"));
        var nigeria = LoadedFor("NG", local => Plan(local, "premium_payroll").Remove("tax_note"));

        Assert.Equal("GST included", india.PayrollPriceNote);
        Assert.Equal("", nigeria.PayrollPriceNote);
    }

    [Fact]
    public void AnEntryWhoseNoteIsNull_ShowsNoNote_EvenWherePremiumHasOne()
    {
        var vm = LoadedFor("IN", local => Plan(local, "premium_payroll")["tax_note"] = null);

        Assert.Equal("GST included", vm.PremiumPriceNote);
        Assert.Equal("", vm.PayrollPriceNote);
    }

    [Fact]
    public void WithoutPlanEntries_PayrollExactStillMarksTheEstimate()
    {
        var vm = LoadedFor("DE", local =>
        {
            local.Remove("plans");
            local.Remove("payroll_offered");
        });

        Assert.Equal("€", vm.PaidCurrencyDisplay);
        Assert.Equal("VAT included", vm.PremiumPriceNote);
        Assert.Equal("≈ €", vm.PayrollCurrencyDisplay);
        Assert.Equal(PayrollMonthlyEstimateNote, vm.PayrollPriceNote);
    }

    [Fact]
    public void WithoutPlanEntries_APayrollPriceInAnotherCurrencyShowsEverythingInCanadianDollars()
    {
        var vm = LoadedFor("NG", local => local.Remove("plans"));

        Assert.Equal("$", vm.PaidCurrencyDisplay);
        Assert.Equal("15", vm.PremiumAmountDisplay);
        Assert.Equal("CAD/month", vm.PremiumBillingPeriod);
        Assert.Equal("30", vm.PayrollAmountDisplay);
    }

    [Fact]
    public void AnOlderServer_IsSellable()
    {
        var vm = new UpgradeModalViewModel();
        vm.ApplyPlansJson(Fixture("plans-usd.json"));

        Assert.True(vm.IsSellable);
        Assert.True(vm.IsPayrollOffered);
        Assert.True(vm.ShowSelectPremium);
        Assert.False(vm.ShowPremiumNotSold);
        Assert.True(vm.ShowPayrollCard);
    }
}
