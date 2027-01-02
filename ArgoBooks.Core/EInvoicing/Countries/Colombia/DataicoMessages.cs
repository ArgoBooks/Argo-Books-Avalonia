namespace ArgoBooks.Core.EInvoicing.Colombian;

/// <summary>What Dataico's answers and DIAN's rules mean, in plain words. The texts are constants because the windows translate them when they show them.</summary>
public static class DataicoMessages
{
    // Connection test.
    public const string NoToken = "Paste the API key you created in Dataico under Opciones, Configuración, Llaves API first.";
    public const string NoAccount = "Paste your Dataico account ID first. Dataico shows it beside your API keys.";
    public const string AccountWrong = "The Dataico account ID is a code of 32 letters and digits in five groups, such as 7c1e4a92-3b58-4f0d-9e26-58a1d3c7f40b. Copy it again from Dataico.";
    public const string TokenRefused = "Dataico didn't accept this API key. Create a new one in Dataico under Opciones, Configuración, Llaves API and paste it here.";
    public const string Unavailable = "Dataico isn't answering right now. Try again in a few minutes.";
    public const string ConnectedTest = "Connected to Dataico in the test environment (PRUEBAS). Test documents never count for DIAN.";
    public const string ConnectedLive = "Connected to Dataico. Every invoice you issue now goes to DIAN for validation.";
    public const string ConnectedWithRanges = "Connected to Dataico. DIAN's numbering resolutions were read and are listed below.";

    // History lines.
    public const string Validated = "DIAN validated the document through Dataico";
    public const string ValidatedTest = "Validated in DIAN's test environment through Dataico, so it doesn't count for DIAN";
    public const string EmailedToCustomer = "Dataico emailed the document to your customer with its XML and DIAN's answer";
    public const string EmailFailed = "Dataico couldn't email the document to your customer, so send it to them yourself";
    public const string DianNotAnswering = "DIAN isn't answering, so Dataico sends the document as soon as DIAN is back (contingency type 04)";
    public const string Unreachable = "Couldn't reach Dataico, trying again soon";
    public const string CustomerAccepted = "Your customer accepted the invoice in DIAN's register (RADIAN)";
    public const string CustomerRejected = "Your customer rejected the invoice in DIAN's register (RADIAN)";

    // What a refusal means and what to do about it.
    public const string Refused = "DIAN or Dataico found something on the document that DIAN's rules don't allow.";
    public const string RefusedStep = "Fix what the message names, then send the document again. It keeps its number.";
    public const string TokenNotAccepted = "Dataico didn't accept the API key.";
    public const string TokenNotAcceptedStep = "In Settings, E-invoicing, paste a new API key from Dataico and press Test connection.";
    public const string EmailMissing = "The customer has no email, which DIAN asks for on an invoice to a business (rule FAK55).";
    public const string EmailMissingStep = "Add the customer's invoicing email, then send the invoice again.";
    public const string CheckDigitWrong = "The customer's NIT or its check digit doesn't match (rules FAK24 and FAK25).";
    public const string CheckDigitWrongStep = "Check the customer's NIT against their RUT.";
    public const string SellerNameWrong = "The company's NIT doesn't match the name DIAN's RUT holds for it (rule FAJ44b).";
    public const string SellerNameWrongStep = "In Settings, E-invoicing, enter the name exactly as box 35 of your RUT gives it.";
    public const string RangeExpired = "The invoice date is after the end of the numbering resolution (rule FAB08a).";
    public const string RangeExpiredStep = "Ask DIAN for a new numbering resolution in MUISCA, then add it in Settings, E-invoicing.";
    public const string RangeUsedUp = "The invoice number is past the end of the numbering resolution's range (rule FAD05c).";
    public const string RangeUsedUpStep = "Ask DIAN for a new numbering resolution in MUISCA, then add it in Settings, E-invoicing.";
    public const string Duplicate = "Dataico already holds a document with this number.";
    public const string DuplicateStep = "Open the document in Dataico to see whether DIAN validated it, then contact Dataico's support to release the number.";
    public const string NumberClash = "Dataico already holds a document with this number for another buyer or another total, so Argo sent nothing.";
    public const string NumberClashStep = "Look the number up in your Dataico account. If it was used outside Argo, move the resolution's next number past it in Settings, E-invoicing, then make this document again so it takes a new number.";
}
