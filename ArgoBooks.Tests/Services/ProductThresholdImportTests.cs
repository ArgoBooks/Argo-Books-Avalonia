using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.AI;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Services;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// A product's thresholds changed by an import reach its stock records the way editing the product
/// in the app does: only records still at the product's old value, and not ones the same import sets.
/// </summary>
public class ProductThresholdImportTests : IDisposable
{
    private readonly List<string> _files = [];

    public void Dispose()
    {
        foreach (var file in _files)
            File.Delete(file);
    }

    private static (CompanyData Data, InventoryItem Shop, InventoryItem Warehouse) Company()
    {
        var data = new CompanyData();
        data.Locations.Add(new Location { Id = "LOC-1", Name = "Shop" });
        data.Locations.Add(new Location { Id = "LOC-2", Name = "Warehouse" });
        data.Products.Add(new Product { Id = "PRD-1", Name = "Flour", TrackInventory = true, ReorderPoint = 2, OverstockThreshold = 50 });
        var shop = new InventoryItem { Id = "INV-1", ProductId = "PRD-1", LocationId = "LOC-1", InStock = 8, ReorderPoint = 2, OverstockThreshold = 50 };
        var warehouse = new InventoryItem { Id = "INV-2", ProductId = "PRD-1", LocationId = "LOC-2", InStock = 8, ReorderPoint = 5, OverstockThreshold = 50 };
        shop.Status = shop.CalculateStatus();
        warehouse.Status = warehouse.CalculateStatus();
        data.Inventory.Add(shop);
        data.Inventory.Add(warehouse);
        return (data, shop, warehouse);
    }

    private static readonly string[][] ProductsSheet =
    [
        ["ID", "Name", "Reorder Point", "Overstock Threshold"],
        ["PRD-1", "Flour", "10", "200"]
    ];

    [Fact]
    public async Task ProductsSheet_CarriesNewThresholds_ToStockStillAtTheOldOnes()
    {
        var (data, shop, warehouse) = Company();

        await new SpreadsheetImportService().ImportFromExcelAsync(Workbook(("Products", ProductsSheet)), data);

        Assert.Equal(10, shop.ReorderPoint);
        Assert.Equal(200, shop.OverstockThreshold);
        Assert.Equal(InventoryStatus.LowStock, shop.Status);
        Assert.Equal(5, warehouse.ReorderPoint);
        Assert.Equal(200, warehouse.OverstockThreshold);
    }

    [Fact]
    public async Task InventorySheet_InTheSameImport_KeepsTheReorderPointItSets()
    {
        var (data, shop, _) = Company();
        string[][] inventory =
        [
            ["ID", "Product ID", "Location ID", "Reorder Point"],
            ["INV-1", "PRD-1", "LOC-1", "2"]
        ];

        await new SpreadsheetImportService().ImportFromExcelAsync(
            Workbook(("Inventory", inventory), ("Products", ProductsSheet)), data);

        Assert.Equal(2, shop.ReorderPoint);
        Assert.Equal(200, shop.OverstockThreshold);
    }

    [Fact]
    public void AiImport_CarriesNewThresholds_ToStockStillAtTheOldOnes()
    {
        var (data, shop, warehouse) = Company();
        var chunk = new LlmProcessedData { EntityType = SpreadsheetSheetType.Products };
        chunk.Entities.Add(JsonDocument.Parse("""{ "id": "PRD-1", "reorderPoint": 10 }""").RootElement.Clone());

        new SpreadsheetImportService().ImportProcessedEntities(data, [chunk], "Products");

        Assert.Equal(10, shop.ReorderPoint);
        Assert.Equal(5, warehouse.ReorderPoint);
        Assert.Equal(50, shop.OverstockThreshold);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AiImport_InventorySheetKeepsTheReorderPointItSets_WhicheverSheetComesFirst(bool inventoryFirst)
    {
        var (data, shop, _) = Company();
        var products = new LlmProcessedData { EntityType = SpreadsheetSheetType.Products };
        products.Entities.Add(JsonDocument.Parse("""{ "id": "PRD-1", "reorderPoint": 10 }""").RootElement.Clone());
        var inventory = new LlmProcessedData { EntityType = SpreadsheetSheetType.Inventory };
        inventory.Entities.Add(JsonDocument.Parse("""{ "id": "INV-1", "productId": "PRD-1", "locationId": "LOC-1", "reorderPoint": 2 }""").RootElement.Clone());
        var service = new SpreadsheetImportService();

        foreach (var (chunk, sheet) in inventoryFirst
                     ? new[] { (inventory, "Inventory"), (products, "Products") }
                     : [(products, "Products"), (inventory, "Inventory")])
            service.ImportProcessedEntities(data, [chunk], sheet);

        Assert.Equal(10, data.Products.Single().ReorderPoint);
        Assert.Equal(2, shop.ReorderPoint);
    }

    private string Workbook(params (string Name, string[][] Cells)[] sheets)
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-thresholds-{Guid.NewGuid():N}.xlsx");
        _files.Add(path);
        using var workbook = new XLWorkbook();
        foreach (var (name, cells) in sheets)
        {
            var sheet = workbook.AddWorksheet(name);
            for (var r = 0; r < cells.Length; r++)
                for (var c = 0; c < cells[r].Length; c++)
                    sheet.Cell(r + 1, c + 1).Value = cells[r][c];
        }
        workbook.SaveAs(path);
        return path;
    }
}
