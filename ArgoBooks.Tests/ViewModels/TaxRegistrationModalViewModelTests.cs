using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The window that adds or edits one sales tax registration.</summary>
public class TaxRegistrationModalViewModelTests
{
    private static TaxRegistrationModalViewModel Opened(string country, string? region, params string[] rules)
    {
        var modal = new TaxRegistrationModalViewModel(SalesTaxTestRules.Service(rules));
        modal.OpenAdd(country, region);
        return modal;
    }

    private static void Choose(TaxRegistrationModalViewModel modal, string country, string agency, string method)
    {
        modal.SelectedCountry = modal.CountryOptions.Single(c => c.Id == country);
        modal.SelectedAgency = modal.AgencyOptions.Single(a => a.Id == agency);
        modal.SelectedFilingMethod = modal.FilingMethodOptions.Single(m => m.Id == method);
    }

    [Fact]
    public void ANumberOutsideTheAgencysFormat_ShowsAWarning_ButStillSaves()
    {
        var modal = Opened("United Kingdom", null, "GB");
        Choose(modal, "GB", "gb-hmrc", "regular");

        modal.Number = "GB 123 4567 89";
        Assert.Null(modal.NumberWarning);

        modal.Number = "GB 123 4567";
        Assert.Contains("HM Revenue and Customs", modal.NumberWarning);
        Assert.True(modal.CanSave);
    }

    [Fact]
    public void TheAgencyListForZZ_HoldsItsAgencies_AndTheOneStopShopAtHome()
    {
        var modal = Opened("ZZ", null);

        modal.SelectedCountry = modal.CountryOptions.Single(c => c.Id == "ZZ");

        Assert.Equal(["zz-tax", "zz-oss"], modal.AgencyOptions.Select(a => a.Id));
        Assert.Equal("Zedland Tax Office", modal.AgencyOptions[0].Name);
        Assert.Equal("One Stop Shop", modal.AgencyOptions[1].Name);
    }

    [Fact]
    public void AForeignEuCountry_OffersNoOneStopShop()
    {
        var modal = Opened("ZY", null);

        modal.SelectedCountry = modal.CountryOptions.Single(c => c.Id == "ZZ");

        Assert.Equal(["zz-tax"], modal.AgencyOptions.Select(a => a.Id));
    }

    [Fact]
    public void TheCountryList_HoldsTheCheckedCountries_AndAnUncheckedHome()
    {
        var modal = Opened("Egypt", null, "CA");

        var codes = modal.CountryOptions.Select(c => c.Id).ToList();
        Assert.Contains("CA", codes);
        Assert.Contains("ZZ", codes);
        Assert.Contains("EG", codes);
        Assert.DoesNotContain("ZB", codes);
        Assert.Equal("EG", modal.SelectedCountry?.Id);
        Assert.Equal(["custom:EG"], modal.AgencyOptions.Select(a => a.Id));
    }

    [Fact]
    public void TheQuickMethod_ShowsTheOntarioOptions()
    {
        var modal = Opened("Canada", "ON", "CA");

        Choose(modal, "CA", "ca-cra", "quick");

        Assert.True(modal.HasSchemeOptions);
        Assert.Equal(["goods", "services"], modal.SchemeOptions.Select(o => o.Id));
        Assert.Equal(["Goods for resale (Ontario)", "Services (Ontario)"], modal.SchemeOptions.Select(o => o.Name));
        Assert.False(modal.ShowCashBasis);
        Assert.False(modal.ShowSchemeStart);
    }

    [Fact]
    public void TheAgencyOffersItsOwnFrequencies_AndStartsOnItsDefault()
    {
        var modal = Opened("Canada", "BC", "CA");

        modal.SelectedCountry = modal.CountryOptions.Single(c => c.Id == "CA");
        modal.SelectedAgency = modal.AgencyOptions.Single(a => a.Id == "ca-bc");

        Assert.Equal(["Monthly", "Quarterly", "HalfYearly", "Yearly"], modal.FrequencyOptions.Select(f => f.Id));
        Assert.Equal("Quarterly", modal.SelectedFrequency?.Id);
        Assert.Equal(["regular"], modal.FilingMethodOptions.Select(m => m.Id));
    }

    [Fact]
    public void TheFlatRateScheme_ShowsItsStartDate_AndSavesTheRegistration()
    {
        var modal = Opened("ZZ", null);
        TaxRegistration? saved = null;
        modal.Saved += (_, reg) => saved = reg;

        Choose(modal, "ZZ", "zz-tax", "flat");
        Assert.True(modal.ShowSchemeStart);
        Assert.False(modal.ShowCashBasis);
        modal.SelectedSchemeOption = modal.SchemeOptions.Single();
        modal.SchemeStart = new DateTime(2027, 2, 1);
        modal.SelectedYearStart = modal.YearStartOptions.Single(m => m.Id == "4");
        modal.Number = "  ZZ123 ";
        modal.SaveCommand.Execute(null);

        Assert.NotNull(saved);
        Assert.Equal("ZZ", saved!.Country);
        Assert.Equal("zz-tax", saved.AgencyId);
        Assert.Equal(SalesTaxFrequency.Quarterly, saved.Frequency);
        Assert.Equal(4, saved.YearStartMonth);
        Assert.Equal("flat", saved.FilingMethodId);
        Assert.Equal("general", saved.SchemeOption);
        Assert.Equal(new DateTime(2027, 2, 1), saved.SchemeStart);
        Assert.Equal("ZZ123", saved.Number);
        Assert.True(saved.IsHome);
        Assert.False(saved.IsOss);
        Assert.False(modal.IsOpen);
    }

    [Fact]
    public void CashBasis_IsOfferedOnlyWhereTheMethodAllowsIt()
    {
        var modal = Opened("ZZ", null);

        Choose(modal, "ZZ", "zz-tax", "regular");
        Assert.True(modal.ShowCashBasis);
        modal.CashBasis = true;

        Choose(modal, "ZZ", "zz-tax", "deemed");
        Assert.False(modal.ShowCashBasis);
    }

    [Fact]
    public void EditingARegistration_KeepsItsId_AndShowsItsChoices()
    {
        var modal = new TaxRegistrationModalViewModel(SalesTaxTestRules.Service("CA"));
        var reg = new TaxRegistration
        {
            Id = "r1", Country = "CA", AgencyId = "ca-cra", Frequency = SalesTaxFrequency.Monthly, YearStartMonth = 4,
            FilingMethodId = "quick", SchemeOption = "services", Number = "123456789RT0001", IsHome = true
        };
        TaxRegistration? saved = null;
        modal.Saved += (_, r) => saved = r;

        modal.OpenEdit(reg, "Canada", "ON");
        Assert.Equal("ca-cra", modal.SelectedAgency?.Id);
        Assert.Equal("Monthly", modal.SelectedFrequency?.Id);
        Assert.Equal("4", modal.SelectedYearStart?.Id);
        Assert.Equal("services", modal.SelectedSchemeOption?.Id);
        Assert.Equal("123456789RT0001", modal.Number);

        modal.SaveCommand.Execute(null);

        Assert.Equal("r1", saved?.Id);
        Assert.Equal("services", saved?.SchemeOption);
    }
    private static TaxRegistration QuickCra() => new()
    {
        Id = "r1", Country = "CA", AgencyId = "ca-cra", Frequency = SalesTaxFrequency.Monthly, YearStartMonth = 4,
        FilingMethodId = "quick", SchemeOption = "services", IsHome = true
    };

    [Fact]
    public void AFiledRegistration_KeepsItsCountryAndAgency_ButTheRestStaysEditable()
    {
        var modal = new TaxRegistrationModalViewModel(SalesTaxTestRules.Service("CA"));
        TaxRegistration? saved = null;
        modal.Saved += (_, r) => saved = r;

        modal.OpenEdit(QuickCra(), "Canada", "ON", isFiled: true);
        Assert.False(modal.CanChangeCountryAndAgency);

        modal.SelectedAgency = modal.AgencyOptions.Single(a => a.Id == "ca-rq");
        modal.SaveCommand.Execute(null);

        Assert.Null(saved);
        Assert.True(modal.IsOpen);
        Assert.Equal("This registration has filed returns. Its country and agency stay as they are.", modal.Error);

        modal.SelectedAgency = modal.AgencyOptions.Single(a => a.Id == "ca-cra");
        modal.SelectedFrequency = modal.FrequencyOptions.Single(f => f.Id == "Quarterly");
        modal.SelectedYearStart = modal.YearStartOptions.Single(m => m.Id == "1");
        modal.SelectedFilingMethod = modal.FilingMethodOptions.Single(m => m.Id == "regular");
        modal.Number = "123456789RT0001";
        modal.SaveCommand.Execute(null);

        Assert.Equal("r1", saved?.Id);
        Assert.Equal("ca-cra", saved?.AgencyId);
        Assert.Equal(SalesTaxFrequency.Quarterly, saved?.Frequency);
        Assert.Equal("regular", saved?.FilingMethodId);
        Assert.Equal("123456789RT0001", saved?.Number);
    }

    [Fact]
    public void TheAddForm_OpensClean_AfterAnEdit()
    {
        var modal = new TaxRegistrationModalViewModel(SalesTaxTestRules.Service("CA"));
        modal.OpenEdit(QuickCra(), "Canada", "ON");
        modal.SaveCommand.Execute(null);

        modal.OpenAdd("Canada", "ON");

        Assert.True(modal.CanChangeCountryAndAgency);
        Assert.Equal("ca-cra", modal.SelectedAgency?.Id);
        Assert.Equal("Yearly", modal.SelectedFrequency?.Id);
        Assert.Equal("1", modal.SelectedYearStart?.Id);
        Assert.Equal("regular", modal.SelectedFilingMethod?.Id);
        Assert.Null(modal.SelectedSchemeOption);
        Assert.False(modal.HasSchemeOptions);
        Assert.Equal(string.Empty, modal.Number);
    }

    [Fact]
    public void AnAgencyAlreadyHeld_IsNotChosenAtTheStart_AndIsRefused()
    {
        var modal = new TaxRegistrationModalViewModel(SalesTaxTestRules.Service("CA"));
        TaxRegistration? saved = null;
        modal.Saved += (_, r) => saved = r;

        modal.OpenAdd("Canada", "ON", heldAgencyIds: ["ca-cra"]);
        Assert.Null(modal.SelectedAgency);
        modal.SelectedAgency = modal.AgencyOptions.Single(a => a.Id == "ca-cra");
        modal.SaveCommand.Execute(null);

        Assert.Null(saved);
        Assert.Equal("You're already registered with this agency.", modal.Error);

        modal.SelectedAgency = modal.AgencyOptions.Single(a => a.Id == "ca-bc");
        Assert.Null(modal.Error);
        modal.SaveCommand.Execute(null);
        Assert.Equal("ca-bc", saved?.AgencyId);
    }

    [Fact]
    public void Mexico_IsOnCashBasis_AndTheBoxIsLocked()
    {
        var modal = Opened("Mexico", null, "MX");
        TaxRegistration? saved = null;
        modal.Saved += (_, r) => saved = r;

        Choose(modal, "MX", "mx-sat", "regular");
        modal.CashBasis = false;
        modal.SaveCommand.Execute(null);

        Assert.True(modal.ShowCashBasis);
        Assert.True(modal.CashBasisLocked);
        Assert.False(string.IsNullOrEmpty(modal.CashBasisLockedNote));
        Assert.True(saved!.CashBasis);
    }

    [Fact]
    public void AnOlderMexicoRegistration_OpensOnCashBasis()
    {
        var modal = new TaxRegistrationModalViewModel(SalesTaxTestRules.Service("MX"));

        modal.OpenEdit(new TaxRegistration { Id = "REG-MX", Country = "MX", AgencyId = "mx-sat", FilingMethodId = "regular", IsHome = true }, "Mexico", null);

        Assert.True(modal.CashBasis);
        Assert.True(modal.CashBasisLocked);
    }

    [Fact]
    public void ZedlandsRegularMethod_LeavesCashBasisToTheOwner()
    {
        var modal = Opened("ZZ", null);

        Choose(modal, "ZZ", "zz-tax", "regular");

        Assert.False(modal.CashBasisLocked);
        Assert.False(modal.CashBasis);
    }

    [Fact]
    public void AnOlderMexicoRegistration_IsListedOnCashBasis()
    {
        var rules = SalesTaxTestRules.Service("MX");
        var reg = new TaxRegistration { Id = "REG-MX", Country = "MX", AgencyId = "mx-sat", FilingMethodId = "regular", IsHome = true };

        Assert.Contains("Cash basis", TaxRegistrationText.Details(reg, rules));
        Assert.True(ArgoBooks.Core.Services.SalesTax.SalesTaxReturns.UsesCashBasis(reg, rules));
    }

    [Fact]
    public void AnAgencysRegistrationOption_IsAsked_SavedWhenTicked_AndShownAgainOnEdit()
    {
        var modal = Opened("China", null, "CN");
        Choose(modal, "CN", "cn-sta", "regular");
        TaxRegistration? saved = null;
        modal.Saved += (_, r) => saved = r;

        var option = Assert.Single(modal.RegistrationOptions);
        Assert.Equal("small-low-profit", option.Id);
        Assert.True(modal.HasRegistrationOptions);
        option.IsChecked = true;
        modal.SaveCommand.Execute(null);

        Assert.Equal(["small-low-profit"], saved!.Options);
        modal.OpenEdit(saved, "China", null);
        Assert.True(Assert.Single(modal.RegistrationOptions).IsChecked);
    }

    [Fact]
    public void AnAgencyWithoutOptions_SavesNone()
    {
        var modal = Opened("ZZ", null);
        Choose(modal, "ZZ", "zz-tax", "regular");
        TaxRegistration? saved = null;
        modal.Saved += (_, r) => saved = r;

        modal.SaveCommand.Execute(null);

        Assert.False(modal.HasRegistrationOptions);
        Assert.Null(saved!.Options);
    }
}
