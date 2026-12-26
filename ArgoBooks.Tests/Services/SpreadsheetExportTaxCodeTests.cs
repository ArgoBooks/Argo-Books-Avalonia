using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The tax code and prices-include-tax columns on the sales and purchases sheets, and each filing's parts per agency.</summary>
public class SpreadsheetExportTaxCodeTests
{
    private static async Task<(List<string> Headers, List<List<string>> Rows)> ExportAsync(CompanyData data, string sheet)
    {
        string path = Path.Combine(Path.GetTempPath(), $"taxcode_{Guid.NewGuid():N}.csv");
        try
        {
            await new SpreadsheetExportService { SalesTaxRules = SalesTaxTestRules.Service("CA") }.ExportToCsvAsync(path, data, [sheet], null, null);
            List<List<string>> rows = CsvReader.ReadAllRows(path, out List<string> headers);
            return (headers, rows);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string Cell(List<string> headers, List<string> row, string header)
    {
        int index = headers.IndexOf(header);
        Assert.True(index >= 0, $"no '{header}' column, headers were: {string.Join(", ", headers)}");
        return index < row.Count ? row[index] : string.Empty;
    }

    [Theory]
    [InlineData("Sales")]
    [InlineData("Purchases")]
    public async Task ARecord_CarriesItsTaxCode_AndWhetherItsPricesIncludeTax(string sheet)
    {
        var data = new CompanyData();
        if (sheet == "Sales")
        {
            data.Revenues.Add(new Revenue { Id = "SAL-1", Date = new DateTime(2027, 1, 15), Total = 112m, TaxAmount = 12m, TaxCodeId = "CA:gst-pst-bc", PricesIncludeTax = true });
            data.Revenues.Add(new Revenue { Id = "SAL-2", Date = new DateTime(2027, 1, 16), Total = 50m });
        }
        else
        {
            data.Expenses.Add(new Expense { Id = "PUR-1", Date = new DateTime(2027, 1, 15), Total = 112m, TaxAmount = 12m, TaxCodeId = "CA:gst-pst-bc", PricesIncludeTax = true });
            data.Expenses.Add(new Expense { Id = "PUR-2", Date = new DateTime(2027, 1, 16), Total = 50m });
        }

        var (headers, rows) = await ExportAsync(data, sheet);

        Assert.Equal(headers.IndexOf("Tax Code") + 1, headers.IndexOf("Prices Include Tax"));
        Assert.Equal("CA:gst-pst-bc", Cell(headers, rows[0], "Tax Code"));
        Assert.Equal("True", Cell(headers, rows[0], "Prices Include Tax"));
        Assert.Equal("", Cell(headers, rows[1], "Tax Code"));
        Assert.Equal("False", Cell(headers, rows[1], "Prices Include Tax"));
    }

    [Fact]
    public async Task AFiling_ListsItsPartsPerAgency()
    {
        var data = new CompanyData();
        data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STF-1", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = new DateTime(2027, 1, 1), PeriodEnd = new DateTime(2027, 3, 31),
            PaidDate = new DateTime(2027, 4, 20), Currency = "CAD", Collected = 12m, ClaimedBack = 0.5m,
            Parts =
            [
                new FiledTaxPart { AgencyId = "ca-cra", PartId = "ca-gst", Name = "GST", Collected = 5m },
                new FiledTaxPart { AgencyId = "ca-bc", PartId = "ca-pst-bc", Name = "PST", Collected = 7m, ClaimedBack = 0.5m }
            ]
        });
        data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STF-2", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = new DateTime(2027, 4, 1), PeriodEnd = new DateTime(2027, 6, 30),
            PaidDate = new DateTime(2027, 7, 20), Currency = "CAD", Collected = 3m
        });

        var (headers, rows) = await ExportAsync(data, "Sales Tax Filings");

        Assert.Equal("Canada Revenue Agency: GST 5.00; British Columbia Ministry of Finance: PST 6.50", Cell(headers, rows[0], "Tax Parts"));
        Assert.Equal("", Cell(headers, rows[1], "Tax Parts"));
    }
}
