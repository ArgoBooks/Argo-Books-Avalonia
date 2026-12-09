using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// A CSV export can be imported back, so a quantity of 0.125 kg or a 9.975% tax rate has to come
/// out as written, not rounded to two places.
/// </summary>
public class SpreadsheetExportDecimalsTests
{
    [Fact]
    public async Task Csv_KeepsEveryDecimalPlace()
    {
        var data = new CompanyData();
        data.Invoices.Add(new Invoice
        {
            Id = "INV-1",
            IssueDate = new DateTime(2026, 5, 1),
            LineItems = [new LineItem { Description = "Cheese", Quantity = 0.125m, UnitPrice = 0.0125m, TaxRate = 0.09975m, Discount = 3m }]
        });
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.csv");

        try
        {
            await new SpreadsheetExportService().ExportToCsvAsync(path, data, ["Invoice Line Items"], null, null);
            var row = Assert.Single(CsvReader.ReadAllRows(path, out var headers));

            Assert.Equal(
                ("0.125", "0.0125", "0.09975", "3.00"),
                (row[headers.IndexOf("Quantity")], row[headers.IndexOf("Unit Price")], row[headers.IndexOf("Tax Rate")], row[headers.IndexOf("Discount")]));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
