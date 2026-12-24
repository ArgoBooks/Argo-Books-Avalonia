using ArgoBooks.Shared.Mobile.V2;

namespace ArgoBooks.Mobile.UI.Formatting;

/// <summary>Words for an item made on this phone where a list row has no room for the engine's full StatusLabel.</summary>
public static class PendingText
{
    /// <summary>"Waiting", "Sent", "Needs a look"; detail pages keep PendingItem.StatusLabel.</summary>
    public static string Short(PendingItem item) => item.State switch
    {
        PendingState.Draft => "To review",
        PendingState.Ready when item.WaitingForComputerUpdate => "Needs an update",
        PendingState.Ready => "Waiting",
        PendingState.Sending => "Sending",
        PendingState.Sent when item.StillWaiting => "Still waiting",
        PendingState.Sent => "Sent",
        PendingState.Booked => "Added",
        PendingState.Held => "On hold",
        _ => "Needs a look"
    };
}
