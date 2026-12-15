using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Integrations;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Stripe and Argo API previews leave out items dated in a filed sales tax period.</summary>
public class StripeFiledPeriodTests
{
    private static CompanyData BooksWithJanuaryFiled()
    {
        var data = new CompanyData();
        data.Settings.Integrations.Stripe.LastRefundCursor = "refund-before";
        data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Monthly,
            PeriodStart = new DateTime(2026, 1, 1), PeriodEnd = new DateTime(2026, 1, 31), DueDate = new DateTime(2026, 2, 28),
            Currency = "USD"
        });
        return data;
    }

    private static long Unix(DateTime local) => new DateTimeOffset(local).ToUnixTimeSeconds();

    private static StripeChargeDetail Charge(string id, DateTime date) =>
        new(id, Unix(date), 1000, 30, "USD", null, null, "Widget", 0, 0, 0);

    [Fact]
    public void Stripe_WithoutFiledPeriods_LeavesFiledChargesOut_AndKeepsThemPending()
    {
        var data = BooksWithJanuaryFiled();
        var preview = new StripeSyncPreview(
            [Charge("ch_filed", new DateTime(2026, 1, 15, 12, 0, 0)), Charge("ch_open", new DateTime(2026, 2, 15, 12, 0, 0))],
            "cursor", [], [], "refund-after", []);

        var kept = preview.WithoutFiledPeriods(data, out var leftOut);

        Assert.Equal(1, leftOut);
        Assert.Equal("ch_open", Assert.Single(kept.Charges).ChargeId);
        Assert.Equal(["ch_filed"], kept.PendingChargeIds);
    }

    [Fact]
    public void Stripe_WithoutFiledPeriods_HoldsRefundCursor_WhenARefundIsLeftOut()
    {
        var data = BooksWithJanuaryFiled();
        var refund = new StripeRefund("re_1", "ch_old", 500, "USD", Unix(new DateTime(2026, 1, 20, 12, 0, 0)));
        var preview = new StripeSyncPreview([], "cursor", [], [refund], "refund-after", []);

        var kept = preview.WithoutFiledPeriods(data, out var leftOut);

        Assert.Equal(1, leftOut);
        Assert.Empty(kept.LaterRefunds);
        Assert.Equal("refund-before", kept.NewRefundCursor);
    }

    [Fact]
    public void ArgoApi_WithoutFiledPeriods_LeavesFiledItemsOut_AndCountsThem()
    {
        var data = BooksWithJanuaryFiled();
        var state = new ArgoImportState("pending", null, null, null);
        ArgoRevenue Sale(string id, string on) =>
            new(id, "Order", 1000, "USD", 0, 0, 0, on, null, null, null, null, null, null, state);
        var preview = new ArgoApiSyncPreview([], [], [], [], [], [Sale("a", "2026-01-15"), Sale("b", "2026-02-15")], [],
            new Dictionary<string, ArgoExternalRef>());

        var kept = preview.WithoutFiledPeriods(data, out var leftOut);

        Assert.Equal(1, leftOut);
        Assert.Equal("b", Assert.Single(kept.Revenue).Id);
    }
}
