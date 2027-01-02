namespace ArgoBooks.Core.EInvoicing.Emirati;

/// <summary>The UAE's problem, status and history texts, kept as constants because the windows translate them when they show them and the translation tool reads constants.</summary>
public static class UaeMessages
{
    public const string SellerTrnMissing = "Your company's TRN is missing or isn't 15 digits starting with 1.";
    public const string SellerTrnStep = "In Settings, E-invoicing, enter your TRN. A business not registered for VAT enters its 10-digit TIN.";
    public const string SellerLicenceMissing = "Your company's trade licence number is missing.";
    public const string SellerLicenceStep = "In Settings, E-invoicing, enter your trade licence number and who issued it.";
    public const string SellerAuthorityMissing = "The authority that issued your trade licence is missing.";
    public const string SellerAuthorityStep = "In Settings, E-invoicing, enter the issuing authority, such as Dubai Economy and Tourism.";
    public const string SellerAddressMissing = "Your company's address needs a street and a city.";
    public const string SellerAddressStep = "In Settings, Company, fill in your street and city.";
    public const string BuyerTrnMissing = "Your customer's TRN or TIN is missing.";
    public const string BuyerTrnStep = "Open the customer and enter their 15-digit TRN, or their 10-digit TIN if they aren't registered for VAT.";
    public const string BuyerLicenceMissing = "Your customer's trade licence or other registration number is missing.";
    public const string BuyerLicenceStep = "Open the customer and enter their trade licence number.";
    public const string BuyerAuthorityMissing = "The authority that issued your customer's trade licence is missing.";
    public const string BuyerAuthorityStep = "Open the customer and enter who issued their trade licence.";
    public const string BuyerEmirateMissing = "Your customer's emirate is missing.";
    public const string BuyerEmirateStep = "Open the customer and choose the emirate of their address.";
    public const string BuyerAddressMissing = "Your customer's address needs a street and a city.";
    public const string BuyerAddressStep = "Open the customer and fill in their street and city.";
    public const string NotRegisteredCategory = "A business not registered for VAT can only issue exempt or out-of-scope lines.";
    public const string NotRegisteredCategoryStep = "Use an exempt or outside-the-scope tax code, or enter your TRN once you are registered.";
    public const string StandardRateWrong = "A standard-rated line must be 5%.";
    public const string StandardRateStep = "Pick the 5% VAT tax code for the line.";
    public const string ExemptReasonMissing = "An exempt line needs the reason it is exempt.";
    public const string ExemptReasonStep = "Open the tax code and choose why it is exempt, such as financial services or residential buildings.";
    public const string ReverseChargeBuyer = "Domestic reverse charge needs your customer's TRN.";
    public const string ReverseChargeBuyerStep = "Open the customer and enter their 15-digit TRN.";
    public const string ReverseChargeGtin = "A reverse-charge item needs its barcode (GTIN).";
    public const string ReverseChargeGtinStep = "Open the product and enter its barcode.";
    public const string DueDateMissing = "A UAE e-invoice needs a due date.";
    public const string DueDateStep = "Set a due date on the invoice.";
    public const string CreditReasonMissing = "A UAE credit note needs one of the FTA's reasons.";
    public const string CreditReasonStep = "Issue the credit note again and choose why it is issued.";
    public const string OriginalMissing = "A UAE credit note must name the invoice it corrects.";
    public const string OriginalStep = "Make the credit note from the original invoice, so Argo adds its number and date.";
    public const string SummaryPeriodMissing = "A summary invoice needs the period it covers.";
    public const string SummaryPeriodStep = "Set the start and end of the billing period on the invoice.";
    public const string AgentBillingNotSupported = "Argo Books can't send disclosed agent billing yet, because it needs the principal's details.";
    public const string AgentBillingStep = "Untick disclosed agent billing, or send this invoice from your provider's own portal.";
    public const string DeliveryAddressMissing = "E-commerce sales and exports need a delivery address.";
    public const string DeliveryAddressStep = "Open the customer and fill in their address.";
    public const string AccountMissing = "The A-Cube sign-in is missing, so the invoice can't be sent.";
    public const string AccountStep = "In Settings, E-invoicing, enter the email and password of your A-Cube sub-account and press Test connection.";

    public const string LoginRefused = "A-Cube didn't accept the email and password. Check the sub-account's details.";
    public const string TinMissing = "Enter your TRN first. Argo reserves your TIN, its first ten digits, with A-Cube.";
    public const string TinTaken = "Another A-Cube account already holds this TIN. Sign in with the account that reserved it.";
    public const string TinRefused = "A-Cube says this TIN isn't valid. Check your TRN.";
    public const string Reserved = "Signed in to A-Cube and your TIN is reserved for 7 days. Choose A-Cube in EmaraTax to finish.";
    public const string Pending = "Signed in to A-Cube. The FTA is confirming your choice of A-Cube in EmaraTax.";
    public const string Active = "Connected to A-Cube. Your business is active, so invoices can go out.";
    public const string Inactive = "Signed in, but A-Cube has your business as inactive. Check it in A-Cube's dashboard.";
    public const string SubAccountOnly = "Signed in to A-Cube. This sub-account can't manage your business, so reserve your TIN with your main A-Cube login.";
    public const string Unreachable = "Argo Books couldn't reach A-Cube. Check your internet connection and try again.";

    public const string WaitingForAccount = "Waiting for the A-Cube sign-in";
    public const string CouldNotReach = "Couldn't reach A-Cube, trying again soon";
    public const string SentToProvider = "Sent to A-Cube";
    public const string StillSending = "A-Cube is delivering it";
    public const string DeliveryRetrying = "The buyer's provider didn't take it yet. A-Cube keeps trying";
    public const string Delivered = "Delivered to the buyer's provider over Peppol";
    public const string ReportedOnly = "Reported to the FTA only. Send your customer the PDF tax invoice";
    public const string BuyerAccepted = "Accepted by the buyer";
    public const string BuyerRejected = "Rejected by the buyer";
    public const string ReportAccepted = "Reported to the FTA";
    public const string ReportRejected = "The FTA refused the report";
    public const string ReportFailed = "The report to the FTA didn't go through";

    public const string FileRefused = "A-Cube refused the invoice.";
    public const string FileRefusedStep = "Fix what A-Cube names, then send the invoice again.";
    public const string Duplicate = "A-Cube already has a document with this number.";
    public const string DuplicateStep = "Check the invoice in A-Cube's dashboard. If it didn't go out, issue it again with a new number.";
    public const string CustomerRefused = "The buyer's system refused the invoice.";
    public const string CustomerRefusedStep = "Issue a credit note, fix what the buyer named, and send a new invoice.";
    public const string ReportRefusedMeaning = "The FTA refused the tax data A-Cube reported for this document.";
    public const string ReportRefusedStep = "Check the document in A-Cube's dashboard and contact A-Cube's support.";
}
