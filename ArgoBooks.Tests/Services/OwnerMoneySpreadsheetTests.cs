using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using System.Reflection;
using System.Text.Json;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Exporting and importing the Owner Money sheet.</summary>
public class OwnerMoneySpreadsheetTests : IDisposable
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
        var path = Path.Combine(Path.GetTempPath(), $"argo-ownermoney-{Guid.NewGuid():N}.xlsx");
        _files.Add(path);
        return path;
    }

    private static List<OwnerMoneyEntry> TwoEntries() =>
    [
        new()
        {
            Id = "OWN-00001", Date = new DateTime(2026, 3, 4), Direction = OwnerMoneyDirection.In,
            Amount = 5000m, Currency = "CAD", Description = "Start-up funds", Notes = "From savings"
        },
        new()
        {
            Id = "OWN-00002", Date = new DateTime(2026, 4, 9), Direction = OwnerMoneyDirection.Out,
            Amount = 1200.5m, Currency = "USD", Description = "Owner draw", Notes = "April"
        }
    ];

    private string WriteSheet(string[] headers, string[] row)
    {
        var path = TempPath();
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Owner Money");
        for (var c = 0; c < headers.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = headers[c];
            sheet.Cell(2, c + 1).Value = row[c];
        }
        workbook.SaveAs(path);
        return path;
    }

    [Fact]
    public async Task Export_HasOwnerMoneySheetWithItsColumns()
    {
        var data = new CompanyData();
        data.OwnerMoney.AddRange(TwoEntries());
        var path = TempPath();

        await new SpreadsheetExportService().ExportToExcelAsync(path, data, ["Owner Money"], null, null);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet("Owner Money");
        var headers = Enumerable.Range(1, 7).Select(c => sheet.Cell(1, c).GetString()).ToArray();
        Assert.Equal(["ID", "Date", "Type", "Description", "Amount", "Currency", "Notes"], headers);
        Assert.Equal("In", sheet.Cell(2, 3).GetString());
        Assert.Equal("Out", sheet.Cell(3, 3).GetString());
        Assert.Equal(1200.5m, (decimal)sheet.Cell(3, 5).GetDouble());
    }

    [Fact]
    public async Task Import_RoundTripsAnExportedSheet()
    {
        var source = new CompanyData();
        source.OwnerMoney.AddRange(TwoEntries());
        var path = TempPath();

        await new SpreadsheetExportService().ExportToExcelAsync(path, source, ["Owner Money"], null, null);
        var target = new CompanyData();
        await new SpreadsheetImportService().ImportFromExcelAsync(path, target);

        Assert.Equal(2, target.OwnerMoney.Count);
        foreach (var expected in TwoEntries())
        {
            var actual = target.OwnerMoney.Single(o => o.Id == expected.Id);
            Assert.Equal(expected.Date.Date, actual.Date.Date);
            Assert.Equal(expected.Direction, actual.Direction);
            Assert.Equal(expected.Amount, actual.Amount);
            Assert.Equal(expected.Currency, actual.Currency);
            Assert.Equal(expected.Description, actual.Description);
            Assert.Equal(expected.Notes, actual.Notes);
            Assert.False(actual.BankMatched);
        }
    }

    [Theory]
    [InlineData("in", OwnerMoneyDirection.In)]
    [InlineData("Contribution", OwnerMoneyDirection.In)]
    [InlineData("deposit", OwnerMoneyDirection.In)]
    [InlineData("OUT", OwnerMoneyDirection.Out)]
    [InlineData("draw", OwnerMoneyDirection.Out)]
    [InlineData("Withdrawal", OwnerMoneyDirection.Out)]
    public async Task Import_TypeWords_MapToDirection(string word, OwnerMoneyDirection expected)
    {
        var path = WriteSheet(["ID", "Date", "Type", "Amount"], ["OWN-00001", "2026-03-04", word, "100"]);
        var data = new CompanyData();

        await new SpreadsheetImportService().ImportFromExcelAsync(path, data);

        Assert.Equal(expected, Assert.Single(data.OwnerMoney).Direction);
    }

    [Theory]
    [InlineData("-250", OwnerMoneyDirection.Out)]
    [InlineData("250", OwnerMoneyDirection.In)]
    public async Task Import_WithNoTypeColumn_TheSignOfTheAmountDecidesTheDirection(string amount, OwnerMoneyDirection expected)
    {
        var path = WriteSheet(["ID", "Date", "Amount"], ["OWN-00001", "2026-03-04", amount]);
        var data = new CompanyData();
        data.Settings.Localization.Currency = "CAD";

        await new SpreadsheetImportService().ImportFromExcelAsync(path, data);

        var entry = Assert.Single(data.OwnerMoney);
        Assert.Equal(expected, entry.Direction);
        Assert.Equal(250m, entry.Amount);
        Assert.Equal("CAD", entry.Currency);
    }

    [Fact]
    public async Task Import_ARowWithNoAmount_IsSkipped()
    {
        var path = WriteSheet(["ID", "Date", "Type", "Amount"], ["OWN-00001", "2026-03-04", "In", "0"]);
        var data = new CompanyData();

        await new SpreadsheetImportService().ImportFromExcelAsync(path, data);

        Assert.Empty(data.OwnerMoney);
    }

    [Fact]
    public async Task Import_RaisesTheIdCounter()
    {
        var path = WriteSheet(["ID", "Date", "Type", "Amount"], ["OWN-00007", "2026-03-04", "In", "100"]);
        var data = new CompanyData();

        await new SpreadsheetImportService().ImportFromExcelAsync(path, data);

        Assert.Equal("OWN-00008", new IdGenerator(data).NextOwnerMoneyId());
    }

    [Theory]
    [InlineData("draw", OwnerMoneyDirection.Out)]
    [InlineData("Contribution", OwnerMoneyDirection.In)]
    public void AiPath_TypeWords_MapToDirection(string word, OwnerMoneyDirection expected)
    {
        var data = new CompanyData();
        var json = JsonDocument.Parse($$"""{"id":"OWN-00001","direction":"{{word}}","amount":100}""").RootElement;
        var method = typeof(SpreadsheetImportService).GetMethod("ImportSingleEntity", BindingFlags.Instance | BindingFlags.NonPublic)!;

        method.Invoke(new SpreadsheetImportService(), [data, SpreadsheetSheetType.OwnerMoney, json, null, null]);

        Assert.Equal(expected, Assert.Single(data.OwnerMoney).Direction);
    }
}
