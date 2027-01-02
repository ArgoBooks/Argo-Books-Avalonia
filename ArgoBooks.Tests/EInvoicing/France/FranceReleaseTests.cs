using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.France.FrenchKit;

namespace ArgoBooks.Tests.EInvoicing.France;

/// <summary>While France's release switch is off, a French company sees no e-invoicing of any kind.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class FranceReleaseTests : IDisposable
{
    private static readonly DateTime IssueDay = new(2027, 10, 4);

    private readonly EInvoicingScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void SwitchedOff_NothingOfFranceAppears()
    {
        EInvoicingRelease.Set(EInvoiceCountry.France, false);
        var data = Company();

        Assert.Null(EInvoiceCountries.Of(data));
        Assert.Null(EInvoiceCountries.For(data));
        Assert.Null(EInvoiceCountries.FromName("FR"));
        Assert.Null(EInvoiceCountries.FromName("France"));
        Assert.Null(EInvoiceIssuer.CountryFor(data, IssueDay));
        Assert.Null(EInvoiceIssuer.Begin(data, data.Invoices.Single()));
    }

    [Fact]
    public void SwitchedOff_TheWindowsShowNoEInvoicingFields_AndASavedUnitCodeStays()
    {
        EInvoicingRelease.Set(EInvoiceCountry.France, false);
        var data = Company();
        data.Categories.Add(new Category { Id = "CAT-FR-01", Name = "Plomberie", Type = CategoryType.Revenue });
        data.Products.Add(new Product { Id = "PRD-FR-01", Name = "Heure de main-d'œuvre", Type = CategoryType.Revenue, CategoryId = "CAT-FR-01", UnitPrice = 65m, UnitCode = "HUR" });
        var before = App.CompanyManager;
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        try
        {
            var customers = new CustomerModalsViewModel();
            customers.OpenAddModal();
            Assert.False(customers.EInvoicingFields.IsShown);
            customers.OpenEditModal(new CustomerDisplayItem { Id = HotelsId, Name = "Hôtels Presqu'île SAS" });
            Assert.False(customers.EInvoicingFields.IsShown);

            var picker = new TaxCodePickerViewModel(() => SalesTaxRulesService.Shared, () => IssueDay);
            picker.OpenAddForm();
            Assert.False(picker.EInvoice.IsShown);

            var products = new ProductModalsViewModel();
            products.OpenEditModal(new ProductDisplayItem { Id = "PRD-FR-01" });
            Assert.False(products.IsEInvoicing);
            Assert.False(products.ShowUnitCode);
            products.SaveEditedProduct();
            Assert.Equal("HUR", data.Products.Single().UnitCode);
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
        EInvoicingRelease.Set(EInvoiceCountry.France, true);
        var data = Company();

        Assert.Equal(EInvoiceCountry.France, EInvoiceCountries.FromName("FR"));
        Assert.Equal(EInvoiceCountry.France, EInvoiceCountries.For(data));
        Assert.Equal(EInvoiceCountry.France, EInvoiceIssuer.CountryFor(data, IssueDay));
    }
}
