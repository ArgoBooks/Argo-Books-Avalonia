using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Mobile.V2.Engine;
using ArgoBooks.Shared.Sync;
using Xunit;

namespace ArgoBooks.Tests.EndToEnd.Sync;

/// <summary>Pairing a phone with the computer through the real sync server.</summary>
[Trait("Category", "E2E")]
public sealed class PairingEndToEndTests(SyncServer server) : IClassFixture<SyncServer>
{
    [SyncE2EFact]
    public async Task APhonePairsFromTheQrCode_AndTheComputerListsItByName()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);

        var (token, _, qr) = await desk.ConnectPhoneAsync();
        var outcome = await phone.Hub.PairFromQrAsync(qr, "Pixel 9 Pro");
        await phone.Hub.WhenIdleAsync();
        var run = await desk.FinishPairingAsync(token);

        Assert.True(outcome.Success, outcome.Error);
        Assert.Equal(desk.CompanyUid, outcome.CompanyUid);
        Assert.Equal((PhoneSyncStop.None, true), (run.Stopped, run.Uploaded));
        Assert.Empty(run.Errors);

        var device = Assert.Single(await desk.DevicesAsync());
        Assert.Equal("Pixel 9 Pro", device.DeviceLabel);
        var pairing = await phone.PairingAsync();
        Assert.Equal(device.Id.ToString(), pairing.DeviceId);
        Assert.Equal(desk.Data.Settings.MobileSync.SyncKeyBase64, pairing.SyncKeyBase64);

        // The QR code pairs one phone; showing it to a second one gets a plain answer and no access.
        await using var second = await HarnessPhone.StartAsync(server);
        var again = await second.Hub.PairFromQrAsync(qr, "Someone else's phone");
        Assert.False(again.Success);
        Assert.Equal(PhonePairing.PairingText.QrExpired, again.Error);
        Assert.Single(await desk.DevicesAsync());
    }

    [SyncE2EFact]
    public async Task APhonePairsFromTheTypedCode_AndTheKeyIsHandedOverOnce()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);

        var (token, shortCode, _) = await desk.ConnectPhoneAsync();
        var pairing = phone.Hub.PairFromCodeAsync(PairingCode.Format(shortCode), "Galaxy S25");
        var run = await desk.FinishPairingAsync(token);
        var outcome = await pairing;

        Assert.True(outcome.Success, outcome.Error);
        Assert.Empty(run.Errors);
        var record = await phone.PairingAsync();
        Assert.Equal(desk.Data.Settings.MobileSync.SyncKeyBase64, record.SyncKeyBase64);
        Assert.Equal("Galaxy S25", Assert.Single(await desk.DevicesAsync()).DeviceLabel);

        var second = await phone.RawClient().FetchPairingKeyAsync(record.DeviceToken, CancellationToken.None);
        Assert.Equal(SyncAnswerKind.NotFound, second.Kind);
        Assert.Null(second.EncryptedSyncKey);

        // The code is spent, so another phone typing it is told plainly and gets nothing.
        await using var other = await HarnessPhone.StartAsync(server);
        var reused = await other.Hub.PairFromCodeAsync(shortCode, "Another phone");
        Assert.False(reused.Success);
        Assert.Equal(PhonePairing.PairingText.CodeNotMatched, reused.Error);
        Assert.Single(await desk.DevicesAsync());
    }

    [SyncE2EFact]
    public async Task AWrongCode_IsRefusedInPlainWords()
    {
        await using var desk = await HarnessDesktop.CreateAsync(server);
        await using var phone = await HarnessPhone.StartAsync(server);
        await desk.ConnectPhoneAsync();

        var outcome = await phone.Hub.PairFromCodeAsync("2222-3333", "Pixel 9 Pro");

        Assert.False(outcome.Success);
        Assert.Equal(PhonePairing.PairingText.CodeNotMatched, outcome.Error);
        Assert.Empty(phone.Hub.Companies);
        Assert.Empty(await desk.DevicesAsync());
    }
}
