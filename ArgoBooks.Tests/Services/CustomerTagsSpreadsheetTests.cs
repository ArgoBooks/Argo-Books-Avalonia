using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.AI;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.Services;

[Collection("ExchangeRateSingleton")]
public class CustomerTagsSpreadsheetTests : IDisposable
{
    private readonly List<string> _files = [];

    public CustomerTagsSpreadsheetTests()
    {
        _ = PendingConversionService.Instance ?? new PendingConversionService();
    }

    public void Dispose()
    {
        foreach (var file in _files)
            File.Delete(file);
    }

    [Fact]
    public async Task Export_WritesTagsRightAfterNotes()
    {
        var data = new CompanyData();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Jane Doe", Tags = ["Red Flag", "2026"] });
        var path = Path.Combine(Path.GetTempPath(), $"tags_{Guid.NewGuid():N}.csv");
        _files.Add(path);

        await new SpreadsheetExportService().ExportToCsvAsync(path, data, ["Customers"], null, null);
        var rows = CsvReader.ReadAllRows(path, out var headers);

        var tagsIndex = headers.IndexOf("Tags");
        Assert.Equal(headers.IndexOf("Notes") + 1, tagsIndex);
        Assert.Contains(rows, r => r[tagsIndex] == "Red Flag, 2026");
    }

    [Fact]
    public async Task Import_ReadsTagsInTheCompanysSpelling()
    {
        var data = new CompanyData();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Old", Tags = ["Red Flag"] });
        var path = CustomerSheet(["ID", "Name", "Tags"], ["CUS-002", "New", "red flag; MLC Jan"]);

        await new SpreadsheetImportService().ImportFromExcelAsync(path, data, new ImportOptions());

        Assert.Equal(["Red Flag", "MLC Jan"], data.Customers.Single(c => c.Id == "CUS-002").Tags);
    }

    [Fact]
    public async Task Import_UpdateWithoutTagsColumn_KeepsTags()
    {
        var data = new CompanyData();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Jane", Tags = ["Green Flag"] });
        var path = CustomerSheet(["ID", "Name", "Notes"], ["CUS-001", "Jane", "Called back"]);

        await new SpreadsheetImportService().ImportFromExcelAsync(path, data, new ImportOptions());

        var customer = Assert.Single(data.Customers);
        Assert.Equal("Called back", customer.Notes);
        Assert.Equal(["Green Flag"], customer.Tags);
    }

    [Theory]
    [InlineData("Archived", EntityStatus.Active)]
    [InlineData("Banned", EntityStatus.Active)]
    [InlineData("inactive", EntityStatus.Inactive)]
    public async Task Import_StatusIsActiveUnlessInactive(string status, EntityStatus expected)
    {
        var data = new CompanyData();
        var path = CustomerSheet(["ID", "Name", "Status"], ["CUS-001", "Jane", status]);

        await new SpreadsheetImportService().ImportFromExcelAsync(path, data, new ImportOptions());

        Assert.Equal(expected, Assert.Single(data.Customers).Status);
    }

    [Fact]
    public void AiImport_TagsText_BecomesAList()
    {
        var data = new CompanyData();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Old", Tags = ["Red Flag"] });
        var chunk = new LlmProcessedData { EntityType = SpreadsheetSheetType.Customers };
        chunk.Entities.Add(JsonDocument.Parse("""{"id":"CUS-002","name":"New","tags":"red flag, 2026"}""").RootElement.Clone());

        new SpreadsheetImportService().ImportProcessedEntities(data, [chunk], "Customers");

        Assert.Equal(["Red Flag", "2026"], data.Customers.Single(c => c.Id == "CUS-002").Tags);
    }

    [Fact]
    public void AiImport_NullTags_StillAddsTheCustomer()
    {
        var data = new CompanyData();
        var chunk = new LlmProcessedData { EntityType = SpreadsheetSheetType.Customers };
        chunk.Entities.Add(JsonDocument.Parse("""{"id":"CUS-002","name":"New","tags":null}""").RootElement.Clone());

        new SpreadsheetImportService().ImportProcessedEntities(data, [chunk], "Customers");

        Assert.Empty(Assert.Single(data.Customers).Tags);
    }

    private string CustomerSheet(params string[][] cells)
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-customers-{Guid.NewGuid():N}.xlsx");
        _files.Add(path);
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Customers");
        for (var r = 0; r < cells.Length; r++)
            for (var c = 0; c < cells[r].Length; c++)
                sheet.Cell(r + 1, c + 1).Value = cells[r][c];
        workbook.SaveAs(path);
        return path;
    }
}
