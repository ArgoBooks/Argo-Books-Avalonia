using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Tests for the EditCompanyModalViewModel.
/// </summary>
public class EditCompanyModalViewModelTests
{
    private readonly EditCompanyModalViewModel _viewModel = new();

    #region HasChanges Tests

    [Fact]
    public void HasChanges_WhenNoModifications_ReturnsFalse()
    {
        _viewModel.Open("Test Company", "LLC", "Technology");

        Assert.False(_viewModel.HasChanges);
    }

    [Fact]
    public void HasChanges_WhenCompanyNameModified_ReturnsTrue()
    {
        _viewModel.Open("Original Name");

        _viewModel.CompanyName = "Modified Name";

        Assert.True(_viewModel.HasChanges);
    }

    [Fact]
    public void HasChanges_WhenBusinessTypeModified_ReturnsTrue()
    {
        _viewModel.Open("Test Company", businessType: "LLC");

        _viewModel.BusinessType = "Corporation";

        Assert.True(_viewModel.HasChanges);
    }

    [Fact]
    public void HasChanges_WhenIndustryModified_ReturnsTrue()
    {
        _viewModel.Open("Test Company", industry: "Technology");

        _viewModel.Industry = "Healthcare";

        Assert.True(_viewModel.HasChanges);
    }

    [Fact]
    public void HasChanges_WhenCountryModified_ReturnsTrue()
    {
        _viewModel.Open("Test Company", country: "United States");

        _viewModel.Country = "Canada";

        Assert.True(_viewModel.HasChanges);
    }

    [Fact]
    public void HasChanges_WhenCityModified_ReturnsTrue()
    {
        _viewModel.Open("Test Company", city: "New York");

        _viewModel.City = "Los Angeles";

        Assert.True(_viewModel.HasChanges);
    }

    [Fact]
    public void HasChanges_WhenAddressModified_ReturnsTrue()
    {
        _viewModel.Open("Test Company", address: "123 Main St");

        _viewModel.Address = "456 Oak Ave";

        Assert.True(_viewModel.HasChanges);
    }

    [Fact]
    public void HasChanges_WhenEmailModified_ReturnsTrue()
    {
        _viewModel.Open("Test Company", email: "old@example.com");

        _viewModel.Email = "new@example.com";

        Assert.True(_viewModel.HasChanges);
    }

    [Fact]
    public void HasChanges_WhenRevertedToOriginal_ReturnsFalse()
    {
        _viewModel.Open("Test Company");

        _viewModel.CompanyName = "Modified";
        Assert.True(_viewModel.HasChanges);

        _viewModel.CompanyName = "Test Company";
        Assert.False(_viewModel.HasChanges);
    }

    #endregion

    #region Data Lists Tests

    [Fact]
    public void BusinessTypes_FollowTheCountry()
    {
        _viewModel.Open("Test Company", country: "United States");

        Assert.Equal(["Sole proprietorship", "Partnership", "LLC", "S corporation", "C corporation", "Non-profit", "Other"],
            _viewModel.BusinessTypeOptions.Select(o => o.Label));

        _viewModel.Country = "Canada";

        Assert.Equal(["Sole proprietorship", "Partnership", "Corporation", "Co-operative", "Non-profit", "Other"],
            _viewModel.BusinessTypeOptions.Select(o => o.Label));
    }

    [Fact]
    public void BusinessTypes_UkSoleTraderStoresSoleProprietorship()
    {
        _viewModel.Open("Test Company", country: "United Kingdom");

        Assert.Equal(["Sole trader", "Partnership", "Limited company", "LLP", "Charity", "Other"],
            _viewModel.BusinessTypeOptions.Select(o => o.Label));

        _viewModel.SelectedBusinessTypeOption = _viewModel.BusinessTypeOptions.Single(o => o.Label == "Sole trader");

        Assert.Equal("Sole Proprietorship", _viewModel.BusinessType);
    }

    [Fact]
    public void BusinessTypes_ShowTheLocalLegalForms()
    {
        _viewModel.Open("Test Company", country: "Germany");

        Assert.Equal(["Sole proprietorship (Einzelunternehmen)", "Partnership (GbR, OHG, KG)", "Limited company (GmbH, UG)",
                "Corporation (AG)", "Non-profit (e.V., gGmbH)", "Other"],
            _viewModel.BusinessTypeOptions.Select(o => o.Label));

        _viewModel.Country = "Australia";

        Assert.Equal(["Sole trader", "Partnership", "Limited company (Pty Ltd)", "Trust", "Non-profit", "Other"],
            _viewModel.BusinessTypeOptions.Select(o => o.Label));
    }

    [Fact]
    public void ACorporationFromBefore_ShowsNoLegalForm()
    {
        _viewModel.Open("Test Company", businessType: "Corporation", country: "Germany", corporationFromBefore: true);

        Assert.Equal("Corporation", _viewModel.SelectedBusinessTypeOption?.Label);
        Assert.Contains("Limited company (GmbH, UG)", _viewModel.BusinessTypeOptions.Select(o => o.Label));
    }

    [Fact]
    public void NoBusinessType_SaysOneIsNeeded()
    {
        _viewModel.Open("Test Company", country: "Canada");
        Assert.True(_viewModel.IsBusinessTypeMissing);
        Assert.False(_viewModel.CanSave);

        _viewModel.BusinessType = "Corporation";

        Assert.False(_viewModel.IsBusinessTypeMissing);
    }

    [Fact]
    public void FinancialYear_FollowsTheCountryUntilChosen()
    {
        _viewModel.Open("Test Company", country: "Canada");
        Assert.Equal(Core.Models.YearStart.January, _viewModel.SelectedFinancialYearOption?.Value);
        Assert.Null(_viewModel.FinancialYearStartToSave);

        _viewModel.Country = "Australia";
        Assert.Equal(new Core.Models.YearStart(7, 1), _viewModel.SelectedFinancialYearOption?.Value);
        Assert.Null(_viewModel.FinancialYearStartToSave);

        _viewModel.SelectedFinancialYearOption = _viewModel.FinancialYearOptions.Single(o => o.Value == new Core.Models.YearStart(10, 1));
        _viewModel.Country = "New Zealand";

        Assert.Equal(new Core.Models.YearStart(10, 1), _viewModel.FinancialYearStartToSave);
        Assert.True(_viewModel.HasChanges);
    }

    [Fact]
    public void FinancialYear_UkSoleTraderStartsOn6April()
    {
        _viewModel.Open("Test Company", businessType: "Limited Company", country: "United Kingdom");
        Assert.Equal(Core.Models.YearStart.January, _viewModel.SelectedFinancialYearOption?.Value);

        _viewModel.SelectedBusinessTypeOption = _viewModel.BusinessTypeOptions.Single(o => o.Value == "Sole Proprietorship");

        Assert.Equal(new Core.Models.YearStart(4, 6), _viewModel.SelectedFinancialYearOption?.Value);
        Assert.Equal("6 April", _viewModel.SelectedFinancialYearOption?.Label);
    }

    [Fact]
    public void FinancialYear_AStoredStartIsShownAndKept()
    {
        _viewModel.Open("Test Company", country: "Canada", financialYearStart: new Core.Models.YearStart(2, 1));

        Assert.Equal(new Core.Models.YearStart(2, 1), _viewModel.SelectedFinancialYearOption?.Value);
        Assert.Equal(new Core.Models.YearStart(2, 1), _viewModel.FinancialYearStartToSave);
        Assert.False(_viewModel.HasChanges);
    }

    [Fact]
    public void BusinessTypes_SavedTypeOutsideTheListIsKept()
    {
        _viewModel.Open("Test Company", businessType: "Corporation", country: "United States");

        Assert.Equal("Corporation", _viewModel.SelectedBusinessTypeOption?.Value);
        Assert.Equal("Corporation", _viewModel.BusinessType);

        _viewModel.Country = "United Kingdom";

        Assert.Equal("Corporation", _viewModel.SelectedBusinessTypeOption?.Value);
        Assert.Equal("Corporation", _viewModel.BusinessType);
    }

    [Fact]
    public void BusinessTypes_SoleProprietorshipStaysSelectedAcrossCountries()
    {
        _viewModel.Open("Test Company", businessType: "Sole Proprietorship", country: "Canada");

        _viewModel.Country = "United Kingdom";

        Assert.Equal("Sole trader", _viewModel.SelectedBusinessTypeOption?.Label);
        Assert.Equal("Sole Proprietorship", _viewModel.BusinessType);
    }

    [Fact]
    public void Industries_IsPopulated()
    {
        Assert.NotEmpty(EditCompanyModalViewModel.Industries);
    }

    [Fact]
    public void Industries_ContainsExpectedIndustries()
    {
        Assert.Contains("Retail", EditCompanyModalViewModel.Industries);
        Assert.Contains("Technology", EditCompanyModalViewModel.Industries);
        Assert.Contains("Healthcare", EditCompanyModalViewModel.Industries);
        Assert.Contains("Manufacturing", EditCompanyModalViewModel.Industries);
    }

    #endregion

    #region Open Tests

    [Fact]
    public void Open_WithCompanyInfo_SetsIsOpenToTrue()
    {
        _viewModel.Open("Test Company");

        Assert.True(_viewModel.IsOpen);
    }

    [Fact]
    public void Open_WithCompanyInfo_SetsCompanyName()
    {
        _viewModel.Open("My Business", "LLC", "Technology");

        Assert.Equal("My Business", _viewModel.CompanyName);
        Assert.Equal("LLC", _viewModel.BusinessType);
        Assert.Equal("Technology", _viewModel.Industry);
    }

    [Fact]
    public void Open_WithAllParameters_SetsAllFields()
    {
        _viewModel.Open(
            companyName: "Test Co",
            businessType: "Corporation",
            industry: "Retail",
            logo: null,
            phone: null,
            country: "Canada",
            city: "Toronto",
            address: "100 King St",
            email: "info@test.co"
        );

        Assert.Equal("Test Co", _viewModel.CompanyName);
        Assert.Equal("Corporation", _viewModel.BusinessType);
        Assert.Equal("Retail", _viewModel.Industry);
        Assert.Equal("Canada", _viewModel.Country);
        Assert.Equal("Toronto", _viewModel.City);
        Assert.Equal("100 King St", _viewModel.Address);
        Assert.Equal("info@test.co", _viewModel.Email);
    }

    #endregion

    #region CanSave Tests

    [Fact]
    public void CanSave_WhenCompanyNameAndCountrySet_ReturnsTrue()
    {
        _viewModel.Open("Test Company", businessType: "Corporation", country: "US", provinceState: "TX");

        Assert.True(_viewModel.CanSave);
    }

    [Fact]
    public void CanSave_WhenCompanyNameEmpty_ReturnsFalse()
    {
        _viewModel.Open("", country: "US");

        Assert.False(_viewModel.CanSave);
    }

    [Fact]
    public void CanSave_WhenCountryNull_ReturnsFalse()
    {
        _viewModel.Open("Test Company", country: null);

        Assert.False(_viewModel.CanSave);
    }

    [Fact]
    public void CanSave_NeedsABusinessType()
    {
        _viewModel.Open("Test Company", country: "US", provinceState: "TX");

        Assert.False(_viewModel.CanSave);
    }

    // A Canadian company's province decides how much of the tax on its purchases it claims back.
    [Fact]
    public void CanSave_CanadaNeedsAProvince()
    {
        _viewModel.Open("Test Company", businessType: "Sole Proprietorship", country: "Canada");

        Assert.True(_viewModel.IsProvinceRequired);
        Assert.False(_viewModel.CanSave);

        _viewModel.ProvinceState = "BC";
        Assert.True(_viewModel.CanSave);
    }

    // A US company's state decides which sales tax codes it gets and when its returns are due.
    [Fact]
    public void CanSave_UnitedStatesNeedsAState()
    {
        _viewModel.Open("Test Company", businessType: "Sole Proprietorship", country: "United States");

        Assert.True(_viewModel.IsProvinceRequired);
        Assert.False(_viewModel.CanSave);

        _viewModel.ProvinceState = "TX";
        Assert.True(_viewModel.CanSave);
    }

    #endregion

    #region Opening balance

    private static readonly Core.Models.OpeningBalance Opening =
        new() { Amount = 5000m, Currency = "CAD", Date = new DateTime(2026, 3, 1) };

    [Fact]
    public void HasChanges_WhenOpenedWithAnOpeningBalance_ReturnsFalse()
    {
        _viewModel.Open("Test Company", businessType: "Sole Proprietorship", openingBalance: Opening);

        Assert.Equal("5000.00", _viewModel.OpeningBalanceText);
        Assert.Contains("start of Mar 1, 2026", _viewModel.OpeningBalanceLabel);
        Assert.False(_viewModel.HasChanges);
    }

    [Fact]
    public void HasChanges_WhenTheOpeningBalanceChanges_ReturnsTrue()
    {
        _viewModel.Open("Test Company", businessType: "Sole Proprietorship", openingBalance: Opening);
        _viewModel.OpeningBalanceText = "5100";

        Assert.True(_viewModel.HasChanges);
    }

    [Fact]
    public void ASavedOpeningBalance_ShowsAsOneLine_UntilChangeIsChosen()
    {
        _viewModel.Open("Test Company", businessType: "Sole Proprietorship", openingBalance: Opening);

        Assert.False(_viewModel.IsEditingOpeningBalance);
        Assert.Contains("5,000.00", _viewModel.OpeningBalanceSummary);
        Assert.Equal("Change", _viewModel.OpeningBalanceActionText);

        _viewModel.EditOpeningBalanceCommand.Execute(null);

        Assert.True(_viewModel.IsEditingOpeningBalance);
    }

    [Fact]
    public void WithoutAnOpeningBalance_TheLineSaysNotSet()
    {
        _viewModel.Open("Test Company", businessType: "Sole Proprietorship");

        Assert.Equal("Not set", _viewModel.OpeningBalanceSummary);
        Assert.Equal("Set", _viewModel.OpeningBalanceActionText);
        Assert.Equal("Bank balance today", _viewModel.OpeningBalanceLabel);
    }

    [Fact]
    public async Task Save_KeepsAnUntouchedOpeningBalanceInItsOwnCurrency()
    {
        CompanyEditedEventArgs? saved = null;
        _viewModel.CompanySaved += (_, e) => saved = e;
        _viewModel.Open("Test Company", businessType: "Sole Proprietorship", country: "Canada", provinceState: "ON", currencyCode: "USD", openingBalance: Opening);
        _viewModel.CompanyName = "Renamed Company";

        await _viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Same(Opening, saved?.OpeningBalance);
    }

    [Fact]
    public async Task Save_WithANewAmount_CorrectsTheBalanceOnItsOwnDay()
    {
        CompanyEditedEventArgs? saved = null;
        _viewModel.CompanySaved += (_, e) => saved = e;
        _viewModel.Open("Test Company", businessType: "Sole Proprietorship", country: "Canada", provinceState: "ON", currencyCode: "USD", openingBalance: Opening);
        _viewModel.OpeningBalanceText = "6000";

        await _viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(Opening with { Amount = 6000m }, saved?.OpeningBalance);
    }

    [Fact]
    public async Task Save_WithTheBoxCleared_RemovesTheBalance()
    {
        CompanyEditedEventArgs? saved = null;
        _viewModel.CompanySaved += (_, e) => saved = e;
        _viewModel.Open("Test Company", businessType: "Sole Proprietorship", country: "Canada", provinceState: "ON", currencyCode: "CAD", openingBalance: Opening);

        _viewModel.OpeningBalanceText = "";
        Assert.True(_viewModel.HasChanges);

        await _viewModel.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(saved);
        Assert.Null(saved!.OpeningBalance);
    }

    #endregion

    #region Sales Tax Registrations

    private static TaxRegistration Cra() => new()
    {
        Id = "cra", Country = "CA", AgencyId = "ca-cra", Frequency = SalesTaxFrequency.Quarterly, IsHome = true
    };

    private static EditCompanyModalViewModel OpenedInOntario(TaxRegistration[] registrations, string[]? filed = null)
    {
        var modal = new EditCompanyModalViewModel(SalesTaxTestRules.Service("CA"));
        modal.Open("Maple Works", businessType: "Sole Proprietorship", country: "Canada", provinceState: "ON", currencyCode: "CAD",
            registrations: registrations, filedRegistrationIds: filed ?? []);
        return modal;
    }

    [Fact]
    public void Open_ListsTheRegistrations_WithNoSuggestions()
    {
        var modal = OpenedInOntario([Cra()]);

        var row = Assert.Single(modal.Registrations);
        Assert.Equal("Canada Revenue Agency", row.AgencyName);
        Assert.Empty(modal.SuggestedRegistrations);
        Assert.False(modal.HasChanges);
    }

    [Fact]
    public async Task SwitchingOntarioToBritishColumbia_SuggestsAddingBc()
    {
        var modal = OpenedInOntario([Cra()]);
        CompanyEditedEventArgs? saved = null;
        modal.CompanySaved += (_, e) => saved = e;

        modal.ProvinceState = "BC";

        var suggestion = Assert.Single(modal.SuggestedRegistrations);
        Assert.Equal("ca-bc", suggestion.Registration.AgencyId);
        Assert.True(suggestion.IsIncluded);

        await modal.SaveCommand.ExecuteAsync(null);

        Assert.Equal(["ca-cra", "ca-bc"], saved!.SalesTaxRegistrations.Select(r => r.AgencyId));
    }

    [Fact]
    public void ARegistrationWithFilings_CannotBeRemoved()
    {
        var modal = OpenedInOntario([Cra()], filed: ["cra"]);

        modal.RemoveRegistrationCommand.Execute(modal.Registrations.Single());

        Assert.Single(modal.Registrations);
        Assert.Equal("This registration has filed returns. Keep it so they stay on the Sales Tax page.", modal.RegistrationError);
        Assert.False(modal.HasChanges);
    }

    [Fact]
    public async Task ARegistrationWithoutFilings_IsRemoved()
    {
        var modal = OpenedInOntario([Cra()]);
        CompanyEditedEventArgs? saved = null;
        modal.CompanySaved += (_, e) => saved = e;

        modal.RemoveRegistrationCommand.Execute(modal.Registrations.Single());
        Assert.Empty(modal.Registrations);
        Assert.True(modal.HasChanges);

        await modal.SaveCommand.ExecuteAsync(null);
        Assert.Empty(saved!.SalesTaxRegistrations);
    }

    [Fact]
    public void AddingARegistration_ListsItOnceTheModalSaves()
    {
        var modal = OpenedInOntario([Cra()]);

        modal.AddRegistrationCommand.Execute(null);
        Assert.True(modal.RegistrationModal.IsOpen);
        modal.RegistrationModal.SelectedCountry = modal.RegistrationModal.CountryOptions.Single(c => c.Id == "ZZ");
        modal.RegistrationModal.SaveCommand.Execute(null);

        Assert.Equal(["ca-cra", "zz-tax"], modal.Registrations.Select(r => r.Registration.AgencyId));
        Assert.False(modal.Registrations[1].Registration.IsHome);
        Assert.True(modal.HasChanges);
    }

    [Fact]
    public void EditingAFiledRegistration_LocksItsCountryAndAgency()
    {
        var modal = OpenedInOntario([Cra()], filed: ["cra"]);

        modal.EditRegistrationCommand.Execute(modal.Registrations.Single());
        Assert.False(modal.RegistrationModal.CanChangeCountryAndAgency);
        modal.RegistrationModal.SelectedAgency = modal.RegistrationModal.AgencyOptions.Single(a => a.Id == "ca-rq");
        modal.RegistrationModal.SaveCommand.Execute(null);

        var row = Assert.Single(modal.Registrations);
        Assert.Equal("cra", row.Registration.Id);
        Assert.Equal("ca-cra", row.Registration.AgencyId);
        Assert.False(modal.HasChanges);
    }

    [Fact]
    public void AddingAnAgencyAlreadyHeld_IsRefused()
    {
        var modal = OpenedInOntario([Cra()]);

        modal.AddRegistrationCommand.Execute(null);
        Assert.Null(modal.RegistrationModal.SelectedAgency);
        modal.RegistrationModal.SelectedAgency = modal.RegistrationModal.AgencyOptions.Single(a => a.Id == "ca-cra");
        modal.RegistrationModal.SaveCommand.Execute(null);

        Assert.Equal("You're already registered with this agency.", modal.RegistrationModal.Error);
        Assert.Single(modal.Registrations);
    }

    [Fact]
    public async Task AddingASuggestedAgencyByHand_SavesItOnce()
    {
        var modal = OpenedInOntario([Cra()]);
        CompanyEditedEventArgs? saved = null;
        modal.CompanySaved += (_, e) => saved = e;
        modal.ProvinceState = "BC";

        modal.AddRegistrationCommand.Execute(null);
        modal.RegistrationModal.SelectedAgency = modal.RegistrationModal.AgencyOptions.Single(a => a.Id == "ca-bc");
        modal.RegistrationModal.SaveCommand.Execute(null);

        Assert.Empty(modal.SuggestedRegistrations);
        await modal.SaveCommand.ExecuteAsync(null);
        Assert.Equal(["ca-cra", "ca-bc"], saved!.SalesTaxRegistrations.Select(r => r.AgencyId));
    }

    [Fact]
    public async Task MovingToAnotherCountry_MakesItsRegistrationsTheHomeOnes()
    {
        var modal = new EditCompanyModalViewModel(SalesTaxTestRules.Service("CA", "US"));
        var texas = new TaxRegistration { Id = "tx", Country = "US", AgencyId = "us-tx", Frequency = SalesTaxFrequency.Monthly };
        modal.Open("Maple Works", businessType: "Sole Proprietorship", country: "Canada", provinceState: "ON", currencyCode: "CAD",
            registrations: [Cra(), texas], filedRegistrationIds: []);
        CompanyEditedEventArgs? saved = null;
        modal.CompanySaved += (_, e) => saved = e;

        modal.Country = "United States";
        modal.ProvinceState = "TX";
        await modal.SaveCommand.ExecuteAsync(null);

        Assert.False(saved!.SalesTaxRegistrations.Single(r => r.AgencyId == "ca-cra").IsHome);
        Assert.True(saved.SalesTaxRegistrations.Single(r => r.AgencyId == "us-tx").IsHome);
    }

    #endregion

    [Fact]
    public void DocumentNumbers_ShowForAnIndianCompany()
    {
        _viewModel.Open("Test Company", country: "Canada");
        Assert.False(_viewModel.ShowsDocumentNumbers);

        _viewModel.Country = "India";

        Assert.True(_viewModel.ShowsDocumentNumbers);
    }
}
