using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Spain;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Spain.SpainTestKit;

namespace ArgoBooks.Tests.EInvoicing.Spain;

/// <summary>While Spain's release switch is off, a Spanish company sees none of its features.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class SpainReleaseTests : IDisposable
{
    private readonly SpainScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void SwitchedOff_NothingOfSpainAppears()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Spain, false);
        var data = Company();
        var invoice = Coffee(data);

        Assert.False(SpainRelease.Ready);
        Assert.False(SpainRelease.IsOn(data));
        Assert.Null(EInvoiceCountries.For(data));
        Assert.Null(EInvoiceIssuer.Begin(data, invoice));
        Assert.Null(data.Verifactu);
        Assert.False(SpainReturnsPageViewModel.AppliesTo(data));
        Assert.Empty(Norma43Reader.OfferedExtensions);
        Assert.False(Norma43Reader.IsNorma43File("extracto-diciembre.n43"));
    }

    [Fact]
    public void SwitchedOff_TheWindowsShowNoEInvoicingFields_AndASavedUnitCodeStays()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Spain, false);
        var data = Company();
        data.Categories.Add(new Category { Id = "CAT-ES-01", Name = "Café", Type = CategoryType.Revenue });
        data.Products.Add(new Product { Id = "PRD-ES-01", Name = "Café Embajadores", Type = CategoryType.Revenue, CategoryId = "CAT-ES-01", UnitPrice = 20m, UnitCode = "KGM" });
        var before = App.CompanyManager;
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        try
        {
            Assert.Null(EInvoiceCountries.Of(data));
            Assert.Null(EInvoiceCountries.FromName("ES"));
            Assert.Null(EInvoiceCountries.FromName("Spain"));

            var customers = new CustomerModalsViewModel();
            customers.OpenAddModal();
            Assert.False(customers.EInvoicingFields.IsShown);
            customers.OpenEditModal(new CustomerDisplayItem { Id = Botanico, Name = "Café Botánico S.L." });
            Assert.False(customers.EInvoicingFields.IsShown);

            var picker = new TaxCodePickerViewModel(() => SalesTaxRulesService.Shared, () => IssueDay);
            picker.OpenAddForm();
            Assert.False(picker.EInvoice.IsShown);

            var products = new ProductModalsViewModel();
            products.OpenEditModal(new ProductDisplayItem { Id = "PRD-ES-01" });
            Assert.False(products.IsEInvoicing);
            Assert.False(products.ShowUnitCode);
            products.SaveEditedProduct();
            Assert.Equal("KGM", data.Products.Single().UnitCode);
        }
        finally
        {
            App.UndoRedoManager.Clear();
            App.SetCompanyManagerForTesting(before);
        }
    }

    [Fact]
    public void SwitchedOn_TheSameCompanyGetsThem()
    {
        var data = Company();

        Assert.True(SpainRelease.IsOn(data));
        Assert.Equal(EInvoiceCountry.Spain, EInvoiceCountries.For(data));
        Assert.True(SpainReturnsPageViewModel.AppliesTo(data));
        Assert.Contains(".n43", Norma43Reader.OfferedExtensions);
    }
}
