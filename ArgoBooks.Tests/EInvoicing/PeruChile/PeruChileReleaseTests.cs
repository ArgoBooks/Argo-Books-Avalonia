using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.PeruChile.PeruChileKit;

namespace ArgoBooks.Tests.EInvoicing.PeruChile;

/// <summary>While a release switch is off, a Peruvian or Chilean company sees no e-invoicing at all.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class PeruChileReleaseTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public void Dispose() => _scope.Dispose();

    public static TheoryData<string> Countries => new() { "Peru", "Chile" };

    private static CompanyData Company(string country) => country == "Peru" ? Peru() : Chile();

    [Fact]
    public void TheSwitches_AreSetOnlyFromInsideTheApp()
    {
        Assert.False(typeof(PeruRelease).GetProperty(nameof(PeruRelease.Ready))!.SetMethod!.IsPublic);
        Assert.False(typeof(ChileRelease).GetProperty(nameof(ChileRelease.Ready))!.SetMethod!.IsPublic);
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public void SwitchedOff_NothingIsIssuedOrNumbered(string country)
    {
        EInvoicingRelease.Set(country == "Peru" ? EInvoiceCountry.Peru : EInvoiceCountry.Chile, false);
        var data = Company(country);
        var invoice = country == "Peru" ? Accepted482(data) : Main1248(data);

        Assert.Null(EInvoiceCountries.Of(data));
        Assert.Null(EInvoiceCountries.FromName(country == "Peru" ? "PE" : "CL"));
        Assert.Null(EInvoiceCountries.FromName(country));
        Assert.Null(EInvoiceIssuer.Begin(data, invoice));
        Assert.Null(PeruChileNumbers.ForInvoice(data, invoice, Today));
        if (country == "Peru")
            Assert.Equal("PE:standard", TaxCodeChooser.ForSaleLine(data, SalesTaxRulesService.Shared, Today, AndinaId, null).CodeId);
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public void SwitchedOff_TheCustomerProductAndTaxCodeWindowsShowNoEInvoicingFields(string country)
    {
        EInvoicingRelease.Set(country == "Peru" ? EInvoiceCountry.Peru : EInvoiceCountry.Chile, false);
        var data = Company(country);
        data.Categories.Add(new Category { Id = "CAT-01", Name = "Ventas", Type = CategoryType.Revenue });
        data.Products.Add(new Product { Id = "PRD-01", Name = "Menú ejecutivo", Type = CategoryType.Revenue, CategoryId = "CAT-01", UnitPrice = 57.50m, UnitCode = "NIU" });
        var before = App.CompanyManager;
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        try
        {
            var customers = new CustomerModalsViewModel();
            customers.OpenAddModal();
            Assert.False(customers.EInvoicingFields.IsShown);
            customers.OpenEditModal(new CustomerDisplayItem { Id = data.Customers[0].Id, Name = data.Customers[0].Name });
            Assert.False(customers.EInvoicingFields.IsShown);

            var picker = new TaxCodePickerViewModel(() => SalesTaxRulesService.Shared, () => Today);
            picker.OpenAddForm();
            Assert.False(picker.EInvoice.IsShown);

            var products = new ProductModalsViewModel();
            products.OpenEditModal(new ProductDisplayItem { Id = "PRD-01" });
            Assert.False(products.IsEInvoicing);
            Assert.False(products.ShowUnitCode);
            products.SaveEditedProduct();
            Assert.Equal("NIU", data.Products.Single().UnitCode);
        }
        finally
        {
            App.UndoRedoManager.Clear();
            App.SetCompanyManagerForTesting(before);
        }
    }

    [Theory]
    [MemberData(nameof(Countries))]
    public void SwitchedOn_TheSameCompanyGetsItsCountry(string country)
    {
        var expected = country == "Peru" ? EInvoiceCountry.Peru : EInvoiceCountry.Chile;
        EInvoicingRelease.Set(expected, true);
        var data = Company(country);

        Assert.Equal(expected, EInvoiceCountries.For(data));
        Assert.Equal(expected, EInvoiceCountries.FromName(country == "Peru" ? "PE" : "CL"));
        Assert.True(country == "Peru" ? PeruRelease.Ready : ChileRelease.Ready);
    }
}
