using System.Globalization;
using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// The totals row under a report table adds up what each column holds: stock as a quantity in its
/// unit, money as money.
/// </summary>
public class ReportTableTotalsTests
{
    [Fact]
    public void StockInOneUnit_TotalsInThatUnit()
    {
        var totals = InventoryTotals(("kg", 5m), ("kg", 2.5m));

        Assert.Equal("7.5 kg", totals["In Stock"]);
    }

    [Fact]
    public void StockCountedInEach_TotalsAsAPlainCount()
    {
        var totals = InventoryTotals((null, 3m), (StockUnits.Each, 4m));

        Assert.Equal("7", totals["In Stock"]);
    }

    [Fact]
    public void StockInMixedUnits_HasNoTotal()
    {
        var totals = InventoryTotals(("kg", 5m), (null, 3m));

        Assert.False(totals.ContainsKey("In Stock"));
    }

    [Fact]
    public void StockOnAComputerThatWritesDecimalCommas_TotalsTheSame()
    {
        var prior = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            var totals = InventoryTotals(("kg", 1500m), ("kg", 2.5m));

            Assert.Equal("1,502.5 kg", totals["In Stock"]);
        }
        finally
        {
            CultureInfo.CurrentCulture = prior;
        }
    }

    /// <summary>The Inventory table's totals row for one stock line per product, each counted in the given unit.</summary>
    private static Dictionary<string, string> InventoryTotals(params (string? Unit, decimal InStock)[] lines)
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "USD";
        for (var i = 0; i < lines.Length; i++)
        {
            data.Products.Add(new Product { Id = $"P{i}", Name = $"Product {i}", UnitOfMeasure = lines[i].Unit! });
            data.Inventory.Add(new InventoryItem { Id = $"INV-{i}", ProductId = $"P{i}", Sku = $"SKU-{i}", InStock = lines[i].InStock });
        }

        var table = new TableReportElement { TransactionType = TransactionType.Inventory, MaxRows = 0 };
        var config = new ReportConfiguration
        {
            Filters = new ReportFilters { StartDate = new DateTime(2024, 1, 1), EndDate = new DateTime(2024, 12, 31) }
        };
        config.Elements.Add(table);

        using var renderer = new ReportRenderer(config, data);
        renderer.ComputeContinuationPlan();
        var plan = renderer.GetContinuationPlan()!;
        var rows = plan.CachedNormalTableData[table.Id];
        var columns = plan.CachedNormalTableColumns[table.Id];

        return (Dictionary<string, string>)typeof(ReportRenderer)
            .GetMethod("CalculateTableTotals", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(renderer, [rows, columns, rows.Count])!;
    }
}
