using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Exporting the Loans and Loan Entries sheets, and leaving both alone on import.</summary>
public class LoanSpreadsheetTests : IDisposable
{
    private readonly List<string> _files = [];

    public void Dispose()
    {
        foreach (var file in _files)
        {
            try { File.Delete(file); }
            catch { /* A temp file left behind is not worth failing a test run over. */ }
        }
        GC.SuppressFinalize(this);
    }

    private string TempPath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-loans-{Guid.NewGuid():N}.xlsx");
        _files.Add(path);
        return path;
    }

    private static CompanyData DataWithLoan()
    {
        var data = new CompanyData();
        data.Loans.Add(new Loan { Id = "LN-00001", Name = "Van loan", Lender = "First Bank", AnnualRatePercent = 6.5m, Currency = "CAD", Notes = "Five years" });
        data.LoanEntries.Add(new LoanEntry { Id = "LE-00001", LoanId = "LN-00001", Date = new DateTime(2026, 1, 5), Kind = LoanEntryKind.Opening, Amount = 10000m, Description = "Balance carried in" });
        data.LoanEntries.Add(new LoanEntry { Id = "LE-00002", LoanId = "LN-00001", Date = new DateTime(2026, 3, 5), Kind = LoanEntryKind.Payment, Amount = 500m, Interest = 50m, Description = "March payment", Notes = "Auto" });
        data.LoanEntries.Add(new LoanEntry { Id = "LE-00003", LoanId = "LN-00001", Date = new DateTime(2026, 6, 5), Kind = LoanEntryKind.Borrowed, Amount = 2000m, Description = "Top up" });
        return data;
    }

    [Fact]
    public async Task Export_HasTheLoansSheetWithItsColumns()
    {
        var path = TempPath();

        await new SpreadsheetExportService().ExportToExcelAsync(path, DataWithLoan(), ["Loans"], new DateTime(2026, 4, 1), new DateTime(2026, 4, 30));

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet("Loans");
        var headers = Enumerable.Range(1, 7).Select(c => sheet.Cell(1, c).GetString()).ToArray();
        Assert.Equal(["ID", "Name", "Lender", "Rate", "Currency", "Owed", "Notes"], headers);
        Assert.Equal("LN-00001", sheet.Cell(2, 1).GetString());
        Assert.Equal("First Bank", sheet.Cell(2, 3).GetString());
        Assert.Equal(6.5m, (decimal)sheet.Cell(2, 4).GetDouble());
        Assert.Equal("CAD", sheet.Cell(2, 5).GetString());
        Assert.Equal(10000m - 450m, (decimal)sheet.Cell(2, 6).GetDouble());
    }

    [Fact]
    public async Task Export_HasTheLoanEntriesSheetWithItsColumns()
    {
        var path = TempPath();

        await new SpreadsheetExportService().ExportToExcelAsync(path, DataWithLoan(), ["Loan Entries"], null, null);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet("Loan Entries");
        var headers = Enumerable.Range(1, 9).Select(c => sheet.Cell(1, c).GetString()).ToArray();
        Assert.Equal(["ID", "Loan ID", "Date", "Type", "Amount", "Interest", "Principal", "Description", "Notes"], headers);
        Assert.Equal("Opening balance", sheet.Cell(2, 4).GetString());
        Assert.Equal("Payment", sheet.Cell(3, 4).GetString());
        Assert.Equal("Borrowed", sheet.Cell(4, 4).GetString());
        Assert.Equal(50m, (decimal)sheet.Cell(3, 6).GetDouble());
        Assert.Equal(450m, (decimal)sheet.Cell(3, 7).GetDouble());
    }

    [Fact]
    public async Task Export_LoanEntriesFollowTheDateRange()
    {
        var path = TempPath();

        await new SpreadsheetExportService().ExportToExcelAsync(path, DataWithLoan(), ["Loans", "Loan Entries"], new DateTime(2026, 3, 1), new DateTime(2026, 3, 31));

        using var workbook = new XLWorkbook(path);
        var entries = workbook.Worksheet("Loan Entries");
        Assert.Equal("LE-00002", entries.Cell(2, 1).GetString());
        Assert.True(entries.Cell(3, 1).IsEmpty());
        Assert.Equal("LN-00001", workbook.Worksheet("Loans").Cell(2, 1).GetString());
    }

    [Fact]
    public async Task Import_SkipsBothLoanSheets()
    {
        var path = TempPath();
        await new SpreadsheetExportService().ExportToExcelAsync(path, DataWithLoan(), ["Loans", "Loan Entries"], null, null);
        var target = new CompanyData();

        await new SpreadsheetImportService().ImportFromExcelAsync(path, target);

        Assert.Empty(target.Loans);
        Assert.Empty(target.LoanEntries);
        Assert.Empty(target.Expenses);
    }
}
