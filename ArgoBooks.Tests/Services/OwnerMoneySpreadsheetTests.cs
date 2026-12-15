using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.AI;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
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
    [InlineData("Drawings", OwnerMoneyDirection.Out)]
    [InlineData("Owner's Draw", OwnerMoneyDirection.Out)]
    [InlineData("Withdraw", OwnerMoneyDirection.Out)]
    public async Task Import_TypeWords_MapToDirection(string word, OwnerMoneyDirection expected)
    {
        var path = WriteSheet(["ID", "Date", "Type", "Amount"], ["OWN-00001", "2026-03-04", word, "100"]);
        var data = new CompanyData();

        await new SpreadsheetImportService().ImportFromExcelAsync(path, data);

        Assert.Equal(expected, Assert.Single(data.OwnerMoney).Direction);
    }

    // An update sheet with no Amount column read the amount as 0 and dropped the row, so the notes never changed.
    [Fact]
    public async Task Import_UpdateWithNoAmountColumn_ChangesTheNotesAndKeepsTheAmount()
    {
        var path = WriteSheet(["ID", "Notes"], ["OWN-00001", "Checked"]);
        var data = new CompanyData();
        data.OwnerMoney.Add(new OwnerMoneyEntry
        {
            Id = "OWN-00001", Date = new DateTime(2026, 3, 4), Direction = OwnerMoneyDirection.Out,
            Amount = 50m, Currency = "USD", Notes = "Old"
        });

        await new SpreadsheetImportService().ImportFromExcelAsync(path, data);

        var entry = Assert.Single(data.OwnerMoney);
        Assert.Equal(("Checked", 50m, OwnerMoneyDirection.Out), (entry.Notes, entry.Amount, entry.Direction));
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
    public async Task Import_ANewRowWithABlankDate_IsLeftOutAndReported()
    {
        var path = TempPath();
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.AddWorksheet("Owner Money");
            string[] headers = ["ID", "Date", "Type", "Amount"];
            for (var c = 0; c < headers.Length; c++) sheet.Cell(1, c + 1).Value = headers[c];
            string[] good = ["OWN-00001", "2026-03-04", "In", "100"];
            string[] blank = ["OWN-00002", "", "In", "200"];
            for (var c = 0; c < headers.Length; c++)
            {
                sheet.Cell(2, c + 1).Value = good[c];
                sheet.Cell(3, c + 1).Value = blank[c];
            }
            workbook.SaveAs(path);
        }
        var data = new CompanyData();
        var analysis = new SpreadsheetAnalysisResult
        {
            Sheets =
            [
                new SheetAnalysis
                {
                    SourceSheetName = "Owner Money",
                    DetectedType = SpreadsheetSheetType.OwnerMoney,
                    Tier = ProcessingTier.Tier1_Mapping,
                    IsIncluded = true
                }
            ]
        };

        var result = await new SpreadsheetImportService().ImportWithMappingsAsync(path, data, analysis, new ImportOptions());

        Assert.Equal("OWN-00001", Assert.Single(data.OwnerMoney).Id);
        Assert.Contains(result.SheetResults.Single().SkipReasons, r => r.Contains("blank or unreadable date"));
    }

    [Fact]
    public async Task Import_WithNoDateColumn_DatesNewRowsToday()
    {
        var path = WriteSheet(["ID", "Type", "Amount"], ["OWN-00001", "In", "100"]);
        var data = new CompanyData();

        await new SpreadsheetImportService().ImportFromExcelAsync(path, data);

        Assert.Equal(DateTime.Today, Assert.Single(data.OwnerMoney).Date.Date);
    }

    [Fact]
    public async Task Import_RaisesTheIdCounter()
    {
        var path = WriteSheet(["ID", "Date", "Type", "Amount"], ["OWN-00007", "2026-03-04", "In", "100"]);
        var data = new CompanyData();

        await new SpreadsheetImportService().ImportFromExcelAsync(path, data);

        Assert.Equal("OWN-00008", new IdGenerator(data).NextOwnerMoneyId());
    }

    private static void ImportAi(CompanyData data, string row)
    {
        var chunk = new LlmProcessedData { EntityType = SpreadsheetSheetType.OwnerMoney };
        chunk.Entities.Add(JsonDocument.Parse(row).RootElement.Clone());
        new SpreadsheetImportService().ImportProcessedEntities(data, [chunk], "OwnerMoney");
    }

    [Theory]
    [InlineData("draw", OwnerMoneyDirection.Out)]
    [InlineData("Contribution", OwnerMoneyDirection.In)]
    public void AiPath_TypeWords_MapToDirection(string word, OwnerMoneyDirection expected)
    {
        var data = new CompanyData();

        ImportAi(data, $$"""{"id":"OWN-00001","direction":"{{word}}","amount":100}""");

        Assert.Equal(expected, Assert.Single(data.OwnerMoney).Direction);
    }

    [Fact]
    public void AiPath_UnknownTypeWord_FailsTheRow()
    {
        var data = new CompanyData();

        ImportAi(data, """{"id":"OWN-00001","direction":"Distribution","amount":100}""");

        Assert.Empty(data.OwnerMoney);
    }

    [Fact]
    public void AiPath_NegativeAmountWithNoDirection_StaysOutOnAnUpdate()
    {
        var data = new CompanyData();
        data.OwnerMoney.Add(new OwnerMoneyEntry { Id = "OWN-00001", Direction = OwnerMoneyDirection.In, Amount = 10m, Date = new DateTime(2026, 1, 1) });

        ImportAi(data, """{"id":"OWN-00001","amount":-75}""");

        var entry = Assert.Single(data.OwnerMoney);
        Assert.Equal(OwnerMoneyDirection.Out, entry.Direction);
        Assert.Equal(75m, entry.Amount);
    }

    [Fact]
    public void AiPath_AnUpdateWithNoAmount_ChangesTheOtherFields()
    {
        var data = new CompanyData();
        data.OwnerMoney.Add(new OwnerMoneyEntry { Id = "OWN-00001", Direction = OwnerMoneyDirection.In, Amount = 10m, Description = "Old" });

        ImportAi(data, """{"id":"OWN-00001","description":"New"}""");

        var entry = Assert.Single(data.OwnerMoney);
        Assert.Equal("New", entry.Description);
        Assert.Equal(10m, entry.Amount);
    }

    [Fact]
    public void AiPath_AnUpdateWithAnExplicitZeroAmount_FailsTheRowAndKeepsTheAmount()
    {
        var data = new CompanyData();
        data.OwnerMoney.Add(new OwnerMoneyEntry { Id = "OWN-00001", Direction = OwnerMoneyDirection.In, Amount = 10m, Description = "Old" });

        var chunk = new LlmProcessedData { EntityType = SpreadsheetSheetType.OwnerMoney };
        chunk.Entities.Add(JsonDocument.Parse("""{"id":"OWN-00001","amount":0,"description":"New"}""").RootElement.Clone());
        var result = new SpreadsheetImportService().ImportProcessedEntities(data, [chunk], "OwnerMoney");

        var entry = Assert.Single(data.OwnerMoney);
        Assert.Equal(10m, entry.Amount);
        Assert.Equal("Old", entry.Description);
        Assert.Equal(1, result.Skipped);
    }

    [Fact]
    public void AiPath_ANewRowWithNoDate_IsDatedToday_AndItsCurrencyIsUpperCased()
    {
        var data = new CompanyData();

        ImportAi(data, """{"id":"OWN-00001","amount":5,"currency":"cad"}""");

        var entry = Assert.Single(data.OwnerMoney);
        Assert.Equal(DateTime.Today, entry.Date.Date);
        Assert.Equal("CAD", entry.Currency);
    }

    [Fact]
    public async Task Import_AnUnknownTypeWord_ImportsNothing()
    {
        var path = WriteSheet(["ID", "Date", "Type", "Amount"], ["OWN-00001", "2026-03-04", "Distribution", "100"]);
        var data = new CompanyData();

        await new SpreadsheetImportService().ImportFromExcelAsync(path, data);

        Assert.Empty(data.OwnerMoney);
    }

    [Fact]
    public async Task Export_LimitedToOneYear_HasOnlyThatYearsEntries()
    {
        var data = new CompanyData();
        data.OwnerMoney.AddRange(
        [
            new OwnerMoneyEntry { Id = "OWN-00001", Date = new DateTime(2025, 6, 1), Amount = 10m },
            new OwnerMoneyEntry { Id = "OWN-00002", Date = new DateTime(2026, 6, 1), Amount = 20m }
        ]);
        var path = TempPath();

        await new SpreadsheetExportService().ExportToExcelAsync(path, data, ["Owner Money"], new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet("Owner Money");
        Assert.Equal("OWN-00002", sheet.Cell(2, 1).GetString());
        Assert.True(sheet.Cell(3, 1).IsEmpty());
    }
}
