using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.SampleBooks;

/// <summary>Every word the sample books show, in one place for translation.</summary>
public static class SampleBooksText
{
    public static string Explore => "Explore with sample books".Translate();

    public static string StripTitle => "Sample books".Translate();
    public static string StripBody => "Nothing here is real, and nothing leaves this phone.".Translate();
    public static string Leave => "Leave sample books".Translate();

    public static string LeaveTitle => "Leave sample books?".Translate();
    public static string LeaveMessage => "Everything you added to the sample books is deleted from this phone. You can explore them again any time.".Translate();
    public static string LeaveConfirm => "Leave".Translate();

    public static string CantEnter => "The sample books couldn't open just now. Try again.".Translate();

    /// <summary>What the sample books say once something made on the phone is "in the books".</summary>
    public static string Booked(string kind) => kind switch
    {
        PhoneOpKinds.InvoiceRemind => "Kept in the sample books. No email was sent.".Translate(),
        PhoneOpKinds.InvoiceCreate => "Added to the sample books. No email was sent.".Translate(),
        _ => "Added to the sample books.".Translate()
    };
}
