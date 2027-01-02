namespace ArgoBooks.Core.Services;

/// <summary>Whether Singapore's GST F5, F7 and InvoiceNow and the Philippine BIR CAS pack are switched on, which waits until the owner has tested them.</summary>
public static class SgPhRelease
{
    public static bool Ready { get; internal set; }
}
