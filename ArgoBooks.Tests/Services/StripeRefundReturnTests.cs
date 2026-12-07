using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class StripeRefundReturnTests
{
    private static StripeChargeDetail Charge(string id, long gross, long refunded)
        => new(id, 1700000000, gross, 100, "usd", "Jane", "jane@x.com", "Premium Plan", 0, 0, refunded);

    [Fact]
    public void Refund_OfImportedCharge_CreatesReturnAgainstRevenue()
    {
        var data = new CompanyData();
        var importer = new StripeDetailImporter();
        importer.ImportCharges(data, [Charge("ch_1", 5000, 0)]);
        var revId = data.Revenues[0].Id;

        var made = importer.ApplyRefunds(data, [Charge("ch_1", 5000, 5000)]);

        Assert.Equal(1, made);
        var ret = Assert.Single(data.Returns);
        Assert.Equal(revId, ret.OriginalTransactionId);
        Assert.Equal(50.00m, ret.RefundAmount);
        Assert.DoesNotContain(data.Expenses, e => e.Description == "Stripe refund"); // no fallback expense
    }

    [Fact]
    public void Refund_NotDoubleRecorded()
    {
        var data = new CompanyData();
        var importer = new StripeDetailImporter();
        importer.ImportCharges(data, [Charge("ch_1", 5000, 0)]);

        importer.ApplyRefunds(data, [Charge("ch_1", 5000, 5000)]);
        importer.ApplyRefunds(data, [Charge("ch_1", 5000, 5000)]);

        Assert.Single(data.Returns);
    }

    [Fact]
    public void Refund_ZeroDecimalCurrency_IsNotDividedBy100()
    {
        var data = new CompanyData();
        var made = new StripeDetailImporter().ApplyRefunds(data,
            [new StripeChargeDetail("ch_old", 1700000000, 1000, 0, "jpy", null, null, "Tea", 0, 0, 1000)]);

        Assert.Equal(1, made);
        Assert.Equal(1000m, data.Expenses.Single().Total);
    }

    [Fact]
    public void Refund_OfImportedCharge_TakesTheMoneyOffOnTheDayItWasRefunded()
    {
        var data = new CompanyData();
        var importer = new StripeDetailImporter();
        importer.ImportCharges(data, [new StripeChargeDetail("ch_1", 1700000000, 5500, 0, "usd", "Jane", null, "Plan", 500, 0, 0)]);
        var refundedOn = DateTimeOffset.FromUnixTimeSeconds(1700090000).LocalDateTime;

        importer.ApplyRefunds(data,
            [new StripeChargeDetail("ch_1", 1700000000, 5500, 0, "usd", "Jane", null, "Plan", 500, 0, 5500)],
            [new StripeRefund("re_1", "ch_1", 5500, "usd", 1700090000)]);

        var ret = Assert.Single(data.Returns);
        var refund = Assert.Single(data.Payments);
        Assert.Equal(refundedOn, ret.ReturnDate);
        Assert.Equal(refund.Id, ret.RefundRecordId);
        Assert.True(refund.IsRefund);
        Assert.Equal(-55.00m, refund.Amount);
        Assert.Equal(5.00m, refund.RefundTaxAmount);
        Assert.Equal(refundedOn, refund.Date);
        Assert.Equal(55.00m, RefundAggregator.GetRefundedInDateRangeUSD(data.Payments, refundedOn.Date, refundedOn.Date.AddDays(1)));
    }

    [Fact]
    public void LaterRefund_TakesTheMoneyOff()
    {
        var data = new CompanyData();
        var importer = new StripeDetailImporter();
        importer.ImportCharges(data, [Charge("ch_1", 5000, 0)]);

        importer.ApplyLaterRefunds(data, [new StripeRefund("re_1", "ch_1", 2000, "usd", 1700090000)]);

        var refund = Assert.Single(data.Payments);
        Assert.Equal(-20.00m, refund.Amount);
        Assert.Equal(refund.Id, data.Returns.Single().RefundRecordId);
    }

    [Fact]
    public void UndoingTheSync_TakesTheRefundOut_AndRedoPutsItBack()
    {
        var data = new CompanyData();
        var svc = new StripeSyncService(new StripeApiClient(new HttpClient()));
        var creation = svc.ImportPreview(data, new StripeSyncPreview([Charge("ch_1", 5000, 5000)], "ch_1", [], [], null, []));
        Assert.Single(data.Payments);

        creation.Undo(data);
        Assert.Empty(data.Payments);

        creation.Redo(data);
        var refund = Assert.Single(data.Payments);
        Assert.Equal(refund.Id, data.Returns.Single().RefundRecordId);
    }

    [Fact]
    public void OpeningACompany_RecordsTheRefundOfAnImportedReturnOnce()
    {
        var data = new CompanyData();
        new StripeDetailImporter().ImportCharges(data, [Charge("ch_1", 5000, 0), Charge("ch_2", 3000, 0)]);
        data.Returns.Add(new Return
        {
            Id = "RET-001", OriginalTransactionId = data.Revenues[0].Id, ReturnType = "Customer",
            ReturnDate = new DateTime(2023, 11, 20), RefundAmount = 50m, Status = ReturnStatus.Completed
        });
        data.Returns.Add(new Return
        {
            Id = "RET-002", OriginalTransactionId = data.Revenues[1].Id, ReturnType = "Customer",
            ReturnDate = new DateTime(2023, 11, 20), RefundAmount = 30m, Status = ReturnStatus.Completed,
            Items = [new ReturnItem { ProductId = "PRD-1", Quantity = 1 }]
        });

        CompanyManager.RecordImportedRefundsIfNeeded(data);
        CompanyManager.RecordImportedRefundsIfNeeded(data);

        var refund = Assert.Single(data.Payments);
        Assert.Equal(-50m, refund.Amount);
        Assert.Equal(new DateTime(2023, 11, 20), refund.Date);
        Assert.Equal(refund.Id, data.Returns[0].RefundRecordId);
    }

    [Fact]
    public void Refund_OfUnimportedCharge_FallsBackToExpense()
    {
        var data = new CompanyData();
        var made = new StripeDetailImporter().ApplyRefunds(data, [Charge("ch_old", 5000, 5000)]);

        Assert.Equal(1, made);
        Assert.Empty(data.Returns);
        Assert.Single(data.Expenses);
        Assert.Equal(50.00m, data.Expenses[0].Total);
    }
}
