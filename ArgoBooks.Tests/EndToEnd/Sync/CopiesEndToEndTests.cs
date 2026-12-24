using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Mobile.V2;
using Xunit;

namespace ArgoBooks.Tests.EndToEnd.Sync;

/// <summary>More than one copy of the company file: old copies, restored backups, Save As and copies made in Explorer.</summary>
[Trait("Category", "E2E")]
public sealed class CopiesEndToEndTests(SyncServer server) : IClassFixture<SyncServer>
{
    [SyncE2EFact]
    public async Task ABackupCopy_NeitherUploadsOverTheNewerOne_NorBooksWhatItBooked_UntilTheUserMakesItReceive()
    {
        var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        HarnessDesktop? backup = null;
        try
        {
            await SyncE2E.PairAsync(desk, phone);
            var a = await SyncE2E.SendAsync(phone, phone.Expense(10m, description: "Before the backup"));
            await desk.RunAsync();
            var backupPath = Path.Combine(Path.GetDirectoryName(desk.FilePath)!, "Harbour Supplies backup.argo");
            File.Copy(desk.FilePath, backupPath);

            var b = await SyncE2E.SendAsync(phone, phone.Expense(20m, description: "After the backup"));
            await desk.RunAsync();
            await phone.RefreshAsync();
            var newerRevision = phone.Books.Snapshot!.Revision;
            var c = await SyncE2E.SendAsync(phone, phone.Expense(30m, description: "Waiting"));
            await desk.DisposeAsync();

            backup = await HarnessDesktop.OpenAsync(server, backupPath, desk.DeviceIdentity);
            var stopped = await backup.RunAsync();
            Assert.Equal(PhoneSyncStop.NotReceiver, stopped.Stopped);
            Assert.Equal(("Harbour Supplies.argo", desk.ComputerName), (stopped.Receiver!.FileName, stopped.Receiver.ComputerName));
            Assert.False(stopped.Uploaded);
            Assert.Null(stopped.Batch);
            Assert.Empty(backup.Faults.CallsTo("queue/pull"));
            Assert.Empty(backup.Faults.CallsTo("snapshot/put"));

            await phone.RefreshAsync();
            Assert.Equal(newerRevision, phone.Books.Snapshot!.Revision);
            Assert.Equal(1, phone.Status.ServerQueueCount);
            Assert.Equal(PendingState.Sent, phone.Item(c.Id).State);

            // The user chooses to carry on in the backup: it books only what still waits, never what the newer copy booked.
            Assert.NotNull(await backup.Sync.ClaimAsync(backup.Data));
            await backup.SaveAsync();
            var taken = await backup.RunAsync();
            Assert.Equal(PhoneSyncStop.None, taken.Stopped);
            Assert.True(taken.Uploaded);
            Assert.Equal((1, 0, 1), (backup.CopiesOf(a.Op!.OpId), backup.CopiesOf(b.Op!.OpId), backup.CopiesOf(c.Op!.OpId)));

            await phone.RefreshAsync();
            Assert.True(phone.Books.Snapshot!.Revision > newerRevision);
            Assert.Null(phone.Status.Problem);
            Assert.All(new[] { a, b, c }, item => Assert.Equal(PendingState.Booked, phone.Item(item.Id).State));
        }
        finally
        {
            await desk.DisposeAsync();
            if (backup != null)
                await backup.DisposeAsync();
        }
    }

    [SyncE2EFact]
    public async Task ACopyMadeWithSaveAs_TakesNothing_AndEveryItemLandsInTheOriginalOnce()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);
        var lineage = desk.Data.Settings.MobileSync.LineageId;

        var copyPath = Path.Combine(Path.GetDirectoryName(desk.FilePath)!, "Harbour Supplies 2027.argo");
        await desk.Manager.SaveCompanyAsAsync(copyPath);
        desk.Faults.ClearCalls();
        Assert.False(desk.Data.Settings.MobileSync.ReceiveOnThisCopy);
        await using var original = await HarnessDesktop.OpenAsync(server, desk.FilePath, desk.DeviceIdentity);
        Assert.True(original.Data.Settings.MobileSync.ReceiveOnThisCopy);

        var items = new List<PendingItem>();
        for (var round = 0; round < 3; round++)
        {
            items.Add(await SyncE2E.SendAsync(phone, phone.Expense(10m + round, description: $"Round {round} first")));
            items.Add(await SyncE2E.SendAsync(phone, phone.Expense(20m + round, description: $"Round {round} second")));

            // The copy runs first, as it would when the user works in it all day, and says which file receives.
            var copyRun = await desk.RunAsync();
            Assert.Equal(PhoneSyncStop.NotReceiver, copyRun.Stopped);
            Assert.Equal("Harbour Supplies.argo", copyRun.Receiver!.FileName);
            var originalRun = await original.RunAsync();
            Assert.Empty(originalRun.Errors);
            await desk.SaveAsync();
            await phone.RefreshAsync();
        }

        Assert.Empty(desk.Faults.CallsTo("queue/pull"));
        Assert.Empty(desk.Faults.CallsTo("snapshot/put"));
        Assert.All(items, item =>
        {
            Assert.Equal(1, original.CopiesOf(item.Op!.OpId));
            Assert.Equal(0, desk.CopiesOf(item.Op!.OpId));
            Assert.Equal(PendingState.Booked, phone.Item(item.Id).State);
        });
        Assert.Equal(lineage, phone.Books.Snapshot!.LineageId);
        Assert.False(phone.Status.CopyReplaced);
        Assert.Equal(0, phone.Status.ServerQueueCount);
    }

    [SyncE2EFact]
    public async Task TwoCopiesAtTheSameRevision_TakingTurns_OnlyTheReceivingOneBooks_AndTheOtherSaysWhereItemsGo()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);
        var copyPath = Path.Combine(Path.GetDirectoryName(desk.FilePath)!, "Harbour Supplies - Copy.argo");
        File.Copy(desk.FilePath, copyPath);
        await using var copy = await HarnessDesktop.OpenAsync(server, copyPath, HarnessDesktop.NewDeviceIdentity());

        var items = new List<PendingItem>();
        var stops = new List<PhoneSyncStop>();
        for (var round = 0; round < 4; round++)
        {
            items.Add(await SyncE2E.SendAsync(phone, phone.Expense(5m + round, description: $"Round {round}")));
            var (first, second) = round % 2 == 0 ? (desk, copy) : (copy, desk);
            stops.Add((await first.RunAsync()).Stopped);
            stops.Add((await second.RunAsync()).Stopped);

            // The user edits and saves both copies between runs.
            first.AddExpense(1m, $"Edit {round}", DateTime.Today);
            await first.SaveAsync();
            second.AddExpense(1m, $"Edit {round}", DateTime.Today);
            await second.SaveAsync();
            await phone.RefreshAsync();
        }

        foreach (var item in items)
        {
            Assert.Equal(1, desk.CopiesOf(item.Op!.OpId));
            Assert.Equal(0, copy.CopiesOf(item.Op!.OpId));
            Assert.Equal(PendingState.Booked, phone.Item(item.Id).State);
        }
        Assert.Equal(0, phone.Status.ServerQueueCount);
        Assert.Empty(copy.Faults.CallsTo("snapshot/put"));
        var copyRun = await copy.RunAsync();
        Assert.Equal(PhoneSyncStop.NotReceiver, copyRun.Stopped);
        Assert.Equal(("Harbour Supplies.argo", desk.ComputerName), (copyRun.Receiver!.FileName, copyRun.Receiver.ComputerName));
    }

    [SyncE2EFact]
    public async Task ASaveAsCopyThatBecomesTheWorkingFile_ReceivesOnceTheUserSaysSo_AndTheOriginalThenTakesNothing()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);
        var originalPath = desk.FilePath;
        await desk.Manager.SaveCompanyAsAsync(Path.Combine(Path.GetDirectoryName(desk.FilePath)!, "Harbour Supplies 2027.argo"));

        var a = await SyncE2E.SendAsync(phone, phone.Expense(12m, description: "Sent after the Save As"));
        var notice = await desk.RunAsync();
        Assert.Equal(PhoneSyncStop.NotReceiver, notice.Stopped);
        Assert.Equal("Harbour Supplies.argo", notice.Receiver!.FileName);

        Assert.Equal("Harbour Supplies.argo", PhoneReceiverLabelOf(await desk.Sync.ClaimAsync(desk.Data), desk)?.FileName);
        await desk.Manager.SaveSettingsNowOrLaterAsync();
        var claimed = await desk.RunAsync();
        Assert.Equal(PhoneSyncStop.None, claimed.Stopped);
        Assert.Equal(1, desk.CopiesOf(a.Op!.OpId));

        await using var original = await HarnessDesktop.OpenAsync(server, originalPath, desk.DeviceIdentity);
        var b = await SyncE2E.SendAsync(phone, phone.Expense(13m, description: "Sent while both are open"));
        var originalRun = await original.RunAsync();
        Assert.Equal(PhoneSyncStop.NotReceiver, originalRun.Stopped);
        Assert.Equal("Harbour Supplies 2027.argo", originalRun.Receiver!.FileName);
        await desk.RunAsync();

        Assert.Equal((1, 0), (desk.CopiesOf(b.Op!.OpId), original.CopiesOf(b.Op!.OpId)));
        Assert.Equal(0, original.CopiesOf(a.Op!.OpId));
        await phone.RefreshAsync();
        Assert.All(new[] { a, b }, item => Assert.Equal(PendingState.Booked, phone.Item(item.Id).State));
    }

    [SyncE2EFact]
    public async Task AFileMovedToAnotherFolder_IsNamed_AndReceivesOnlyOnceTheUserSaysSo()
    {
        var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        HarnessDesktop? moved = null;
        try
        {
            await SyncE2E.PairAsync(desk, phone);
            var item = await SyncE2E.SendAsync(phone, phone.Expense(14m, description: "Sent before the move"));
            var identity = desk.DeviceIdentity;
            var oldPath = desk.FilePath;
            await desk.DisposeAsync();
            var newPath = Path.Combine(TestTempFolder.New("argo-e2e-moved-"), "Harbour Supplies.argo");
            Directory.CreateDirectory(Path.GetDirectoryName(newPath)!);
            File.Move(oldPath, newPath);

            moved = await HarnessDesktop.OpenAsync(server, newPath, identity);
            var run = await moved.RunAsync();

            Assert.Equal(PhoneSyncStop.NotReceiver, run.Stopped);
            Assert.True(run.ReceiverMissingHere);
            Assert.Equal(oldPath, run.Receiver!.Path);
            Assert.Equal(0, moved.CopiesOf(item.Op!.OpId));
            Assert.Empty(moved.Faults.CallsTo("queue/pull"));

            Assert.NotNull(await moved.Sync.ClaimAsync(moved.Data));
            await moved.Manager.SaveSettingsNowOrLaterAsync();
            Assert.Equal(PhoneSyncStop.None, (await moved.RunAsync()).Stopped);
            Assert.Equal(1, moved.CopiesOf(item.Op!.OpId));
        }
        finally
        {
            await desk.DisposeAsync();
            if (moved != null)
                await moved.DisposeAsync();
        }
    }

    private static ArgoBooks.Shared.Sync.V2.PhoneReceiverLabel? PhoneReceiverLabelOf(ReceiverInfo? info, HarnessDesktop desk) =>
        ArgoBooks.Shared.Sync.V2.PhoneReceiverLabel.Open(info?.SealedLabel, desk.Data.Settings.MobileSync.SyncKeyBase64!, desk.CompanyUid);

    [SyncE2EFact]
    public async Task AnOlderDesktopUploadingItsSnapshot_DoesNotMakeTheNewOneUploadEveryRun()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);
        var revision = phone.Books.Snapshot!.Revision;

        // Argo Books 2.0.27 on the same computer: the older identity only, and a sync v1 snapshot.
        var older = new SyncService(desk.Http, server.BaseUrl)
        {
            AddLegacyIdentity = request => LicenseAuthHelper.AddAuthHeaders(request, null, desk.DeviceIdentity),
            OwnerSecretFor = _ => null
        };
        await older.UploadSnapshotAsync(desk.CompanyUid, Convert.ToBase64String(new byte[512]), null, CancellationToken.None);

        var first = await desk.RunAsync();
        var second = await desk.RunAsync();
        Assert.Empty(first.Errors);
        Assert.False(first.Uploaded);
        Assert.False(second.Uploaded);

        await phone.RefreshAsync();
        Assert.Null(phone.Status.Problem);
        Assert.Equal(revision, phone.Books.Snapshot!.Revision);
    }

    [SyncE2EFact]
    public async Task ARestartBeforeTheUploadHashIsSaved_UploadsTheSameBooksOnce_AndThePhoneShowsNothingNew()
    {
        var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        try
        {
            await SyncE2E.PairAsync(desk, phone);
            var shown = phone.Books.Snapshot!;

            desk = await desk.ReopenAsync();
            var run = await desk.RunAsync();
            var next = await desk.RunAsync();
            Assert.Empty(run.Errors);
            Assert.True(run.Uploaded);
            Assert.False(next.Uploaded);

            await phone.RefreshAsync();
            Assert.Equal((shown.LineageId, shown.Revision), (phone.Books.Snapshot!.LineageId, phone.Books.Snapshot.Revision));
            Assert.False(phone.Status.CopyReplaced);
            Assert.False(phone.Status.OlderCopy);
            Assert.Null(phone.Status.Problem);
        }
        finally
        {
            await desk.DisposeAsync();
        }
    }
}
