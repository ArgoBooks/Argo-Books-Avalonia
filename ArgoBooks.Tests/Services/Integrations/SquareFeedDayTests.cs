using ArgoBooks.Core.Services.Integrations;
using Xunit;
using static ArgoBooks.Tests.Services.Integrations.SquareFeedFixtures;

namespace ArgoBooks.Tests.Services.Integrations;

public class SquareFeedDayTests
{
    [Fact]
    public void Dec28_SumsTheCafesDay()
    {
        var day = Assert.Single(Build(Reads(Dec28Orders(), Dec28Payments()), Dec28, Dec28));

        Assert.Equal(Dec28, day.Date);
        Assert.Equal("Fort Street", day.LocationName);
        Assert.Equal(3, day.Orders);
        Assert.Equal(1418.50m, day.GrossSales);
        Assert.Equal(36.40m, day.Discounts);
        Assert.Equal(0m, day.Refunds);
        Assert.Equal(1382.10m, day.NetSales);
        Assert.Equal(69.11m, day.Tax);
        Assert.Equal(112.35m, day.Tips);
        Assert.Equal(41.43m, day.CardFees);

        var detail = day.Detail!;
        Assert.Equal(Fort, detail.LocationId);
        Assert.Equal(["Croissant", "Drip coffee", "Latte"], detail.Lines.Select(l => l.ProductName));
        var latte = detail.Lines.Single(l => l.ProductName == "Latte");
        Assert.Equal(120m, latte.Quantity);
        Assert.Equal(5.25m, latte.UnitPrice);
        Assert.Equal(12.60m, latte.Discount);
        Assert.Equal(617.40m, latte.Subtotal);
        Assert.Equal(30.87m, latte.Tax);
        var gst = Assert.Single(detail.Taxes);
        Assert.Equal(("GST-5", "GST", 5m), (gst.Key, gst.Name, gst.Percent));
    }

    [Fact]
    public void LocalDay_EndsAtMidnightInTheLocationsTimeZone()
    {
        var days = Build(Reads(Dec28Orders().Concat(Dec29Orders())), Dec28, Dec29);

        Assert.Equal([Dec28, Dec29], days.Select(d => d.Date));
        // 07:55 UTC on the 29th is 23:55 on the 28th in Vancouver; 08:00 UTC is midnight on the 29th.
        Assert.Contains(days[0].Detail!.Lines, l => l.ProductName == "Drip coffee");
        Assert.Equal(105.00m, days[1].GrossSales);
        Assert.Equal(1, days[1].Orders);

        var onlyDec28 = Assert.Single(Build(Reads(Dec28Orders().Concat(Dec29Orders())), Dec28, Dec28));
        Assert.Equal(1418.50m, onlyDec28.GrossSales);
    }

    [Fact]
    public void ReturnOrder_RefundsWithItsTax_OnTheDayGiven()
    {
        var day = Assert.Single(Build(Reads(Dec29Orders(), Dec29Payments(), Dec29Refunds()), Dec29, Dec29));

        Assert.Equal(105.00m, day.GrossSales);
        Assert.Equal(12.50m, day.Refunds);
        Assert.Equal(0.63m, day.RefundTax);
        Assert.Equal(13.13m, day.Detail!.RefundTotal);
        Assert.Equal(92.50m, day.NetSales);
        Assert.Equal(5.25m - 0.63m, day.Tax);
        // The refund is listed by the Refunds API as well as on the return order, and counts once.
        Assert.Equal(3.00m - 0.35m, day.CardFees);
        Assert.Equal(1, day.Orders);
    }

    [Fact]
    public void RefundWithoutItems_TakesItsOrdersTaxShare()
    {
        var refund = Refund("pay-ord-1228-b_loose", "2026-12-29T18:00:00Z", 1050, 30, "pay-ord-1228-b", "ord-1228-b");

        var days = Build(Reads(Dec28Orders(), Dec28Payments(), [refund]), Dec28, Dec29);

        var dec29 = days.Single(d => d.Date == Dec29);
        // Order b's 694.00 held 33.05 of GST, so 10.50 back holds 0.50 of it.
        Assert.Equal(10.00m, dec29.Refunds);
        Assert.Equal(0.50m, dec29.RefundTax);
        Assert.Equal(0, dec29.Orders);
        Assert.Equal(-0.30m, dec29.CardFees);
    }

    [Fact]
    public void RefundOfAnOlderOrder_TakesTheDaysTaxShare()
    {
        var refund = Refund("pay-old_rf", "2026-12-29T20:00:00Z", 1050, 0, "pay-old", "ord-old");

        var day = Assert.Single(Build(Reads(Dec29Orders().Take(1), Dec29Payments(), [refund]), Dec29, Dec29));

        Assert.Equal(10.00m, day.Refunds);
        Assert.Equal(0.50m, day.RefundTax);
    }

    [Fact]
    public void Tips_AreKeptApartFromTheTaxedSales()
    {
        var day = Assert.Single(Build(Reads([Order("ord-tip", "2026-12-28T18:00:00Z", 250, [new("Latte", 1, 525, 0, 26)])]), Dec28, Dec28));

        Assert.Equal(2.50m, day.Tips);
        Assert.Equal(0.26m, day.Tax);
        Assert.Equal(5.25m, day.GrossSales);
        Assert.DoesNotContain(day.Detail!.Lines, l => l.ProductName.Contains("Tip", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ServiceCharge_IsTaxedLikeAnItem()
    {
        var order = Order("ord-sc", "2026-12-28T18:00:00Z", 0, [new("Latte", 2, 525, 0, 53)], ("Delivery", 500, 25));

        var day = Assert.Single(Build(Reads([order]), Dec28, Dec28));

        Assert.Equal(15.50m, day.GrossSales);
        Assert.Equal(5.00m, day.ServiceCharges);
        Assert.Equal(0.78m, day.Tax);
        var charge = day.Detail!.Lines.Single(l => l.IsServiceCharge);
        Assert.Equal("Delivery", charge.ProductName);
        Assert.Equal(5.00m, charge.Subtotal);
        Assert.Equal(new SquareLineTax("GST-5", 0.25m), Assert.Single(charge.Taxes));
        Assert.False(day.Detail.Lines[0].IsServiceCharge);
    }

    [Fact]
    public void CardFees_AreTotalledForEachDay()
    {
        var days = Build(Reads(Dec28Orders().Concat(Dec29Orders()), Dec28Payments().Concat(Dec29Payments())), Dec28, Dec29);

        Assert.Equal([41.43m, 3.00m], days.Select(d => d.CardFees));
    }

    [Fact]
    public void CardFees_StatedAsNegativeDeductions_AreStillCosts()
    {
        var payments = Dec28Payments().Select(p => p.Replace("\"type\":\"INITIAL\",\"amount_money\":{\"amount\":", "\"type\":\"INITIAL\",\"amount_money\":{\"amount\":-"));

        var day = Assert.Single(Build(Reads(Dec28Orders(), payments), Dec28, Dec28));

        Assert.Equal(41.43m, day.CardFees);
    }

    [Fact]
    public void Fingerprint_ChangesOnlyWhenTheDayDoes()
    {
        var first = Assert.Single(Build(Reads(Dec28Orders(), Dec28Payments()), Dec28, Dec28));
        var again = Assert.Single(Build(Reads(Dec28Orders(), Dec28Payments()), Dec28, Dec28));
        var late = Order("ord-1228-late", "2026-12-28T23:00:00Z", 0, [new("Latte", 4, 525, 0, 105)]);
        var withLate = Assert.Single(Build(Reads([.. Dec28Orders(), late], Dec28Payments()), Dec28, Dec28));

        Assert.Equal(first.Detail!.Fingerprint, again.Detail!.Fingerprint);
        Assert.NotEqual(first.Detail.Fingerprint, withLate.Detail!.Fingerprint);
        Assert.Equal(1439.50m, withLate.GrossSales);
    }

    [Fact]
    public void PriceNotAWholeCentPerUnit_IsOneLineWithTheQuantityInItsName()
    {
        var order = """
            {"id":"ord-beans","location_id":"LFORT8QZ3","state":"COMPLETED","closed_at":"2026-12-28T19:00:00Z",
             "line_items":[{"uid":"li-1","name":"Coffee beans","quantity":"1.5","variation_name":"Per kg","item_type":"ITEM",
               "gross_sales_money":{"amount":2999,"currency":"CAD"},"total_discount_money":{"amount":0,"currency":"CAD"},
               "total_tax_money":{"amount":0,"currency":"CAD"},"total_money":{"amount":2999,"currency":"CAD"},"applied_taxes":[]}],
             "taxes":[],"total_money":{"amount":2999,"currency":"CAD"},"total_tip_money":{"amount":0,"currency":"CAD"},
             "total_discount_money":{"amount":0,"currency":"CAD"}}
            """;

        var line = Assert.Single(Assert.Single(Build(Reads([order]), Dec28, Dec28)).Detail!.Lines);

        Assert.Equal("Coffee beans - Per kg", line.ProductName);
        Assert.Equal(1m, line.Quantity);
        Assert.Equal(29.99m, line.UnitPrice);
        Assert.Equal("Coffee beans - Per kg (1.5 sold)", line.Description);
        Assert.Empty(line.Taxes);
    }
}
