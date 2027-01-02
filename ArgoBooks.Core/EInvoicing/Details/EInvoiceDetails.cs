namespace ArgoBooks.Core.EInvoicing.Details;

/// <summary>The company identifiers e-invoices need beyond its name, address and VAT number (which stays in the home tax registration).</summary>
public class CompanyEInvoiceIdentity
{
    /// <summary>The legal name in Arabic, which Saudi invoices print beside the English and UAE invoices carry as the FTA holds it.</summary>
    [JsonPropertyName("nameArabic")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NameArabic { get; set; }

    /// <summary>BT-30: the trade-register or company number, such as a Slovak IČO or Hungarian cégjegyzékszám.</summary>
    [JsonPropertyName("legalRegistrationId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalRegistrationId { get; set; }

    /// <summary>BT-32: the national tax number when it differs from the VAT number, such as a Hungarian adószám, Slovak DIČ, Italian codice fiscale or German Steuernummer.</summary>
    [JsonPropertyName("nationalTaxId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NationalTaxId { get; set; }

    /// <summary>The ISO 3166-2 subdivision, such as a Romanian county (RO-CJ) or Bucharest sector.</summary>
    [JsonPropertyName("subdivision")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Subdivision { get; set; }

    [JsonPropertyName("iban")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Iban { get; set; }

    [JsonPropertyName("bic")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Bic { get; set; }

    /// <summary>BT-34: where other businesses send this company e-invoices.</summary>
    [JsonPropertyName("electronicAddress")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ElectronicAddress { get; set; }

    /// <summary>The electronic address scheme (EAS), such as 0245 Slovak DIČ, 9934 Croatian OIB or EM email.</summary>
    [JsonPropertyName("electronicAddressScheme")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ElectronicAddressScheme { get; set; }

    /// <summary>BT-29: the SIRET of the establishment a French company invoices from; its SIREN is the legal registration.</summary>
    [JsonPropertyName("franceSiret")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FranceSiret { get; set; }

    /// <summary>The Saudi national address's four-digit building number, which ZATCA requires of the seller and of a business buyer.</summary>
    [JsonPropertyName("buildingNumber")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BuildingNumber { get; set; }

    /// <summary>The Saudi national address's four-digit additional number.</summary>
    [JsonPropertyName("additionalNumber")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AdditionalNumber { get; set; }

    /// <summary>The district of a Saudi national address, such as Al Sahafah.</summary>
    [JsonPropertyName("district")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? District { get; set; }
}

/// <summary>The German e-invoice format a business customer gets.</summary>
public enum GermanEInvoiceFormat
{
    Zugferd,
    XRechnungUbl,
    XRechnungCii,
    PdfOnly
}

/// <summary>A customer's e-invoicing details. The VAT ID stays in <see cref="Models.Entities.Customer.TaxNumber"/>.</summary>
public class CustomerEInvoiceDetails
{
    /// <summary>The customer's name in Arabic, printed beside the English on a Saudi tax invoice.</summary>
    [JsonPropertyName("nameArabic")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NameArabic { get; set; }

    /// <summary>True for a private person, false for a business, null to go by whether the customer has a tax number.</summary>
    [JsonPropertyName("isConsumer")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsConsumer { get; set; }

    /// <summary>BT-47: the customer's company or registration number, separate from its VAT ID.</summary>
    [JsonPropertyName("legalId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalId { get; set; }

    /// <summary>The customer's national tax number when it differs from the VAT ID, such as a Hungarian adószám or Italian codice fiscale.</summary>
    [JsonPropertyName("nationalTaxId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NationalTaxId { get; set; }

    /// <summary>BT-49: where the customer receives e-invoices.</summary>
    [JsonPropertyName("electronicAddress")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ElectronicAddress { get; set; }

    [JsonPropertyName("electronicAddressScheme")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ElectronicAddressScheme { get; set; }

    /// <summary>Italy's 7-character codice destinatario.</summary>
    [JsonPropertyName("codiceDestinatario")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CodiceDestinatario { get; set; }

    /// <summary>The customer's PEC address, used by SdI when there is no codice destinatario.</summary>
    [JsonPropertyName("pec")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Pec { get; set; }

    /// <summary>BT-10 default for this customer, such as a German public buyer's Leitweg-ID.</summary>
    [JsonPropertyName("buyerReference")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BuyerReference { get; set; }

    /// <summary>The ISO 3166-2 subdivision, which Romanian addresses need.</summary>
    [JsonPropertyName("subdivision")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Subdivision { get; set; }

    /// <summary>The format a German customer gets, or null for the default for its kind.</summary>
    [JsonPropertyName("germanFormat")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GermanEInvoiceFormat? GermanFormat { get; set; }

    /// <summary>A Mexican customer's code in c_RegimenFiscal, as its Constancia de Situación Fiscal gives it.</summary>
    [JsonPropertyName("mexicoRegimenFiscal")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MexicoRegimenFiscal { get; set; }

    /// <summary>The c_UsoCFDI code the customer uses the invoice for, such as G03 for general expenses.</summary>
    [JsonPropertyName("mexicoUsoCfdi")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MexicoUsoCfdi { get; set; }

    /// <summary>The postal code of the customer's fiscal address, which CFDI 4.0 checks against the SAT's register.</summary>
    [JsonPropertyName("mexicoPostalCode")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MexicoPostalCode { get; set; }

    /// <summary>A Colombian customer's identity document type by DIAN's code, such as 31 for a NIT or 13 for a cédula.</summary>
    [JsonPropertyName("colombiaIdType")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ColombiaIdType { get; set; }

    /// <summary>1 for a persona jurídica, 2 for a persona natural.</summary>
    [JsonPropertyName("colombiaPersonType")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ColombiaPersonType { get; set; }

    /// <summary>The customer's fiscal responsibilities from its RUT, such as O-13 for a gran contribuyente.</summary>
    [JsonPropertyName("colombiaResponsibilities")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? ColombiaResponsibilities { get; set; }

    /// <summary>The customer's municipality by its DANE code.</summary>
    [JsonPropertyName("colombiaMunicipality")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ColombiaMunicipality { get; set; }

    /// <summary>The kind of identity document a Peruvian customer is known by, as Nubefact codes it: 6 RUC, 1 DNI, 4 carnet de extranjería, 7 pasaporte.</summary>
    [JsonPropertyName("peruIdentityType")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PeruIdentityType { get; set; }

    /// <summary>A Chilean customer's giro, the line of business its DTEs name it by.</summary>
    [JsonPropertyName("chileGiro")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ChileGiro { get; set; }

    /// <summary>The comuna of a Chilean customer's address, which every DTE carries.</summary>
    [JsonPropertyName("chileComuna")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ChileComuna { get; set; }

    /// <summary>The files a Czech customer's invoices go out as, or null for ISDOC inside the PDF.</summary>
    [JsonPropertyName("czechFile")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Models.Czech.CzechInvoiceFile? CzechFile { get; set; }

    /// <summary>BT-46: the SIRET of the customer's establishment invoices are made out to; the SIREN is the legal ID.</summary>
    [JsonPropertyName("franceSiret")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FranceSiret { get; set; }

    /// <summary>What the French national directory said about the customer when last looked up, including the address chosen for its invoices.</summary>
    [JsonPropertyName("franceDirectory")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public French.FrenchDirectoryEntry? FranceDirectory { get; set; }

    /// <summary>The Saudi national address's four-digit building number, which ZATCA requires of the seller and of a business buyer.</summary>
    [JsonPropertyName("buildingNumber")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BuildingNumber { get; set; }

    /// <summary>The Saudi national address's four-digit additional number.</summary>
    [JsonPropertyName("additionalNumber")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AdditionalNumber { get; set; }

    /// <summary>The district of a Saudi national address, such as Al Sahafah.</summary>
    [JsonPropertyName("district")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? District { get; set; }

    /// <summary>What a Saudi buyer's ID is when it has no VAT number: CRN commercial registration, NAT national ID, IQA iqama and the rest of ZATCA's list.</summary>
    [JsonPropertyName("saudiIdScheme")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SaudiIdScheme { get; set; }

    /// <summary>The document behind a UAE buyer's legal registration number (BTAE-16).</summary>
    [JsonPropertyName("uaeRegistrationType")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Emirati.UaeRegistrationType? UaeRegistrationType { get; set; }

    /// <summary>Who issued a UAE buyer's trade licence (BTAE-11).</summary>
    [JsonPropertyName("uaeIssuingAuthority")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UaeIssuingAuthority { get; set; }

    /// <summary>The emirate of a UAE buyer's address, as PINT AE codes it.</summary>
    [JsonPropertyName("emirate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Emirate { get; set; }
}

/// <summary>An invoice's e-invoicing fields beyond what every invoice has.</summary>
public class InvoiceEInvoiceDetails
{
    /// <summary>BT-3, or null for a plain invoice (380).</summary>
    [JsonPropertyName("typeCode")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TypeCode { get; set; }

    /// <summary>The time of issue, which Croatia prints and signs.</summary>
    [JsonPropertyName("issueTime")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TimeOnly? IssueTime { get; set; }

    [JsonPropertyName("buyerReference")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BuyerReference { get; set; }

    [JsonPropertyName("orderReference")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OrderReference { get; set; }

    [JsonPropertyName("contractReference")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ContractReference { get; set; }

    /// <summary>BT-81, UNTDID 4461.</summary>
    [JsonPropertyName("paymentMeansCode")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PaymentMeansCode { get; set; }

    /// <summary>True for a Colombian paper invoice made while the business couldn't invoice electronically, sent later as a factura de contingencia (type 03).</summary>
    [JsonPropertyName("colombiaContingency")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ColombiaContingency { get; set; }

    /// <summary>BT-83, such as Croatia's HR model reference.</summary>
    [JsonPropertyName("paymentReference")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PaymentReference { get; set; }

    /// <summary>The Argo id of the invoice this one replaces or corrects, as Romania's new 380 after a 381 does.</summary>
    [JsonPropertyName("precedingInvoiceId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PrecedingInvoiceId { get; set; }

    /// <summary>An Italian health invoice to a patient, which goes to the Tessera Sanitaria and never to SdI.</summary>
    [JsonPropertyName("italyHealthToPatient")]
    public bool ItalyHealthToPatient { get; set; }

    [JsonPropertyName("italyWithholding")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Model.EInvoiceItalyWithholding? ItalyWithholding { get; set; }

    [JsonPropertyName("italyPensionFund")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Model.EInvoiceItalyPensionFund? ItalyPensionFund { get; set; }

    /// <summary>The format this invoice was made in when it differs from the customer's.</summary>
    [JsonPropertyName("germanFormat")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GermanEInvoiceFormat? GermanFormat { get; set; }

    /// <summary>Croatia's payment method mark for CIS: G cash, K card, T transfer, O other.</summary>
    [JsonPropertyName("croatiaPaymentMethod")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CroatiaPaymentMethod { get; set; }

    /// <summary>The premises and device marks a Croatian consumer invoice was numbered under.</summary>
    [JsonPropertyName("croatiaPremises")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CroatiaPremises { get; set; }

    [JsonPropertyName("croatiaDevice")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CroatiaDevice { get; set; }

    [JsonPropertyName("croatiaOperatorOib")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CroatiaOperatorOib { get; set; }

    /// <summary>The myDATA invoice type when it differs from the default for the customer, such as 2.1 for services.</summary>
    [JsonPropertyName("greeceInvoiceType")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GreeceInvoiceType { get; set; }

    /// <summary>The c_UsoCFDI code for this invoice when it differs from the customer's.</summary>
    [JsonPropertyName("mexicoUsoCfdi")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MexicoUsoCfdi { get; set; }

    /// <summary>The c_FormaPago code, such as 03 for a transfer, or 99 while a PPD invoice is still unpaid.</summary>
    [JsonPropertyName("mexicoFormaPago")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MexicoFormaPago { get; set; }

    /// <summary>PUE when the invoice is paid in one payment by the end of its month, PPD when it is paid later or in instalments.</summary>
    [JsonPropertyName("mexicoMetodoPago")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MexicoMetodoPago { get; set; }

    /// <summary>Whether a French invoice covers goods, services or both, or null to go by its products.</summary>
    [JsonPropertyName("franceCategory")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public French.FrenchOperationCategory? FranceCategory { get; set; }

    /// <summary>Where a French invoice's goods went or its work was done, when that isn't the customer's own address.</summary>
    [JsonPropertyName("franceDelivery")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public French.FrenchDeliveryAddress? FranceDelivery { get; set; }

    /// <summary>A Peruvian invoice's comprobante, factura or boleta, with its series and how it is paid.</summary>
    [JsonPropertyName("peru")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Peruvian.PeruInvoiceChoices? Peru { get; set; }

    /// <summary>A Chilean invoice's DTE type, how it is paid and the documents it cites.</summary>
    [JsonPropertyName("chile")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Chilean.ChileInvoiceChoices? Chile { get; set; }

    /// <summary>A UAE invoice's eight transaction facts (BTAE-02), as PINT AE writes them, such as 00000001 for an export.</summary>
    [JsonPropertyName("uaeTransactionFlags")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UaeTransactionFlags { get; set; }

    /// <summary>Each line's UAE item type (BTAE-13) where it differs from its product: G goods, S services or B both.</summary>
    [JsonPropertyName("uaeItemTypes")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? UaeItemTypes { get; set; }
}

/// <summary>A tax code's e-invoice codes: the EN 16931 category and every code a country's file needs for it.</summary>
public class TaxCodeEInvoice
{
    /// <summary>UNCL 5305: S, Z, E, AE, K, G, O, L or M.</summary>
    [JsonPropertyName("category")]
    public string Category { get; set; } = Model.EInvoiceVatCategories.Standard;

    /// <summary>The VATEX exemption reason code, such as VATEX-EU-132 or VATEX-EU-AE.</summary>
    [JsonPropertyName("vatex")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Vatex { get; set; }

    /// <summary>The exemption reason text printed with the code, such as the law article.</summary>
    [JsonPropertyName("vatexReason")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VatexReason { get; set; }

    /// <summary>KSeF FA(3) P_12: 23, 22, 8, 7, 5, 4, 3, 0 KR, 0 WDT, 0 EX, zw, oo, np I or np II.</summary>
    [JsonPropertyName("ksefP12")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KsefP12 { get; set; }

    /// <summary>NAV's vatRate choice: percentage, or vatExemption/vatOutOfScope/vatDomesticReverseCharge/noVatCharge with its case code after a colon, such as vatExemption:AAM.</summary>
    [JsonPropertyName("navCase")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NavCase { get; set; }

    /// <summary>FatturaPA Natura, such as N2.2 or N6.9.</summary>
    [JsonPropertyName("italyNatura")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ItalyNatura { get; set; }

    /// <summary>myDATA vatCategory, 1 to 9.</summary>
    [JsonPropertyName("myDataVatCategory")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MyDataVatCategory { get; set; }

    /// <summary>myDATA vatExemptionCategory, 1 to 31.</summary>
    [JsonPropertyName("myDataExemption")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MyDataExemption { get; set; }

    /// <summary>The Croatian tax category name HR-CIUS carries, such as PDV25 or OOP.</summary>
    [JsonPropertyName("hrCategoryName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HrCategoryName { get; set; }

    /// <summary>The CFDI's ObjetoImp for the code's lines, from the SAT's c_ObjetoImp: 01 not subject to tax, 02 subject to tax.</summary>
    [JsonPropertyName("mexicoObjetoImp")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MexicoObjetoImp { get; set; }
}
