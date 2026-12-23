using System.Text.Json;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>Nothing from the phone is booked twice, and nothing that can't be booked is lost: it is held with its ciphertext.</summary>
public class ApplyHoldAndDedupeTests
{
    #region Duplicates

    [Fact]
    public void TheSameOpSentTwice_IsBookedOnce()
    {
        var data = ApplyKit.Company();
        var op = ApplyKit.Op(PhoneOpKinds.ExpenseAdd, ApplyKit.Purchase());

        // The server keeps every copy a phone resends, so the second one comes in under a new id.
        var batch = ApplyKit.Apply(data, ApplyKit.Item(1, op), ApplyKit.Item(2, op));
        var later = ApplyKit.Apply(data, ApplyKit.Item(3, op));

        Assert.Single(data.Expenses);
        Assert.Single(data.Receipts);
        Assert.Equal([PhoneItemOutcome.Booked, PhoneItemOutcome.Duplicate], batch.Items.Select(i => i.Outcome));
        Assert.Equal(PhoneItemOutcome.Duplicate, Assert.Single(later.Items).Outcome);
        Assert.True(later.Items[0].CanAcknowledge);
        Assert.False(later.Changed);
    }

    [Fact]
    public void AnOpWhoseRecordIsInTheBooksButNotNoted_IsNotBookedAgain_AndIsNoted()
    {
        var data = ApplyKit.Company();
        var op = ApplyKit.Op(PhoneOpKinds.ExpenseAdd, ApplyKit.Purchase());
        data.Expenses.Add(new Expense { Id = "PUR-2026-11-001", Date = new DateTime(2026, 11, 20), Total = 54m, PhoneUid = op.OpId });

        var batch = ApplyKit.Apply(data, ApplyKit.Item(1, op));

        Assert.Single(data.Expenses);
        Assert.Equal(PhoneItemOutcome.Duplicate, Assert.Single(batch.Items).Outcome);
        Assert.Contains(op.OpId, data.PhoneSync.AppliedOpIds);
        var result = Assert.Single(data.PhoneSync.RecentResults);
        Assert.Equal(PhoneOpStatus.Booked, result.Status);
        Assert.Equal("PUR-2026-11-001", result.RecordId);
        Assert.True(batch.Changed);
    }

    [Fact]
    public void AV1CaptureSentTwice_IsBookedOnce_EvenAfterItsScanIdLeftTheIngestedList()
    {
        var data = ApplyKit.Company();
        var capture = Capture("aaaaaaaa-1111-2222-3333-444444444444");

        ApplyKit.Apply(data, new PulledPhoneItem(1, ApplyKit.SealCapture(capture)));
        data.IngestedScanUids.Clear();
        data.PhoneSync.AppliedOpIds.Clear();
        var again = ApplyKit.Apply(data, new PulledPhoneItem(2, ApplyKit.SealCapture(capture)));

        Assert.Single(data.Expenses);
        Assert.Equal(PhoneItemOutcome.Duplicate, Assert.Single(again.Items).Outcome);
        Assert.Contains(capture.ScanUid, data.PhoneSync.AppliedOpIds);
    }

    [Fact]
    public void AV1CaptureAlreadyIngestedByAnOlderVersion_IsADuplicate()
    {
        var data = ApplyKit.Company();
        var capture = Capture("bbbbbbbb-1111-2222-3333-444444444444");
        data.IngestedScanUids.Add(capture.ScanUid);

        var batch = ApplyKit.Apply(data, new PulledPhoneItem(1, ApplyKit.SealCapture(capture)));

        Assert.Empty(data.Expenses);
        Assert.Equal(PhoneItemOutcome.Duplicate, Assert.Single(batch.Items).Outcome);
    }

    #endregion

    #region v1 captures

    [Fact]
    public void AV1Capture_BooksWhatTheCaptureIngestServiceBooks()
    {
        var data = ApplyKit.Company();
        var capture = Capture("cccccccc-1111-2222-3333-444444444444");

        var batch = ApplyKit.Apply(data, new PulledPhoneItem(4, ApplyKit.SealCapture(capture)));

        var twin = ApplyKit.Company();
        CaptureIngestService.Ingest(twin, capture, rateFor: ApplyKit.Rate);
        var expense = Assert.Single(data.Expenses);
        var expected = Assert.Single(twin.Expenses);
        Assert.Equal(expected.Id, expense.Id);
        Assert.Equal(expected.Total, expense.Total);
        Assert.Equal(expected.TaxAmount, expense.TaxAmount);
        Assert.Equal(expected.Amount, expense.Amount);
        Assert.Equal(capture.ScanUid, expense.PhoneUid);
        Assert.Equal(capture.ScanUid, Assert.Single(data.Receipts).PhoneUid);

        var applied = Assert.Single(batch.Items);
        Assert.Equal(PhoneItemOutcome.Booked, applied.Outcome);
        Assert.Equal(PhoneOpApplier.CaptureKind, applied.Kind);
        Assert.Equal(PhoneRecordKinds.Expense, applied.Result!.RecordKind);
        Assert.Contains(capture.ScanUid, data.PhoneSync.AppliedOpIds);
        Assert.Contains(capture.ScanUid, data.IngestedScanUids);
    }

    [Fact]
    public void AV1Trip_IsBookedAsATrip()
    {
        var data = ApplyKit.Company();
        var capture = new CapturedTransaction
        {
            ScanUid = "dddddddd-1111-2222-3333-444444444444",
            Trip = new CapturedTrip { Date = new DateTime(2026, 11, 4), WhereTo = "Bank", Purpose = "Deposit", Distance = 12.5m }
        };

        var batch = ApplyKit.Apply(data, new PulledPhoneItem(1, ApplyKit.SealCapture(capture)));

        var trip = Assert.Single(data.Trips);
        Assert.Equal(capture.ScanUid, trip.PhoneUid);
        Assert.Equal(PhoneOpKinds.TripAdd, Assert.Single(batch.Items).Kind);
    }

    [Fact]
    public void AV1CaptureThatCantBeBooked_IsHeld_BecauseTheOldPhoneForgetsWhatItSent()
    {
        var data = ApplyKit.Company();
        var capture = Capture("eeeeeeee-1111-2222-3333-444444444444");
        capture.Total = 0;

        var batch = ApplyKit.Apply(data, new PulledPhoneItem(1, ApplyKit.SealCapture(capture)));

        Assert.Empty(data.Expenses);
        Assert.Empty(data.Receipts);
        Assert.Equal(PhoneItemOutcome.Held, Assert.Single(batch.Items).Outcome);
        Assert.Equal(PhoneOpCodes.Invalid, Assert.Single(data.PhoneSync.Held).Reason);
    }

    private static CapturedTransaction Capture(string scanUid) => new()
    {
        Type = CapturedTransactionType.Expense,
        SupplierOrCustomer = "Office Depot",
        Date = new DateTime(2026, 6, 1),
        Total = 54.00m,
        Tax = 4.00m,
        LineItems = [new CapturedLineItem { Description = "Printer paper", Quantity = 2, UnitPrice = 25.00m, Total = 50.00m }],
        ImageBase64 = ApplyKit.Photo(),
        ScanUid = scanUid
    };

    #endregion

    #region Held items

    [Fact]
    public void ACorruptItem_IsHeldWithItsCiphertext()
    {
        var data = ApplyKit.Company();
        var good = ApplyKit.Seal(ApplyKit.Op(PhoneOpKinds.ExpenseAdd, ApplyKit.Purchase()));
        var damaged = good[..^8] + (good[^8] == 'A' ? 'B' : 'A') + good[^7..];

        var batch = ApplyKit.Apply(data, new PulledPhoneItem(5, damaged));

        Assert.Empty(data.Expenses);
        var applied = Assert.Single(batch.Items);
        Assert.Equal(PhoneItemOutcome.Held, applied.Outcome);
        Assert.True(applied.CanAcknowledge);
        var held = Assert.Single(data.PhoneSync.Held);
        Assert.Equal(damaged, held.Ciphertext);
        Assert.Equal(5, held.ServerId);
        Assert.Equal(PhoneOpCodes.DecryptFailed, held.Reason);
        Assert.False(string.IsNullOrWhiteSpace(held.Message));
        Assert.True(batch.Changed);
    }

    [Fact]
    public void AnItemSealedWithAnotherKey_IsHeld()
    {
        var data = ApplyKit.Company();
        var op = ApplyKit.Op(PhoneOpKinds.ExpenseAdd, ApplyKit.Purchase());

        ApplyKit.Apply(data, new PulledPhoneItem(1, ApplyKit.Seal(op, SyncCrypto.GenerateSyncKey())));

        var held = Assert.Single(data.PhoneSync.Held);
        Assert.Equal(PhoneOpCodes.DecryptFailed, held.Reason);
        Assert.Equal(op.OpId, held.OpId);
        Assert.Equal(PhoneOpStatus.Held, Assert.Single(data.PhoneSync.RecentResults).Status);
    }

    [Fact]
    public void AnUnknownKind_IsHeld_NotLost()
    {
        var data = ApplyKit.Company();
        var op = ApplyKit.Op("bill.add", new { total = 10 });

        var batch = ApplyKit.Apply(data, ApplyKit.Item(1, op));

        Assert.Equal(PhoneItemOutcome.Held, Assert.Single(batch.Items).Outcome);
        var held = Assert.Single(data.PhoneSync.Held);
        Assert.Equal(PhoneOpCodes.UnsupportedKind, held.Reason);
        Assert.Equal(PhoneOpApplier.NewerVersionMessage, held.Message);
        Assert.DoesNotContain(op.OpId, data.PhoneSync.AppliedOpIds);
    }

    [Fact]
    public void AnOpWithAFieldThisVersionDoesNotKnow_IsHeld_RatherThanBookedWithoutIt()
    {
        var data = ApplyKit.Company();
        var op = ApplyKit.Op(PhoneOpKinds.ExpenseAdd, ApplyKit.Purchase());
        var json = JsonSerializer.Serialize(op, SyncJson.Options);
        var newer = json.Replace("\"paymentMethod\":", "\"tip\":5,\"paymentMethod\":");
        Assert.NotEqual(json, newer);

        ApplyKit.Apply(data, new PulledPhoneItem(1, ApplyKit.SealJson(op.OpId, newer)));

        Assert.Empty(data.Expenses);
        Assert.Equal(PhoneOpCodes.UnsupportedKind, Assert.Single(data.PhoneSync.Held).Reason);
    }

    [Fact]
    public void AHeldItem_ArrivingAgain_IsADuplicate_AndARetryThatBooksTakesItOffTheHeldList()
    {
        var data = ApplyKit.Company();
        var op = ApplyKit.Op(PhoneOpKinds.ExpenseAdd, ApplyKit.Purchase());
        data.PhoneSync.Held.Add(new HeldPhoneItem
        {
            ServerId = 1, Ciphertext = ApplyKit.Seal(op), OpId = op.OpId, Reason = PhoneOpCodes.UnsupportedKind, FirstSeenAt = ApplyKit.Now, Attempts = 1
        });

        var resent = ApplyKit.Apply(data, ApplyKit.Item(2, op));
        Assert.Equal(PhoneItemOutcome.Duplicate, Assert.Single(resent.Items).Outcome);
        Assert.Empty(data.Expenses);

        var held = data.PhoneSync.Held.Single();
        var retry = ApplyKit.Applier(data).Apply([PhoneOpApplier.Reopen(held, ApplyKit.Key, ApplyKit.Uid)]);

        var applied = Assert.Single(retry.Items);
        Assert.Equal(PhoneItemOutcome.Booked, applied.Outcome);
        Assert.True(applied.IsRetry);
        Assert.False(applied.CanAcknowledge);
        Assert.Single(data.Expenses);
        Assert.Empty(data.PhoneSync.Held);
    }

    [Fact]
    public void ARetryThatStillCantBeBooked_StaysHeld_CountingTheAttempt()
    {
        var data = ApplyKit.Company();
        var op = ApplyKit.Op(PhoneOpKinds.InvoiceCreate, new InvoiceCreateData { CustomerId = "CUS-001", IssueDate = new DateOnly(2026, 11, 1) });
        ApplyKit.Apply(data, ApplyKit.Item(1, op));
        var held = Assert.Single(data.PhoneSync.Held);

        var retry = ApplyKit.Applier(data).Apply([PhoneOpApplier.Reopen(held, ApplyKit.Key, ApplyKit.Uid)]);

        Assert.Same(held, Assert.Single(data.PhoneSync.Held));
        Assert.Equal(2, held.Attempts);
        Assert.Equal(PhoneItemOutcome.Held, Assert.Single(retry.Items).Outcome);
        Assert.False(retry.Changed);
    }

    [Fact]
    public void DiscardingAHeldItem_DropsIt_AndTellsThePhone()
    {
        var data = ApplyKit.Company();
        var op = ApplyKit.Op("bill.add", new { total = 10 });
        ApplyKit.Apply(data, ApplyKit.Item(1, op));

        PhoneOpApplier.Discard(data, data.PhoneSync.Held.Single(), ApplyKit.Now);

        Assert.Empty(data.PhoneSync.Held);
        var result = data.PhoneSync.RecentResults.Last();
        Assert.Equal(op.OpId, result.OpId);
        Assert.Equal(PhoneOpStatus.Rejected, result.Status);
        Assert.Equal(PhoneOpApplier.DiscardedMessage, result.Message);
    }

    [Fact]
    public void AHeldItemDiscardedWhileARunWasOpeningIt_StaysDiscarded()
    {
        var data = ApplyKit.Company();
        var op = ApplyKit.Op(PhoneOpKinds.ExpenseAdd, ApplyKit.Purchase());
        var held = new HeldPhoneItem { ServerId = 1, Ciphertext = ApplyKit.Seal(op), OpId = op.OpId, Reason = PhoneOpCodes.Error, Attempts = 1 };
        data.PhoneSync.Held.Add(held);
        var reopened = PhoneOpApplier.Reopen(held, ApplyKit.Key, ApplyKit.Uid);

        PhoneOpApplier.Discard(data, held, ApplyKit.Now);
        var batch = ApplyKit.Applier(data).Apply([reopened]);

        Assert.Empty(data.Expenses);
        Assert.Empty(data.PhoneSync.Held);
        Assert.Equal(PhoneItemOutcome.Duplicate, Assert.Single(batch.Items).Outcome);
    }

    #endregion
}
