using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Tests.EndToEnd.Sync;

/// <summary>Steps most end-to-end tests share.</summary>
internal static class SyncE2E
{
    /// <summary>Pairs the phone from the QR code and gets it the computer's first books.</summary>
    public static async Task PairAsync(HarnessDesktop desk, HarnessPhone phone, string label = "Pixel 9 Pro")
    {
        var (token, _, qr) = await desk.ConnectPhoneAsync();
        var outcome = await phone.Hub.PairFromQrAsync(qr, label);
        Assert.True(outcome.Success, outcome.Error);
        await phone.Hub.WhenIdleAsync();
        var run = await desk.FinishPairingAsync(token);
        Assert.Empty(run.Errors);
        await phone.RefreshAsync();
        Assert.NotNull(phone.Books.Snapshot);
    }

    /// <summary>Saves an item on the phone and checks it reached the server.</summary>
    public static async Task<PendingItem> SendAsync(HarnessPhone phone, PhoneOp op, params string[] attachments)
    {
        var item = await phone.SaveAsync(op, attachments);
        Assert.Equal(PendingState.Sent, item.State);
        return item;
    }

    /// <summary>How many items wait on the server for the computer, read the way the phone reads it.</summary>
    public static int? ServerQueueCount(HarnessPhone phone) => phone.Status.ServerQueueCount;
}
