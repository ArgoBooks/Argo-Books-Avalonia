using ArgoBooks.Core.Models;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The payroll card names the company's own country, both in its pitch and when the Canadian plan does not cover that country.</summary>
[Collection(PayrollReleaseSwitchesCollection.Name)]
public class UpgradeModalPayrollWordingTests
{
    private const string OldFallback = "Run Canadian, US or Indian payroll yourself, right in your books. One price, no per-employee fees.";

    [Theory]
    [InlineData("United States", "Add US payroll", "Your plan covers Canadian payroll. US payroll needs Premium with payroll.")]
    [InlineData("India", "Add Indian payroll", "Your plan covers Canadian payroll. Indian payroll needs Premium with payroll.")]
    [InlineData("South Africa", "Add South African payroll", "Your plan covers Canadian payroll. South African payroll needs Premium with payroll.")]
    [InlineData("Singapore", "Add Singapore payroll", "Your plan covers Canadian payroll. Singapore payroll needs Premium with payroll.")]
    [InlineData("Ireland", "Add Irish payroll", "Your plan covers Canadian payroll. Irish payroll needs Premium with payroll.")]
    public void TheCanadianPlanElsewhere_NamesTheCountryItDoesNotCover(string country, string button, string note)
    {
        Assert.Equal(button, UpgradeModalViewModel.CanadaOnlyButtonFor(country));
        Assert.Equal(note, UpgradeModalViewModel.CanadaOnlyNoteFor(country));
    }

    [Theory]
    [InlineData("India", "Add Indian payroll")]
    [InlineData("South Africa", "Add South African payroll")]
    [InlineData("Singapore", "Add Singapore payroll")]
    [InlineData("Ireland", "Add Irish payroll")]
    public void TheCanadianPlanElsewhere_CardOffersThatCountrysPayroll(string country, string button)
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: true, ireland: true);
        var vm = new UpgradeModalViewModel { Plan = PlanTier.PremiumPayrollCanada, CompanyCountry = country };

        Assert.Equal(button, vm.PayrollCtaText);
        Assert.Equal(UpgradeModalViewModel.CanadaOnlyNoteFor(country), vm.PayrollCardNote);
        Assert.True(vm.ShowSelectPayroll);
        Assert.False(vm.ShowPayrollActive);
        Assert.False(vm.ShowCancelPayroll);
    }

    [Theory]
    [InlineData("South Africa", "Run payroll yourself, right in your books, with PAYE, UIF and SDL worked out every month and IRP5s ready at year end. One price, no per-employee fees.")]
    [InlineData("Singapore", "Run payroll yourself, right in your books, with CPF, SDL and self-help group funds worked out every month and IR8A ready at year end. One price, no per-employee fees.")]
    [InlineData("Ireland", "Run Irish payroll: RPNs, PAYE, USC, PRSI and MyFutureFund, with the files ROS and the MyFutureFund portal take.")]
    public void ANewCountrysPitch_NamesItsOwnContributions(string country, string expected)
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: true, ireland: true);

        Assert.Equal(expected, UpgradeModalViewModel.PayrollPitchFor(country));
    }

    [Fact]
    public void ACountryWithNoPayroll_GetsThePitchThatNamesEveryPayrollCountry()
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: true, ireland: false);

        Assert.Equal(
            "Run payroll for Canada, the US, India, South Africa or Singapore yourself, right in your books. One price, no per-employee fees.",
            UpgradeModalViewModel.PayrollPitchFor("Germany"));
    }

    [Fact]
    public void OnceIrishPayrollIsReleased_TheGeneralPitchNamesIreland()
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: true, ireland: true);

        Assert.Equal(
            "Run payroll for Canada, the US, India, South Africa, Singapore or Ireland yourself, right in your books. One price, no per-employee fees.",
            UpgradeModalViewModel.PayrollPitchFor("Germany"));
    }

    [Fact]
    public void BeforeIrishPayrollIsReleased_AnIrishCompanyGetsTheGeneralPitch()
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: true, ireland: false);

        Assert.Equal(
            "Run payroll for Canada, the US, India, South Africa or Singapore yourself, right in your books. One price, no per-employee fees.",
            UpgradeModalViewModel.PayrollPitchFor("Ireland"));
    }

    [Theory]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    [InlineData("Ireland")]
    [InlineData("Germany")]
    public void UntilTheNewCountriesAreReleased_ThePitchStaysAsItWas(string country)
    {
        using var release = new PayrollReleaseScope(southAfrica: false, singapore: false, ireland: false);

        Assert.Equal(OldFallback, UpgradeModalViewModel.PayrollPitchFor(country));
    }
}
