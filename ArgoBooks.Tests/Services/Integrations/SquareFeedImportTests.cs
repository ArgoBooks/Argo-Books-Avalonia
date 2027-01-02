using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.Services.Integrations.SquareFeedFixtures;

namespace ArgoBooks.Tests.Services.Integrations;

public class SquareFeedImportTests
{
    private static readonly DateTime Now = new(2027, 1, 4, 8, 20, 0);

    private readonly CompanyData _data = Cafe();
    private readonly SalesTaxRulesService _rules = Rules();

    public SquareFeedImportTests() => MapGst(_data);

    private static SquareDay Dec28Day() => Assert.Single(Build(Reads(Dec28Orders(), Dec28Payments()), Dec28, Dec28));

    private static SquareDay Dec29Day() => Assert.Single(Build(Reads(Dec29Orders(), Dec29Payments(), Dec29Refunds()), Dec29, Dec29));

    private SquareImportCreation Import(IReadOnlyList<SquareDay> days, IReadOnlyList<SquarePayout>? payouts = null) =>
        SquareFeedSync.Import(_data, new SquareSyncPreview("CAD", days, payouts ?? []), Now, _rules);

    private string CategoryOf(string? productId) =>
        _data.Categories.Single(c => c.Id == _data.Products.Single(p => p.Id == productId).CategoryId).Name;

    [Fact]
    public void Day_IsOneSaleToSquare_WithALinePerItem()
    {
        Import([Dec28Day()]);

        var sale = Assert.Single(_data.Revenues);
        Assert.Equal("SQUARE-20261228-LFORT8QZ3", sale.ReferenceNumber);
        Assert.Equal(Dec28, sale.Date);
        Assert.Equal("Square sales, Fort Street", sale.Description);
        Assert.Equal("Square", _data.Customers.Single(c => c.Id == sale.CustomerId).Name);
        Assert.Equal(["Croissant", "Drip coffee", "Latte", "Tips"], sale.LineItems.Select(l => l.Description));

        var latte = sale.LineItems[2];
        Assert.Equal((120m, 5.25m, 12.60m, 30.87m, "CA:gst"), (latte.Quantity, latte.UnitPrice, latte.Discount, latte.TaxAmount, latte.TaxCodeId));
        Assert.Equal(20.19m, sale.LineItems[0].TaxAmount);
        Assert.Equal("Square sales", CategoryOf(latte.ProductId));

        Assert.Equal(1494.45m, sale.Subtotal);
        Assert.Equal(0m, sale.Discount);
        Assert.Equal(69.11m, sale.TaxAmount);
        Assert.Equal(1563.56m, sale.Total);
        Assert.Equal(sale.Total, sale.LineItems.Sum(l => l.Amount));
        Assert.Equal("CA:gst", sale.TaxCodeId);
        Assert.False(sale.PricesIncludeTax);
        Assert.Equal(("CA", "BC"), (sale.SupplyPlace!.Country, sale.SupplyPlace.Region));
        var part = Assert.Single(sale.TaxParts);
        Assert.Equal((5m, 1382.10m, 69.11m), (part.Percent, part.Taxable, part.Amount));

        Assert.Equal("CAD", sale.OriginalCurrency);
        Assert.Equal(PaymentMethod.Square, sale.PaymentMethod);
        Assert.Equal(RevenuePaymentStatus.Paid, sale.PaymentStatus);
        Assert.Equal("Imported from Square", sale.Notes);
        Assert.Equal(ImportTracking.Square, sale.ImportSource);
        Assert.True(ImportTracking.IsFromSync(sale));
        Assert.True(SquareImporter.IsSquareRecord(sale));
    }

    [Fact]
    public void Tips_AreALineWithNoTax()
    {
        Import([Dec28Day()]);

        var tips = _data.Revenues.Single().LineItems.Single(l => l.Description == "Tips");
        Assert.Equal(112.35m, tips.UnitPrice);
        Assert.Equal(0m, tips.TaxRate);
        Assert.Equal(0m, tips.TaxAmount);
        Assert.Equal("CA:none", tips.TaxCodeId);
        Assert.Equal("Tips", CategoryOf(tips.ProductId));
    }

    [Fact]
    public void CardFees_AreOneExpenseADay_FromSquare()
    {
        Import([Dec28Day(), Dec29Day()]);

        Assert.Equal(2, _data.Expenses.Count);
        var fees = _data.Expenses.Single(e => e.Date == Dec28);
        Assert.Equal("Square card fees, Fort Street", fees.Description);
        Assert.Equal(41.43m, fees.Total);
        Assert.Equal(0m, fees.TaxAmount);
        Assert.Equal("CA:none", fees.TaxCodeId);
        Assert.Equal("Square", _data.Suppliers.Single(s => s.Id == fees.SupplierId).Name);
        Assert.Equal("SQUARE-20261228-LFORT8QZ3", fees.ReferenceNumber);
        var line = Assert.Single(fees.LineItems);
        Assert.Equal("Card processing fees", CategoryOf(line.ProductId));
        Assert.Equal(2.65m, _data.Expenses.Single(e => e.Date == Dec29).Total);
        Assert.Single(_data.Suppliers);
    }

    [Fact]
    public void Refunds_AreAReturnOnTheDaysSale_WithTheirTax()
    {
        Import([Dec29Day()]);

        var sale = Assert.Single(_data.Revenues);
        Assert.Equal(125.25m, sale.Total);
        var ret = Assert.Single(_data.Returns);
        Assert.Equal(sale.Id, ret.OriginalTransactionId);
        Assert.Equal(13.13m, ret.RefundAmount);
        Assert.Equal(0.63m, ret.RefundTax);
        Assert.Equal(Dec29, ret.ReturnDate);
        Assert.Equal("Square refunds 2026-12-29", ret.Notes);
        Assert.Empty(ret.Items);
    }

    [Fact]
    public void Refunds_OnADayWithNoSale_AreAnExpenseGivingTheTaxBack()
    {
        var day = Assert.Single(Build(Reads(Dec29Orders().Skip(1), [], Dec29Refunds()), Dec29, Dec29));

        Import([day]);

        Assert.Empty(_data.Revenues);
        var refund = _data.Expenses.Single(e => e.Description == "Square refunds, Fort Street");
        Assert.Equal((12.50m, 0.63m, 13.13m), (refund.Amount, refund.TaxAmount, refund.Total));
        Assert.Equal("CA:gst", refund.TaxCodeId);
        Assert.Equal(0.63m, Assert.Single(refund.TaxParts).Amount);
        Assert.Equal("Square", _data.Suppliers.Single(s => s.Id == refund.SupplierId).Name);
    }

    [Fact]
    public void GstAndPstOnOneLine_UseTheCombinedCode()
    {
        _data.Settings.Integrations.Square.TaxCodes.Add(new SquareTaxSetting { SquareTaxId = "PST-7", SquareName = "PST", Percentage = 7m, TaxCodeId = "CA:pst-bc" });
        const string order = """
            {"id":"ord-mug","location_id":"LFORT8QZ3","state":"COMPLETED","closed_at":"2026-12-28T20:00:00Z",
             "taxes":[{"uid":"t-gst","catalog_object_id":"GST-5","name":"GST","percentage":"5.0","type":"ADDITIVE","scope":"LINE_ITEM"},
                      {"uid":"t-pst","catalog_object_id":"PST-7","name":"PST","percentage":"7.0","type":"ADDITIVE","scope":"LINE_ITEM"}],
             "line_items":[{"uid":"li-1","name":"Travel mug","quantity":"2","item_type":"ITEM","base_price_money":{"amount":2000,"currency":"CAD"},
               "gross_sales_money":{"amount":4000,"currency":"CAD"},"total_discount_money":{"amount":0,"currency":"CAD"},
               "total_tax_money":{"amount":480,"currency":"CAD"},"total_money":{"amount":4480,"currency":"CAD"},
               "applied_taxes":[{"uid":"a1","tax_uid":"t-gst","applied_money":{"amount":200,"currency":"CAD"}},
                                {"uid":"a2","tax_uid":"t-pst","applied_money":{"amount":280,"currency":"CAD"}}]}],
             "total_money":{"amount":4480,"currency":"CAD"},"total_tax_money":{"amount":480,"currency":"CAD"},
             "total_discount_money":{"amount":0,"currency":"CAD"},"total_tip_money":{"amount":0,"currency":"CAD"}}
            """;

        Import([Assert.Single(Build(Reads([order]), Dec28, Dec28))]);

        var sale = Assert.Single(_data.Revenues);
        Assert.Equal("CA:gst-pst-bc", sale.TaxCodeId);
        Assert.Equal("CA:gst-pst-bc", Assert.Single(sale.LineItems).TaxCodeId);
        Assert.Equal(4.80m, sale.TaxAmount);
        Assert.Equal([(5m, 2.00m), (7m, 2.80m)], sale.TaxParts.OrderBy(p => p.Percent).Select(p => (p.Percent, p.Amount)));
        Assert.All(sale.TaxParts, p => Assert.Equal(40.00m, p.Taxable));
    }

    [Fact]
    public void Payouts_AreStored_AndTheSyncIsRecorded()
    {
        var payout = new SquarePayout("po-1229", Dec29, 1522.13m, "PAID", SquarePayoutMatch.Matched, Currency: "CAD");

        Import([Dec28Day()], [payout]);

        var square = _data.Settings.Integrations.Square;
        var stored = Assert.Single(square.ImportedPayouts);
        Assert.Equal(("po-1229", 152213L, "CAD", Dec29), (stored.PayoutId, stored.AmountCents, stored.Currency, stored.ArrivalDate));
        Assert.Equal(Now, square.LastSyncTime);
        var history = Assert.Single(square.SyncHistory);
        Assert.Equal(("imported", 1, 1), (history.Outcome, history.Days, history.Payouts));
        var imported = Assert.Single(square.ImportedDays);
        Assert.Equal((Fort, Dec28, Dec28Day().Detail!.Fingerprint), (imported.LocationId, imported.Date, imported.Fingerprint));
    }

    [Fact]
    public void Undo_TakesTheWholeImportOut_AndRedoPutsItBack()
    {
        var payout = new SquarePayout("po-1229", Dec29, 1522.13m, "PAID", SquarePayoutMatch.Matched, Currency: "CAD");
        var creation = Import([Dec28Day(), Dec29Day()], [payout]);
        Assert.True(creation.AnyCreated);

        creation.Undo(_data);

        var square = _data.Settings.Integrations.Square;
        Assert.Empty(_data.Revenues);
        Assert.Empty(_data.Expenses);
        Assert.Empty(_data.Returns);
        Assert.Empty(_data.Customers);
        Assert.Empty(_data.Suppliers);
        Assert.Empty(_data.Products);
        Assert.Empty(_data.Categories);
        Assert.Empty(square.ImportedPayouts);
        Assert.Empty(square.ImportedDays);
        Assert.Null(square.LastSyncTime);
        Assert.Null(square.SalesCategoryId);

        creation.Redo(_data);

        Assert.Equal(2, _data.Revenues.Count);
        Assert.Equal(2, _data.Expenses.Count);
        Assert.Single(_data.Returns);
        Assert.Single(square.ImportedPayouts);
        Assert.Equal(2, square.ImportedDays.Count);
        Assert.Equal(Now, square.LastSyncTime);
        Assert.Equal("Square sales", _data.Categories.Single(c => c.Id == square.SalesCategoryId).Name);
    }

    [Fact]
    public void ChangedDay_ReplacesItsRecords_KeepingTheSalesId_AndUndoPutsTheOldOnesBack()
    {
        Import([Dec28Day()]);
        var before = Assert.Single(_data.Revenues);
        var beforeFees = Assert.Single(_data.Expenses);
        var firstPrint = Dec28Day().Detail!.Fingerprint;
        var lateOrder = Order("ord-1228-late", "2026-12-28T23:00:00Z", 0, [new("Latte", 4, 525, 0, 105)]);
        var latePayment = Payment("pay-ord-1228-late", "2026-12-28T23:00:00Z", 2205, 58, "ord-1228-late");
        var late = Assert.Single(Build(Reads([.. Dec28Orders(), lateOrder], [.. Dec28Payments(), latePayment]), Dec28, Dec28));

        var creation = Import([late]);

        var after = Assert.Single(_data.Revenues);
        Assert.NotSame(before, after);
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(1563.56m + 22.05m, after.Total);
        Assert.Equal(124m, after.LineItems.Single(l => l.Description == "Latte").Quantity);
        Assert.Equal(42.01m, Assert.Single(_data.Expenses).Total);
        Assert.Equal(1, creation.UpdatedDays);
        Assert.Equal(late.Detail!.Fingerprint, Assert.Single(_data.Settings.Integrations.Square.ImportedDays).Fingerprint);

        creation.Undo(_data);

        Assert.Same(before, Assert.Single(_data.Revenues));
        Assert.Same(beforeFees, Assert.Single(_data.Expenses));
        Assert.Equal(firstPrint, Assert.Single(_data.Settings.Integrations.Square.ImportedDays).Fingerprint);

        creation.Redo(_data);

        Assert.Same(after, Assert.Single(_data.Revenues));
        Assert.Equal(42.01m, Assert.Single(_data.Expenses).Total);
    }

    private InventoryItem StockedLattes()
    {
        _data.Locations.Add(new Location { Id = "LOC-1", Name = "Counter" });
        _data.Products.Add(new Product { Id = "PRD-1", Name = "Latte", Type = CategoryType.Revenue, TrackInventory = true, CostPrice = 1m });
        _data.Inventory.Add(new InventoryItem { Id = "INV-1", ProductId = "PRD-1", LocationId = "LOC-1", InStock = 200, UnitCost = 1m });
        return _data.Inventory.Single();
    }

    [Fact]
    public void ChangedDay_MovesTheSaleStockOnce()
    {
        var lattes = StockedLattes();
        Import([Dec28Day()]);
        var lateOrder = Order("ord-1228-late", "2026-12-28T23:00:00Z", 0, [new("Latte", 4, 525, 0, 105)]);
        var latePayment = Payment("pay-ord-1228-late", "2026-12-28T23:00:00Z", 2205, 58, "ord-1228-late");
        var late = Assert.Single(Build(Reads([.. Dec28Orders(), lateOrder], [.. Dec28Payments(), latePayment]), Dec28, Dec28));

        var creation = Import([late]);
        var afterChange = lattes.InStock;
        creation.Undo(_data);
        var afterUndo = lattes.InStock;
        creation.Redo(_data);

        Assert.Equal((76m, 80m, 76m), (afterChange, afterUndo, lattes.InStock));
    }

    [Fact]
    public void ChangedDayWithOnlyRefundsLeft_GivesTheSaleStockBack()
    {
        var lattes = StockedLattes();
        Import([Dec29Day()]);
        var refundsOnly = Assert.Single(Build(Reads(Dec29Orders().Skip(1), [], Dec29Refunds()), Dec29, Dec29));

        var creation = Import([refundsOnly]);
        var afterChange = lattes.InStock;
        creation.Undo(_data);
        var afterUndo = lattes.InStock;
        creation.Redo(_data);

        Assert.Empty(_data.Revenues);
        Assert.Equal((200m, 180m, 200m), (afterChange, afterUndo, lattes.InStock));
    }

    [Fact]
    public void SameDayTwiceInOnePreview_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => Import([Dec28Day(), Dec28Day()]));
        Assert.Empty(_data.Revenues);
    }
}
