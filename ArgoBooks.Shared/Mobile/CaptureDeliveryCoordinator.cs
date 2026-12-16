using ArgoBooks.Core.Services.Sync;

namespace ArgoBooks.Shared.Mobile;

/// <summary>What happened to a trip the user saved on the phone.</summary>
public enum TripDelivery
{
    /// <summary>It reached the desktop's queue.</summary>
    Sent,

    /// <summary>The push failed, so it waits in the outbox for the next retry.</summary>
    SavedOffline,

    /// <summary>The desktop can't take trips yet, so it waits in the outbox until it can.</summary>
    WaitingForUpdate,
}

/// <summary>
/// Gets a confirmed capture to the desktop: a push that fails is parked in <see cref="PendingScanOutbox"/> and re-sent by <see cref="RetryAwaitingPushAsync"/>.
/// The queue id is the ScanUid throughout, so a retry re-sends the same idempotency key and the desktop books the receipt once.
/// A trip is held in the outbox while its company's desktop is too old to take trips, because that desktop would throw it away.
/// </summary>
public class CaptureDeliveryCoordinator
{
    private readonly CapturePushCoordinator _push;
    private readonly PendingScanOutbox _outbox;
    private readonly Func<string?, Task<bool>> _offersTrips;

    /// <param name="offersTrips">Whether a company's desktop takes trips. Left out, every trip is held.</param>
    public CaptureDeliveryCoordinator(CapturePushCoordinator push, PendingScanOutbox outbox, Func<string?, Task<bool>>? offersTrips = null)
    {
        _push = push ?? throw new ArgumentNullException(nameof(push));
        _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        _offersTrips = offersTrips ?? (_ => Task.FromResult(false));
    }

    /// <summary>
    /// "Add to my books": sends <paramref name="transaction"/> to <paramref name="companyUid"/> now,
    /// or keeps it for a later attempt. <paramref name="queueId"/> is the outbox id when the capture
    /// came from the offline queue, null for one taken online. Returns whether it reached the
    /// desktop; false means it is safely queued, not lost.
    /// </summary>
    public async Task<bool> DeliverAsync(CapturedTransaction transaction, string? queueId, string? companyUid, CancellationToken ct)
    {
        if (transaction == null) throw new ArgumentNullException(nameof(transaction));

        var id = queueId ?? transaction.ScanUid;
        if (string.IsNullOrWhiteSpace(id))
        {
            id = Guid.NewGuid().ToString("N");
        }

        transaction.ScanUid = id;

        if (await _push.PushAsync(transaction, companyUid, ct))
        {
            await _outbox.RemoveAsync(id);
            return true;
        }

        await _outbox.SaveReviewedAsync(id, transaction, companyUid);
        return false;
    }

    /// <summary>Sends a trip now when its company's desktop takes trips, and otherwise keeps it in the outbox.</summary>
    public async Task<TripDelivery> DeliverTripAsync(CapturedTransaction trip, string? companyUid, CancellationToken ct)
    {
        if (trip == null) throw new ArgumentNullException(nameof(trip));
        if (trip.Trip == null) throw new ArgumentException("The transaction holds no trip.", nameof(trip));

        if (!await _offersTrips(companyUid))
        {
            if (string.IsNullOrWhiteSpace(trip.ScanUid))
            {
                trip.ScanUid = Guid.NewGuid().ToString("N");
            }

            await _outbox.SaveReviewedAsync(trip.ScanUid, trip, companyUid);
            return TripDelivery.WaitingForUpdate;
        }

        return await DeliverAsync(trip, queueId: null, companyUid, ct) ? TripDelivery.Sent : TripDelivery.SavedOffline;
    }

    /// <summary>
    /// Re-sends every capture the user has already confirmed but that has not reached the desktop.
    /// Items for a company that is no longer paired, and trips whose desktop is too old, stay queued rather than going into another company's books. Returns how many were sent.
    /// </summary>
    public async Task<int> RetryAwaitingPushAsync(IReadOnlyCollection<string>? pairedCompanyUids, CancellationToken ct)
    {
        var delivered = 0;
        var isHeld = NewHeldTripCheck();

        foreach (var pending in await _outbox.GetAwaitingPushAsync(pairedCompanyUids))
        {
            if (await isHeld(pending))
            {
                continue;
            }

            if (await _push.PushAsync(pending.Transaction, pending.CompanyUid, ct))
            {
                await _outbox.RemoveAsync(pending.Id);
                delivered++;
            }
        }

        return delivered;
    }

    /// <summary>How many saved trips are waiting for their company's desktop to take trips.</summary>
    public async Task<int> CountTripsWaitingForUpdateAsync(IReadOnlyCollection<string>? pairedCompanyUids)
    {
        var count = 0;
        var isHeld = NewHeldTripCheck();

        foreach (var pending in await _outbox.GetAwaitingPushAsync(pairedCompanyUids))
        {
            if (await isHeld(pending))
            {
                count++;
            }
        }

        return count;
    }

    // Reading whether a company takes trips means reading its whole cached snapshot, so each company is asked once per pass.
    private Func<PendingCapture, Task<bool>> NewHeldTripCheck()
    {
        var offers = new Dictionary<string, bool>();
        return async pending =>
        {
            if (pending.Transaction.Trip == null)
            {
                return false;
            }

            var key = pending.CompanyUid ?? string.Empty;
            if (!offers.TryGetValue(key, out var offered))
            {
                offered = await _offersTrips(pending.CompanyUid);
                offers[key] = offered;
            }

            return !offered;
        };
    }
}
