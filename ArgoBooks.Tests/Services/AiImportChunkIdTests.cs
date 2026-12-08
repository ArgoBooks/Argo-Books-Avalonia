using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.AI;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Each chunk of a sheet is converted by the AI on its own, so the ids it makes up for a sheet
/// without an id column can come back the same from two chunks for two different rows.
/// </summary>
public class AiImportChunkIdTests
{
    private static LlmProcessedData Customers(params string[] entities)
    {
        var chunk = new LlmProcessedData { EntityType = SpreadsheetSheetType.Customers };
        foreach (var entity in entities)
            chunk.Entities.Add(JsonDocument.Parse(entity).RootElement.Clone());
        return chunk;
    }

    [Fact]
    public void MadeUpIdRepeatedInALaterChunk_IsRenamed_SoBothRecordsImport()
    {
        var data = new CompanyData();
        List<List<List<string>>> rows = [[["Acme Ltd"]], [["Beta Inc"]]];
        LlmProcessedData?[] chunks =
        [
            Customers("{\"id\":\"CUS-001\",\"name\":\"Acme Ltd\"}"),
            Customers("{\"id\":\"CUS-001\",\"name\":\"Beta Inc\"}")
        ];

        SpreadsheetAnalysisService.MakeMadeUpIdsUniqueAcrossChunks(rows, chunks);
        new SpreadsheetImportService().ImportProcessedEntities(data, [chunks[0]!, chunks[1]!], "Customers");

        Assert.Equal(2, data.Customers.Count);
        Assert.Equal("CUS-001-c2", chunks[1]!.Entities[0].GetProperty("id").GetString());
    }

    [Fact]
    public void IdTheAiPrefixedFromACellOfTheSheet_IsKept()
    {
        List<List<List<string>>> rows = [[["1001", "Acme Ltd"]], [["1001", "Acme Ltd"]]];
        LlmProcessedData?[] chunks =
        [
            Customers("{\"id\":\"INV-1001\",\"name\":\"Acme Ltd\"}"),
            Customers("{\"id\":\"INV-1001\",\"name\":\"Acme Ltd\"}")
        ];

        SpreadsheetAnalysisService.MakeMadeUpIdsUniqueAcrossChunks(rows, chunks);

        Assert.Equal("INV-1001", chunks[1]!.Entities[0].GetProperty("id").GetString());
    }

    [Fact]
    public void RenamedId_DoesNotMatchTheNumberedCopiesTheBackupImportMakes()
    {
        List<List<List<string>>> rows = [[["X", "a"], ["X", "b"]], [["Beta Inc"]]];
        LlmProcessedData?[] chunks =
        [
            Customers("{\"id\":\"X\",\"name\":\"a\"}", "{\"id\":\"X\",\"name\":\"b\"}"),
            Customers("{\"id\":\"X\",\"name\":\"Beta Inc\"}")
        ];

        SpreadsheetAnalysisService.MakeMadeUpIdsUniqueAcrossChunks(rows, chunks);
        var idsSeen = new Dictionary<string, int>();
        var ids = chunks.SelectMany(c => c!.Entities)
            .Select(e => SpreadsheetAnalysisService.WithUniqueId(e, idsSeen).GetProperty("id").GetString())
            .ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void IdFromTheSheetItself_IsKept_WhenALaterChunkRepeatsIt()
    {
        List<List<List<string>>> rows = [[["C-7", "Acme Ltd"]], [["C-7", "Acme Ltd"]]];
        LlmProcessedData?[] chunks =
        [
            Customers("{\"id\":\"C-7\",\"name\":\"Acme Ltd\"}"),
            Customers("{\"id\":\"C-7\",\"name\":\"Acme Ltd\"}")
        ];

        SpreadsheetAnalysisService.MakeMadeUpIdsUniqueAcrossChunks(rows, chunks);

        Assert.Equal("C-7", chunks[1]!.Entities[0].GetProperty("id").GetString());
    }

    /// <summary>Imports one customer row the AI gave an id that is not in the sheet.</summary>
    private static void ImportRowWithMadeUpId(CompanyData data, string json, string cell, ImportOptions? options = null)
    {
        List<List<List<string>>> rows = [[[cell]]];
        LlmProcessedData?[] chunks = [Customers(json)];
        SpreadsheetAnalysisService.NoteMadeUpIds(rows, chunks);
        new SpreadsheetImportService().ImportProcessedEntities(data, [chunks[0]!], "Customers", options);
    }

    [Fact]
    public void MadeUpIdOfAnotherExistingCustomer_AddsTheRowAsANewCustomer()
    {
        var data = new CompanyData();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Alice" });

        ImportRowWithMadeUpId(data, "{\"id\":\"CUS-001\",\"name\":\"Bob\"}", "Bob");

        Assert.Equal(2, data.Customers.Count);
        Assert.Equal("Alice", data.Customers.Single(c => c.Id == "CUS-001").Name);
        Assert.Contains(data.Customers, c => c.Name == "Bob" && c.Id != "CUS-001");
    }

    [Fact]
    public void MadeUpIdOfAnotherExistingCustomer_IsAddedWhenExistingRecordsAreSkipped()
    {
        var data = new CompanyData();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Alice" });

        ImportRowWithMadeUpId(data, "{\"id\":\"CUS-001\",\"name\":\"Bob\"}", "Bob", new ImportOptions { SkipExistingRecords = true });

        Assert.Equal(2, data.Customers.Count);
        Assert.Contains(data.Customers, c => c.Name == "Bob");
    }

    [Fact]
    public void MadeUpIdOfTheSameCustomer_UpdatesIt()
    {
        var data = new CompanyData();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Alice" });

        ImportRowWithMadeUpId(data, "{\"id\":\"CUS-001\",\"name\":\"Alice\",\"notes\":\"Pays late\"}", "Alice");

        var customer = Assert.Single(data.Customers);
        Assert.Equal("Pays late", customer.Notes);
    }

    [Fact]
    public void RowGivenAnotherRecordsMadeUpIdTwice_IsAddedOnlyOnce()
    {
        var data = new CompanyData();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Alice" });

        ImportRowWithMadeUpId(data, "{\"id\":\"CUS-001\",\"name\":\"Bob\"}", "Bob");
        ImportRowWithMadeUpId(data, "{\"id\":\"CUS-001\",\"name\":\"Bob\"}", "Bob");

        Assert.Equal(2, data.Customers.Count);
    }

    [Fact]
    public void StockAdjustmentSheetWithNoIdImportedTwice_IsAddedOnlyOnce()
    {
        var data = new CompanyData();
        const string row = "{\"id\":\"ADJ-001\",\"inventoryItemId\":\"INV-ITM-1\",\"adjustmentType\":\"Add\",\"quantity\":5,\"timestamp\":\"2026-03-01\",\"reason\":\"Count\"}";

        for (var i = 0; i < 2; i++)
        {
            List<List<List<string>>> rows = [[["Widget", "5", "2026-03-01", "Count"]]];
            var chunk = new LlmProcessedData { EntityType = SpreadsheetSheetType.StockAdjustments };
            chunk.Entities.Add(JsonDocument.Parse(row).RootElement.Clone());
            LlmProcessedData?[] chunks = [chunk];
            SpreadsheetAnalysisService.NoteMadeUpIds(rows, chunks);
            new SpreadsheetImportService().ImportProcessedEntities(data, [chunk], "Stock Adjustments");
        }

        Assert.Single(data.StockAdjustments);
    }

    [Fact]
    public void IdWrittenInTheSheet_StillUpdatesTheRecordItNames()
    {
        var data = new CompanyData();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Alice" });
        List<List<List<string>>> rows = [[["CUS-001", "Alice Smith"]]];
        LlmProcessedData?[] chunks = [Customers("{\"id\":\"CUS-001\",\"name\":\"Alice Smith\"}")];

        SpreadsheetAnalysisService.NoteMadeUpIds(rows, chunks);
        new SpreadsheetImportService().ImportProcessedEntities(data, [chunks[0]!], "Customers");

        var customer = Assert.Single(data.Customers);
        Assert.Equal("Alice Smith", customer.Name);
    }
}
