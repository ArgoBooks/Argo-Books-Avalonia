using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Colombia;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Colombia.ColombiaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Colombia;

/// <summary>While Colombia's release switches are off, a Colombian company sees none of its invoicing or payroll.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class ColombiaReleaseTests : IDisposable
{
    private readonly ColombiaScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void InvoicingSwitchedOff_NothingOfDianAppears()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Colombia, false);
        var data = Company();
        var invoice = Fehl1287(data);

        Assert.False(ColombiaRelease.Ready);
        Assert.False(ColombiaRelease.IsOn(data));
        Assert.Null(EInvoiceCountries.For(data));
        Assert.Null(EInvoiceIssuer.Begin(data, invoice));
        Assert.False(EInvoiceIssuer.SupportDocumentApplies(data, new Expense { Id = "EXP-CO-004", SupplierId = Rubiel, Date = new DateTime(2027, 1, 26) }));
    }

    [Fact]
    public void InvoicingSwitchedOff_TheWindowsShowNoEInvoicingFields_AndASavedUnitCodeStays()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Colombia, false);
        var data = Company();
        data.Categories.Add(new Category { Id = "CAT-CO-01", Name = "Panadería", Type = CategoryType.Revenue });
        data.Products.Add(new Product { Id = "PRD-CO-01", Name = "Pandebono", Type = CategoryType.Revenue, CategoryId = "CAT-CO-01", UnitPrice = 1_800m, UnitCode = "94" });
        var before = App.CompanyManager;
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        try
        {
            Assert.Null(EInvoiceCountries.Of(data));
            Assert.Null(EInvoiceCountries.FromName("CO"));
            Assert.Null(EInvoiceCountries.FromName("Colombia"));

            var customers = new CustomerModalsViewModel();
            customers.OpenAddModal();
            Assert.False(customers.EInvoicingFields.IsShown);
            customers.OpenEditModal(new CustomerDisplayItem { Id = Hotel, Name = "Hotel Los Almendros S.A.S." });
            Assert.False(customers.EInvoicingFields.IsShown);

            var picker = new TaxCodePickerViewModel(() => SalesTaxRulesService.Shared, () => new DateTime(2027, 1, 29));
            picker.OpenAddForm();
            Assert.False(picker.EInvoice.IsShown);

            var products = new ProductModalsViewModel();
            products.OpenEditModal(new ProductDisplayItem { Id = "PRD-CO-01" });
            Assert.False(products.IsEInvoicing);
            Assert.False(products.ShowUnitCode);
            products.SaveEditedProduct();
            Assert.Equal("94", data.Products.Single().UnitCode);
        }
        finally
        {
            App.UndoRedoManager.Clear();
            App.SetCompanyManagerForTesting(before);
        }
    }

    [Fact]
    public void PayrollSwitchedOff_AColombianCompanyKeepsTheDefaultPayroll()
    {
        CoPayrollRelease.Ready = false;

        Assert.Equal(PayrollRegion.Canada, PayrollRegions.For("Colombia"));
        Assert.False(PayrollAccess.CoversCountry("Colombia"));
    }

    [Fact]
    public void SwitchedOn_TheSameCompanyGetsThem()
    {
        var data = Company();
        var before = App.CompanyManager;
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        try
        {
            Assert.True(ColombiaRelease.IsOn(data));
            Assert.Equal(EInvoiceCountry.Colombia, EInvoiceCountries.For(data));
            Assert.Equal(EInvoiceCountry.Colombia, EInvoiceCountries.FromName("CO"));
            Assert.Equal(PayrollRegion.Colombia, PayrollRegions.For(data));

            var customers = new CustomerModalsViewModel();
            customers.OpenEditModal(new CustomerDisplayItem { Id = Hotel, Name = "Hotel Los Almendros S.A.S." });
            Assert.True(customers.EInvoicingFields.IsShown);
        }
        finally
        {
            App.UndoRedoManager.Clear();
            App.SetCompanyManagerForTesting(before);
        }
    }
}
