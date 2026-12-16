using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Sync;
using Xunit;

namespace ArgoBooks.Tests.Services.Sync;

/// <summary>
/// Tests for <see cref="SnapshotBuilder"/>, the read-model projector that turns
/// <see cref="CompanyData"/> into the small <see cref="MobileSnapshot"/> DTO the
/// phone renders read-only.
/// </summary>
public class SnapshotBuilderTests
{
    [Fact]
    public void Build_computes_money_in_out_profit()
    {
        var data = new CompanyData();

        // Two revenues totalling 100 (real Revenue model: Total is the gross amount,
        // PaymentStatus defaults to Paid so both count as collected).
        data.Revenues.Add(new Revenue
        {
            Id = "REV-1",
            Date = new DateTime(2026, 1, 1),
            Description = "Consulting",
            Total = 60m
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-2",
            Date = new DateTime(2026, 1, 2),
            Description = "Retainer",
            Total = 40m
        });

        // One expense totalling 40 (real Expense model: Total is the gross amount).
        data.Expenses.Add(new Expense
        {
            Id = "EXP-1",
            Date = new DateTime(2026, 1, 3),
            Description = "Office supplies",
            Total = 40m
        });

        var snap = SnapshotBuilder.Build(data);

        Assert.Equal(100m, snap.Dashboard.MoneyIn);
        Assert.Equal(40m, snap.Dashboard.MoneyOut);
        Assert.Equal(60m, snap.Dashboard.Profit);
    }

    // The phone's monthly chart sits under the Money In and Money Out cards, so it counts only money that moved, the way they do.
    [Fact]
    public void Build_monthly_cash_flow_counts_what_the_cards_count()
    {
        var data = new CompanyData();
        data.Revenues.Add(new Revenue { Id = "REV-1", Date = new DateTime(2026, 1, 5), Total = 100m });
        data.Revenues.Add(new Revenue { Id = "REV-2", Date = new DateTime(2026, 1, 10), Total = 50m, PaymentStatus = RevenuePaymentStatus.Pending });
        data.Expenses.Add(new Expense { Id = "EXP-1", Date = new DateTime(2026, 1, 3), Total = 40m });
        data.Expenses.Add(new Expense { Id = "EXP-2", Date = new DateTime(2026, 2, 2), Total = 30m, DueDate = new DateTime(2026, 3, 2) });

        var snap = SnapshotBuilder.Build(data);

        var month = Assert.Single(snap.MonthlyCashFlow);
        Assert.Equal(("2026-01", 100m, 40m), (month.Month, month.MoneyIn, month.MoneyOut));
        Assert.Equal(snap.Dashboard.MoneyIn, snap.MonthlyCashFlow.Sum(m => m.MoneyIn));
        Assert.Equal(snap.Dashboard.MoneyOut, snap.MonthlyCashFlow.Sum(m => m.MoneyOut));
    }

    // The phone shows the status every desktop screen shows (docs/Calculations.md §6), never the saved one.
    [Fact]
    public void Build_invoice_rows_show_the_displayed_status()
    {
        var data = new CompanyData();
        data.Invoices.Add(new Invoice
        {
            Id = "INV-1", InvoiceNumber = "#INV-1", IssueDate = DateTime.Today.AddDays(-40),
            DueDate = DateTime.Today.AddDays(-10), Total = 100m, Balance = 100m, Status = InvoiceStatus.Sent
        });
        data.Invoices.Add(new Invoice
        {
            Id = "INV-2", InvoiceNumber = "#INV-2", IssueDate = DateTime.Today.AddDays(-5),
            DueDate = DateTime.Today.AddDays(20), Total = 100m, Balance = 100m, Status = InvoiceStatus.Overdue
        });
        data.Invoices.Add(new Invoice
        {
            Id = "INV-3", InvoiceNumber = "#INV-3", IssueDate = DateTime.Today.AddDays(-50),
            DueDate = DateTime.Today.AddDays(-20), Total = 100m, AmountPaid = 100m, AmountRefunded = 40m,
            Status = InvoiceStatus.Paid
        });

        var rows = SnapshotBuilder.Build(data).Invoices.ToDictionary(r => r.Title, r => r.Subtitle);

        Assert.Equal("Overdue", rows["#INV-1"]);
        Assert.Equal("Sent", rows["#INV-2"]);
        Assert.Equal("Partially Refunded", rows["#INV-3"]);
    }

    [Fact]
    public void Serialize_roundtrips_via_json()
    {
        var snap = SnapshotBuilder.Build(new CompanyData());
        var bytes = SnapshotBuilder.Serialize(snap);

        Assert.NotEmpty(bytes);
    }

    // The phone offers "Add trip" only when the snapshot carries mileage, and shows the distance in this unit.
    [Theory]
    [InlineData("United States", "miles")]
    [InlineData("Canada", "km")]
    public void Snapshot_OffersTripsWithTheUnit(string country, string unit)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;

        var back = JsonSerializer.Deserialize<MobileSnapshot>(SnapshotBuilder.Serialize(SnapshotBuilder.Build(data)));

        Assert.NotNull(back);
        Assert.NotNull(back.Mileage);
        Assert.Equal(unit, back.Mileage.Unit);
    }

    [Fact]
    public void OldSnapshotJson_OffersNoTrips()
    {
        const string json = """{"dashboard":{"moneyIn":10,"moneyOut":4,"profit":6,"profitMargin":0.6},"expenses":[],"generatedAt":"2026-01-01T00:00:00Z"}""";

        var snapshot = JsonSerializer.Deserialize<MobileSnapshot>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(snapshot);
        Assert.Equal(10m, snapshot.Dashboard.MoneyIn);
        Assert.Null(snapshot.Mileage);
    }
}
