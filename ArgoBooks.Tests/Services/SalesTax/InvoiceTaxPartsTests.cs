using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class InvoiceTaxPartsTests
{
    private static readonly DateTime Date = new(2027, 1, 15);

    private static Func<string?, ResolvedTaxCode?> OntarioCodes()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "ON";
        var catalog = new TaxCodeCatalog(data, SalesTaxTestRules.Service("CA"));
        return id => catalog.Resolve(id, Date);
    }

    private static LineItem Line(decimal price, string? codeId) =>
        new() { Description = codeId ?? "untaxed", Quantity = 1, UnitPrice = price, TaxCodeId = codeId };

    [Fact]
    public void MixedLinesWithDiscount()
    {
        List<LineItem> lines = [Line(100.00m, "CA:hst-on"), Line(50.00m, "CA:zero")];
        decimal subtotal = InvoiceMath.Subtotal(lines);
        decimal discount = InvoiceMath.Discount(subtotal, 10, isPercent: true);
        Assert.Equal(15.00m, discount);

        List<RecordedTaxPart> parts = InvoiceMath.TaxParts(lines, discount, 0m, 0m, OntarioCodes(), pricesIncludeTax: false);

        Assert.Equal(11.70m, parts.Single(p => p.PartId == "ca-hst-on").Amount);
        Assert.Equal(0.00m, parts.Where(p => p.PartId != "ca-hst-on").Sum(p => p.Amount));
        decimal total = InvoiceMath.Total(InvoiceMath.TaxableBase(subtotal, discount, 0m, 0m), TaxPartMath.Tax(parts), 0m);
        Assert.Equal(146.70m, total);
    }

    [Fact]
    public void ShippingFollowsLines()
    {
        List<LineItem> lines = [Line(100.00m, "CA:hst-on"), Line(100.00m, "CA:zero")];

        List<RecordedTaxPart> parts = InvoiceMath.TaxParts(lines, 0m, 0m, 20.00m, OntarioCodes(), pricesIncludeTax: false);

        RecordedTaxPart hst = parts.Single(p => p.PartId == "ca-hst-on");
        Assert.Equal(110.00m, hst.Taxable);
        Assert.Equal(14.30m, hst.Amount);
    }

    [Fact]
    public void LineWithNoCode_AddsNoTax()
    {
        List<LineItem> lines = [Line(100.00m, "CA:hst-on"), Line(100.00m, null)];

        List<RecordedTaxPart> parts = InvoiceMath.TaxParts(lines, 0m, 0m, 0m, OntarioCodes(), pricesIncludeTax: false);

        Assert.Equal(13.00m, TaxPartMath.Tax(parts));
    }

    [Fact]
    public void PricesIncludeTax_WorksTheTaxOutFromInside()
    {
        List<LineItem> lines = [Line(113.00m, "CA:hst-on")];

        List<RecordedTaxPart> parts = InvoiceMath.TaxParts(lines, 0m, 0m, 0m, OntarioCodes(), pricesIncludeTax: true);

        Assert.Equal(13.00m, Assert.Single(parts).Amount);
    }
}
