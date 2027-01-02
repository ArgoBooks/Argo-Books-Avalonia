using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.Pakistan;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Pakistan.PakistanTestKit;

namespace ArgoBooks.Tests.EInvoicing.Pakistan;

/// <summary>While Pakistan's release switch is off, a Pakistani company sees none of its features and keeps what it has saved.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class PakistanReleaseTests : IDisposable
{
    private readonly PakistanScope _scope = new(on: false);

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void SwitchedOff_NothingOfPakistanAppears()
    {
        var data = Company();
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));

        Assert.False(PakistanRelease.Ready);
        Assert.False(PakistanRelease.IsOn(data));
        Assert.Null(EInvoiceCountries.FromName("PK"));
        Assert.Null(EInvoiceCountries.FromName("Pakistan"));
        Assert.Null(EInvoiceCountries.For(data));
        Assert.False(FbrDigitalInvoicing.Is(data));
        Assert.Null(EInvoiceIssuer.Begin(data, invoice));
        Assert.Null(DocumentNumbering.ForEInvoicing(data));
        Assert.Null(SalesTaxForms.KindFor(data.Settings.Company.SalesTaxRegistrations[0]));
        Assert.DoesNotContain("DIGITAL INVOICING", new InvoiceHtmlRenderer().RenderInvoice(invoice, data.InvoiceTemplates[0], data, "Rs"));
    }

    [Fact]
    public void SwitchedOff_TheCustomerProductAndTaxCodeWindowsShowNothingNew_AndSavedDetailsStay()
    {
        var data = Company();
        var before = App.CompanyManager;
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        try
        {
            var customers = new CustomerModalsViewModel();
            customers.OpenAddModal();
            Assert.False(customers.EInvoicingFields.IsShown);
            Assert.False(customers.EInvoicingFields.ShowPakistan);
            customers.OpenEditModal(new CustomerDisplayItem { Id = Bilal, Name = "Bilal Tailors" });
            Assert.False(customers.EInvoicingFields.IsShown);
            Assert.False(customers.EInvoicingFields.ShowPakistan);

            var picker = new TaxCodePickerViewModel(() => SalesTaxRulesService.Shared, () => IssueDay);
            picker.OpenAddForm();
            Assert.False(picker.EInvoice.IsShown);

            var products = new ProductModalsViewModel();
            products.OpenEditModal(new ProductDisplayItem { Id = Drill });
            Assert.False(products.IsEInvoicing);
            Assert.False(products.IsPakistan);
            Assert.False(products.ShowUnitCode);
            products.SaveEditedProduct();
            Assert.Equal(new ProductPakistan { HsCode = "5209.3200", FbrUnit = "Meter" }, data.GetProduct(Drill)!.Pakistan);
            Assert.Equal(FbrBuyerType.Unregistered, data.GetCustomer(Bilal)!.Pakistan!.BuyerType);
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
        EInvoicingRelease.Set(EInvoiceCountry.Pakistan, true);
        var data = Company();

        Assert.True(PakistanRelease.IsOn(data));
        Assert.Equal(EInvoiceCountry.Pakistan, EInvoiceCountries.For(data));
        Assert.Equal(SalesTaxFormKind.PakistanStr7, SalesTaxForms.KindFor(data.Settings.Company.SalesTaxRegistrations[0]));
        var invoice = Draft(data, Seaview, IssueDay, Line(data, Drill, 100));
        Assert.Contains("DIGITAL INVOICING", new InvoiceHtmlRenderer().RenderInvoice(invoice, data.InvoiceTemplates[0], data, "Rs"));
    }
}
