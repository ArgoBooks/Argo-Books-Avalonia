using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.AccountantExports;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Brazil.BrazilTestKit;

namespace ArgoBooks.Tests.EInvoicing.Brazil;

/// <summary>While Brazil's release switch is off, a Brazilian company sees none of its features.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class BrazilReleaseTests : IDisposable
{
    private readonly BrazilScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void SwitchedOff_NothingOfBrazilAppears()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Brazil, false);
        var data = Company();
        var invoice = Invoice(data, "198", Padaria, IssueDay, 4_800m);
        invoice.Status = InvoiceStatus.Draft;

        Assert.False(BrazilRelease.Ready);
        Assert.False(BrazilRelease.IsOn(data));
        Assert.Null(EInvoiceCountries.For(data));
        Assert.Null(EInvoiceIssuer.Begin(data, invoice));
        Assert.False(SimplesNacionalPageViewModel.AppliesTo(data));
        Assert.False(AccountantExportAvailability.OffersDominio("Brazil"));
        Assert.Null(DanfseHtml.EmailFiles(data, invoice));
        var html = new InvoiceHtmlRenderer().RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "R$");
        Assert.DoesNotContain("DANFSe", html);
    }

    [Fact]
    public void SwitchedOff_TheWindowsShowNoEInvoicingFields_AndASavedUnitCodeStays()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Brazil, false);
        var data = Company();
        data.Categories.Add(new Category { Id = "CAT-BR-01", Name = "Serviços", Type = CategoryType.Revenue });
        data.Products.Add(new Product { Id = "PRD-BR-01", Name = "Gestão de redes sociais", Type = CategoryType.Revenue, CategoryId = "CAT-BR-01", UnitPrice = 4_800m, UnitCode = "C62" });
        var before = App.CompanyManager;
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        try
        {
            Assert.Null(EInvoiceCountries.Of(data));
            Assert.Null(EInvoiceCountries.FromName("BR"));
            Assert.Null(EInvoiceCountries.FromName("Brazil"));

            var customers = new CustomerModalsViewModel();
            customers.OpenAddModal();
            Assert.False(customers.EInvoicingFields.IsShown);
            Assert.False(customers.EInvoicingFields.ShowBrazil);
            Assert.Empty(customers.EInvoicingFields.BrazilCityChoices);
            customers.OpenEditModal(new CustomerDisplayItem { Id = Padaria, Name = "Padaria Vila Madalena Ltda." });
            Assert.False(customers.EInvoicingFields.IsShown);

            var picker = new TaxCodePickerViewModel(() => SalesTaxRulesService.Shared, () => IssueDay);
            picker.OpenAddForm();
            Assert.False(picker.EInvoice.IsShown);

            var products = new ProductModalsViewModel();
            products.OpenEditModal(new ProductDisplayItem { Id = "PRD-BR-01" });
            Assert.False(products.IsEInvoicing);
            Assert.False(products.ShowUnitCode);
            products.SaveEditedProduct();
            Assert.Equal("C62", data.Products.Single().UnitCode);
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

        Assert.True(BrazilRelease.IsOn(data));
        Assert.Equal(EInvoiceCountry.Brazil, EInvoiceCountries.For(data));
        Assert.Equal(EInvoiceCountry.Brazil, EInvoiceCountries.FromName("BR"));
        Assert.True(SimplesNacionalPageViewModel.AppliesTo(data));
        Assert.True(AccountantExportAvailability.OffersDominio("Brazil"));

        var fields = new CustomerEInvoicingFieldsViewModel();
        fields.Load(null, null, EInvoiceCountries.Of(data));
        Assert.True(fields.ShowBrazil);
        Assert.Equal(BrazilCities.All.Count + 1, fields.BrazilCityChoices.Count);
    }
}
