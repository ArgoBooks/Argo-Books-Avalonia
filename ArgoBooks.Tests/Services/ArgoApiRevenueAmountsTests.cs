using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// A revenue pushed through the Argo Books API is stored the way the entry form stores one:
/// Subtotal before the discount (Total = Subtotal − Discount + Tax) and TaxRate as a percentage.
/// </summary>
public class ArgoApiRevenueAmountsTests
{
    [Fact]
    public void DiscountedTaxedSale_StoresSubtotalBeforeTheDiscount_AndAPercentageRate()
    {
        var data = new CompanyData();
        var sale = new ArgoRevenue(
            Id: "rev_1", Description: "Order #7",
            Amount: 10800, Currency: "USD", TaxAmount: 800, DiscountAmount: 1000, FeeAmount: 0,
            OccurredOn: "2026-08-14", Customer: null, Category: null, PaymentMethod: null,
            Reference: null, Notes: null, LineItems: null,
            Import: new ArgoImportState("pending", null, null, null));

        new ArgoApiImporter().Import(data, new ArgoApiSyncPreview([], [], [], [], [], [sale], [], new Dictionary<string, ArgoExternalRef>()), new ArgoApiImportCreation());

        var revenue = Assert.Single(data.Revenues);
        Assert.Equal(110m, revenue.Subtotal);             // 108 charged + 10 discount − 8 tax
        Assert.Equal(110m, revenue.LineItems[0].Subtotal);
        Assert.Equal(8m, revenue.TaxRate);                // 8 on a taxable 100
        Assert.Equal(108m, revenue.Total);
    }

    [Fact]
    public void ASaleWithTax_GetsTheChoosersCode_WithPartsSummingToTheTaxPushed()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "Quebec";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "CA", AgencyId = "ca-rq", IsHome = true });
        var sale = new ArgoRevenue(
            Id: "rev_1", Description: "Order #8",
            Amount: 11498, Currency: "CAD", TaxAmount: 1498, DiscountAmount: 0, FeeAmount: 0,
            OccurredOn: "2027-03-15", Customer: null, Category: null, PaymentMethod: null,
            Reference: null, Notes: null, LineItems: null,
            Import: new ArgoImportState("pending", null, null, null));

        new ArgoApiImporter(SalesTaxTestRules.Service("CA")).Import(data,
            new ArgoApiSyncPreview([], [], [], [], [], [sale], [], new Dictionary<string, ArgoExternalRef>()), new ArgoApiImportCreation());

        var revenue = Assert.Single(data.Revenues);
        Assert.Equal("CA:gst-qst", revenue.TaxCodeId);
        Assert.Equal(14.98m, revenue.TaxParts.Sum(p => p.Amount));
        Assert.Equal(2, revenue.TaxParts.Count);
        Assert.Equal(14.98m, revenue.TaxAmount);
        Assert.Equal(114.98m, revenue.Total);
    }
}
