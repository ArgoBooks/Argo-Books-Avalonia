using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services.Accountant;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>The régimen fiscal a Mexican company starts under follows its business type until the owner picks one.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public class CatalogRegimenTests
{
    private const string PersonRfc = "GOMA800101AB1";
    private const string CompanyRfc = "TGO010101AB1";

    private static CompanyData Mexican(string? businessType, string country = "Mexico")
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.BusinessType = businessType;
        return data;
    }

    [Theory]
    [InlineData(CompanyInfo.SoleProprietorship, "612")]
    [InlineData(CompanyInfo.Partnership, "601")]
    [InlineData(CompanyInfo.LimitedCompany, "601")]
    [InlineData(CompanyInfo.Corporation, "601")]
    [InlineData(CompanyInfo.NonProfit, "603")]
    [InlineData(CompanyInfo.Charity, "603")]
    [InlineData(CompanyInfo.OtherBusinessType, null)]
    [InlineData(null, null)]
    public void EachTypeStartsUnderItsUsualRegimen(string? businessType, string? regimen) =>
        Assert.Equal(regimen, MexicoRegimen.DefaultFor(businessType));

    [Fact]
    public void TheDefaultsAreCurrentRegimenesForTheRightKindOfTaxpayer()
    {
        var on = new DateOnly(2027, 1, 1);
        Assert.Contains(SatCatalogs.RegimenesFor(PersonRfc, on), r => r.Code == MexicoRegimen.Person);
        Assert.Contains(SatCatalogs.RegimenesFor(CompanyRfc, on), r => r.Code == MexicoRegimen.Company);
        Assert.Contains(SatCatalogs.RegimenesFor(CompanyRfc, on), r => r.Code == MexicoRegimen.NonProfit);
    }

    [Fact]
    public void AMexicanCompanyGetsTheRegimenForItsType()
    {
        var data = Mexican(CompanyInfo.SoleProprietorship);

        MexicoRegimen.Follow(data);

        Assert.Equal("612", data.Settings.EInvoicing?.Mexico?.RegimenFiscal);
        Assert.False(data.Settings.EInvoicing!.Mexico!.RegimenChosen);
    }

    [Fact]
    public void ACompanyElsewhereIsLeftAlone()
    {
        var data = Mexican(CompanyInfo.SoleProprietorship, "Canada");

        MexicoRegimen.Follow(data);

        Assert.Null(data.Settings.EInvoicing);
    }

    [Fact]
    public void ATypeThatSaysNothingKeepsTheRegimen()
    {
        var data = Mexican(CompanyInfo.OtherBusinessType);
        data.Settings.EInvoicing = new EInvoicingSettings { Mexico = new MexicoEInvoiceSettings { RegimenFiscal = "621" } };

        MexicoRegimen.Follow(data);

        Assert.Equal("621", data.Settings.EInvoicing.Mexico.RegimenFiscal);
    }

    [Fact]
    public void TheRegimenMovesWithTheTypeUntilTheOwnerPicksOne()
    {
        var data = Mexican(CompanyInfo.SoleProprietorship);
        MexicoRegimen.Follow(data);

        data.Settings.Company.BusinessType = CompanyInfo.Corporation;
        MexicoRegimen.Follow(data);
        Assert.Equal("601", data.Settings.EInvoicing!.Mexico!.RegimenFiscal);

        data.Settings.EInvoicing.Mexico.RegimenFiscal = "626";
        data.Settings.EInvoicing.Mexico.RegimenChosen = true;
        data.Settings.Company.BusinessType = CompanyInfo.SoleProprietorship;
        MexicoRegimen.Follow(data);
        Assert.Equal("626", data.Settings.EInvoicing.Mexico.RegimenFiscal);
    }

    [Fact]
    public void PickingARegimenInSettingsKeepsItWhenTheTypeChanges()
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(EInvoiceCountry.Mexico, true);
        var data = Mexican(CompanyInfo.SoleProprietorship);
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "home", Country = "Mexico", IsHome = true, Number = PersonRfc });
        MexicoRegimen.Follow(data);
        var vm = new EInvoicingSettingsViewModel { OpenUpgrade = _ => { } };
        vm.Load(data, true, true);
        Assert.Equal("612", vm.SelectedMexicoRegimen?.Value);

        vm.SelectedMexicoRegimen = vm.MexicoRegimenChoices.Single(c => c.Value == "626");
        Assert.True(vm.Save());

        Assert.True(data.Settings.EInvoicing!.Mexico!.RegimenChosen);
        data.Settings.Company.BusinessType = CompanyInfo.Corporation;
        MexicoRegimen.Follow(data);
        Assert.Equal("626", data.Settings.EInvoicing.Mexico.RegimenFiscal);
    }

    [Fact]
    public async Task ANewCompanyStartsUnderItsRegimenAndAFileWithoutOneGetsItOnOpen()
    {
        var root = Path.Combine(Path.GetTempPath(), $"mx-regimen-{Guid.NewGuid():N}");
        var path = Path.Combine(root, "Taller.argo");
        Directory.CreateDirectory(root);
        var footerService = new FooterService();
        using var manager = new CompanyManager(
            new FileService(new CompressionService(), footerService, new EncryptionService()),
            new GlobalSettingsService(new AccountantBooksKit.TempPlatform(Path.Combine(root, "appdata"))),
            footerService);
        try
        {
            var info = new CompanyInfo { Name = "Taller Gómez", Country = "Mexico", BusinessType = CompanyInfo.SoleProprietorship };
            await manager.CreateCompanyAsync(path, "Taller Gómez", companyInfo: info);
            Assert.Equal("612", manager.CompanyData!.Settings.EInvoicing?.Mexico?.RegimenFiscal);

            manager.CompanyData.Settings.EInvoicing = null;
            await manager.SaveCompanyAsync();
            await manager.CloseCompanyAsync();

            Assert.True(await manager.OpenCompanyAsync(path));
            Assert.Equal("612", manager.CompanyData!.Settings.EInvoicing?.Mexico?.RegimenFiscal);
        }
        finally
        {
            await manager.CloseCompanyAsync();
            try { Directory.Delete(root, recursive: true); } catch { /* best effort */ }
        }
    }
}
