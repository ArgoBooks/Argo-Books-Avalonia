using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Shared.Mobile.V2;

// One paired company's books on this phone: the last copy from the computer plus everything made here that isn't in it yet.
// Every member is safe to call from the UI thread; the work runs on background threads.
public interface IBooks
{
    string CompanyUid { get; }

    // The token this phone signs other requests with for this company, such as receipt reads; null until pairing is complete.
    string? DeviceToken { get; }

    // The company's name from the books, or the label it was paired with until the first copy arrives.
    string CompanyName { get; }

    // The cached books have been read from storage, so Snapshot is as good as it gets without the network.
    bool IsLoaded { get; }

    // The books, read-only: a new object replaces it on every change and the old one is never modified. Null before the first copy.
    PhoneSnapshot? Snapshot { get; }

    // Everything made on this phone for this company that the books don't have yet, plus booked items for 30 days, newest first.
    IReadOnlyList<PendingItem> Pending { get; }

    SyncStatus Status { get; }

    // Raised on any thread after Snapshot, Pending or Status changes; the UI moves to its own thread before touching controls.
    event EventHandler? Changed;

    // Reads the cached books from storage; calling it again does nothing.
    Task LoadAsync(CancellationToken ct = default);

    // Fetches the latest books, sends what is waiting and matches results; joins a run already going rather than starting a second.
    Task RefreshAsync(CancellationToken ct = default);

    // Whether the computer takes this kind of item; others wait until it is updated.
    bool Supports(string kind);

    // A new op for this company with the phone's id, app version and the revision of the books shown filled in.
    PhoneOp CreateOp<T>(string kind, T data);

    PendingItem? FindPending(string id);

    // Saves photos as a draft before anything else happens; the files are copied in and the caller's own files are left alone.
    Task<PendingItem> SaveDraftAsync(IReadOnlyList<string> photoFiles, string kind = PhoneOpKinds.ExpenseAdd,
        string source = PhoneOpSources.Scan, CancellationToken ct = default);

    // Saves an op ready to send and starts sending; an op whose id matches a draft or an editable item replaces it under the same id.
    Task<PendingItem> SaveAsync(PhoneOp op, IReadOnlyList<string> attachmentFiles, CancellationToken ct = default);

    // Sends an item again now; resending is safe because the computer books an op id once.
    Task RetryAsync(string id);

    // Removes an item the user no longer wants; false when it can't be, such as one already sent.
    Task<bool> DiscardAsync(string id);

    // Shows the older copy of the books the computer sent in place of the newer one.
    Task AcceptOlderCopyAsync();

    // Keeps the books shown and drops the older copy, so that copy isn't offered again.
    Task KeepNewerCopyAsync();

    // Hides the notice that the books now come from a different copy of the file.
    Task DismissNoticeAsync();
}
