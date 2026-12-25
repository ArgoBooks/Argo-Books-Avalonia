using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.SampleBooks;

/// <summary>Every word the sample books show, in one place for translation.</summary>
public static class SampleBooksText
{
    public const string Explore = "Explore with sample books";

    public const string StripTitle = "Sample books";
    public const string StripBody = "Nothing here is real, and nothing leaves this phone.";
    public const string Leave = "Leave sample books";

    public const string LeaveTitle = "Leave sample books?";
    public const string LeaveMessage = "Everything you added to the sample books is deleted from this phone. You can explore them again any time.";
    public const string LeaveConfirm = "Leave";

    public const string CantEnter = "The sample books couldn't open just now. Try again.";

    /// <summary>What the sample books say once something made on the phone is "in the books".</summary>
    public static string Booked(string kind) => kind switch
    {
        PhoneOpKinds.InvoiceRemind => "Kept in the sample books. No email was sent.",
        PhoneOpKinds.InvoiceCreate => "Added to the sample books. No email was sent.",
        _ => "Added to the sample books."
    };
}
