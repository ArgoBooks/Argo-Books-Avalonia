using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Gulf;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Gulf;

/// <summary>While the Saudi and UAE switches are off, companies in those countries see nothing new anywhere.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class GulfReleaseTests : IDisposable
{
    private readonly GulfScope _scope = new(on: false);

    public void Dispose() => _scope.Dispose();

    private static CompanyData Dubai()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Marsa Byte IT Services L.L.C";
        data.Settings.Company.Country = "United Arab Emirates";
        data.Settings.Company.City = "Dubai";
        data.Settings.Localization.Currency = "AED";
        return data;
    }

    private static CompanyData WithSallaStore(CompanyData data)
    {
        data.Settings.Integrations.Salla = new SallaIntegrationSettings
        {
            Connected = true, StoreId = "1948207315", StoreName = "Nasaem Al Diriyah", ConnectionToken = "slc_test", ImportFrom = new DateTime(2027, 1, 1)
        };
        return data;
    }

    [Fact]
    public void SwitchedOff_FromNameFindsNeitherCountry()
    {
        Assert.False(SaudiRelease.Ready);
        Assert.False(UaeRelease.Ready);
        Assert.Null(EInvoiceCountries.FromName("SA"));
        Assert.Null(EInvoiceCountries.FromName("Saudi Arabia"));
        Assert.Null(EInvoiceCountries.FromName("AE"));
        Assert.Null(EInvoiceCountries.FromName("United Arab Emirates"));
    }

    [Fact]
    public void SwitchedOff_NothingOfSaudiArabiaOrTheUaeAppears()
    {
        var riyadh = WithSallaStore(GulfTestKit.Riyadh());
        var dubai = Dubai();

        Assert.False(SaudiRelease.IsOn(riyadh));
        Assert.False(UaeRelease.IsOn(dubai));
        Assert.Null(EInvoiceCountries.For(riyadh));
        Assert.Null(EInvoiceCountries.For(dubai));
        Assert.Null(EInvoiceCountries.Of(riyadh));
        Assert.Null(EInvoiceCountries.Of(dubai));
        Assert.False(SallaSync.IsConnected(riyadh));
    }

    [Theory]
    [InlineData("SA")]
    [InlineData("AE")]
    public void SwitchedOff_TheCustomerProductAndTaxCodeWindowsShowNothingNew(string country)
    {
        var data = country == "SA" ? GulfTestKit.Riyadh() : Dubai();
        data.Customers.Add(new Customer
        {
            Id = "CUS-G-01", Name = "Al Murooj Hospitality Co.", CompanyName = "Al Murooj Hospitality Co.", TaxNumber = country == "SA" ? "300418273600003" : "100217394800003",
            EInvoicing = new CustomerEInvoiceDetails { BuildingNumber = "2417", District = "Al Olaya" }
        });
        data.Categories.Add(new Category { Id = "CAT-G-01", Name = "Perfume", Type = CategoryType.Revenue });
        data.Products.Add(new Product { Id = "PRD-G-01", Name = "Oud Al Diriyah 100 ml", Type = CategoryType.Revenue, CategoryId = "CAT-G-01", UnitPrice = 300m, UnitCode = "H87" });
        var before = App.CompanyManager;
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        try
        {
            var customers = new CustomerModalsViewModel();
            customers.OpenAddModal();
            Assert.False(customers.EInvoicingFields.IsShown);
            customers.OpenEditModal(new CustomerDisplayItem { Id = "CUS-G-01", Name = "Al Murooj Hospitality Co." });
            Assert.False(customers.EInvoicingFields.IsShown);
            Assert.False(customers.EInvoicingFields.ShowSaudiBusiness);
            Assert.False(customers.EInvoicingFields.ShowSaudiConsumer);
            Assert.False(customers.EInvoicingFields.ShowUaeBusiness);
            Assert.False(customers.EInvoicingFields.ShowUaeConsumer);

            var picker = new TaxCodePickerViewModel(() => SalesTaxRulesService.Shared, () => new DateTime(2027, 1, 26));
            picker.OpenAddForm();
            Assert.False(picker.EInvoice.IsShown);

            var products = new ProductModalsViewModel();
            products.OpenEditModal(new ProductDisplayItem { Id = "PRD-G-01" });
            Assert.False(products.IsEInvoicing);
            Assert.False(products.ShowUnitCode);
            products.SaveEditedProduct();
            Assert.Equal("H87", data.Products.Single().UnitCode);
        }
        finally
        {
            App.UndoRedoManager.Clear();
            App.SetCompanyManagerForTesting(before);
        }
    }

    [Fact]
    public void SwitchedOn_TheSameCompaniesGetThem()
    {
        EInvoicingRelease.Set(EInvoiceCountry.SaudiArabia, true);
        EInvoicingRelease.Set(EInvoiceCountry.UnitedArabEmirates, true);
        var riyadh = WithSallaStore(GulfTestKit.Riyadh());

        Assert.Equal(EInvoiceCountry.SaudiArabia, EInvoiceCountries.FromName("SA"));
        Assert.Equal(EInvoiceCountry.UnitedArabEmirates, EInvoiceCountries.FromName("AE"));
        Assert.Equal(EInvoiceCountry.SaudiArabia, EInvoiceCountries.For(riyadh));
        Assert.Equal(EInvoiceCountry.UnitedArabEmirates, EInvoiceCountries.For(Dubai()));
        Assert.True(SallaSync.IsConnected(riyadh));
    }
}
