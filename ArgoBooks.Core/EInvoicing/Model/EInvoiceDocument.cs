namespace ArgoBooks.Core.EInvoicing.Model;

/// <summary>
/// One invoice or corrective document in the EN 16931 semantic model, which every country's file is written from and every reader fills.
/// The BT and BG numbers are the standard's business terms and groups.
/// </summary>
public sealed class EInvoiceDocument
{
    /// <summary>BT-1.</summary>
    public string Number { get; set; } = string.Empty;

    /// <summary>BT-2.</summary>
    public DateOnly IssueDate { get; set; }

    /// <summary>The time of issue, which Croatia and Greece need.</summary>
    public TimeOnly? IssueTime { get; set; }

    /// <summary>BT-3, from UNTDID 1001: 380 invoice, 381 credit note, 383 debit note, 384 corrected invoice, 389 self-billed.</summary>
    public string TypeCode { get; set; } = EInvoiceTypeCodes.Invoice;

    /// <summary>BT-5, ISO 4217.</summary>
    public string Currency { get; set; } = "EUR";

    /// <summary>BT-6, when VAT is accounted in another currency.</summary>
    public string? TaxCurrency { get; set; }

    /// <summary>The rate from the invoice currency to the tax currency that BT-111 was worked out with.</summary>
    public decimal? TaxCurrencyRate { get; set; }

    /// <summary>BT-7.</summary>
    public DateOnly? TaxPointDate { get; set; }

    /// <summary>BT-8, UNTDID 2005.</summary>
    public string? TaxPointDateCode { get; set; }

    /// <summary>BT-9.</summary>
    public DateOnly? DueDate { get; set; }

    /// <summary>BT-10, the German Leitweg-ID for a public buyer.</summary>
    public string? BuyerReference { get; set; }

    /// <summary>BT-11.</summary>
    public string? ProjectReference { get; set; }

    /// <summary>BT-12.</summary>
    public string? ContractReference { get; set; }

    /// <summary>BT-13.</summary>
    public string? OrderReference { get; set; }

    /// <summary>BT-14.</summary>
    public string? SalesOrderReference { get; set; }

    /// <summary>BT-19.</summary>
    public string? BuyerAccountingReference { get; set; }

    /// <summary>BT-20.</summary>
    public string? PaymentTerms { get; set; }

    /// <summary>BT-23.</summary>
    public string? BusinessProcess { get; set; }

    /// <summary>BT-24, the specification identifier that names the CIUS or extension the file follows.</summary>
    public string? Specification { get; set; }

    /// <summary>BG-1.</summary>
    public List<EInvoiceNote> Notes { get; set; } = [];

    /// <summary>BG-3, required on every corrective document.</summary>
    public List<EInvoicePrecedingInvoice> PrecedingInvoices { get; set; } = [];

    /// <summary>BG-4.</summary>
    public EInvoiceParty Seller { get; set; } = new();

    /// <summary>BG-7.</summary>
    public EInvoiceParty Buyer { get; set; } = new();

    /// <summary>BG-10.</summary>
    public EInvoiceParty? Payee { get; set; }

    /// <summary>BG-11.</summary>
    public EInvoiceParty? SellerTaxRepresentative { get; set; }

    /// <summary>BG-13.</summary>
    public EInvoiceDelivery? Delivery { get; set; }

    /// <summary>BG-14 at document level.</summary>
    public EInvoicePeriod? InvoicePeriod { get; set; }

    /// <summary>BG-16.</summary>
    public List<EInvoicePaymentInstruction> PaymentInstructions { get; set; } = [];

    /// <summary>BG-20 and BG-21: the document's allowances (discounts) and charges (fees, shipping).</summary>
    public List<EInvoiceAllowanceCharge> AllowancesCharges { get; set; } = [];

    /// <summary>BG-22.</summary>
    public EInvoiceTotals Totals { get; set; } = new();

    /// <summary>BG-23, one row per VAT category and rate.</summary>
    public List<EInvoiceVatBreakdown> VatBreakdown { get; set; } = [];

    /// <summary>BG-24.</summary>
    public List<EInvoiceAttachment> Attachments { get; set; } = [];

    /// <summary>BG-25.</summary>
    public List<EInvoiceLine> Lines { get; set; } = [];

    /// <summary>What only one country's file carries, which EN 16931 has no place for.</summary>
    public EInvoiceCountryData Country { get; set; } = new();

    /// <summary>Set by a reader: the format the document came in and its original bytes.</summary>
    public EInvoiceSource? Source { get; set; }

    /// <summary>Why a corrective document was issued, as printed on it.</summary>
    public string? CorrectionReason { get; set; }

    /// <summary>What the builder found on the invoice that the file can't carry, such as a flat tax amount; the checks report these first.</summary>
    public List<Records.EInvoiceProblem> BuildProblems { get; set; } = [];

    public bool IsCorrection => TypeCode is EInvoiceTypeCodes.CreditNote or EInvoiceTypeCodes.DebitNote or EInvoiceTypeCodes.Corrected
                                || PrecedingInvoices.Count > 0;
}

public static class EInvoiceTypeCodes
{
    public const string Invoice = "380";
    public const string CreditNote = "381";
    public const string DebitNote = "383";
    public const string Corrected = "384";
    public const string SelfBilled = "389";
    public const string Prepayment = "386";
}

/// <summary>BG-1.</summary>
public sealed class EInvoiceNote
{
    /// <summary>BT-21, UNTDID 4451.</summary>
    public string? SubjectCode { get; set; }

    /// <summary>BT-22.</summary>
    public string Text { get; set; } = string.Empty;
}

/// <summary>BG-3.</summary>
public sealed class EInvoicePrecedingInvoice
{
    /// <summary>BT-25.</summary>
    public string Number { get; set; } = string.Empty;

    /// <summary>BT-26.</summary>
    public DateOnly? IssueDate { get; set; }

    /// <summary>The number the tax system gave the original, such as its KSeF number, MARK or SdI identifier.</summary>
    public string? SystemId { get; set; }
}

/// <summary>An identifier with its scheme, such as a legal registration number or an electronic address.</summary>
public sealed class EInvoiceId
{
    public string Value { get; set; } = string.Empty;

    /// <summary>The scheme: an ISO 6523 ICD for party identifiers, or an EAS code such as 0245, 9934 or EM for electronic addresses.</summary>
    public string? Scheme { get; set; }

    public EInvoiceId() { }

    public EInvoiceId(string value, string? scheme = null)
    {
        Value = value;
        Scheme = scheme;
    }

    public override string ToString() => Scheme == null ? Value : $"{Scheme}:{Value}";
}

/// <summary>BG-4 or BG-7, and the payee and tax representative.</summary>
public sealed class EInvoiceParty
{
    /// <summary>BT-27 or BT-44.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>BT-28 or BT-45.</summary>
    public string? TradingName { get; set; }

    /// <summary>BT-29 or BT-46.</summary>
    public List<EInvoiceId> Identifiers { get; set; } = [];

    /// <summary>BT-30 or BT-47.</summary>
    public EInvoiceId? LegalRegistrationId { get; set; }

    /// <summary>BT-31 or BT-48, with its country prefix.</summary>
    public string? VatId { get; set; }

    /// <summary>BT-32, the seller's national tax number when it differs from the VAT ID.</summary>
    public string? TaxRegistrationId { get; set; }

    /// <summary>BT-33.</summary>
    public string? AdditionalLegalInfo { get; set; }

    /// <summary>BT-34 or BT-49.</summary>
    public EInvoiceId? ElectronicAddress { get; set; }

    /// <summary>BG-5 or BG-8.</summary>
    public EInvoiceAddress Address { get; set; } = new();

    /// <summary>BG-6 or BG-9.</summary>
    public EInvoiceContact? Contact { get; set; }

    /// <summary>A private person rather than a business, which several countries send differently.</summary>
    public bool IsConsumer { get; set; }
}

/// <summary>BG-5, BG-8, BG-12 or BG-15.</summary>
public sealed class EInvoiceAddress
{
    public string? Line1 { get; set; }
    public string? Line2 { get; set; }
    public string? Line3 { get; set; }
    public string? City { get; set; }
    public string? PostCode { get; set; }

    /// <summary>The ISO 3166-2 subdivision, such as RO-CJ, or a Bucharest sector code.</summary>
    public string? Subdivision { get; set; }

    /// <summary>ISO 3166-1 alpha-2.</summary>
    public string CountryCode { get; set; } = string.Empty;
}

/// <summary>BG-6 or BG-9.</summary>
public sealed class EInvoiceContact
{
    public string? Name { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
}

/// <summary>BG-13.</summary>
public sealed class EInvoiceDelivery
{
    /// <summary>BT-70.</summary>
    public string? PartyName { get; set; }

    /// <summary>BT-71.</summary>
    public EInvoiceId? LocationId { get; set; }

    /// <summary>BT-72.</summary>
    public DateOnly? Date { get; set; }

    /// <summary>BG-15.</summary>
    public EInvoiceAddress? Address { get; set; }
}

/// <summary>BG-14 or BG-26.</summary>
public sealed class EInvoicePeriod
{
    public DateOnly? Start { get; set; }
    public DateOnly? End { get; set; }
}

/// <summary>BG-16.</summary>
public sealed class EInvoicePaymentInstruction
{
    /// <summary>BT-81, UNTDID 4461: 30 credit transfer, 58 SEPA credit transfer, 10 cash, 48 card, 59 SEPA direct debit.</summary>
    public string MeansCode { get; set; } = "30";

    /// <summary>BT-82.</summary>
    public string? MeansText { get; set; }

    /// <summary>BT-83, the payment reference, such as Croatia's HR model reference.</summary>
    public string? RemittanceInformation { get; set; }

    /// <summary>BG-17.</summary>
    public List<EInvoiceCreditTransfer> CreditTransfers { get; set; } = [];

    /// <summary>BG-18, the last digits of the card (BT-87).</summary>
    public string? CardLastDigits { get; set; }

    /// <summary>BG-19, BT-89 mandate reference.</summary>
    public string? DirectDebitMandate { get; set; }

    /// <summary>BT-91, the debited account.</summary>
    public string? DebitedAccount { get; set; }
}

/// <summary>BG-17.</summary>
public sealed class EInvoiceCreditTransfer
{
    /// <summary>BT-84.</summary>
    public string AccountId { get; set; } = string.Empty;

    /// <summary>BT-85.</summary>
    public string? AccountName { get; set; }

    /// <summary>BT-86.</summary>
    public string? ProviderId { get; set; }
}

/// <summary>BG-20 or BG-21, and BG-27 or BG-28 on a line.</summary>
public sealed class EInvoiceAllowanceCharge
{
    public bool IsCharge { get; set; }

    /// <summary>BT-92, BT-99, BT-136 or BT-141.</summary>
    public decimal Amount { get; set; }

    /// <summary>BT-93, BT-100, BT-137 or BT-142.</summary>
    public decimal? BaseAmount { get; set; }

    /// <summary>BT-94, BT-101, BT-138 or BT-143.</summary>
    public decimal? Percent { get; set; }

    /// <summary>BT-95 or BT-102, document level only.</summary>
    public string? VatCategory { get; set; }

    /// <summary>BT-96 or BT-103, document level only.</summary>
    public decimal? VatRate { get; set; }

    /// <summary>BT-97, BT-104, BT-139 or BT-144.</summary>
    public string? Reason { get; set; }

    /// <summary>BT-98, BT-105, BT-140 or BT-145: UNTDID 5189 for allowances, 7161 for charges.</summary>
    public string? ReasonCode { get; set; }

    /// <summary>The country's own name for the VAT category, such as Croatia's HR:PDV25.</summary>
    public string? VatCategoryName { get; set; }

    /// <summary>The tax code the amount was charged under.</summary>
    public string? TaxCodeId { get; set; }
}

/// <summary>BG-22.</summary>
public sealed class EInvoiceTotals
{
    /// <summary>BT-106.</summary>
    public decimal LineNetTotal { get; set; }

    /// <summary>BT-107.</summary>
    public decimal AllowanceTotal { get; set; }

    /// <summary>BT-108.</summary>
    public decimal ChargeTotal { get; set; }

    /// <summary>BT-109.</summary>
    public decimal TaxExclusive { get; set; }

    /// <summary>BT-110.</summary>
    public decimal TaxTotal { get; set; }

    /// <summary>BT-111.</summary>
    public decimal? TaxTotalInTaxCurrency { get; set; }

    /// <summary>BT-112.</summary>
    public decimal TaxInclusive { get; set; }

    /// <summary>BT-113.</summary>
    public decimal Prepaid { get; set; }

    /// <summary>BT-114.</summary>
    public decimal Rounding { get; set; }

    /// <summary>BT-115.</summary>
    public decimal Payable { get; set; }
}

/// <summary>BG-23.</summary>
public sealed class EInvoiceVatBreakdown
{
    /// <summary>BT-116.</summary>
    public decimal TaxableAmount { get; set; }

    /// <summary>BT-117.</summary>
    public decimal TaxAmount { get; set; }

    /// <summary>BT-118, UNCL 5305.</summary>
    public string Category { get; set; } = EInvoiceVatCategories.Standard;

    /// <summary>BT-119, as a percentage such as 23.</summary>
    public decimal Rate { get; set; }

    /// <summary>BT-120.</summary>
    public string? ExemptionReason { get; set; }

    /// <summary>BT-121, a VATEX code.</summary>
    public string? ExemptionReasonCode { get; set; }

    /// <summary>The tax code the row came from, so a country writer can read its own codes off it.</summary>
    public string? TaxCodeId { get; set; }

    /// <summary>The country's own name for the category, such as Croatia's HR:PDV25.</summary>
    public string? CategoryName { get; set; }
}

/// <summary>UNCL 5305 VAT category codes used by EN 16931.</summary>
public static class EInvoiceVatCategories
{
    public const string Standard = "S";
    public const string Zero = "Z";
    public const string Exempt = "E";
    public const string ReverseCharge = "AE";
    public const string IntraCommunity = "K";
    public const string Export = "G";
    public const string OutOfScope = "O";
    public const string CanaryIslands = "L";
    public const string CeutaMelilla = "M";
}

/// <summary>BG-24.</summary>
public sealed class EInvoiceAttachment
{
    /// <summary>BT-122.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>BT-123.</summary>
    public string? Description { get; set; }

    /// <summary>BT-124.</summary>
    public string? ExternalUri { get; set; }

    /// <summary>BT-125.</summary>
    public byte[]? Content { get; set; }

    public string? MimeCode { get; set; }
    public string? FileName { get; set; }
}

/// <summary>BG-25.</summary>
public sealed class EInvoiceLine
{
    /// <summary>BT-126.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>BT-127.</summary>
    public string? Note { get; set; }

    /// <summary>BT-128.</summary>
    public EInvoiceId? ObjectId { get; set; }

    /// <summary>BT-129.</summary>
    public decimal Quantity { get; set; }

    /// <summary>BT-130, UN/ECE Recommendation 20 or 21.</summary>
    public string UnitCode { get; set; } = "C62";

    /// <summary>BT-131.</summary>
    public decimal NetAmount { get; set; }

    /// <summary>BT-132.</summary>
    public string? OrderLineReference { get; set; }

    /// <summary>BT-133.</summary>
    public string? AccountingCost { get; set; }

    /// <summary>BG-26.</summary>
    public EInvoicePeriod? Period { get; set; }

    /// <summary>BG-27 and BG-28.</summary>
    public List<EInvoiceAllowanceCharge> AllowancesCharges { get; set; } = [];

    /// <summary>BT-146.</summary>
    public decimal NetPrice { get; set; }

    /// <summary>BT-147.</summary>
    public decimal? PriceDiscount { get; set; }

    /// <summary>BT-148.</summary>
    public decimal? GrossPrice { get; set; }

    /// <summary>BT-149.</summary>
    public decimal? BaseQuantity { get; set; }

    /// <summary>BT-150.</summary>
    public string? BaseQuantityUnitCode { get; set; }

    /// <summary>BT-151.</summary>
    public string VatCategory { get; set; } = EInvoiceVatCategories.Standard;

    /// <summary>BT-152, as a percentage.</summary>
    public decimal? VatRate { get; set; }

    /// <summary>The country's own name for the line's VAT category, such as Croatia's HR:PDV25 (HR-BT-12).</summary>
    public string? VatCategoryName { get; set; }

    /// <summary>BT-153.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>BT-154.</summary>
    public string? Description { get; set; }

    /// <summary>BT-155.</summary>
    public string? SellerItemId { get; set; }

    /// <summary>BT-156.</summary>
    public string? BuyerItemId { get; set; }

    /// <summary>BT-157.</summary>
    public EInvoiceId? StandardItemId { get; set; }

    /// <summary>BT-158 with its list identifier (BT-158-1), such as Croatia's KPD code under CG.</summary>
    public List<EInvoiceId> Classifications { get; set; } = [];

    /// <summary>BT-159.</summary>
    public string? OriginCountry { get; set; }

    /// <summary>BG-32.</summary>
    public List<EInvoiceItemAttribute> Attributes { get; set; } = [];

    /// <summary>The tax code the line came from.</summary>
    public string? TaxCodeId { get; set; }

    /// <summary>True when the line's product is a service, false when it is goods, and null when the line has no product.</summary>
    public bool? IsService { get; set; }

    /// <summary>On a corrective document, the line as it stood on the original invoice.</summary>
    public EInvoiceLine? Before { get; set; }
}

/// <summary>BG-32.</summary>
public sealed class EInvoiceItemAttribute
{
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

/// <summary>Set by a reader, so the original can be kept and the format shown.</summary>
public sealed class EInvoiceSource
{
    public EInvoiceSourceFormat Format { get; set; }

    /// <summary>The profile or CIUS the file declares, such as XRechnung 3.0 or ZUGFeRD EN 16931.</summary>
    public string? Profile { get; set; }

    public byte[] Original { get; set; } = [];

    /// <summary>The XML inside a hybrid PDF.</summary>
    public byte[]? EmbeddedXml { get; set; }
}

public enum EInvoiceSourceFormat
{
    Ubl,
    Cii,
    Zugferd,
    KsefFa3,
    NavInvoiceData,
    FatturaPa,
    MyData,
    Unknown,
    Cfdi
}

/// <summary>Fields only one country's file carries.</summary>
public sealed class EInvoiceCountryData
{
    public EInvoicePolandData? Poland { get; set; }
    public EInvoiceHungaryData? Hungary { get; set; }
    public EInvoiceItalyData? Italy { get; set; }
    public EInvoiceGreeceData? Greece { get; set; }
    public EInvoiceRomaniaData? Romania { get; set; }
    public EInvoiceCroatiaData? Croatia { get; set; }
    public EInvoiceSlovakiaData? Slovakia { get; set; }
    public EInvoiceGermanyData? Germany { get; set; }
    public EInvoiceSingaporeData? Singapore { get; set; }
    public EInvoiceFranceData? France { get; set; }
    public EInvoiceGulfData? Gulf { get; set; }
}

public sealed class EInvoicePolandData
{
    /// <summary>VAT, KOR, ZAL, ROZ, UPR, KOR_ZAL or KOR_ROZ (RodzajFaktury).</summary>
    public string Kind { get; set; } = "VAT";

    /// <summary>The reason printed on a KOR (PrzyczynaKorekty).</summary>
    public string? CorrectionReason { get; set; }

    /// <summary>The split-payment mark for invoices over PLN 15,000 of annex 15 goods (P_18A).</summary>
    public bool SplitPayment { get; set; }

    /// <summary>The supplier's KSeF number, on an expense read from KSeF.</summary>
    public string? KsefNumber { get; set; }
}

public sealed class EInvoiceHungaryData
{
    /// <summary>NORMAL, SIMPLIFIED or AGGREGATE (invoiceAppearance is separate).</summary>
    public string Category { get; set; } = "NORMAL";

    /// <summary>PAPER, ELECTRONIC, EDI or UNKNOWN.</summary>
    public string Appearance { get; set; } = "PAPER";

    /// <summary>CREATE, MODIFY or STORNO.</summary>
    public string Operation { get; set; } = "CREATE";

    public int? ModificationIndex { get; set; }

    /// <summary>The buyer's VAT status: DOMESTIC, OTHER or PRIVATE_PERSON.</summary>
    public string CustomerVatStatus { get; set; } = "DOMESTIC";

    /// <summary>True when the original invoice was never reported to NAV, such as one issued before reporting began.</summary>
    public bool ModifyWithoutMaster { get; set; }

    /// <summary>How many line numbers the original and its earlier modifications already used, which a modification's lines continue from.</summary>
    public int LineNumberBase { get; set; }
}

public sealed class EInvoiceItalyData
{
    /// <summary>TD01 invoice, TD04 credit note, TD05 debit note, TD17 to TD19 purchases from abroad.</summary>
    public string DocumentType { get; set; } = "TD01";

    /// <summary>RF01 ordinary, RF19 forfettario and the rest of the RegimeFiscale list.</summary>
    public string RegimeFiscale { get; set; } = "RF01";

    /// <summary>The 7-character codice destinatario, or 0000000 when a PEC address or nothing is given.</summary>
    public string CodiceDestinatario { get; set; } = "0000000";

    public string? PecDestinatario { get; set; }

    /// <summary>The 5-character progressive that names the file.</summary>
    public string? FileProgressive { get; set; }

    /// <summary>The EUR 2 imposta di bollo, added on exempt invoices over EUR 77.47.</summary>
    public decimal? StampDuty { get; set; }

    public EInvoiceItalyWithholding? Withholding { get; set; }

    public EInvoiceItalyPensionFund? PensionFund { get; set; }

    /// <summary>The buyer's codice fiscale, for a consumer or alongside a partita IVA.</summary>
    public string? BuyerCodiceFiscale { get; set; }

    /// <summary>A health invoice to a patient, which goes to the Tessera Sanitaria and never to SdI.</summary>
    public bool HealthToPatient { get; set; }
}

/// <summary>Ritenuta d'acconto.</summary>
public sealed class EInvoiceItalyWithholding
{
    /// <summary>RT01 persons, RT02 companies and the rest of TipoRitenuta.</summary>
    public string Type { get; set; } = "RT01";

    public decimal Rate { get; set; }
    public decimal Amount { get; set; }

    /// <summary>CausalePagamento, such as A for professional fees.</summary>
    public string PaymentReason { get; set; } = "A";
}

/// <summary>Cassa previdenziale.</summary>
public sealed class EInvoiceItalyPensionFund
{
    /// <summary>TC01 to TC22.</summary>
    public string Type { get; set; } = "TC22";

    public decimal Rate { get; set; }
    public decimal Amount { get; set; }
    public decimal Base { get; set; }
    public decimal VatRate { get; set; }
    public string? Natura { get; set; }
}

public sealed class EInvoiceGreeceData
{
    /// <summary>The myDATA invoice type, such as 1.1, 2.1, 5.1 or 11.1.</summary>
    public string InvoiceType { get; set; } = "1.1";

    public int Branch { get; set; }

    /// <summary>The series the number belongs to, which myDATA keys on.</summary>
    public string? Series { get; set; }

    /// <summary>The MARK of the invoice a credit note corrects.</summary>
    public string? CorrelatedMark { get; set; }

    /// <summary>The document's own MARK, when it was read from myDATA.</summary>
    public string? Mark { get; set; }
}

public sealed class EInvoiceRomaniaData
{
    /// <summary>Thirteen zeros for a consumer without a tax code.</summary>
    public bool ConsumerWithoutCode { get; set; }

    /// <summary>The customer's tax number as typed, since an RO prefix is what marks a Romanian VAT payer.</summary>
    public string? BuyerTaxNumber { get; set; }
}

public sealed class EInvoiceCroatiaData
{
    /// <summary>The business premises mark in the three-part number.</summary>
    public string Premises { get; set; } = string.Empty;

    /// <summary>The device mark in the three-part number.</summary>
    public string Device { get; set; } = string.Empty;

    public string OperatorOib { get; set; } = string.Empty;

    /// <summary>The operator's mark printed on the invoice (HR-BT-4).</summary>
    public string OperatorMark { get; set; } = string.Empty;

    /// <summary>P1 to P12 (HRFISK20 process type).</summary>
    public string ProcessType { get; set; } = "P1";

    /// <summary>The cash, card or transfer mark CIS needs: G, K, T, O or the rest.</summary>
    public string PaymentMethod { get; set; } = "T";

    public string? Zki { get; set; }
}

public sealed class EInvoiceSlovakiaData
{
    public string? Uuid { get; set; }
}

/// <summary>What a PINT SG invoice carries beyond EN 16931: the UUID IRAS keeps each invoice's data under (BT-SG-003).</summary>
public sealed class EInvoiceSingaporeData
{
    public string? Uuid { get; set; }
}

public sealed class EInvoiceGermanyData
{
    /// <summary>The format chosen for the invoice, else for the customer, or null to take the default.</summary>
    public Details.GermanEInvoiceFormat? Format { get; set; }

    /// <summary>The format the invoice was already made in, which its corrections keep.</summary>
    public Records.EInvoiceFormat? IssuedFormat { get; set; }

    /// <summary>The customer's Argo number, which XRechnung takes as the buyer reference when there is no Leitweg-ID.</summary>
    public string? CustomerId { get; set; }

    /// <summary>The invoice template the readable PDF is drawn with.</summary>
    public string? TemplateId { get; set; }

    /// <summary>The logo the invoice went out under, when the template's logo has changed since.</summary>
    public string? LogoId { get; set; }
}

public sealed class EInvoiceFranceData
{
    /// <summary>Goods, services or both (the 8° bis mention and BT-23), or null to go by the lines' products.</summary>
    public French.FrenchOperationCategory? Category { get; set; }

    /// <summary>Where the goods went or the work was done (the 7° bis mention), when that isn't the buyer's own address.</summary>
    public French.FrenchDeliveryAddress? Delivery { get; set; }

    public string? SellerSiret { get; set; }

    public string? BuyerSiret { get; set; }

    /// <summary>The address the national directory gave for the buyer's invoices, such as 0225:534072194.</summary>
    public string? BuyerDirectoryAddress { get; set; }

    /// <summary>The customer the invoice is to, whose directory entry the checks read.</summary>
    public string? CustomerId { get; set; }

    /// <summary>The invoice template the readable PDF is drawn with.</summary>
    public string? TemplateId { get; set; }

    /// <summary>The logo the invoice went out under, when the template's logo has changed since.</summary>
    public string? LogoId { get; set; }
}

/// <summary>The parts of a Saudi national address the shared address has no place for.</summary>
public sealed class EInvoiceNationalAddress
{
    public string? BuildingNumber { get; set; }
    public string? AdditionalNumber { get; set; }
    public string? District { get; set; }
}

/// <summary>What Saudi Arabia's and the UAE's files carry beyond EN 16931.</summary>
public sealed class EInvoiceGulfData
{
    public string? CustomerId { get; set; }

    public string? SellerNameArabic { get; set; }
    public string? BuyerNameArabic { get; set; }

    public EInvoiceNationalAddress Seller { get; set; } = new();
    public EInvoiceNationalAddress Buyer { get; set; } = new();

    /// <summary>What the buyer's other ID is when it has no VAT number, such as CRN or NAT, from ZATCA's list.</summary>
    public string? BuyerIdScheme { get; set; }

    public Emirati.UaeRegistrationType? BuyerRegistrationType { get; set; }
    public string? BuyerIssuingAuthority { get; set; }
    public string? BuyerEmirate { get; set; }

    /// <summary>The eight UAE transaction flags (BTAE-02), such as 00001000.</summary>
    public string? TransactionFlags { get; set; }

    /// <summary>Each line's UAE item type: G goods, S services or B both.</summary>
    public List<string>? ItemTypes { get; set; }

    /// <summary>A UAE credit note's reason (BTAE-03), such as DL8.61.1.A.</summary>
    public string? CreditReason { get; set; }
}
