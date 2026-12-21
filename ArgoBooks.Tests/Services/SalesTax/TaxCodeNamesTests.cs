using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class TaxCodeNamesTests
{
    [Fact]
    public void Resolve_UsesTheRateOnTheDate()
    {
        SalesTaxRules zz = SalesTaxTestRules.Fixture("ZZ");
        TaxCodeRule standard = zz.Codes.First(c => c.Id == "standard");

        Assert.Equal("VAT 20%", TaxCodeNames.Resolve(zz, standard, new DateTime(2027, 6, 30)));
        Assert.Equal("VAT 21%", TaxCodeNames.Resolve(zz, standard, new DateTime(2027, 7, 1)));
    }

    [Fact]
    public void Resolve_FillsPerPartRates()
    {
        var rules = new SalesTaxRules
        {
            Parts =
            [
                new TaxPartRule { Id = "a", Rates = [new DatedRate { From = new DateTime(2020, 1, 1), Percent = 5 }] },
                new TaxPartRule { Id = "b", Rates = [new DatedRate { From = new DateTime(2020, 1, 1), Percent = 9.975m }] },
            ],
        };
        var code = new TaxCodeRule { Name = "GST {rate:a} + QST {rate:b}", Parts = [new CodePartRule { PartId = "a" }, new CodePartRule { PartId = "b" }] };

        Assert.Equal("GST 5% + QST 9.975%", TaxCodeNames.Resolve(rules, code, new DateTime(2026, 1, 1)));
    }
}
