using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>An import leaves out rows dated in a filed sales tax period, and counts them first.</summary>
public class SpreadsheetImportFiledPeriodTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"filed_{Guid.NewGuid():N}.xlsx");

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
        GC.SuppressFinalize(this);
    }

    private static CompanyData BooksWithJanuaryFiled()
    {
        var data = new CompanyData();
        data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Monthly,
            PeriodStart = new DateTime(2026, 1, 1), PeriodEnd = new DateTime(2026, 1, 31), DueDate = new DateTime(2026, 2, 28),
            Currency = "USD"
        });
        return data;
    }

    private async Task<ImportOptions> ImportAsync(CompanyData data, string sheet, bool skipFiled, string[] headers, params object[][] rows)
    {
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet(sheet);
            for (int c = 0; c < headers.Length; c++)
                ws.Cell(1, c + 1).Value = headers[c];
            for (int r = 0; r < rows.Length; r++)
                for (int c = 0; c < rows[r].Length; c++)
                    ws.Cell(r + 2, c + 1).Value = XLCellValue.FromObject(rows[r][c]);
            wb.SaveAs(_path);
        }

        var options = new ImportOptions { SkipExistingRecords = false, SkipFiledPeriods = skipFiled };
        await new SpreadsheetImportService().ImportFromExcelAsync(_path, data, options);
        return options;
    }

    [Fact]
    public async Task Import_SkipFiledPeriods_LeavesLockedRowsOut_AndCountsThem()
    {
        var data = BooksWithJanuaryFiled();

        var options = await ImportAsync(data, "Expenses", true, ["ID", "Date", "Description", "Total"],
            ["PUR-001", new DateTime(2026, 1, 15), "Filed month", 50],
            ["PUR-002", new DateTime(2026, 2, 15), "Open month", 60]);

        var kept = Assert.Single(data.Expenses);
        Assert.Equal("PUR-002", kept.Id);
        Assert.Equal(1, options.LockedSkippedCount);
    }

    [Fact]
    public async Task Import_DoesNotUpdateALockedRecord()
    {
        var data = BooksWithJanuaryFiled();
        data.Revenues.Add(new Revenue { Id = "REV-001", Date = new DateTime(2026, 1, 10), ReferenceNumber = "R1", Total = 100m });

        var options = await ImportAsync(data, "Revenue", true, ["ID", "Reference"], ["REV-001", "R2"]);

        Assert.Equal("R1", Assert.Single(data.Revenues).ReferenceNumber);
        Assert.Equal(1, options.LockedSkippedCount);
    }

    [Fact]
    public void CountFiledPeriodRows_CountsOnlyLockedDates()
    {
        var data = BooksWithJanuaryFiled();
        data.Expenses.Add(new Expense { Id = "PUR-009", Date = new DateTime(2026, 1, 3), Total = 5m });
        var before = data.Expenses.Count;

        var headers = new List<string> { "ID", "Date", "Description", "Total" };
        var rows = new List<List<object?>>
        {
            new() { "PUR-001", new DateTime(2026, 1, 15), "Filed", 50 },
            new() { "PUR-002", new DateTime(2026, 2, 15), "Open", 60 },
            new() { "PUR-009", new DateTime(2026, 3, 1), "Moves a filed record", 5 },
            new() { "PUR-003", new DateTime(2026, 3, 15), "Open too", 70 }
        };

        var count = new SpreadsheetImportService().CountFiledPeriodRows(data, SpreadsheetSheetType.Expenses, headers, rows);

        Assert.Equal(2, count);
        Assert.Equal(before, data.Expenses.Count);
    }

    private static LostDamaged Loss(string id, DateTime found, bool tookTaxBack) => new()
    {
        Id = id, InventoryItemId = "PUR-001", Quantity = 1, DateDiscovered = found,
        ReversedTax = tookTaxBack
            ? [new RecordedTaxPart { AgencyId = "zz-tax", PartId = "zz-vat", Name = "VAT", Percent = 20m, Taxable = 10m, Amount = 2m }]
            : null
    };

    // January's return counted the tax a loss took back, so a row may neither change such a loss nor move one into January.
    [Fact]
    public async Task Import_LeavesALossThatTookTaxBack_OutOfTheFiledPeriod()
    {
        var data = BooksWithJanuaryFiled();
        data.Expenses.Add(new Expense { Id = "PUR-001", Date = new DateTime(2025, 12, 20), Total = 120m, TaxAmount = 20m });
        data.LostDamaged.AddRange([
            Loss("LOST-001", new DateTime(2026, 1, 10), tookTaxBack: true),
            Loss("LOST-002", new DateTime(2026, 2, 12), tookTaxBack: true),
            Loss("LOST-003", new DateTime(2026, 2, 14), tookTaxBack: false)
        ]);
        string[] headers = ["ID", "Date Discovered", "Quantity"];
        object[][] rows =
        [
            ["LOST-001", new DateTime(2026, 2, 10), 1],
            ["LOST-002", new DateTime(2026, 1, 15), 1],
            ["LOST-003", new DateTime(2026, 1, 16), 1]
        ];

        var counted = new SpreadsheetImportService().CountFiledPeriodRows(data, SpreadsheetSheetType.LostDamaged, [.. headers],
            rows.Select(r => r.Cast<object?>().ToList()).ToList());
        var options = await ImportAsync(data, "Lost Damaged", true, headers, rows);

        Assert.Equal(2, counted);
        Assert.Equal(2, options.LockedSkippedCount);
        Assert.Equal(new DateTime(2026, 1, 10), data.LostDamaged.Single(l => l.Id == "LOST-001").DateDiscovered);
        Assert.Equal(new DateTime(2026, 2, 12), data.LostDamaged.Single(l => l.Id == "LOST-002").DateDiscovered);
        Assert.Equal(new DateTime(2026, 1, 16), data.LostDamaged.Single(l => l.Id == "LOST-003").DateDiscovered);
    }
}
