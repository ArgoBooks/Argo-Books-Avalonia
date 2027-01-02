using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class StripeDetailImporterTests
{
    private static StripeChargeDetail Charge(string id, long gross, long fee, long tax, long discount,
        string product = "Premium Plan", string? name = "Jane Doe", string? email = "jane@x.com")
        => new(id, 1700000000, gross, fee, "usd", name, email, product, tax, discount, 0);

    [Fact]
    public void Import_CreatesRevenue_WithProductCustomerTaxDiscount()
    {
        var data = new CompanyData();
        var result = new StripeDetailImporter().ImportCharges(data, [Charge("ch_1", 5000, 175, 400, 500)]);

        Assert.Equal(1, result.RevenuesCreated);
        var rev = Assert.Single(data.Revenues);
        Assert.Equal(50.00m, rev.Total);            // gross
        Assert.Equal(4.00m, rev.TaxAmount);         // tax
        Assert.Equal(5.00m, rev.Discount);          // discount
        Assert.Equal(51.00m, rev.Subtotal);         // before the discount: gross - tax + discount
        Assert.Equal(51.00m, rev.LineItems[0].Subtotal); // the discount isn't taken off the line too
        Assert.Equal(8.70m, Math.Round(rev.TaxRate, 2)); // a percentage: 4 / (51 - 5)
        Assert.Equal("ch_1", rev.ReferenceNumber);  // charge id for refund linkage
        Assert.NotEmpty(rev.CustomerId!);
        Assert.Single(rev.LineItems);
        Assert.NotEmpty(rev.LineItems[0].ProductId!);

        // Auto-created customer + product (+ Stripe category) + fee expense.
        Assert.Single(data.Customers);
        Assert.Equal("Jane Doe", data.Customers[0].Name);
        Assert.Single(data.Products);
        Assert.Equal("Premium Plan", data.Products[0].Name);
        Assert.Contains(data.Categories, c => c.Name == "Stripe");
        Assert.Single(data.Expenses);
        Assert.Equal(1.75m, data.Expenses[0].Total);
    }

    [Fact]
    public void Import_ReusesExistingCustomerAndProduct()
    {
        var data = new CompanyData();
        var importer = new StripeDetailImporter();
        importer.ImportCharges(data, [Charge("ch_1", 5000, 100, 0, 0)]);
        importer.ImportCharges(data, [Charge("ch_2", 3000, 100, 0, 0)]);

        Assert.Single(data.Customers);   // same Jane
        Assert.Single(data.Products);    // same Premium Plan
        Assert.Equal(2, data.Revenues.Count);
    }

    /// <summary>Stripe gives JPY, KRW and the like in whole units, so dividing by 100 files 1000 yen as 10.</summary>
    [Fact]
    public void Import_ZeroDecimalCurrency_IsNotDividedBy100()
    {
        var data = new CompanyData();
        new StripeDetailImporter().ImportCharges(data,
            [new StripeChargeDetail("ch_1", 1700000000, 1000, 40, "jpy", null, null, "Tea", 0, 0, 0)]);

        Assert.Equal(1000m, data.Revenues.Single().Total);
        Assert.Equal(40m, data.Expenses.Single().Total);
    }

    [Fact]
    public void Import_NoCustomer_LeavesCustomerEmpty()
    {
        var data = new CompanyData();
        new StripeDetailImporter().ImportCharges(data, [Charge("ch_1", 5000, 0, 0, 0, name: null, email: null)]);
        Assert.Empty(data.Customers);
        Assert.True(string.IsNullOrEmpty(data.Revenues[0].CustomerId));
    }

    [Fact]
    public void Import_ManyCharges_GetDistinctIds_PastOneTypedByHand()
    {
        var data = new CompanyData();
        data.Revenues.Add(new ArgoBooks.Core.Models.Transactions.Revenue { Id = "REV-2023-00002" });

        new StripeDetailImporter().ImportCharges(data,
            [Charge("ch_1", 1000, 30, 0, 0), Charge("ch_2", 1000, 30, 0, 0), Charge("ch_3", 1000, 30, 0, 0)]);

        Assert.Equal(["REV-2023-00001", "REV-2023-00003", "REV-2023-00004"],
            data.Revenues.Where(r => r.ReferenceNumber.StartsWith("ch_")).Select(r => r.Id).ToList());
        Assert.Equal(3, data.Expenses.Select(e => e.Id).Distinct().Count());
    }

    private static CompanyData Registered(string country, string? province, string cc, string agencyId)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = province;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = cc, AgencyId = agencyId, IsHome = true });
        return data;
    }

    [Fact]
    public void Import_AChargeWithTax_ForAnOntarioCompany_GetsHstOnKeepingStripesTax()
    {
        var data = Registered("Canada", "Ontario", "CA", "ca-cra");

        new StripeDetailImporter(SalesTaxTestRules.Service("CA")).ImportCharges(data, [Charge("ch_1", 11300, 0, 1300, 0)]);

        var rev = Assert.Single(data.Revenues);
        Assert.Equal("CA:hst-on", rev.TaxCodeId);
        Assert.Equal(13.00m, rev.TaxAmount);
        Assert.Equal([13.00m], rev.TaxParts.Select(p => p.Amount));
        Assert.Equal(100.00m, rev.TaxParts[0].Taxable);
        Assert.Equal(113.00m, rev.Total);
        Assert.Equal("ON", rev.SupplyPlace?.Region);
    }

    [Fact]
    public void Import_AChargeWithNoTax_InACountryWhosePricesIncludeTax_WorksTheTaxOutFromInside()
    {
        var data = Registered("Zedland", null, "ZZ", "zz-tax");
        var july = new DateTimeOffset(new DateTime(2027, 7, 15, 12, 0, 0, DateTimeKind.Local)).ToUnixTimeSeconds();

        new StripeDetailImporter(SalesTaxTestRules.Service()).ImportCharges(data,
            [new StripeChargeDetail("ch_1", july, 12100, 0, "eur", null, null, "Widget", 0, 0, 0)]);

        var rev = Assert.Single(data.Revenues);
        Assert.Equal("ZZ:standard", rev.TaxCodeId);
        Assert.True(rev.PricesIncludeTax);
        Assert.Equal(21.00m, rev.TaxAmount);
        Assert.Equal(121.00m, rev.Total);
        Assert.Equal(21.00m, TaxPartMath.Tax(rev.TaxParts));
    }

    [Fact]
    public void Import_TheFee_GetsTheHomeNoTaxCode()
    {
        var data = Registered("Canada", "Ontario", "CA", "ca-cra");

        new StripeDetailImporter(SalesTaxTestRules.Service("CA")).ImportCharges(data, [Charge("ch_1", 11300, 330, 1300, 0)]);

        var fee = Assert.Single(data.Expenses);
        Assert.Equal("CA:none", fee.TaxCodeId);
        Assert.Empty(fee.TaxParts);
        Assert.Equal(0m, fee.TaxAmount);
        Assert.Equal(3.30m, fee.Total);
    }

    [Fact]
    public void Import_AChargeWhoseTaxStripeWorkedOutAsZero_KeepsItsTaxAtZero_OnTheHomeNoTaxCode()
    {
        var data = Registered("Zedland", null, "ZZ", "zz-tax");
        var july = new DateTimeOffset(new DateTime(2027, 7, 15, 12, 0, 0, DateTimeKind.Local)).ToUnixTimeSeconds();

        new StripeDetailImporter(SalesTaxTestRules.Service()).ImportCharges(data,
            [new StripeChargeDetail("ch_1", july, 12100, 0, "eur", null, null, "Widget", 0, 0, 0, TaxReported: true)]);

        var rev = Assert.Single(data.Revenues);
        Assert.Equal("ZZ:none", rev.TaxCodeId);
        Assert.False(rev.PricesIncludeTax);
        Assert.Equal(0m, rev.TaxAmount);
        Assert.Empty(rev.TaxParts);
        Assert.Equal(121.00m, rev.Total);
    }

    [Theory]
    [InlineData("{\"id\":\"ch_1\",\"amount\":12100,\"currency\":\"eur\",\"invoice\":{\"tax\":0}}", true)]
    [InlineData("{\"id\":\"ch_1\",\"amount\":12100,\"currency\":\"eur\",\"invoice\":{\"tax\":null}}", false)]
    [InlineData("{\"id\":\"ch_1\",\"amount\":12100,\"currency\":\"eur\"}", false)]
    public void ParseCharge_TellsATaxOfZeroFromNoTax(string json, bool reported)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);

        var charge = StripeApiClient.ParseCharge(doc.RootElement);

        Assert.Equal(0, charge.TaxCents);
        Assert.Equal(reported, charge.TaxReported);
    }
}
