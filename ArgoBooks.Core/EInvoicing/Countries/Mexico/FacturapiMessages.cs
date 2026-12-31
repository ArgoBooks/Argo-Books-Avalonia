namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>What Facturapi's answers and the SAT's states mean, in plain words. The texts are constants because the windows translate them when they show them.</summary>
public static class FacturapiMessages
{
    // Connection test.
    public const string KeyRefused = "Facturapi didn't accept this key. Copy the organization's test or live key again from its API keys page in Facturapi.";
    public const string ConnectedTest = "Connected to Facturapi in test mode. Test invoices never reach the SAT.";
    public const string ConnectedLive = "Connected to Facturapi. Every invoice you issue is now stamped and sent to the SAT.";
    public const string NoKey = "Paste the organization's test or live key from Facturapi first.";
    public const string UserKey = "This is your account's user key. Paste the organization's own test or live key instead.";
    public const string Unavailable = "Facturapi isn't answering right now. Try again in a few minutes.";
    public const string OtherRfc = "This key belongs to a Facturapi organization with a different RFC. Paste the key of the organization for your RFC.";
    public const string LiveNotReady = "Facturapi can't stamp live invoices for this organization yet. Finish the steps below in Facturapi, then connect again.";

    // History lines.
    public const string Stamped = "Stamped by Facturapi and sent to the SAT";
    public const string StampedTest = "Stamped by Facturapi in test mode, so the SAT doesn't see it";
    public const string EmailedToCustomer = "Facturapi emailed the PDF and XML to your customer";
    public const string EmailFailed = "Facturapi couldn't email the invoice to your customer, so send it to them yourself";
    public const string StampPending = "The SAT's stamping service is slow to answer, so Facturapi keeps trying for up to an hour";
    public const string FetchingXml = "Stamped, fetching the stamped XML from Facturapi";
    public const string Unreachable = "Couldn't reach Facturapi, trying again soon";
    public const string CancelRequested = "Cancellation sent to the SAT";
    public const string WaitingForAcceptance = "Waiting for your customer to accept the cancellation in the SAT's portal";
    public const string Cancelled = "The SAT cancelled the CFDI";
    public const string PaymentComplementStamped = "Payment complement stamped for this invoice";

    // What a refusal means and what to do about it.
    public const string Refused = "Facturapi or the SAT found something on the invoice that a CFDI can't carry.";
    public const string RefusedStep = "Fix what the message names, then send the invoice again.";
    public const string KeyNotAccepted = "Facturapi didn't accept the organization's key.";
    public const string KeyNotAcceptedStep = "In Settings, E-invoicing, paste the organization's test or live key again and connect.";
    public const string NotReady = "Facturapi can't stamp for your organization yet: its fiscal details, CSD certificate or Carta Manifiesto are missing.";
    public const string NotReadyStep = "Finish your organization's setup in Facturapi, then send the invoice again.";
    public const string NoPlan = "Your Facturapi plan doesn't allow stamping these invoices, or its payment is due.";
    public const string NoPlanStep = "Check your plan and payment in Facturapi, then send the invoice again.";
    public const string NameMismatch = "The customer's name doesn't match the name the SAT has for their RFC.";
    public const string NameMismatchStep = "Enter the customer's name as their Constancia de Situación Fiscal gives it, without S.A. de C.V. or a similar company type.";
    public const string PostalCodeMismatch = "The customer's postal code doesn't match the fiscal address the SAT has for their RFC.";
    public const string PostalCodeMismatchStep = "In the customer's e-invoicing details, enter the postal code their Constancia de Situación Fiscal gives.";
    public const string RfcNotFound = "The SAT has no record of the customer's RFC.";
    public const string RfcNotFoundStep = "Check the customer's RFC against their Constancia de Situación Fiscal.";
    public const string RegimenMismatch = "The SAT doesn't have the customer's RFC under this régimen fiscal.";
    public const string RegimenMismatchStep = "In the customer's e-invoicing details, choose the régimen their Constancia de Situación Fiscal gives.";
    public const string StampFailed = "Facturapi couldn't stamp the invoice: the SAT's stamping service didn't answer for an hour.";
    public const string StampFailedStep = "Send the invoice again.";
}
