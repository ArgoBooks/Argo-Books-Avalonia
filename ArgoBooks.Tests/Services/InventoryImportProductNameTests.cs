using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// A stock sheet usually lists products by name, so the import matches a name to the product of that
/// name and creates the products it does not know, the way it does for suppliers and locations.
/// </summary>
[Collection("ExchangeRateSingleton")]
public class InventoryImportProductNameTests : IDisposable
{
    private readonly List<string> _files = [];

    public InventoryImportProductNameTests()
    {
        _ = PendingConversionService.Instance ?? new PendingConversionService();
    }

    public void Dispose()
    {
        foreach (var file in _files)
            File.Delete(file);
    }

    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Locations.Add(new Location { Id = "LOC-1", Name = "Shop" });
        data.Products.Add(new Product { Id = "PRD-1", Name = "Steel bar", TrackInventory = true });
        return data;
    }

    [Fact]
    public async Task UnknownProductName_IsCreatedAndTheStockRecordPointsAtIt()
    {
        var data = Company();
        var path = InventorySheet(
            ["Product ID", "Location ID", "In Stock"],
            ["Steel sheet", "LOC-1", "12"]);
        var service = new SpreadsheetImportService();

        var validation = await service.ValidateImportAsync(path, data);
        Assert.False(validation.HasNonAutoFixableIssues);
        Assert.Contains("Products (stock)", validation.MissingReferences.Keys);

        await service.ImportFromExcelAsync(path, data, new ImportOptions { AutoCreateMissingReferences = true });

        var created = Assert.Single(data.Products, p => p.Name == "Steel sheet");
        Assert.True(created.TrackInventory);
        var record = Assert.Single(data.Inventory);
        Assert.Equal(created.Id, record.ProductId);
        Assert.Equal(12m, record.InStock);
    }

    [Fact]
    public async Task ExistingProductName_LinksToThatProductWithoutADuplicate()
    {
        var data = Company();
        var path = InventorySheet(
            ["Product ID", "Location ID", "In Stock"],
            ["STEEL BAR", "LOC-1", "5"]);
        var service = new SpreadsheetImportService();

        var validation = await service.ValidateImportAsync(path, data);
        Assert.DoesNotContain(validation.Issues, i => i.ColumnName == "Product ID");

        await service.ImportFromExcelAsync(path, data, new ImportOptions { AutoCreateMissingReferences = true });

        Assert.Single(data.Products);
        Assert.Equal("PRD-1", Assert.Single(data.Inventory).ProductId);
    }

    private string InventorySheet(params string[][] cells)
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-inventory-{Guid.NewGuid():N}.xlsx");
        _files.Add(path);
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Inventory");
        for (var r = 0; r < cells.Length; r++)
            for (var c = 0; c < cells[r].Length; c++)
                sheet.Cell(r + 1, c + 1).Value = cells[r][c];
        workbook.SaveAs(path);
        return path;
    }
}
