namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>What stops a cancellation or a related CFDI, and what the SAT and the customer answered, in plain words. The texts are constants because the windows translate them when they show them.</summary>
public static class CfdiCancellationMessages
{
    // What stops a cancellation, a credit or debit note or a replacement before it goes.
    public const string ComplementsStanding = "This invoice has payments with payment complements. Cancel those complements first, then cancel the invoice.";
    public const string ComplementsStandingStep = "Cancel the payment complement of each payment on this invoice with the SAT, then send the cancellation again.";
    public const string MotiveOneOnlyForReplacing = "Motive 01 is only for a CFDI that a corrected one replaces.";
    public const string MotiveOneOnlyForReplacingStep = "To replace the CFDI, choose Fix other details. To cancel it with nothing in its place, choose motive 02, 03 or 04.";
    public const string MotiveUnknown = "This isn't one of the SAT's cancellation motives.";
    public const string MotiveUnknownStep = "Choose motive 02, 03 or 04.";
    public const string MotiveFourOnlyForGlobal = "Motive 04 is only for a global invoice to the general public.";
    public const string MotiveFourOnlyForGlobalStep = "For an invoice made out to a customer, choose motive 02 or 03.";
    public const string DeadlinePassed = "The SAT takes a cancellation only until the end of the month the annual return for the CFDI's year is due, and that day has passed.";
    public const string DeadlinePassedStep = "Issue a credit note (CFDI de egreso) for the amount instead.";
    public const string NotStamped = "The invoice has no folio fiscal yet, so the SAT has nothing to cancel or relate to.";
    public const string NotStampedStep = "Wait until Facturapi has stamped the invoice, then try again.";
    public const string AlreadyCancelling = "A cancellation of this CFDI is already with the SAT.";
    public const string AlreadyCancellingStep = "Wait for the SAT's answer before you change this invoice again.";
    public const string AlreadyCancelled = "The SAT has cancelled this CFDI, so nothing more can be issued against it.";
    public const string AlreadyCancelledStep = "To bill the sale again, make a new invoice.";

    // What Facturapi and the SAT answered.
    public const string Refused = "The SAT didn't take the cancellation.";
    public const string RefusedStep = "Read the SAT's message below, put it right and send the cancellation again.";
    public const string NotCancelable = "The SAT says this CFDI can't be cancelled, usually because a payment complement or another CFDI still relates to it.";
    public const string NotCancelableStep = "Cancel the CFDIs that relate to it first, or issue a credit note (CFDI de egreso) instead.";
    public const string OtherRfc = "This CFDI was stamped under another RFC than the Facturapi organization this key belongs to.";
    public const string OtherRfcStep = "In Settings, E-invoicing, paste the key of the organization that stamped the invoice.";
    public const string NotFound = "Facturapi has no CFDI with this invoice's Facturapi ID.";
    public const string NotFoundStep = "Check in Facturapi that the invoice is there, then send the cancellation again.";
    public const string CustomerRefused = "Your customer turned down the cancellation in the SAT's portal, so the CFDI still stands.";
    public const string CustomerRefusedStep = "Talk to your customer. Once they agree, send the cancellation again.";
    public const string Expired = "Your customer didn't answer the cancellation in time. After an earlier refusal, saying nothing doesn't count as yes, so the CFDI still stands.";
    public const string ExpiredStep = "Ask your customer to accept the cancellation in the SAT's portal, then send it again.";
    public const string NoRequest = "The SAT has no cancellation request for this CFDI, so it still stands.";
    public const string NoRequestStep = "Send the cancellation again.";
    public const string ReplacementGone = "The replacement invoice was deleted, so the SAT can't be told which CFDI takes this one's place.";
    public const string ReplacementGoneStep = "Cancel the invoice in full with motive 02 instead, then make a new invoice.";

    // History lines.
    public const string SatChecking = "Waiting for the SAT to confirm the cancellation";
    public const string WaitingForReplacement = "Waiting for you to stamp the replacement invoice. Argo cancels this CFDI right after.";
    public const string RefusedByCustomer = "Your customer turned down the cancellation";
    public const string NotAnswered = "Your customer didn't answer the cancellation in time";
    public const string WaitingForKey = "Waiting for the Facturapi key in Settings";
    public const string KeyDoesNotMatch = "Waiting for a Facturapi key for the mode the invoice was stamped in";
    public const string CouldNotReach = "Couldn't reach Facturapi, trying again soon";
}
