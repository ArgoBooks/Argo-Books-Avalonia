namespace ArgoBooks.Shared.Mobile.V2.Engine;

// The words the engine puts in a status or an item, kept together so the tone stays the same everywhere.
internal static class EngineText
{
    public const string Offline = "You're offline. Showing the last copy of your books.";
    public const string NotReachingServer = "The connection isn't reaching Argo Books. If you're on public Wi-Fi, sign in to it first.";
    public const string ServerBusy = "The server is busy. Trying again shortly.";
    public const string ServerUnexpected = "The server answered in a way this app doesn't expect. Trying again later.";
    public const string NotChecked = "Couldn't check for new books just now. Trying again soon.";
    public const string Revoked = "This phone was disconnected from the company on your computer. Pair it again to keep sending.";
    public const string NeedsPairing = "Pair this phone again to read the latest books.";
    public const string MissingPairing = "This company's pairing details are missing on this phone. Pair it again.";
    public const string AppTooOld = "Update Argo Books on this phone to see the latest books.";
    public const string ComputerTooOld = "Update Argo Books on your computer so it can sync with this phone.";
    public const string LatestCopyUnreadable = "The latest books from your computer couldn't be opened. Showing your last copy.";
    public const string Interrupted = "Something got in the way of syncing. Trying again soon.";

    public const string TooLarge = "Too large to send. Save it again with fewer pages or smaller photos.";

    public const string PdfTooLarge = "This PDF is too large to send. Save a smaller copy of it, or take photos of its pages instead.";
    public const string PhotoMissing = "A photo for this item is missing on this phone. Edit it and add the photo again.";
    public const string NotPrepared = "This item couldn't be made ready to send. It will try again.";

    public static string PageUnreadable(int page) => $"Page {page} of this receipt can't be opened on this phone. Edit the item and take that page again, or remove it.";
    public const string NotTakenYet = "The server didn't take this item yet. It will try again.";
    public const string DefaultRejected = "Your computer couldn't add this. Check it and send it again.";
    public const string DefaultHeld = "Your computer is keeping this until it can add it.";
    public const string DiscardedItemTitle = "Discarded item";
    public const string NoAnswer = "The server didn't answer in time. Trying again soon.";

    public static string NotCollected(string? computer) => string.IsNullOrWhiteSpace(computer)
        ? "Your computer hasn't collected these yet. Open Argo Books on your computer to book them."
        : $"Your computer hasn't collected these yet. Open Argo Books on {computer.Trim()} to book them.";
}
