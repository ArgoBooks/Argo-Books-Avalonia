using ArgoBooks.Shared.Localization;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Shared.Mobile.V2;

// Where something made on this phone is on its way into the books.
public enum PendingState
{
    // Photos saved the moment they were taken, not reviewed yet; a draft is never sent.
    Draft,

    // Saved and waiting to send.
    Ready,

    // On its way to the server right now.
    Sending,

    // The server has it and the computer has not booked it yet.
    Sent,

    // In the books; the phone keeps it 30 days for its photos and history, then cleans it up.
    Booked,

    // Refused by the computer or the server; the user edits and resends it, or discards it.
    Rejected,

    // Kept by the computer without booking, for example a kind it needs an update for; it books it later.
    Held
}

// Codes the phone gives an item itself, beside the computer's PhoneOpCodes.
public static class PendingCodes
{
    // The server refused it for its size; saving it again with smaller photos fixes it.
    public const string TooLarge = "PAYLOAD_TOO_LARGE";

    // The item's saved details can't be opened on this phone; its photos are kept.
    public const string Unreadable = "UNREADABLE";
}

// One thing made on this phone, as the lists and the Sync and activity screen show it; every change publishes a new copy.
public sealed class PendingItem
{
    // The op's id, made once on the phone and kept through every retry.
    public required string Id { get; init; }

    // The company it was made for; it is only ever sent there.
    public required string CompanyUid { get; init; }

    // One of PhoneOpKinds.
    public required string Kind { get; init; }

    public required PendingState State { get; init; }

    // When it was first saved, in UTC.
    public DateTime CreatedAt { get; init; }

    // When its state or contents last changed, in UTC.
    public DateTime UpdatedAt { get; init; }

    // The last time the phone tried to send it, in UTC.
    public DateTime? LastAttemptAt { get; init; }

    // How many sends have been tried since it was last saved.
    public int Attempts { get; init; }

    // When the server confirmed it has it, in UTC.
    public DateTime? SentAt { get; init; }

    // When the phone saw it in the books, in UTC.
    public DateTime? BookedAt { get; init; }

    // One of PhoneOpCodes or PendingCodes when it was rejected or held.
    public string? Code { get; init; }

    // What went wrong, in plain words the screen shows as they are.
    public string? Error { get; init; }

    // The op as the user saved it; null for a draft, which has photos only.
    public PhoneOp? Op { get; init; }

    // Full paths of the photos or PDFs kept with it on this phone, in page order.
    public IReadOnlyList<string> Attachments { get; init; } = [];

    // What the computer did with it, once known.
    public PhoneOpResult? Result { get; init; }

    // A short name for lists, such as the supplier or customer.
    public string Title { get; init; } = string.Empty;

    // The money involved in the company's currency, or null when the kind has none.
    public decimal? Amount { get; init; }

    // The date of the record it makes, such as the receipt or trip date.
    public DateOnly? Date { get; init; }

    // One of PhoneOpSources for an expense or revenue.
    public string? Source { get; init; }

    // Waiting to send because the computer's version of Argo Books doesn't take this kind yet.
    public bool WaitingForComputerUpdate { get; init; }

    // Sent more than 7 days ago and still missing from a newer copy of the books.
    public bool StillWaiting { get; init; }

    // Ready, but its photos wait for Wi-Fi because the phone is on mobile data and photos aren't allowed there.
    public bool WaitingForWifi { get; init; }

    public bool NeedsAttention => State is PendingState.Rejected or PendingState.Held;

    // Not on the server yet, so it exists only on this phone.
    public bool IsOnlyOnPhone => State is PendingState.Draft or PendingState.Ready or PendingState.Sending
        || (State == PendingState.Rejected && Code == PendingCodes.TooLarge);

    public bool CanEdit => State is PendingState.Draft or PendingState.Ready or PendingState.Rejected or PendingState.Held;

    public bool CanDiscard => State is PendingState.Draft or PendingState.Ready or PendingState.Rejected
        or PendingState.Held or PendingState.Booked
        || (State == PendingState.Sent && StillWaiting);

    public bool CanRetry => State is PendingState.Ready or PendingState.Rejected or PendingState.Held
        || (State == PendingState.Sent && StillWaiting);

    // The words for the item's status pill.
    public string StatusLabel => State switch
    {
        PendingState.Draft => SharedText.Translate("To review"),
        PendingState.Ready when WaitingForComputerUpdate => SharedText.Translate("Needs an update on your computer"),
        PendingState.Ready when WaitingForWifi => SharedText.Translate("Waiting for Wi-Fi"),
        PendingState.Ready => SharedText.Translate("Waiting to send"),
        PendingState.Sending => SharedText.Translate("Sending"),
        PendingState.Sent when StillWaiting => SharedText.Translate("Still waiting for your computer"),
        PendingState.Sent => SharedText.Translate("Sent, waiting for your computer"),
        PendingState.Booked => SharedText.Translate("Added to your books"),
        _ => SharedText.Translate("Needs attention")
    };
}
