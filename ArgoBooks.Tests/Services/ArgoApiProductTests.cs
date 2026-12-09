using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Integrations;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// A product pushed through the Argo Books API keeps its price, SKU and description, as one
/// typed into the product form would.
/// </summary>
public class ArgoApiProductTests
{
    private static CompanyData Import(string? currency, string companyCurrency = "CAD")
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = companyCurrency;
        var product = new ArgoProduct(
            Id: "prd_1", Name: "Hand cream", Sku: "HC-50", Description: "50 ml tube",
            UnitAmount: 1250, Currency: currency, TaxRate: null, Category: null,
            Import: new ArgoImportState("pending", null, null, null));

        new ArgoApiImporter().Import(data,
            new ArgoApiSyncPreview([], [], [], [product], [], [], [], new Dictionary<string, ArgoExternalRef>()),
            new ArgoApiImportCreation());
        return data;
    }

    [Fact]
    public void ProductInTheCompanysCurrency_KeepsItsPriceSkuAndDescription()
    {
        var product = Assert.Single(Import("CAD").Products);

        Assert.Equal((12.50m, "HC-50", "50 ml tube"), (product.UnitPrice, product.Sku, product.Description));
    }

    [Fact]
    public void ProductWithNoCurrency_IsPricedInTheCompanysCurrency()
    {
        Assert.Equal(12.50m, Assert.Single(Import(null).Products).UnitPrice);
    }

    [Fact]
    public void ProductPricedInAnotherCurrency_IsLeftWithoutAPrice()
    {
        Assert.Equal(0m, Assert.Single(Import("EUR").Products).UnitPrice);
    }
}
