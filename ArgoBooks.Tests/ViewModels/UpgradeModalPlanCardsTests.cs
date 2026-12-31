using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// The upgrade window offers Premium and Premium with payroll side by side, and which cards and
/// buttons show depends on the plan the customer already has.
/// </summary>
public class UpgradeModalPlanCardsTests
{
    [Fact]
    public void Free_ShowsThreeCardsAt1120()
    {
        var vm = new UpgradeModalViewModel { Plan = PlanTier.Free };

        Assert.True(vm.ShowFreeCard);
        Assert.True(vm.ShowPremiumCard);
        Assert.True(vm.ShowSelectPremium);
        Assert.True(vm.ShowSelectPayroll);
        Assert.False(vm.ShowPremiumActive);
        Assert.False(vm.ShowPayrollActive);
        Assert.Equal("Buy now", vm.PayrollCtaText);
        Assert.Equal(1120, vm.ModalWidth);
    }

    [Fact]
    public void Premium_ShowsPremiumActiveAndAddPayroll()
    {
        var vm = new UpgradeModalViewModel { Plan = PlanTier.Premium };

        Assert.False(vm.ShowFreeCard);
        Assert.True(vm.ShowPremiumCard);
        Assert.True(vm.ShowPremiumActive);
        Assert.True(vm.ShowCancelPremium);
        Assert.False(vm.ShowSelectPremium);
        Assert.True(vm.ShowSelectPayroll);
        Assert.False(vm.ShowPayrollActive);
        Assert.Equal("Add payroll", vm.PayrollCtaText);
        Assert.Equal(780, vm.ModalWidth);
    }

    [Theory]
    [InlineData(PlanTier.PremiumPayroll)]
    [InlineData(PlanTier.PremiumPayrollCanada)]
    public void Payroll_ShowsOnlyPayrollActive(PlanTier plan)
    {
        var vm = new UpgradeModalViewModel { Plan = plan };

        Assert.False(vm.ShowFreeCard);
        Assert.False(vm.ShowPremiumCard);
        Assert.False(vm.ShowPremiumActive);
        Assert.True(vm.ShowPayrollActive);
        Assert.True(vm.ShowCancelPayroll);
        Assert.False(vm.ShowSelectPayroll);
        Assert.Equal(780, vm.ModalWidth);
    }

    [Fact]
    public void CanadianPayroll_ShowsTheNote()
    {
        Assert.Equal("Your plan includes payroll for Canada.",
            new UpgradeModalViewModel { Plan = PlanTier.PremiumPayrollCanada }.PayrollCardNote);
        Assert.Null(new UpgradeModalViewModel { Plan = PlanTier.PremiumPayroll }.PayrollCardNote);
    }

    [Fact]
    public void CanadianPayrollInAUsCompany_SaysItCoversCanada_AndOffersAddUsPayroll()
    {
        var vm = new UpgradeModalViewModel { Plan = PlanTier.PremiumPayrollCanada, CompanyCountry = "United States" };

        Assert.Equal("Your plan covers Canadian payroll. US payroll needs Premium with payroll.", vm.PayrollCardNote);
        Assert.True(vm.ShowSelectPayroll);
        Assert.Equal("Add US payroll", vm.PayrollCtaText);
        Assert.False(vm.ShowPayrollActive);
        Assert.False(vm.ShowCancelPayroll);
    }

    [Fact]
    public void CanadianPayrollInACanadianCompany_StaysActive()
    {
        var vm = new UpgradeModalViewModel { Plan = PlanTier.PremiumPayrollCanada, CompanyCountry = "Canada" };

        Assert.True(vm.ShowPayrollActive);
        Assert.False(vm.ShowSelectPayroll);
        Assert.Equal("Your plan includes payroll for Canada.", vm.PayrollCardNote);
    }

    [Theory]
    [InlineData("Canada", "T4s")]
    [InlineData("United States", "W-2s")]
    [InlineData("India", "PF, ESI, Professional Tax and TDS")]
    public void PayrollPitch_NamesTheCountrysForms(string country, string expected)
    {
        Assert.Contains(expected, UpgradeModalViewModel.PayrollPitchFor(country));
    }

    [Fact]
    public void PlansJson_FillsBothPaidCards()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Plans", "plans.json"));
        var vm = new UpgradeModalViewModel();

        vm.ApplyPlansJson(json);
        Assert.Equal("15", vm.PremiumAmountDisplay);
        Assert.Equal("30", vm.PayrollAmountDisplay);
        Assert.Equal("Save up to $60", vm.YearlySavingsDisplay);
        Assert.Equal(5, vm.PayrollPlanFeatures.Count);

        vm.IsYearlyBilling = true;
        Assert.Equal("12.50", vm.PremiumAmountDisplay);
        Assert.Equal("25", vm.PayrollAmountDisplay);
        Assert.Equal("Billed annually at $300 CAD", vm.PayrollBilledText);
        Assert.Equal("$30/month", vm.PayrollStrikeText);
    }

    [Fact]
    public void PartnerName_ShowsOnTheActivePlanCard()
    {
        var premium = new UpgradeModalViewModel { Plan = PlanTier.Premium, PartnerName = "CPA Ontario" };
        Assert.Equal("Premium through CPA Ontario", premium.PartnerPlanText);
        Assert.True(premium.ShowPremiumPartner);
        Assert.False(premium.ShowPayrollPartner);

        var payroll = new UpgradeModalViewModel { Plan = PlanTier.PremiumPayroll, PartnerName = "CPA Ontario" };
        Assert.False(payroll.ShowPremiumPartner);
        Assert.True(payroll.ShowPayrollPartner);
    }

    [Fact]
    public void NoPartnerName_ShowsNoPartnerLine()
    {
        var vm = new UpgradeModalViewModel { Plan = PlanTier.Premium };

        Assert.Null(vm.PartnerPlanText);
        Assert.False(vm.ShowPremiumPartner);
        Assert.False(vm.ShowPayrollPartner);
    }

    [Fact]
    public void AnAppliedAccountantCode_BuysThroughTheAccountantsCheckoutLink()
    {
        var vm = new UpgradeModalViewModel { Plan = PlanTier.Free, IsYearlyBilling = true };
        vm.ShowAccountantCode(new AccountantCodeResult("shahco", "Mei Lin Shah", null, AccountantOffer.HalfPriceFirstYear,
            ApiConfig.BaseUrl + "/a/shahco?to=checkout&via=code"));

        Assert.Equal(ApiConfig.BaseUrl + "/a/shahco?to=checkout&via=code&billing=yearly&plan=premium_payroll", vm.PurchaseUrl("premium_payroll"));
    }

    [Fact]
    public void WithoutAnAccountantCode_BuyingGoesToThePricingPage()
    {
        var vm = new UpgradeModalViewModel { Plan = PlanTier.Free, OpenedFrom = "invoices" };

        Assert.Equal(WebsiteUrls.Pricing + "?source=app-invoices", vm.PurchaseUrl("premium"));
    }

    [Fact]
    public void Free_ShowsNoPartnerLine()
    {
        var vm = new UpgradeModalViewModel { Plan = PlanTier.Free, PartnerName = "CPA Ontario" };

        Assert.False(vm.ShowPremiumPartner);
        Assert.False(vm.ShowPayrollPartner);
    }
}
