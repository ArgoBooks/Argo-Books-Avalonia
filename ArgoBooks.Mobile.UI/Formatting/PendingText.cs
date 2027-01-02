using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Formatting;

/// <summary>Words for an item made on this phone where a list row has no room for the engine's full StatusLabel.</summary>
public static class PendingText
{
    /// <summary>"Waiting", "Sent", "Needs a look"; detail pages keep PendingItem.StatusLabel.</summary>
    public static string Short(PendingItem item) => item.State switch
    {
        PendingState.Draft => "To review".Translate(),
        PendingState.Ready when item.WaitingForComputerUpdate => "Needs an update".Translate(),
        PendingState.Ready => "Waiting".Translate(),
        PendingState.Sending => "Sending".Translate(),
        PendingState.Sent when item.StillWaiting => "Still waiting".Translate(),
        PendingState.Sent => "Sent".Translate(),
        PendingState.Booked => "Added".Translate(),
        PendingState.Held => "On hold".Translate(),
        _ => "Needs a look".Translate()
    };
}
