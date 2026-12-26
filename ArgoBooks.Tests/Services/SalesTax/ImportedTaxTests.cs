using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

/// <summary>An import gives each record its code through one shared catalog and chooser.</summary>
public class ImportedTaxTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("US");

    /// <summary>Imports the rows one at a time as the importers do, for a Texas company whose customers' last-used code is looked up on every row.</summary>
    private static long SalesReadInUsImport(int rows)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Settings.Company.ProvinceState = "Texas";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "US", AgencyId = "us-tx", IsHome = true });
        data.TaxCodes.Add(new TaxCode
        {
            Id = "custom:us-tx-8.25", Name = "TX 8.25%", Treatment = TaxTreatment.Standard, Country = "US", Region = "TX",
            Parts = [new TaxCodePart { Id = TaxCodePart.NewId(), AgencyId = "us-tx", Name = "Sales tax", Percent = 8.25m }]
        });
        for (int c = 1; c <= 50; c++)
        {
            data.Customers.Add(new Customer { Id = $"CUS-{c:000}", Name = $"Buyer {c}", Address = new Address { Country = "United States", State = "Texas" } });
        }

        var taxCodes = new ImportTaxContext(data, Rules);
        for (int r = 0; r < rows; r++)
        {
            var sale = new Revenue
            {
                Id = $"SAL-{r + 1:00000}", Date = new DateTime(2027, 1, 1).AddDays(r % 300), CustomerId = $"CUS-{r % 50 + 1:000}",
                Quantity = 1, UnitPrice = 100m, Amount = 100m, Subtotal = 100m, TaxAmount = 8.25m, Total = 108.25m,
                LineItems = [new LineItem { Description = "Widget", Quantity = 1, UnitPrice = 100m }]
            };
            ImportedTax.Apply(taxCodes, sale);
            data.Revenues.Add(sale);
        }

        Assert.All(data.Revenues, s => Assert.Equal("custom:us-tx-8.25", s.TaxCodeId));
        return taxCodes.Chooser.SalesRead;
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("Acme Ltd", false)]
    public void AnImportedSaleWithNoTaxFigure_ReadsItsPricesTheWayANewInvoiceForTheCustomerWould(string? company, bool inside)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Zedland";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "ZZ", AgencyId = "zz-tax", IsHome = true });
        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Ana", CompanyName = company, Address = new Address { Country = "Zedland" } });
        var sale = new Revenue
        {
            Id = "SAL-1", Date = new DateTime(2027, 1, 5), CustomerId = "CUS-1", Quantity = 1, UnitPrice = 120m, Amount = 120m, Subtotal = 120m,
            LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = 120m }]
        };

        ImportedTax.Apply(data, sale, SalesTaxTestRules.With(SalesTaxTestRules.Fixture("ZZ")), "ZZ:standard", taxGiven: false);

        Assert.Equal(inside, sale.PricesIncludeTax);
    }

    [Fact]
    public void AUsImportFiveTimesLonger_ReadsAboutFiveTimesAsManySales()
    {
        long thousand = SalesReadInUsImport(1_000);
        long fiveThousand = SalesReadInUsImport(5_000);

        // Rescanning every saved sale on each row would read about 25 times as many.
        Assert.True(fiveThousand < thousand * 6, $"1,000 rows read {thousand} sales, 5,000 rows read {fiveThousand}.");
        Assert.True(fiveThousand < 5_000 * 4, $"5,000 rows read {fiveThousand} sales.");
    }
}
