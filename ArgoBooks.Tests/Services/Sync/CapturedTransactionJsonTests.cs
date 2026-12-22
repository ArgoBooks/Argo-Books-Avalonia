using System.Text.Json;
using ArgoBooks.Core.Services.Sync;
using Xunit;

namespace ArgoBooks.Tests.Services.Sync;

/// <summary>
/// Locks down the wire format of <see cref="CapturedTransaction"/> (and its line-item type) to the
/// explicit lowerCamelCase <c>JsonPropertyName</c> values, since the phone and desktop must agree on
/// this shape independent of any future C# member-casing change.
/// </summary>
public class CapturedTransactionJsonTests
{
    private static CapturedTransaction NewTransaction() => new()
    {
        Type = CapturedTransactionType.Expense,
        SupplierOrCustomer = "Office Depot",
        Date = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
        Total = 54.00m,
        Tax = 4.00m,
        LineItems =
        [
            new CapturedLineItem
            {
                Description = "Printer paper",
                Quantity = 2,
                UnitPrice = 25.00m,
                Total = 50.00m,
                ProductName = "Printer paper"
            }
        ],
        ImageBase64 = Convert.ToBase64String([1, 2, 3, 4]),
        ScanUid = "11111111-1111-1111-1111-111111111111"
    };

    [Fact]
    public void Serialize_UsesExplicitLowerCamelCasePropertyNames()
    {
        var json = JsonSerializer.Serialize(NewTransaction());
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.True(root.TryGetProperty("type", out _));
        Assert.True(root.TryGetProperty("supplierOrCustomer", out _));
        Assert.True(root.TryGetProperty("date", out _));
        Assert.True(root.TryGetProperty("total", out _));
        Assert.True(root.TryGetProperty("tax", out _));
        Assert.True(root.TryGetProperty("lineItems", out var lineItems));
        Assert.True(root.TryGetProperty("imageBase64", out _));
        Assert.True(root.TryGetProperty("scanUid", out var scanUid));
        Assert.Equal("11111111-1111-1111-1111-111111111111", scanUid.GetString());

        var line = lineItems[0];
        Assert.True(line.TryGetProperty("description", out _));
        Assert.True(line.TryGetProperty("quantity", out _));
        Assert.True(line.TryGetProperty("unitPrice", out _));
        Assert.True(line.TryGetProperty("total", out _));
        Assert.True(line.TryGetProperty("productName", out _));
    }

    [Fact]
    public void RoundTrips_ThroughJson_CaseInsensitive()
    {
        var original = NewTransaction();
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        var json = JsonSerializer.Serialize(original, options);
        var back = JsonSerializer.Deserialize<CapturedTransaction>(json, options);

        Assert.NotNull(back);
        Assert.Equal(original.Type, back.Type);
        Assert.Equal(original.SupplierOrCustomer, back.SupplierOrCustomer);
        Assert.Equal(original.Date, back.Date);
        Assert.Equal(original.Total, back.Total);
        Assert.Equal(original.Tax, back.Tax);
        Assert.Equal(original.ImageBase64, back.ImageBase64);
        Assert.Equal(original.ScanUid, back.ScanUid);

        Assert.Single(back.LineItems);
        var line = back.LineItems[0];
        var originalLine = original.LineItems[0];
        Assert.Equal(originalLine.Description, line.Description);
        Assert.Equal(originalLine.Quantity, line.Quantity);
        Assert.Equal(originalLine.UnitPrice, line.UnitPrice);
        Assert.Equal(originalLine.Total, line.Total);
        Assert.Equal(originalLine.ProductName, line.ProductName);
    }

    // The desktop tells a trip from a receipt only by the "trip" object, so it must be on the wire under that name.
    [Fact]
    public void TripPayload_RoundTripsWithItsMark()
    {
        var trip = new CapturedTrip
        {
            Date = new DateTime(2026, 3, 4),
            WhereTo = "Client office, Main St",
            Purpose = "Quarterly review",
            Distance = 18.5m
        };
        var original = new CapturedTransaction { Date = trip.Date, ScanUid = "33333333333333333333333333333333", Trip = trip };
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        var json = JsonSerializer.Serialize(original);

        Assert.Contains("\"trip\":{", json);
        using (var doc = JsonDocument.Parse(json))
        {
            var wire = doc.RootElement.GetProperty("trip");
            Assert.Equal("Client office, Main St", wire.GetProperty("whereTo").GetString());
            Assert.Equal("Quarterly review", wire.GetProperty("purpose").GetString());
            Assert.Equal(18.5m, wire.GetProperty("distance").GetDecimal());
            Assert.Equal(new DateTime(2026, 3, 4), wire.GetProperty("date").GetDateTime());
        }

        var back = JsonSerializer.Deserialize<CapturedTransaction>(json, options);
        Assert.NotNull(back);
        Assert.NotNull(back.Trip);
        Assert.Equal(original.ScanUid, back.ScanUid);
        Assert.Equal(trip.Date, back.Trip.Date);
        Assert.Equal(trip.WhereTo, back.Trip.WhereTo);
        Assert.Equal(trip.Purpose, back.Trip.Purpose);
        Assert.Equal(trip.Distance, back.Trip.Distance);

        var receiptJson = JsonSerializer.Serialize(NewTransaction());
        Assert.DoesNotContain("\"trip\"", receiptJson);
        Assert.Null(JsonSerializer.Deserialize<CapturedTransaction>(receiptJson, options)!.Trip);
    }

    [Fact]
    public void RoundTrips_WithUppercasePropertyNames_CaseInsensitive()
    {
        // Simulates a wire payload written with PascalCase keys (e.g. an older client); the
        // explicit JsonPropertyName + case-insensitive options must still bind correctly.
        const string json = """
        {
            "Type": 1,
            "SupplierOrCustomer": "Acme Corp",
            "Date": "2026-06-02T00:00:00Z",
            "Total": 220.00,
            "Tax": 20.00,
            "LineItems": [ { "Description": "Consulting", "Quantity": 1, "UnitPrice": 200.00, "Total": 200.00 } ],
            "ScanUid": "22222222-2222-2222-2222-222222222222"
        }
        """;

        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var tx = JsonSerializer.Deserialize<CapturedTransaction>(json, options);

        Assert.NotNull(tx);
        Assert.Equal(CapturedTransactionType.Revenue, tx.Type);
        Assert.Equal("Acme Corp", tx.SupplierOrCustomer);
        Assert.Equal(220.00m, tx.Total);
        Assert.Equal("22222222-2222-2222-2222-222222222222", tx.ScanUid);
        Assert.Single(tx.LineItems);
        Assert.Equal("Consulting", tx.LineItems[0].Description);
    }

    // The desktop matches the printed tax lines to a tax code, so their names on the wire must not drift.
    [Fact]
    public void TaxLines_RoundTripUnderTheirWireNames()
    {
        var original = NewTransaction();
        original.TaxLines = [new ArgoBooks.Core.Services.ScannedTaxLine("GST", 2.50m, 5m), new ArgoBooks.Core.Services.ScannedTaxLine("PST", 1.50m, null)];

        var json = JsonSerializer.Serialize(original);

        using (var doc = JsonDocument.Parse(json))
        {
            var first = doc.RootElement.GetProperty("taxLines")[0];
            Assert.Equal("GST", first.GetProperty("name").GetString());
            Assert.Equal(2.50m, first.GetProperty("amount").GetDecimal());
            Assert.Equal(5m, first.GetProperty("percent").GetDecimal());
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("taxLines")[1].GetProperty("percent").ValueKind);
        }

        var back = JsonSerializer.Deserialize<CapturedTransaction>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.Equal(original.TaxLines, back!.TaxLines);
    }

    // An older phone sends no tax lines and an older desktop must read a line-less payload as before.
    [Fact]
    public void APayloadWithoutTaxLines_LeavesTheFieldOut_AndReadsBackAsNull()
    {
        var json = JsonSerializer.Serialize(NewTransaction());

        Assert.DoesNotContain("\"taxLines\"", json);
        Assert.Null(JsonSerializer.Deserialize<CapturedTransaction>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!.TaxLines);
    }
}
