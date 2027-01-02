using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Mobile.V2.Engine;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Tests.EndToEnd.Sync;

/// <summary>A revoked phone, damaged items and snapshots, and a server that is busy, limited or answering oddly.</summary>
[Trait("Category", "E2E")]
public sealed class TroubleEndToEndTests(SyncServer server) : IClassFixture<SyncServer>
{
    [SyncE2EFact]
    public async Task ARevokedPhone_IsToldPlainly_KeepsItsUnsentItems_AndStopsSending()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);
        var sent = await SyncE2E.SendAsync(phone, phone.Expense(31m, description: "Sent before"));

        var device = Assert.Single(await desk.DevicesAsync());
        await desk.RevokeAsync(device.Id);
        Assert.Empty(await desk.DevicesAsync());

        // What the phone sent before it was removed is still booked.
        var run = await desk.RunAsync();
        Assert.Empty(run.Errors);
        Assert.Equal(1, desk.CopiesOf(sent.Op!.OpId));

        var unsent = await phone.SaveAsync(phone.Expense(9m, description: "Made after"));
        phone.Time.Advance(TimeSpan.FromSeconds(31));
        await phone.RefreshAsync();
        Assert.True(phone.Status.Revoked);
        Assert.Equal(EngineText.Revoked, phone.Status.Problem);

        var kept = phone.Item(unsent.Id);
        Assert.Equal(PendingState.Ready, kept.State);
        Assert.Equal(9m, kept.Op!.DataAs<TransactionAddData>().Total);

        var calls = phone.Faults.Calls.Count;
        for (var i = 0; i < 3; i++)
        {
            phone.Time.Advance(TimeSpan.FromMinutes(10));
            await phone.RefreshAsync();
            await phone.RunWhenDueAsync();
        }

        Assert.DoesNotContain(phone.Faults.Calls.Skip(calls), c => c.Endpoint == "queue/push");
        Assert.True(phone.Faults.Calls.Count - calls <= 6);
        Assert.Equal(0, desk.CopiesOf(unsent.Op!.OpId));
    }

    [SyncE2EFact]
    public async Task DamagedAndUnknownItems_AreHeldOnce_StayOnTheServer_AndDoNotBlockTheGoodOne()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);
        var pairing = await phone.PairingAsync();
        var raw = phone.RawClient();
        var key = pairing.SyncKeyBase64;

        string Sealed(PhoneOp op, string withKey) => SyncEnvelope.Seal(SyncJson.Serialize(op), withKey,
            new EnvelopeHeader(EnvelopeKinds.Op, op.OpId, desk.CompanyUid, Gzip: true));

        var wrongKey = phone.Expense(1m);
        var truncated = phone.Expense(2m);
        var tampered = phone.Expense(3m);
        var unknown = phone.Books.CreateOp("expense.split", new TransactionAddData { Total = 4m, Description = "Split" });
        var good = phone.Expense(5m, description: "Good");

        var truncatedText = Sealed(truncated, key);
        var tamperedBytes = Convert.FromBase64String(Sealed(tampered, key)[SyncEnvelope.Prefix.Length..]);
        tamperedBytes[4] ^= 0x01;
        var pushes = new (PhoneOp Op, string Ciphertext)[]
        {
            (wrongKey, Sealed(wrongKey, SyncCrypto.GenerateSyncKey())),
            (truncated, truncatedText[..(truncatedText.Length / 2)]),
            (tampered, SyncEnvelope.Prefix + Convert.ToBase64String(tamperedBytes)),
            (unknown, Sealed(unknown, key)),
            (good, Sealed(good, key))
        };
        foreach (var (op, ciphertext) in pushes)
            Assert.Equal(SyncAnswerKind.Ok, (await raw.PushAsync(pairing.DeviceToken, ciphertext, op.OpId, CancellationToken.None)).Kind);

        var run = await desk.RunAsync();
        Assert.Equal([run.Batch!.Items.Single(i => i.OpId == good.OpId).ServerId], run.Acknowledged);
        Assert.Equal(1, desk.CopiesOf(good.OpId));
        Assert.Equal(3, desk.Data.PhoneSync.Held.Count(h => h.Reason == PhoneOpCodes.DecryptFailed));
        Assert.Single(desk.Data.PhoneSync.Held, h => h.Reason == PhoneOpCodes.UnsupportedKind && h.OpId == unknown.OpId);

        // Held items wait on the server for whichever file receives, and the next run neither books nor counts them again.
        var next = await desk.RunAsync();
        Assert.Null(next.Batch);
        Assert.Empty(next.Errors);
        Assert.All(desk.Data.PhoneSync.Held, h => Assert.Equal(1, h.Attempts));

        await phone.RefreshAsync();
        Assert.Equal(4, phone.Status.ServerQueueCount);
        Assert.Contains(phone.Books.Snapshot!.AppliedOps, r => r.OpId == unknown.OpId && r.Status == PhoneOpStatus.Held);
    }

    [SyncE2EFact]
    public async Task AnUnreadableSnapshot_LeavesThePhoneOnItsLastGoodCopy_AndTheComputerReplacesIt()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);
        var shown = phone.Books.Snapshot!;

        var peek = await desk.Service.PeekSnapshotAsync(desk.CompanyUid, null, null, CancellationToken.None);
        var bytes = Convert.FromBase64String(peek.Ciphertext![SyncEnvelope.Prefix.Length..]);
        bytes[^20] ^= 0xFF;
        await desk.Service.UploadSnapshotAsync(desk.CompanyUid, SyncEnvelope.Prefix + Convert.ToBase64String(bytes), desk.Receiver, CancellationToken.None);

        await phone.RefreshAsync();
        Assert.Same(shown, phone.Books.Snapshot);
        Assert.Equal(EngineText.LatestCopyUnreadable, phone.Status.Problem);

        desk.Faults.ClearCalls();
        var run = await desk.RunAsync();
        Assert.True(run.Uploaded);
        await phone.RefreshAsync();
        Assert.Null(phone.Status.Problem);
        Assert.Equal(shown.Revision, phone.Books.Snapshot!.Revision);
    }

    [SyncE2EFact]
    public async Task ABusyServer_IsAskedAgainOnlyAfterItsWait()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);

        foreach (var fault in new[] { Fault.Busy("queue/push", TimeSpan.FromSeconds(90)), Fault.RateLimited("queue/push", TimeSpan.FromSeconds(90)) })
        {
            phone.Faults.Add(fault);
            var item = await phone.SaveAsync(phone.Expense(14m));
            Assert.Equal(PendingState.Ready, phone.Item(item.Id).State);
            Assert.Equal(EngineText.ServerBusy, phone.Status.Problem);
            var pushes = phone.Faults.CallsTo("queue/push").Count;

            await phone.RefreshAsync();
            phone.Time.Advance(TimeSpan.FromSeconds(60));
            await phone.RefreshAsync();
            Assert.Equal(pushes, phone.Faults.CallsTo("queue/push").Count);
            Assert.Equal(PendingState.Ready, phone.Item(item.Id).State);

            phone.Time.Advance(TimeSpan.FromSeconds(31));
            await phone.RefreshAsync();
            Assert.Equal(PendingState.Sent, phone.Item(item.Id).State);
        }

        await desk.RunAsync();
        await phone.RefreshAsync();
        Assert.All(phone.Books.Pending, p => Assert.Equal(PendingState.Booked, p.State));
    }

    [SyncE2EFact]
    public async Task TheServersOwnRateLimit_IsWaitedOut()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);
        phone.Harness.Limits = HarnessHandler.GenerousLimits.Replace("RL_SYNC_PUSH_DEVICE_MAX=1000000", "RL_SYNC_PUSH_DEVICE_MAX=2");

        var items = new List<PendingItem>();
        for (var i = 0; i < 3; i++)
            items.Add(await phone.SaveAsync(phone.Expense(1m + i)));

        var limited = Assert.Single(phone.Faults.CallsTo("queue/push"), c => c.Status == 429);
        Assert.Equal(2, items.Count(i => phone.Item(i.Id).State == PendingState.Sent));
        Assert.Equal(EngineText.ServerBusy, phone.Status.Problem);
        var pushes = phone.Faults.CallsTo("queue/push").Count;
        await phone.RefreshAsync();
        Assert.Equal(pushes, phone.Faults.CallsTo("queue/push").Count);
        Assert.NotNull(limited);
    }

    [SyncE2EFact]
    public async Task ATooLargeAnswerWithoutJson_TellsTheUser_AndTheNextItemStillGoes()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);

        phone.Faults.Add(Fault.TooLargeNoJson("queue/push"));
        var big = await phone.SaveAsync(phone.Expense(80m), phone.Photo(1200, 1600, noisy: true));
        Assert.Equal((PendingState.Rejected, PendingCodes.TooLarge, EngineText.TooLarge), (big.State, big.Code, big.Error));

        var next = await phone.SaveAsync(phone.Expense(6m));
        Assert.Equal(PendingState.Sent, next.State);
        Assert.Equal(PendingState.Rejected, phone.Item(big.Id).State);
    }

    [SyncE2EFact]
    public async Task AServerErrorPage_IsTriedAgainLater_NotTakenAsAnAnswer()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await SyncE2E.PairAsync(desk, phone);
        var shown = phone.Books.Snapshot;

        phone.Faults.Add(Fault.ServerErrorHtml("queue/push"));
        var item = await phone.SaveAsync(phone.Expense(17m));
        Assert.Equal(PendingState.Ready, phone.Item(item.Id).State);
        Assert.NotNull(phone.Status.Problem);

        phone.Time.Advance(TimeSpan.FromMinutes(5));
        await phone.RefreshAsync();
        Assert.Equal(PendingState.Sent, phone.Item(item.Id).State);

        phone.Faults.Add(Fault.ServerErrorHtml("snapshot/get"));
        phone.Time.Advance(TimeSpan.FromMinutes(5));
        await phone.RefreshAsync();
        Assert.Same(shown, phone.Books.Snapshot);
        Assert.NotNull(phone.Status.Problem);

        desk.Faults.ClearCalls();
        desk.Faults.Add(Fault.ServerErrorHtml("queue/pull"));
        var failed = await desk.RunAsync();
        Assert.NotEmpty(failed.Errors);
        Assert.Single(desk.Faults.CallsTo("queue/pull"));
        Assert.Equal(0, desk.CopiesOf(item.Op!.OpId));

        desk.Faults.Add(Fault.Busy("queue/pull", TimeSpan.FromSeconds(120)));
        var busy = await desk.RunAsync();
        var refused = Assert.IsType<SyncRequestException>(Assert.Single(busy.Errors));
        Assert.Equal(TimeSpan.FromSeconds(120), refused.RetryAfter);

        await desk.RunAsync();
        Assert.Equal(1, desk.CopiesOf(item.Op!.OpId));
    }
}
