using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Mobile.V2.Engine;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Tests.EndToEnd.Sync;

/// <summary>Items made on the phone reaching the computer's books once, through outages, lost replies and crashes.</summary>
[Trait("Category", "E2E")]
public sealed class CaptureEndToEndTests(SyncServer server) : IClassFixture<SyncServer>
{
    [SyncE2EFact]
    public async Task AnItemSavedOffline_WaitsThroughARestart_AndIsBookedOnceTheServerIsBack()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);

        phone.Faults.Offline = true;
        var item = await phone.SaveAsync(phone.Expense(42.50m, description: "Printer paper"));
        Assert.Equal(PendingState.Ready, item.State);
        Assert.Equal(EngineText.Offline, phone.Status.Problem);

        await phone.RestartAsync();
        Assert.Equal(PendingState.Ready, phone.Item(item.Id).State);

        phone.Faults.Offline = false;
        await phone.RefreshAsync();
        Assert.Equal(PendingState.Sent, phone.Item(item.Id).State);

        var opId = item.Op!.OpId;
        var run = await desk.RunAsync();
        Assert.Empty(run.Errors);
        Assert.True(run.Saved);
        Assert.True(run.Uploaded);
        Assert.Single(run.Acknowledged);
        var expense = Assert.Single(desk.Data.Expenses, e => e.PhoneUid == opId);
        Assert.Equal(42.50m, expense.Total);

        await phone.RefreshAsync();
        var booked = phone.Item(item.Id);
        Assert.Equal(PendingState.Booked, booked.State);
        Assert.Equal(expense.Id, booked.Result?.RecordId);
        Assert.False(string.IsNullOrWhiteSpace(booked.Result?.RecordLabel));
        Assert.Contains(phone.Books.Snapshot!.AppliedOps, r => r.OpId == opId && r.Status == PhoneOpStatus.Booked);

        // The booking is in the file itself, not only in the open company.
        await using var reopened = await desk.ReopenAsync();
        Assert.Equal(1, reopened.CopiesOf(opId));
    }

    [SyncE2EFact]
    public async Task APushWhoseReplyIsLost_IsSentAgain_AndBookedOnce()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);

        phone.Faults.Add(Fault.LoseReply("queue/push"));
        var item = await phone.SaveAsync(phone.Expense(19.99m));
        Assert.NotEqual(PendingState.Sent, item.State);

        await phone.RefreshAsync();
        Assert.Equal(PendingState.Sent, phone.Item(item.Id).State);
        Assert.Equal(2, phone.Faults.CallsTo("queue/push").Count(c => c.ReachedServer));

        var opId = item.Op!.OpId;
        var run = await desk.RunAsync();
        Assert.Empty(run.Errors);
        Assert.Equal(1, desk.CopiesOf(opId));
        // The server keeps one row per op id, so the second push stored nothing new.
        Assert.Single(run.Acknowledged);

        var next = await desk.RunAsync();
        Assert.Null(next.Batch);

        await phone.RefreshAsync();
        Assert.Equal(PendingState.Booked, phone.Item(item.Id).State);
        Assert.Single(phone.Books.Pending, p => p.Op?.OpId == opId);
        Assert.Equal(0, phone.Status.ServerQueueCount);
    }

    [SyncE2EFact]
    public async Task AnAckThatNeverArrives_LeavesOneCopy_AfterTheComputerRestarts()
    {
        var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        try
        {
            await SyncE2E.PairAsync(desk, phone);
            var item = await SyncE2E.SendAsync(phone, phone.Expense(73.10m));
            var opId = item.Op!.OpId;

            desk.Faults.Add(Fault.Offline("queue/ack"));
            var run = await desk.RunAsync();
            Assert.True(run.Saved);
            Assert.Empty(run.Acknowledged);
            Assert.NotEmpty(run.Errors);

            desk = await desk.ReopenAsync();
            Assert.Equal(1, desk.CopiesOf(opId));
            var again = await desk.RunAsync();
            Assert.Empty(again.Errors);
            Assert.Single(again.Acknowledged);
            Assert.Equal(1, desk.CopiesOf(opId));

            await phone.RefreshAsync();
            Assert.Equal(PendingState.Booked, phone.Item(item.Id).State);
        }
        finally
        {
            await desk.DisposeAsync();
        }
    }

    [SyncE2EFact]
    public async Task AnAckWhoseReplyIsLost_LeavesOneCopy()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);
        var item = await SyncE2E.SendAsync(phone, phone.Expense(12.00m));

        desk.Faults.Add(Fault.LoseReply("queue/ack"));
        var run = await desk.RunAsync();
        Assert.True(run.Saved);
        var next = await desk.RunAsync();

        Assert.Equal(1, desk.CopiesOf(item.Op!.OpId));
        Assert.Null(next.Batch);
        await phone.RefreshAsync();
        Assert.Equal(PendingState.Booked, phone.Item(item.Id).State);
    }

    [SyncE2EFact]
    public async Task AComputerThatCrashesBetweenBookingAndSaving_BooksTheItemOnceWhenItOpensAgain()
    {
        var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        try
        {
            await SyncE2E.PairAsync(desk, phone);
            var item = await SyncE2E.SendAsync(phone, phone.Expense(55.55m));
            var opId = item.Op!.OpId;

            desk.SaveFails = true;
            var run = await desk.RunAsync();
            Assert.False(run.Saved);
            Assert.Empty(run.Acknowledged);
            Assert.False(run.Uploaded);
            Assert.Equal(1, desk.CopiesOf(opId));

            // The phone hears nothing booked while the computer holds the item unsaved.
            await phone.RefreshAsync();
            Assert.Equal(PendingState.Sent, phone.Item(item.Id).State);

            desk = await desk.ReopenAsync();
            Assert.Equal(0, desk.CopiesOf(opId));
            var again = await desk.RunAsync();
            Assert.Empty(again.Errors);
            Assert.Single(again.Acknowledged);
            Assert.Equal(1, desk.CopiesOf(opId));

            await phone.RefreshAsync();
            Assert.Equal(PendingState.Booked, phone.Item(item.Id).State);
        }
        finally
        {
            await desk.DisposeAsync();
        }
    }

    [SyncE2EFact]
    public async Task UnsavedEditsOnTheComputer_HoldBackThePhoneItems_AndQuittingWithoutSavingLosesNothing()
    {
        var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        try
        {
            await SyncE2E.PairAsync(desk, phone);
            var item = await SyncE2E.SendAsync(phone, phone.Expense(8.25m));
            var opId = item.Op!.OpId;

            desk.AddExpense(300m, "Desk chair", DateTime.Today);
            var run = await desk.RunAsync();
            Assert.Equal(PhoneSyncStop.UnsavedChanges, run.Stopped);
            Assert.False(run.Saved);
            Assert.Empty(run.Acknowledged);
            Assert.False(run.Uploaded);
            Assert.Equal(0, desk.CopiesOf(opId));

            await phone.RefreshAsync();
            Assert.Equal(PendingState.Sent, phone.Item(item.Id).State);
            Assert.Equal(1, phone.Status.ServerQueueCount);

            // The user quits without saving: the item is still on the server for the next run.
            desk = await desk.ReopenAsync();
            Assert.Equal(0, desk.CopiesOf(opId));
            var again = await desk.RunAsync();
            Assert.Single(again.Acknowledged);
            Assert.Equal(1, desk.CopiesOf(opId));

            await phone.RefreshAsync();
            Assert.Equal(PendingState.Booked, phone.Item(item.Id).State);
        }
        finally
        {
            await desk.DisposeAsync();
        }
    }

    [SyncE2EFact]
    public async Task UnsavedEditsOnTheComputer_AreAckedOnceTheUserSaves()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);
        var item = await SyncE2E.SendAsync(phone, phone.Expense(8.25m));

        desk.AddExpense(300m, "Desk chair", DateTime.Today);
        var first = await desk.RunAsync();
        Assert.Empty(first.Acknowledged);

        await desk.SaveAsync();
        var second = await desk.RunAsync();
        Assert.Single(second.Acknowledged);
        Assert.True(second.Uploaded);
        Assert.Equal(1, desk.CopiesOf(item.Op!.OpId));

        await phone.RefreshAsync();
        Assert.Equal(PendingState.Booked, phone.Item(item.Id).State);
    }

    [SyncE2EFact]
    public async Task AReceiptPhotoOfSeveralMegabytes_ArrivesBitForBit_AndThePhoneKeepsItUntilBooked()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);

        var expense = desk.AddExpense(129.99m, "Office chair", DateTime.Today.AddDays(-2));
        await desk.SaveAsync();
        Assert.True((await desk.RunAsync()).Uploaded);
        await phone.RefreshAsync();
        Assert.Contains(phone.Books.Snapshot!.Lists.Transactions, t => t.Id == expense.Id && !t.HasReceipt);

        // Upright, within the phone's size limits and under the computer's 4 MiB, so the phone sends the photo as it was taken.
        var photo = phone.Photo(1600, 2400, noisy: true, quality: 80);
        var photoBytes = await File.ReadAllBytesAsync(photo);
        Assert.InRange(photoBytes.Length, 2_000_000, 4 * 1024 * 1024);

        var op = phone.Books.CreateOp(PhoneOpKinds.ReceiptAttach,
            new ReceiptAttachData { TransactionId = expense.Id, TransactionKind = PhoneRecordKinds.Expense });
        var item = await SyncE2E.SendAsync(phone, op, photo);
        var kept = Assert.Single(item.Attachments);
        Assert.True(File.Exists(kept));
        Assert.True(phone.Faults.CallsTo("queue/push").Last().RequestLength > photoBytes.Length);

        // The computer can't save yet, so the phone still keeps the photo.
        desk.SaveFails = true;
        await desk.RunAsync();
        desk.SaveFails = false;
        await phone.RefreshAsync();
        Assert.Equal(PendingState.Sent, phone.Item(item.Id).State);
        Assert.True(File.Exists(kept));

        await desk.SaveAsync();
        var run = await desk.RunAsync();
        Assert.Empty(run.Errors);
        var receipt = Assert.Single(desk.Data.Receipts, r => r.PhoneUid == op.OpId);
        Assert.Equal(photoBytes, Convert.FromBase64String(receipt.FileData!));
        Assert.Equal(receipt.Id, desk.Data.Expenses.Single(e => e.Id == expense.Id).ReceiptId);

        await using (var reopened = await desk.ReopenAsync())
        {
            await reopened.Manager.EnsureReceiptsLoadedAsync();
            var saved = Assert.Single(reopened.Data.Receipts, r => r.PhoneUid == op.OpId);
            Assert.Equal(photoBytes, Convert.FromBase64String(saved.FileData!));
        }

        await phone.RefreshAsync();
        var booked = phone.Item(item.Id);
        Assert.Equal(PendingState.Booked, booked.State);
        Assert.Contains(phone.Books.Snapshot!.Lists.Transactions, t => t.Id == expense.Id && t.HasReceipt);
        Assert.True(File.Exists(kept));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(kept)!, ReceiptPreparer.PreparedPrefix + "*"));

        // A booked item is kept 30 days for its photo, then cleaned up.
        phone.Time.Advance(CompanyBooks.BookedKeptFor + TimeSpan.FromDays(1));
        await phone.RefreshAsync();
        Assert.Null(phone.Books.FindPending(item.Id));
        Assert.False(File.Exists(kept));
    }
}
