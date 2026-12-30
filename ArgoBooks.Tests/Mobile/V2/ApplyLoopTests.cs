using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>The sync loop deletes nothing from the server until the company file holds it, and an older copy of the file takes nothing.</summary>
public class ApplyLoopTests
{
    private readonly CompanyData _data = ApplyKit.Company();
    private readonly FakeSyncTransport _server = new();
    private readonly FakeSyncHost _host;
    private readonly FakeSnapshotSource _snapshots = new();
    private IPhoneInvoiceHandler _invoices = new HeldPhoneInvoiceHandler();
    private readonly DesktopPhoneSync _sync;

    public ApplyLoopTests()
    {
        _host = new FakeSyncHost(_data, _server);
        _sync = new DesktopPhoneSync(_server, _host, () => _invoices, () => _snapshots);
    }

    private Task<PhoneSyncRun> RunAsync(bool retryHeld = false) => _sync.RunAsync(_data, new PhoneSyncOptions { RetryHeld = retryHeld });

    private PhoneOp Queue(long id, PhoneOp? op = null)
    {
        op ??= ApplyKit.Op(PhoneOpKinds.ExpenseAdd, ApplyKit.Purchase("Supplier " + id));
        _server.Push(id, ApplyKit.Seal(op));
        return op;
    }

    [Fact]
    public async Task BookedItems_AreAcknowledgedOnlyAfterTheSaveThatHoldsThem()
    {
        Queue(1);
        Queue(2);

        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.None, run.Stopped);
        Assert.Equal(2, _data.Expenses.Count);
        Assert.True(run.Saved);
        Assert.Equal([1L, 2L], _server.Acked);
        Assert.True(_server.Calls.IndexOf("save") < _server.Calls.IndexOf("ack:1,2"));
        Assert.True(run.Uploaded);
        Assert.True(_server.Calls.IndexOf("ack:1,2") < _server.Calls.IndexOf("upload"));
        Assert.Empty(run.Errors);
    }

    [Fact]
    public async Task TheStoredIdentity_IsSealedOffTheCallersThread()
    {
        var path = Path.Combine(Path.GetTempPath(), "argo-identities-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var sync = new DesktopPhoneSync(_server, _host, () => _invoices, () => _snapshots, identities: new PhoneIdentityStore(path));

            var run = sync.RunAsync(_data, new PhoneSyncOptions());
            var writtenBeforeReturning = File.Exists(path);
            await run;

            Assert.False(writtenBeforeReturning);
            Assert.True(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ARenameTheAppMade_KeepsTheFileReceiving()
    {
        Assert.Equal(PhoneSyncStop.None, (await RunAsync()).Stopped);
        _host.FilePath = Path.Combine(Path.GetTempPath(), "argo-fake-company renamed.argo");

        Assert.True(await _sync.FollowRenameAsync(_data));
        Queue(1);
        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.None, run.Stopped);
        Assert.Single(_data.Expenses);
        Assert.True(_data.Settings.MobileSync.ReceiveOnThisCopy);
    }

    [Fact]
    public async Task AnUploadTheServerNoLongerTakes_AfterTheLastPhoneLeft_EndsTheRunQuietly()
    {
        Queue(1);
        _server.UploadError = new SyncRequestException("No receiver.", System.Net.HttpStatusCode.Conflict, SyncRequestException.NotReceiver);

        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.None, run.Stopped);
        Assert.Equal([1L], _server.Acked);
        Assert.False(run.Uploaded);
        Assert.Null(run.UploadError);
        Assert.Empty(run.Errors);
    }

    [Fact]
    public async Task ABackupFromBeforeSyncV2_TakesTheIdentityThisComputerUsed_SoItsPhonesStayWithIt()
    {
        var path = Path.Combine(Path.GetTempPath(), "argo-identities-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var identities = new PhoneIdentityStore(path);
            await new DesktopPhoneSync(_server, _host, () => _invoices, () => _snapshots, identities: identities).RunAsync(_data, new PhoneSyncOptions());
            var (secret, lineage) = (_data.Settings.MobileSync.OwnerSecretBase64, _data.Settings.MobileSync.LineageId);
            Assert.False(string.IsNullOrEmpty(secret));

            var backup = ApplyKit.Company();
            var host = new FakeSyncHost(backup, _server);
            await new DesktopPhoneSync(_server, host, () => _invoices, () => _snapshots, identities: new PhoneIdentityStore(path))
                .RunAsync(backup, new PhoneSyncOptions());

            Assert.Equal((secret, lineage), (backup.Settings.MobileSync.OwnerSecretBase64, backup.Settings.MobileSync.LineageId));
            var other = ApplyKit.Company();
            other.Settings.MobileSync.SyncKeyBase64 = SyncCrypto.GenerateSyncKey();
            Assert.Null(new PhoneIdentityStore(path).Recall(ApplyKit.Uid, other.Settings.MobileSync.SyncKeyBase64));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task WhenTheSaveWritesNothing_NothingIsAcknowledged_AndTheFileReadsAsChanged()
    {
        Queue(1);
        _host.SaveWorks = false;

        var run = await RunAsync();

        Assert.Single(_data.Expenses);
        Assert.Empty(_server.Acked);
        Assert.True(_data.ChangesMade);
        Assert.False(run.Uploaded);
        Assert.Single(_server.Queue);
    }

    [Fact]
    public async Task UnsavedEdits_TakeNothing_UntilTheUserSaves()
    {
        Queue(1);
        _data.MarkAsModified();

        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.UnsavedChanges, run.Stopped);
        Assert.Empty(_data.Expenses);
        Assert.DoesNotContain(_server.Calls, c => c.StartsWith("pull") || c == "save" || c == "upload");
        Assert.Single(_server.Queue);

        _data.MarkAsSaved();
        await RunAsync();

        Assert.Single(_data.Expenses);
        Assert.Equal([1L], _server.Acked);
    }

    [Fact]
    public async Task AnotherCopyReceives_ThisOneTakesNothing_AndSaysWhich()
    {
        Queue(1);
        OtherFileReceives(Path.Combine(Path.GetTempPath(), "Acme 2025.argo"), "LAPTOP", install: "another-install");

        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.NotReceiver, run.Stopped);
        Assert.Equal(("Acme 2025.argo", "LAPTOP"), (run.Receiver!.FileName, run.Receiver.ComputerName));
        Assert.Empty(_data.Expenses);
        Assert.Equal(["peek"], _server.Calls);
        Assert.Single(_server.Queue);
    }

    [Fact]
    public async Task ACopyThatLosesReceivingAfterThePeek_TakesNothing()
    {
        Queue(1);
        OtherFileReceives(Path.Combine(Path.GetTempPath(), "Acme 2025.argo"), "LAPTOP", install: "another-install");
        _server.Peek = new SnapshotPeek(false, false, null, null, new ReceiverInfo(null, null, null, You: true));

        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.NotReceiver, run.Stopped);
        Assert.Equal("Acme 2025.argo", run.Receiver!.FileName);
        Assert.Empty(_data.Expenses);
        Assert.Empty(_server.Acked);
    }

    [Fact]
    public async Task AReceiverMissingFromThisComputer_IsNamed_AndNothingIsTakenWithoutTheUser()
    {
        Identity(revision: 5);
        Queue(1);
        var gone = Path.Combine(Path.GetTempPath(), "argo-moved-away-" + Guid.NewGuid().ToString("N") + ".argo");
        OtherFileReceives(gone, "OFFICE-PC", install: _host.InstallId);

        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.NotReceiver, run.Stopped);
        Assert.True(run.ReceiverMissingHere);
        Assert.Equal(gone, run.Receiver!.Path);
        Assert.DoesNotContain("claim", _server.Calls);
        Assert.Empty(_data.Expenses);
        Assert.Empty(_server.Acked);
    }

    [Fact]
    public async Task WhenNoFileReceivesYet_NothingIsTaken_AndTheRunSaysSo()
    {
        _server.FirstFileReceives = false;
        Queue(1);

        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.NoReceiver, run.Stopped);
        Assert.False(_data.Settings.MobileSync.ReceiveOnThisCopy);
        Assert.Equal(["peek"], _server.Calls);
        Assert.Empty(_data.Expenses);
    }

    [Fact]
    public async Task AFileStillAtItsPath_OrFromAnotherLine_IsNotTakenOver()
    {
        Identity(revision: 5);
        Queue(1);
        var stillThere = Path.GetTempFileName();
        OtherFileReceives(stillThere, "OFFICE-PC", install: _host.InstallId);
        var run = await RunAsync();
        Assert.Equal(PhoneSyncStop.NotReceiver, run.Stopped);
        Assert.False(run.ReceiverMissingHere);

        OtherFileReceives(stillThere + ".gone", "OFFICE-PC", install: _host.InstallId, lineage: "lineage-of-a-save-as");
        Assert.Equal(PhoneSyncStop.NotReceiver, (await RunAsync()).Stopped);
        Assert.Empty(_data.Expenses);
        Assert.DoesNotContain("claim", _server.Calls);
        File.Delete(stillThere);
    }

    [Fact]
    public async Task ASaveAsWhileTheItemsOpen_BooksNothing_AndAcknowledgesNothing()
    {
        Queue(1);
        _host.BeforeBooking = () =>
        {
            _data.Settings.MobileSync.ReceiveOnThisCopy = false;
            _host.FilePath = Path.Combine(Path.GetTempPath(), "argo-fake-company - Copy.argo");
        };

        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.NotReceiving, run.Stopped);
        Assert.Empty(_data.Expenses);
        Assert.False(_data.ChangesMade);
        Assert.Empty(_server.Acked);
        Assert.DoesNotContain("upload", _server.Calls);
    }

    [Fact]
    public async Task AServerWithoutPeek_FailsTheRun_RatherThanBookingUnguarded()
    {
        Queue(1);
        _server.PeekError = new SyncRequestException("Not found.", System.Net.HttpStatusCode.NotFound, null);

        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.Failed, run.Stopped);
        Assert.Empty(_data.Expenses);
        Assert.Equal(["peek"], _server.Calls);
    }

    [Fact]
    public async Task TheUsersClaim_MakesThisCopyReceive_AndTakesItemsTheOtherCopyLeft()
    {
        Identity(revision: 5);
        Queue(1);
        OtherFileReceives(Path.Combine(Path.GetTempPath(), "Acme 2025.argo"), "LAPTOP", install: "another-install");
        Assert.Equal(PhoneSyncStop.NotReceiver, (await RunAsync()).Stopped);
        Assert.False(_data.Settings.MobileSync.ReceiveOnThisCopy);

        var previous = await _sync.ClaimAsync(_data);
        var run = await RunAsync();

        Assert.NotNull(previous);
        Assert.True(_data.Settings.MobileSync.ReceiveOnThisCopy);
        Assert.Equal(PhoneSyncStop.None, run.Stopped);
        Assert.Single(_data.Expenses);
    }

    [Fact]
    public async Task ASnapshotOverTheLimitPeekGives_IsUploadedWithThisYearOnly()
    {
        var sync = new DesktopPhoneSync(_server, _host, () => _invoices, () => new SizedSnapshotSource(full: 5000, compact: 500));
        _server.LimitBytes = 3000;

        var run = await sync.RunAsync(_data, new PhoneSyncOptions());

        Assert.True(run.Uploaded);
        Assert.Equal(500, Assert.Single(_server.Uploads).Length);
        Assert.Empty(_server.RefusedUploads);
        Assert.Null(run.UploadError);
    }

    [Fact]
    public async Task ASnapshotTheServerRefusesAsTooLarge_IsTriedOnceMoreWithThisYearOnly()
    {
        var sync = new DesktopPhoneSync(_server, _host, () => _invoices, () => new SizedSnapshotSource(full: 5000, compact: 500));
        _server.LimitBytes = 3000;
        _server.PeekReportsLimit = false;

        var run = await sync.RunAsync(_data, new PhoneSyncOptions());

        Assert.True(run.Uploaded);
        Assert.Equal([5000], _server.RefusedUploads);
        Assert.Equal(500, Assert.Single(_server.Uploads).Length);
    }

    [Fact]
    public async Task ASnapshotTooLargeEvenForThisYear_IsReported()
    {
        var sync = new DesktopPhoneSync(_server, _host, () => _invoices, () => new SizedSnapshotSource(full: 5000, compact: 4000));
        _server.LimitBytes = 3000;

        var run = await sync.RunAsync(_data, new PhoneSyncOptions());

        Assert.False(run.Uploaded);
        var error = Assert.IsType<SyncRequestException>(run.UploadError);
        Assert.Equal(System.Net.HttpStatusCode.RequestEntityTooLarge, error.StatusCode);
        Assert.Contains(error, run.Errors);
    }

    [Fact]
    public async Task AHeldItem_StaysOnTheServer_AndIsNotBookedAgainUntilItIsTried()
    {
        _server.Push(1, ApplyKit.Seal(ApplyKit.Op("bill.add", new { total = 10 })));

        var run = await RunAsync();
        Assert.Single(_data.PhoneSync.Held);
        Assert.True(run.Saved);

        var again = await RunAsync();

        Assert.Empty(_server.Acked);
        Assert.Single(_server.Queue);
        Assert.Single(_data.PhoneSync.Held);
        Assert.Null(again.Batch);
    }

    [Fact]
    public async Task AHeldItem_IsAcknowledgedOnceItIsBooked()
    {
        _server.Push(1, ApplyKit.Seal(ApplyKit.Op(PhoneOpKinds.InvoiceCreate, new InvoiceCreateData { CustomerId = "CUS-001", Send = false })));
        await RunAsync();
        Assert.Empty(_server.Acked);

        _invoices = new LoggingInvoiceHandler(_server);
        await RunAsync(retryHeld: true);

        Assert.Single(_data.Invoices);
        Assert.Equal([1L], _server.Acked);
    }

    [Fact]
    public async Task AFileThatTakesOverReceiving_GetsTheItemsTheOldFileHeld()
    {
        _server.Push(1, ApplyKit.Seal(ApplyKit.Op(PhoneOpKinds.InvoiceCreate, new InvoiceCreateData { CustomerId = "CUS-001", Send = false })));
        await RunAsync();
        Assert.Single(_data.PhoneSync.Held);

        var copy = ApplyKit.Company();
        copy.Settings.MobileSync.OwnerSecretBase64 = _data.Settings.MobileSync.OwnerSecretBase64;
        copy.Settings.MobileSync.LineageId = _data.Settings.MobileSync.LineageId;
        var copyHost = new FakeSyncHost(copy, _server) { FilePath = Path.Combine(Path.GetTempPath(), "argo-fake-company - Copy.argo") };
        var copySync = new DesktopPhoneSync(_server, copyHost, () => new LoggingInvoiceHandler(_server), () => _snapshots);
        await copySync.ClaimAsync(copy);
        await copySync.RunAsync(copy, new PhoneSyncOptions());

        Assert.Single(copy.Invoices);
        Assert.Equal([1L], _server.Acked);
        Assert.Equal(PhoneSyncStop.NotReceiver, (await RunAsync(retryHeld: true)).Stopped);
        Assert.Empty(_data.Invoices);

        // Taking receiving back, the old file doesn't book what the copy already settled.
        _invoices = new LoggingInvoiceHandler(_server);
        await _sync.ClaimAsync(_data);
        Assert.Equal(PhoneSyncStop.None, (await RunAsync(retryHeld: true)).Stopped);
        Assert.Empty(_data.Invoices);
    }

    [Fact]
    public async Task PullsUntilNothingRemains_PassingTheLastIdItGot()
    {
        _server.BatchSize = 2;
        for (var id = 1; id <= 5; id++)
            Queue(id);

        await RunAsync();

        Assert.Equal(["pull:0", "pull:2", "pull:4"], _server.Calls.Where(c => c.StartsWith("pull")));
        Assert.Equal(5, _data.Expenses.Count);
        Assert.Equal([1L, 2L, 3L, 4L, 5L], _server.Acked);
    }

    [Fact]
    public async Task PullsAtMostTenBatchesARun()
    {
        _server.BatchSize = 1;
        for (var id = 1; id <= 12; id++)
            Queue(id);

        await RunAsync();

        Assert.Equal(DesktopPhoneSync.MaxBatches, _server.Calls.Count(c => c.StartsWith("pull")));
        Assert.Equal(10, _data.Expenses.Count);
        Assert.Equal(2, _server.Queue.Count);
    }

    [Fact]
    public async Task AnOlderCopyOfTheFile_TakesNothing_AndUploadsNothing()
    {
        Identity(revision: 5);
        _server.Peek = SnapshotOnServer("lineage-1", revision: 9);
        Queue(1);

        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.OlderCopy, run.Stopped);
        Assert.Equal(9, run.ServerRevision);
        Assert.Equal(["peek"], _server.Calls);
        Assert.Empty(_data.Expenses);
        Assert.Single(_server.Queue);
    }

    [Fact]
    public async Task AnOlderCopy_ReceivesAgainOnceTheUserTakesItOver()
    {
        Identity(revision: 5);
        _server.Peek = SnapshotOnServer("lineage-1", revision: 9);
        Queue(1);
        var stopped = await RunAsync();

        DesktopPhoneSync.TakeOver(_data, stopped.ServerRevision!.Value);
        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.None, run.Stopped);
        Assert.Single(_data.Expenses);
        Assert.Equal([1L], _server.Acked);
        Assert.True(_data.Settings.MobileSync.SyncRevision > 9);
    }

    [Theory]
    [InlineData("lineage-1", 4)]
    [InlineData("lineage-1", 5)]
    [InlineData("another-file", 99)]
    public async Task TheCurrentCopy_OrAnotherFile_GoesAhead(string lineage, long revision)
    {
        Identity(revision: 5);
        _server.Peek = SnapshotOnServer(lineage, revision);
        Queue(1);

        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.None, run.Stopped);
        Assert.Single(_data.Expenses);
    }

    [Fact]
    public async Task TheServerDecidesWhetherThisFileReceives_NotTheFilesOwnSetting()
    {
        _data.Settings.MobileSync.ReceiveOnThisCopy = false;
        Queue(1);

        var run = await RunAsync();

        Assert.Equal(PhoneSyncStop.None, run.Stopped);
        Assert.True(_data.Settings.MobileSync.ReceiveOnThisCopy);
        Assert.Single(_data.Expenses);
    }

    [Fact]
    public async Task AnUnchangedFile_IsNotUploadedAgain()
    {
        await RunAsync();
        await RunAsync();

        Assert.Single(_server.Uploads);
    }

    [Fact]
    public async Task ASnapshotTheServerNoLongerHas_IsUploadedAgain_ThoughNothingChanged()
    {
        await RunAsync();

        // The server drops the snapshot when the last phone is removed, and a newly paired phone waits for one.
        _server.Peek = new SnapshotPeek(false, false, null, null);
        await RunAsync();

        Assert.Equal(2, _server.Uploads.Count);
    }

    [Fact]
    public async Task ASnapshotAPhoneOnSyncV2CantRead_IsReplaced_ThoughNothingChanged()
    {
        await RunAsync();

        // A desktop still on sync v1 uploaded over it.
        _server.Peek = new SnapshotPeek(true, false, SyncCrypto.Encrypt("{}"u8.ToArray(), ApplyKit.Key), "2026-12-01T13:00:00Z");
        await RunAsync();

        Assert.Equal(2, _server.Uploads.Count);
    }

    [Fact]
    public async Task TheUploadedSnapshot_OpensOnThePhone_WithTheBookedOp_AndOnlyTheKindsThisDesktopBooks()
    {
        var op = Queue(1);
        var sync = new DesktopPhoneSync(_server, _host, () => _invoices, () => new BuilderSnapshotSource());

        await sync.RunAsync(_data, new PhoneSyncOptions());

        var settings = _data.Settings.MobileSync;
        var snapshot = SyncJson.Deserialize<PhoneSnapshot>(
            SyncEnvelope.Open(Assert.Single(_server.Uploads), ApplyKit.Key, new EnvelopeExpectation(EnvelopeKinds.Snapshot, ApplyKit.Uid)));
        Assert.Equal(settings.LineageId, snapshot.LineageId);
        Assert.Equal(settings.SyncRevision, snapshot.Revision);
        Assert.Contains(snapshot.AppliedOps, r => r.OpId == op.OpId && r.Status == PhoneOpStatus.Booked);
        Assert.Contains(PhoneOpKinds.ExpenseAdd, snapshot.Capabilities.OpKinds);
        Assert.DoesNotContain(PhoneOpKinds.InvoiceCreate, snapshot.Capabilities.OpKinds);
        Assert.Equal(SnapshotBuilderV2.ContentHash(snapshot), settings.LastUploadedSnapshotHash);
    }

    [Fact]
    public async Task TheOwnerSecretIsMadeOnlyInACleanFile_AndOnlyKeptOnceSaved()
    {
        var sync = _data.Settings.MobileSync;
        _data.MarkAsModified();
        await RunAsync();
        Assert.Null(sync.OwnerSecretBase64);
        Assert.Null(sync.LineageId);

        _data.MarkAsSaved();
        _host.SaveWorks = false;
        await RunAsync();
        Assert.Null(sync.OwnerSecretBase64);
        Assert.Null(sync.LineageId);

        _host.SaveWorks = true;
        await RunAsync();
        Assert.Equal(32, Convert.FromBase64String(sync.OwnerSecretBase64!).Length);
        Assert.Equal(32, sync.LineageId!.Length);
    }

    [Fact]
    public async Task AnInvoiceIsEmailedOnlyAfterTheSaveThatHoldsIt_AndAcknowledgedAfterTheNextSave()
    {
        _invoices = new LoggingInvoiceHandler(_server);
        Queue(1, ApplyKit.Op(PhoneOpKinds.InvoiceCreate, new InvoiceCreateData { CustomerId = "CUS-001", IssueDate = new DateOnly(2026, 11, 28), Send = true }));

        var run = await RunAsync();

        var invoice = Assert.Single(_data.Invoices);
        var send = _server.Calls.IndexOf("send:" + invoice.Id);
        Assert.True(send > _server.Calls.IndexOf("save"));
        Assert.True(_server.Calls.LastIndexOf("save") > send);
        Assert.True(_server.Calls.IndexOf("ack:1") > _server.Calls.LastIndexOf("save"));
        Assert.Equal([1L], run.Acknowledged);
        Assert.Equal(PhoneOpStatus.Booked, _data.PhoneSync.RecentResults.Last().Status);
    }

    [Fact]
    public async Task HeldItemsAreTriedAgain_WhenAsked()
    {
        _server.Push(1, ApplyKit.Seal(ApplyKit.Op(PhoneOpKinds.InvoiceCreate, new InvoiceCreateData { CustomerId = "CUS-001", Send = false })));
        await RunAsync();
        Assert.Single(_data.PhoneSync.Held);

        _invoices = new LoggingInvoiceHandler(_server);
        await RunAsync(retryHeld: true);

        Assert.Empty(_data.PhoneSync.Held);
        Assert.Single(_data.Invoices);
    }

    private void Identity(long revision)
    {
        var sync = _data.Settings.MobileSync;
        sync.OwnerSecretBase64 = Convert.ToBase64String(new byte[32]);
        sync.LineageId = "lineage-1";
        sync.SyncRevision = revision;
    }

    private void OtherFileReceives(string path, string computer, string install, string lineage = "lineage-1")
    {
        var label = new PhoneReceiverLabel
        {
            FileName = Path.GetFileName(path), ComputerName = computer, Path = path, InstallHash = PhoneReceiver.InstallHash(install), LineageId = lineage
        };
        _server.ReceiverKey = "key-of-" + path;
        _server.ReceiverLabel = label.Seal(ApplyKit.Key, ApplyKit.Uid);
    }

    /// <summary>Seals a snapshot of a set size, smaller when it lists this year only.</summary>
    private sealed class SizedSnapshotSource(int full, int compact) : IPhoneSnapshotSource
    {
        public PhoneSnapshot Build(CompanyData data, PhoneSnapshotRequest request) => new() { LineageId = request.Compact ? "compact" : "full" };

        public string ContentHash(PhoneSnapshot snapshot) => snapshot.LineageId;

        public string Seal(PhoneSnapshot snapshot, string syncKeyBase64) => new('x', snapshot.LineageId == "compact" ? compact : full);
    }

    private static SnapshotPeek SnapshotOnServer(string lineage, long revision)
    {
        var snapshot = new PhoneSnapshot { LineageId = lineage, Revision = revision };
        var sealedSnapshot = SyncEnvelope.Seal(SyncJson.Serialize(snapshot), ApplyKit.Key,
            new EnvelopeHeader(EnvelopeKinds.Snapshot, $"{lineage}:{revision}", ApplyKit.Uid, Gzip: false));
        return new SnapshotPeek(true, false, sealedSnapshot, "2026-11-30T09:00:00Z");
    }

    /// <summary>Books a bare invoice and logs each email into the server's call log, so the order can be checked.</summary>
    private sealed class LoggingInvoiceHandler(FakeSyncTransport server) : IPhoneInvoiceHandler
    {
        public PhoneOpResult Create(CompanyData data, PhoneOp op, InvoiceCreateData payload)
        {
            var invoice = new Invoice
            {
                Id = new IdGenerator(data).NextInvoiceId(), InvoiceNumber = "INV-2026-0001", CustomerId = payload.CustomerId ?? "CUS-001", Total = 100m,
                Status = payload.Send ? InvoiceStatus.Pending : InvoiceStatus.Draft, PhoneUid = op.OpId
            };
            data.Invoices.Add(invoice);
            return new PhoneOpResult { OpId = op.OpId, Status = PhoneOpStatus.Booked, RecordKind = PhoneRecordKinds.Invoice, RecordId = invoice.Id };
        }

        public Task<PhoneOpResult> SendAsync(CompanyData data, string invoiceId, string? sendTo, string? message, bool reminder, CancellationToken ct, string? sendKey = null,
            string? shownTo = null)
        {
            server.Calls.Add("send:" + invoiceId);
            return Task.FromResult(new PhoneOpResult { Status = PhoneOpStatus.Booked });
        }
    }
}
