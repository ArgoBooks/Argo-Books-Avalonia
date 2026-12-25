using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>A phone's discards and edits reach the books as the user left them, and anything the books can't be sure of is held for a look.</summary>
public class ApplyEditsAndCancelsTests
{
    private static PhoneOp Expense(TransactionAddData? data = null) => ApplyKit.Op(PhoneOpKinds.ExpenseAdd, data ?? ApplyKit.Purchase());

    private static PhoneOp CancelOf(params string[] opIds) => ApplyKit.Op(PhoneOpKinds.OpCancel, new OpCancelData { OpIds = [.. opIds] });

    private static PhoneOp EditOf(PhoneOp earlier, TransactionAddData data)
    {
        var edit = Expense(data);
        edit.Replaces = [earlier.OpId];
        return edit;
    }

    private static TransactionAddData HeldPurchase()
    {
        var purchase = ApplyKit.Purchase();
        purchase.Tax = purchase.Total;
        return purchase;
    }

    #region Cancels

    [Fact]
    public void ACancel_DropsTheHeldItem_AndALateCopyIsNeverBooked()
    {
        var data = ApplyKit.Company();
        var op = Expense(HeldPurchase());
        ApplyKit.Apply(data, ApplyKit.Item(1, op));
        Assert.Single(data.PhoneSync.Held);

        var batch = ApplyKit.Apply(data, ApplyKit.Item(2, CancelOf(op.OpId)));
        var late = ApplyKit.Apply(data, ApplyKit.Item(3, op));

        Assert.Empty(data.PhoneSync.Held);
        Assert.Empty(data.Expenses);
        Assert.Equal(PhoneItemOutcome.Booked, Assert.Single(batch.Items).Outcome);
        Assert.Equal(PhoneItemOutcome.Rejected, Assert.Single(late.Items).Outcome);
        var result = data.PhoneSync.RecentResults.Single(r => r.OpId == op.OpId);
        Assert.Equal((PhoneOpStatus.Rejected, PhoneOpCodes.Cancelled), (result.Status, result.Code));
    }

    [Fact]
    public void ACancelAndItsItemInTheSameRun_BooksNothing_WhicheverComesFirst()
    {
        var data = ApplyKit.Company();
        var op = Expense();

        ApplyKit.Apply(data, ApplyKit.Item(1, op), ApplyKit.Item(2, CancelOf(op.OpId)));

        Assert.Empty(data.Expenses);
        Assert.Equal(PhoneOpCodes.Cancelled, data.PhoneSync.RecentResults.Single(r => r.OpId == op.OpId).Code);
    }

    [Fact]
    public void ACancelOfAnItemAlreadyBooked_KeepsTheRecord_AndSaysItIsAlreadyBooked()
    {
        var data = ApplyKit.Company();
        var op = Expense();
        ApplyKit.Apply(data, ApplyKit.Item(1, op));
        var cancel = CancelOf(op.OpId);

        ApplyKit.Apply(data, ApplyKit.Item(2, cancel));

        Assert.Single(data.Expenses);
        var result = data.PhoneSync.RecentResults.Single(r => r.OpId == cancel.OpId);
        Assert.Equal((PhoneOpStatus.Rejected, PhoneOpCodes.Conflict), (result.Status, result.Code));
        Assert.Equal(PhoneOpApplier.AlreadyBookedMessage, result.Message);
        Assert.Equal(PhoneRecordKinds.Expense, result.RecordKind);
        Assert.Equal(PhoneOpStatus.Booked, data.PhoneSync.RecentResults.Single(r => r.OpId == op.OpId).Status);
    }

    #endregion

    #region Edits

    [Fact]
    public void AnEditOfAHeldItem_TakesItsPlace_AndOnlyTheEditIsBooked()
    {
        var data = ApplyKit.Company();
        var original = Expense(HeldPurchase());
        ApplyKit.Apply(data, ApplyKit.Item(1, original));
        var edit = EditOf(original, ApplyKit.Purchase());

        ApplyKit.Apply(data, ApplyKit.Item(2, edit));
        var late = ApplyKit.Apply(data, ApplyKit.Item(3, original));

        var expense = Assert.Single(data.Expenses);
        Assert.Equal(edit.OpId, expense.PhoneUid);
        Assert.Empty(data.PhoneSync.Held);
        Assert.Equal(PhoneItemOutcome.Rejected, Assert.Single(late.Items).Outcome);
        Assert.Equal(PhoneOpCodes.Replaced, data.PhoneSync.RecentResults.Single(r => r.OpId == original.OpId).Code);
        Assert.Equal(PhoneOpStatus.Booked, data.PhoneSync.RecentResults.Single(r => r.OpId == edit.OpId).Status);
    }

    [Fact]
    public void AnEditThatArrivesWithItsOriginal_BooksOnlyTheEdit()
    {
        var data = ApplyKit.Company();
        var original = Expense();
        var changed = ApplyKit.Purchase();
        changed.Description = "Toner";
        var edit = EditOf(original, changed);

        ApplyKit.Apply(data, ApplyKit.Item(1, original), ApplyKit.Item(2, edit));

        var expense = Assert.Single(data.Expenses);
        Assert.Equal(edit.OpId, expense.PhoneUid);
        Assert.Equal("Toner", expense.Description);
    }

    [Fact]
    public void AnEditOfAnItemAlreadyBooked_IsNotBooked_AndTheFirstVersionStays()
    {
        var data = ApplyKit.Company();
        var original = Expense();
        ApplyKit.Apply(data, ApplyKit.Item(1, original));
        var edit = EditOf(original, ApplyKit.Purchase());

        ApplyKit.Apply(data, ApplyKit.Item(2, edit));

        Assert.Equal(original.OpId, Assert.Single(data.Expenses).PhoneUid);
        var result = data.PhoneSync.RecentResults.Single(r => r.OpId == edit.OpId);
        Assert.Equal((PhoneOpStatus.Rejected, PhoneOpCodes.Conflict), (result.Status, result.Code));
    }

    #endregion

    #region Rejections and results

    [Fact]
    public void AnOpRefusedOnce_IsRefusedTheSameWayAgain_EvenAfterItsResultWasTrimmed()
    {
        var data = ApplyKit.Company();
        var pay = ApplyKit.Op(PhoneOpKinds.PaymentRecord, new PaymentRecordData { InvoiceId = "INV-9", Date = new DateOnly(2026, 11, 25), Amount = 10m });
        ApplyKit.Apply(data, ApplyKit.Item(1, pay));
        data.PhoneSync.RecentResults.Clear();
        data.Invoices.Add(new Invoice
        {
            Id = "INV-9", InvoiceNumber = "#9", CustomerId = "CUS-001", Total = 100m, Balance = 100m, TotalUSD = 100m, Status = InvoiceStatus.Sent,
            IssueDate = new DateTime(2026, 11, 1), DueDate = new DateTime(2026, 12, 1)
        });

        var again = ApplyKit.Apply(data, ApplyKit.Item(2, pay));

        Assert.Empty(data.Payments);
        Assert.Equal(PhoneItemOutcome.Rejected, Assert.Single(again.Items).Outcome);
        Assert.Equal(PhoneOpCodes.NotFound, Assert.Single(data.PhoneSync.RecentResults).Code);
    }

    [Fact]
    public void ARunWithMoreThan500Rejections_KeepsEveryResultForThePhone()
    {
        var state = new PhoneSyncState();
        for (var i = 0; i < 1200; i++)
            state.AddResult(new PhoneOpResult { OpId = $"op-{i}", Status = PhoneOpStatus.Rejected, At = ApplyKit.Now }, ApplyKit.Now);

        Assert.Equal(1200, state.RecentResults.Count);
    }

    [Fact]
    public void BookingsThePhoneFindsInTheLists_KeepTheNewest500_WithoutPushingOutOtherResults()
    {
        var state = new PhoneSyncState();
        state.AddResult(new PhoneOpResult { OpId = "rejected", Status = PhoneOpStatus.Rejected, At = ApplyKit.Now }, ApplyKit.Now);
        for (var i = 0; i < 600; i++)
            state.AddResult(new PhoneOpResult { OpId = $"booked-{i}", Status = PhoneOpStatus.Booked, At = ApplyKit.Now }, ApplyKit.Now, listed: true);

        Assert.Equal(501, state.RecentResults.Count);
        Assert.Contains(state.RecentResults, r => r.OpId == "rejected");
        Assert.DoesNotContain(state.RecentResults, r => r.OpId == "booked-99");
        Assert.Contains(state.RecentResults, r => r.OpId == "booked-100");
    }

    #endregion

    #region Held for a look

    [Fact]
    public void TaxAsLargeAsTheTotal_IsHeldToCheckTheTax()
    {
        var data = ApplyKit.Company();

        var batch = ApplyKit.Apply(data, ApplyKit.Item(1, Expense(HeldPurchase())));

        Assert.Empty(data.Expenses);
        Assert.Equal(PhoneItemOutcome.Held, Assert.Single(batch.Items).Outcome);
        Assert.Equal(PhoneOpCodes.CheckTax, Assert.Single(data.PhoneSync.Held).Reason);
    }

    [Fact]
    public void AnOpMadeFromAnotherCopy_ThatNamesARecordById_IsHeld_AndOneThatNamesNoneIsBooked()
    {
        var data = ApplyKit.Company();
        data.Settings.MobileSync.LineageId = "lineage-here";
        data.Suppliers.Add(new Supplier { Id = "SUP-001", Name = "Office Depot" });
        var named = ApplyKit.Purchase();
        named.CounterpartyId = "SUP-001";
        var byId = PhoneOp.Create(PhoneOpKinds.ExpenseAdd, named, "device-1", "2.0.0", 3, "lineage-elsewhere");
        var byName = PhoneOp.Create(PhoneOpKinds.ExpenseAdd, ApplyKit.Purchase("Staples"), "device-1", "2.0.0", 3, "lineage-elsewhere");

        ApplyKit.Apply(data, ApplyKit.Item(1, byId), ApplyKit.Item(2, byName));

        Assert.Equal(byName.OpId, Assert.Single(data.Expenses).PhoneUid);
        Assert.Equal(PhoneOpCodes.OtherCopy, Assert.Single(data.PhoneSync.Held).Reason);
    }

    [Fact]
    public void APayment_OnAnInvoiceThatChangedSinceThePhoneSawIt_IsHeld_AndTwoOnAnUnchangedInvoiceBothBook()
    {
        var data = ApplyKit.Company();
        var invoice = new Invoice
        {
            Id = "INV-1", InvoiceNumber = "#1", CustomerId = "CUS-001", Total = 500m, Balance = 500m, TotalUSD = 500m, Status = InvoiceStatus.Sent,
            IssueDate = new DateTime(2026, 11, 1), DueDate = new DateTime(2026, 12, 1)
        };
        data.Invoices.Add(invoice);
        var seen = SnapshotBuilderV2.InvoiceRevision(invoice);
        PhoneOp Pay(decimal amount, string revision) => ApplyKit.Op(PhoneOpKinds.PaymentRecord, new PaymentRecordData
        {
            InvoiceId = "INV-1", Date = new DateOnly(2026, 11, 25), Amount = amount, InvoiceRevision = revision
        });

        ApplyKit.Apply(data, ApplyKit.Item(1, Pay(100m, seen)), ApplyKit.Item(2, Pay(50m, seen)));
        invoice.CustomerId = "CUS-002";
        ApplyKit.Apply(data, ApplyKit.Item(3, Pay(25m, seen)));

        Assert.Equal(2, data.Payments.Count);
        Assert.Equal(PhoneOpCodes.InvoiceChanged, Assert.Single(data.PhoneSync.Held).Reason);
    }

    [Fact]
    public void AReminderThatWasntSent_IsRefused_SoThePhoneShowsItFailed()
    {
        var data = ApplyKit.Company();
        data.Invoices.Add(new Invoice
        {
            Id = "INV-1", InvoiceNumber = "#1", CustomerId = "CUS-001", Total = 500m, Balance = 500m, TotalUSD = 500m, Status = InvoiceStatus.Sent,
            IssueDate = new DateTime(2026, 11, 1), DueDate = new DateTime(2026, 12, 1)
        });
        var applier = ApplyKit.Applier(data, new FailingSends());
        var remind = ApplyKit.Op(PhoneOpKinds.InvoiceRemind, new InvoiceRemindData { InvoiceId = "INV-1" });
        var batch = ApplyKit.Apply(applier, ApplyKit.Item(1, remind));

        applier.CompleteSend(batch, Assert.Single(batch.Sends),
            new PhoneOpResult { Status = PhoneOpStatus.Booked, Code = PhoneOpCodes.SendFailed, Message = "The reminder for invoice #1 wasn't sent." });

        var result = data.PhoneSync.RecentResults.Single(r => r.OpId == remind.OpId);
        Assert.Equal((PhoneOpStatus.Rejected, PhoneOpCodes.SendFailed), (result.Status, result.Code));
    }

    private sealed class FailingSends : IPhoneInvoiceHandler
    {
        public PhoneOpResult Create(Core.Data.CompanyData data, PhoneOp op, InvoiceCreateData payload) => throw new NotSupportedException();

        public Task<PhoneOpResult> SendAsync(Core.Data.CompanyData data, string invoiceId, string? sendTo, string? message, bool reminder,
            CancellationToken ct, string? sendKey = null, string? shownTo = null) => throw new NotSupportedException();
    }

    #endregion

    #region Tax numbers

    [Fact]
    public void AScannedTaxNumber_NeverGoesIntoNotes_AndFillsOnlyASupplierWithoutOne()
    {
        var data = ApplyKit.Company();
        data.Suppliers.Add(new Supplier { Id = "SUP-001", Name = "Office Depot" });
        data.Suppliers.Add(new Supplier { Id = "SUP-002", Name = "Staples", TaxNumber = "KEEP-1" });
        TransactionAddData Scan(string supplierId, string taxNumber)
        {
            var scan = ApplyKit.Purchase();
            scan.CounterpartyId = supplierId;
            scan.SupplierTaxNumber = taxNumber;
            return scan;
        }

        var fresh = Scan("SUP-001", "123456789RT0001");
        var other = Scan("SUP-002", "987654321RT0001");
        var unknown = ApplyKit.Purchase("Corner Store");
        unknown.SupplierTaxNumber = "555555555RT0001";
        ApplyKit.Apply(data, ApplyKit.Item(1, Expense(fresh)), ApplyKit.Item(2, Expense(other)), ApplyKit.Item(3, Expense(unknown)));

        Assert.Equal(3, data.Expenses.Count);
        Assert.All(data.Expenses, e => Assert.DoesNotContain("RT0001", e.Notes));
        Assert.Equal("123456789RT0001", data.GetSupplier("SUP-001")!.TaxNumber);
        Assert.Equal("KEEP-1", data.GetSupplier("SUP-002")!.TaxNumber);
        Assert.Equal("555555555RT0001", data.Suppliers.Single(s => s.Name == "Corner Store").TaxNumber);
    }

    #endregion
}
