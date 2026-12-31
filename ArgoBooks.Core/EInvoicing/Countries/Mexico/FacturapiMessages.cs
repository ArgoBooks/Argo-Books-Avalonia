namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>What Facturapi's answers and the SAT's states mean, in plain words. The texts are constants because the windows translate them when they show them.</summary>
public static class FacturapiMessages
{
    // Connection test.
    public const string KeyRefused = "Facturapi didn't accept this key. Copy the organization's test or live key again from its API keys page in Facturapi.";
    public const string ConnectedTest = "Connected to Facturapi in test mode. Test invoices never reach the SAT.";
    public const string ConnectedLive = "Connected to Facturapi. Every invoice you issue is now stamped and sent to the SAT.";

    // History lines.
    public const string Stamped = "Stamped by Facturapi and sent to the SAT";
    public const string EmailedToCustomer = "Facturapi emailed the PDF and XML to your customer";
    public const string CancelRequested = "Cancellation sent to the SAT";
    public const string WaitingForAcceptance = "Waiting for your customer to accept the cancellation in the SAT's portal";
    public const string Cancelled = "The SAT cancelled the CFDI";
    public const string PaymentComplementStamped = "Payment complement stamped for this invoice";
}
