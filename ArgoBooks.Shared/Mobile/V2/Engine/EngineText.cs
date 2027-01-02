using ArgoBooks.Shared.Localization;

namespace ArgoBooks.Shared.Mobile.V2.Engine;

// The words the engine puts in a status or an item, kept together so the tone stays the same everywhere.
internal static class EngineText
{
    public static string Offline => SharedText.Translate("You're offline. Showing the last copy of your books.");
    public static string NotReachingServer => SharedText.Translate("The connection isn't reaching Argo Books. If you're on public Wi-Fi, sign in to it first.");
    public static string ServerBusy => SharedText.Translate("The server is busy. Trying again shortly.");
    public static string ServerUnexpected => SharedText.Translate("The server answered in a way this app doesn't expect. Trying again later.");
    public static string NotChecked => SharedText.Translate("Couldn't check for new books just now. Trying again soon.");
    public static string Revoked => SharedText.Translate("This phone was disconnected from the company on your computer. Pair it again to keep sending.");
    public static string NeedsPairing => SharedText.Translate("Pair this phone again to read the latest books.");
    public static string MissingPairing => SharedText.Translate("This company's pairing details are missing on this phone. Pair it again.");
    public static string AppTooOld => SharedText.Translate("Update Argo Books on this phone to see the latest books.");
    public static string ComputerTooOld => SharedText.Translate("Update Argo Books on your computer so it can sync with this phone.");
    public static string LatestCopyUnreadable => SharedText.Translate("The latest books from your computer couldn't be opened. Showing your last copy.");
    public static string Interrupted => SharedText.Translate("Something got in the way of syncing. Trying again soon.");

    public static string TooLarge => SharedText.Translate("Too large to send. Save it again with fewer pages or smaller photos.");

    public static string PdfTooLarge => SharedText.Translate("This PDF is too large to send. Save a smaller copy of it, or take photos of its pages instead.");
    public static string PhotoMissing => SharedText.Translate("A photo for this item is missing on this phone. Edit it and add the photo again.");
    public static string NotPrepared => SharedText.Translate("This item couldn't be made ready to send. It will try again.");

    public static string PageUnreadable(int page) =>
        SharedText.Fill(SharedText.Translate("Page {0} of this receipt can't be opened on this phone. Edit the item and take that page again, or remove it."), page);
    public static string NotTakenYet => SharedText.Translate("The server didn't take this item yet. It will try again.");
    public static string DefaultRejected => SharedText.Translate("Your computer couldn't add this. Check it and send it again.");
    public static string DefaultHeld => SharedText.Translate("Your computer is keeping this until it can add it.");
    public static string DiscardedItemTitle => SharedText.Translate("Discarded item");
    public static string NoAnswer => SharedText.Translate("The server didn't answer in time. Trying again soon.");

    public static string NotCollected(string? computer) => string.IsNullOrWhiteSpace(computer)
        ? SharedText.Translate("Your computer hasn't collected these yet. Open Argo Books on your computer to book them.")
        : SharedText.Fill(SharedText.Translate("Your computer hasn't collected these yet. Open Argo Books on {0} to book them."), computer.Trim());
}
