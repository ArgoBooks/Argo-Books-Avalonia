using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Settings;

/// <summary>The company's e-invoicing setup for its country, and the credentials it signs in with.</summary>
public class EInvoicingSettings
{
    [JsonPropertyName("poland")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PolandEInvoiceSettings? Poland { get; set; }

    [JsonPropertyName("hungary")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HungaryEInvoiceSettings? Hungary { get; set; }

    [JsonPropertyName("italy")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ItalyEInvoiceSettings? Italy { get; set; }

    [JsonPropertyName("greece")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GreeceEInvoiceSettings? Greece { get; set; }

    [JsonPropertyName("romania")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RomaniaEInvoiceSettings? Romania { get; set; }

    [JsonPropertyName("croatia")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CroatiaEInvoiceSettings? Croatia { get; set; }

    [JsonPropertyName("slovakia")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SlovakiaEInvoiceSettings? Slovakia { get; set; }

    [JsonPropertyName("germany")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GermanyEInvoiceSettings? Germany { get; set; }

    [JsonPropertyName("mexico")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MexicoEInvoiceSettings? Mexico { get; set; }

    [JsonPropertyName("france")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FranceEInvoiceSettings? France { get; set; }
    [JsonPropertyName("spain")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpainEInvoiceSettings? Spain { get; set; }
    [JsonPropertyName("pakistan")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PakistanEInvoiceSettings? Pakistan { get; set; }

    /// <summary>Every secret, kept together so it can be left out of copies in one place.</summary>
    [JsonPropertyName("credentials")]
    public EInvoiceCredentials Credentials { get; set; } = new();

    public EInvoiceCountrySettings? For(EInvoiceCountry country) => country switch
    {
        EInvoiceCountry.Poland => Poland,
        EInvoiceCountry.Hungary => Hungary,
        EInvoiceCountry.Italy => Italy,
        EInvoiceCountry.Greece => Greece,
        EInvoiceCountry.Romania => Romania,
        EInvoiceCountry.Croatia => Croatia,
        EInvoiceCountry.Slovakia => Slovakia,
        EInvoiceCountry.Mexico => Mexico,
        EInvoiceCountry.France => France,
        EInvoiceCountry.Spain => Spain,
        EInvoiceCountry.Pakistan => Pakistan,
        _ => Germany
    };

    /// <summary>The country's settings, made when first asked for.</summary>
    public EInvoiceCountrySettings Ensure(EInvoiceCountry country) => country switch
    {
        EInvoiceCountry.Poland => Poland ??= new PolandEInvoiceSettings(),
        EInvoiceCountry.Hungary => Hungary ??= new HungaryEInvoiceSettings(),
        EInvoiceCountry.Italy => Italy ??= new ItalyEInvoiceSettings(),
        EInvoiceCountry.Greece => Greece ??= new GreeceEInvoiceSettings(),
        EInvoiceCountry.Romania => Romania ??= new RomaniaEInvoiceSettings(),
        EInvoiceCountry.Croatia => Croatia ??= new CroatiaEInvoiceSettings(),
        EInvoiceCountry.Slovakia => Slovakia ??= new SlovakiaEInvoiceSettings(),
        EInvoiceCountry.Mexico => Mexico ??= new MexicoEInvoiceSettings(),
        EInvoiceCountry.France => France ??= new FranceEInvoiceSettings(),
        EInvoiceCountry.Spain => Spain ??= new SpainEInvoiceSettings(),
        EInvoiceCountry.Pakistan => Pakistan ??= new PakistanEInvoiceSettings(),
        _ => Germany ??= new GermanyEInvoiceSettings()
    };
}

/// <summary>Which way a country's invoices go, where there is a choice.</summary>
public enum EInvoiceRouteChoice
{
    /// <summary>Argo sends each invoice itself.</summary>
    Live,
    /// <summary>Argo saves each file for the business to upload.</summary>
    FileExport
}

/// <summary>What every country's settings have.</summary>
public abstract class EInvoiceCountrySettings
{
    /// <summary>True once the business has connected or picked the file route, which is when e-invoicing starts for the company.</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Invoices issued on or after this day go through e-invoicing; earlier ones keep today's behaviour. Defaults to the day it is enabled.</summary>
    [JsonPropertyName("startDate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? StartDate { get; set; }

    [JsonPropertyName("environment")]
    public EInvoiceEnvironment Environment { get; set; } = EInvoiceEnvironment.Test;

    [JsonPropertyName("route")]
    public EInvoiceRouteChoice Route { get; set; } = EInvoiceRouteChoice.Live;

    /// <summary>Whether supplier invoices are fetched every hour while the company is open.</summary>
    [JsonPropertyName("fetchIncoming")]
    public bool FetchIncoming { get; set; } = true;

    [JsonPropertyName("lastFetchedAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? LastFetchedAt { get; set; }

    /// <summary>When the tax system last accepted something, shown in the status panel.</summary>
    [JsonPropertyName("lastAcceptedAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? LastAcceptedAt { get; set; }

    /// <summary>When Test connection last succeeded.</summary>
    [JsonPropertyName("lastConnectedAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? LastConnectedAt { get; set; }

    /// <summary>True when an invoice issued on this day goes through e-invoicing.</summary>
    public bool Covers(DateTime issueDate) => Enabled && (StartDate == null || issueDate.Date >= StartDate.Value.Date);
}

public enum KsefSignIn
{
    Token,
    Certificate
}

public class PolandEInvoiceSettings : EInvoiceCountrySettings
{
    [JsonPropertyName("signIn")]
    public KsefSignIn SignIn { get; set; } = KsefSignIn.Token;

    [JsonPropertyName("tokenValidUntil")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? TokenValidUntil { get; set; }

    /// <summary>A KSeF certificate held on a card or in the system store, kept as its thumbprint only.</summary>
    [JsonPropertyName("certificateThumbprint")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CertificateThumbprint { get; set; }

    [JsonPropertyName("offlineCertificateName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OfflineCertificateName { get; set; }

    /// <summary>With the Test environment, sends to KSeF's DEMO (pre-production) system, which takes real sign-in, instead of TEST.</summary>
    [JsonPropertyName("useDemo")]
    public bool UseDemo { get; set; }

    /// <summary>The KSeF storage time the last fetch of supplier invoices reached, where the next fetch carries on.</summary>
    [JsonPropertyName("incomingFrom")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? IncomingFrom { get; set; }
}

public class HungaryEInvoiceSettings : EInvoiceCountrySettings
{
    [JsonPropertyName("login")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Login { get; set; }
}

public class ItalyEInvoiceSettings : EInvoiceCountrySettings
{
    public ItalyEInvoiceSettings() => Route = EInvoiceRouteChoice.FileExport;

    /// <summary>RF01 ordinary, RF19 forfettario and the rest of RegimeFiscale.</summary>
    [JsonPropertyName("regimeFiscale")]
    public string RegimeFiscale { get; set; } = "RF01";

    [JsonPropertyName("pecAddress")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PecAddress { get; set; }

    [JsonPropertyName("smtpHost")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SmtpHost { get; set; }

    [JsonPropertyName("smtpPort")]
    public int SmtpPort { get; set; } = 465;

    [JsonPropertyName("imapHost")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ImapHost { get; set; }

    [JsonPropertyName("imapPort")]
    public int ImapPort { get; set; } = 993;

    /// <summary>The address SdI answered the first file from, which every later file goes to.</summary>
    [JsonPropertyName("sdiAddress")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SdiAddress { get; set; }

    [JsonPropertyName("lastReceiptAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? LastReceiptAt { get; set; }

    /// <summary>The last progressive used in a file name.</summary>
    [JsonPropertyName("lastProgressive")]
    public int LastProgressive { get; set; }
}

public class GreeceEInvoiceSettings : EInvoiceCountrySettings
{
    /// <summary>The myDATA branch number, 0 for the head office.</summary>
    [JsonPropertyName("branch")]
    public int Branch { get; set; }

    [JsonPropertyName("myDataUserId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MyDataUserId { get; set; }

    /// <summary>The income classification category sent after each MARK, such as category1_1.</summary>
    [JsonPropertyName("incomeCategory")]
    public string IncomeCategory { get; set; } = "category1_1";

    /// <summary>The income classification type, such as E3_561_001.</summary>
    [JsonPropertyName("incomeType")]
    public string IncomeType { get; set; } = "E3_561_001";

    [JsonPropertyName("expenseCategory")]
    public string ExpenseCategory { get; set; } = "category2_1";

    [JsonPropertyName("expenseType")]
    public string ExpenseType { get; set; } = "E3_102_001";

    /// <summary>The Invopop plan the account is on, as Invopop reports it.</summary>
    [JsonPropertyName("planName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlanName { get; set; }

    /// <summary>The Invopop workflow that sends invoices to myDATA, found by Test connection.</summary>
    [JsonPropertyName("workflowId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WorkflowId { get; set; }

    /// <summary>The highest MARK fetched from myDATA, which the next fetch starts after.</summary>
    [JsonPropertyName("lastIncomingMark")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastIncomingMark { get; set; }
}

public class RomaniaEInvoiceSettings : EInvoiceCountrySettings
{
    public RomaniaEInvoiceSettings() => Route = EInvoiceRouteChoice.FileExport;

    /// <summary>The qualified certificate's thumbprint. Its private key stays on the token.</summary>
    [JsonPropertyName("certificateThumbprint")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CertificateThumbprint { get; set; }

    [JsonPropertyName("certificateName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CertificateName { get; set; }

    [JsonPropertyName("certificateValidTo")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CertificateValidTo { get; set; }
}

/// <summary>A Croatian business premises, which numbers and fiscalises the invoices issued there.</summary>
public class CroatiaPremises
{
    [JsonPropertyName("mark")]
    public string Mark { get; set; } = string.Empty;

    [JsonPropertyName("devices")]
    public List<string> Devices { get; set; } = ["1"];
}

/// <summary>A person who issues Croatian invoices, whose OIB goes on each one.</summary>
public class CroatiaOperator
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("oib")]
    public string Oib { get; set; } = string.Empty;
}

public class CroatiaEInvoiceSettings : EInvoiceCountrySettings
{
    /// <summary>The FINA e-Račun account name.</summary>
    [JsonPropertyName("finaAccount")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FinaAccount { get; set; }

    /// <summary>The address of FINA's web services, which FINA gives with the account, such as its demo or production host.</summary>
    [JsonPropertyName("finaAddress")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FinaAddress { get; set; }

    [JsonPropertyName("fiscalCertificateName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FiscalCertificateName { get; set; }

    [JsonPropertyName("fiscalCertificateValidTo")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? FiscalCertificateValidTo { get; set; }

    /// <summary>A fiscal certificate on a card or in the system store, kept as its thumbprint only.</summary>
    [JsonPropertyName("fiscalCertificateThumbprint")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FiscalCertificateThumbprint { get; set; }

    [JsonPropertyName("premises")]
    public List<CroatiaPremises> Premises { get; set; } = [];

    [JsonPropertyName("operators")]
    public List<CroatiaOperator> Operators { get; set; } = [];

    /// <summary>The premises and device this computer issues from.</summary>
    [JsonPropertyName("currentPremises")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CurrentPremises { get; set; }

    [JsonPropertyName("currentDevice")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CurrentDevice { get; set; }

    [JsonPropertyName("currentOperatorOib")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CurrentOperatorOib { get; set; }

    [JsonPropertyName("fiscaliseConsumerInvoices")]
    public bool FiscaliseConsumerInvoices { get; set; } = true;

    /// <summary>Whether the monthly payment and rejection reports go to the Tax Administration by the 20th.</summary>
    [JsonPropertyName("sendReports")]
    public bool SendReports { get; set; } = true;

    [JsonPropertyName("lastReportMonth")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastReportMonth { get; set; }
}

public class SlovakiaEInvoiceSettings : EInvoiceCountrySettings
{
    /// <summary>The B2Brouter account id the API key belongs to.</summary>
    [JsonPropertyName("accountId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccountId { get; set; }

    [JsonPropertyName("planName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlanName { get; set; }
}

public class GermanyEInvoiceSettings : EInvoiceCountrySettings
{
    public GermanyEInvoiceSettings() => Route = EInvoiceRouteChoice.FileExport;

    [JsonPropertyName("defaultFormat")]
    public GermanEInvoiceFormat DefaultFormat { get; set; } = GermanEInvoiceFormat.Zugferd;

    /// <summary>Whether total turnover last year was over EUR 800,000, which moves the e-invoice duty to 1 January 2027. Null until worked out from Argo's figures.</summary>
    [JsonPropertyName("turnoverOverThreshold")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? TurnoverOverThreshold { get; set; }

    /// <summary>The folder e-invoices are saved to, or null for Documents\Argo Books\E-Rechnungen.</summary>
    [JsonPropertyName("saveFolder")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SaveFolder { get; set; }

    /// <summary>Whether Argo watches a mailbox for incoming e-invoices.</summary>
    [JsonPropertyName("watchMailbox")]
    public bool WatchMailbox { get; set; }

    [JsonPropertyName("mailboxAddress")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MailboxAddress { get; set; }

    [JsonPropertyName("imapHost")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ImapHost { get; set; }

    [JsonPropertyName("imapPort")]
    public int ImapPort { get; set; } = 993;

    [JsonPropertyName("mailboxUser")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MailboxUser { get; set; }
}

public class MexicoEInvoiceSettings : EInvoiceCountrySettings
{
    // Facturapi does not collect supplier CFDIs, so they come in as XML files the business adds.
    public MexicoEInvoiceSettings() => FetchIncoming = false;

    /// <summary>The company's code in the SAT's c_RegimenFiscal, such as 601 for a company under the general regime or 626 for RESICO.</summary>
    [JsonPropertyName("regimenFiscal")]
    public string RegimenFiscal { get; set; } = "601";

    /// <summary>True once the owner picks the régimen; until then it follows the company's business type (see MexicoRegimen).</summary>
    [JsonPropertyName("regimenChosen")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RegimenChosen { get; set; }

    /// <summary>The company's name exactly as its Constancia de Situación Fiscal gives it, which CFDI 4.0 checks against the SAT's register.</summary>
    [JsonPropertyName("legalName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalName { get; set; }

    /// <summary>The postal code of the company's fiscal address, which every CFDI carries as its place of issue.</summary>
    [JsonPropertyName("postalCode")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PostalCode { get; set; }

    /// <summary>The Facturapi organization the key belongs to, as Facturapi names it.</summary>
    [JsonPropertyName("organizationName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OrganizationName { get; set; }

    /// <summary>What Facturapi still needs before the organization can stamp live, such as its CSD certificate or the signed Carta Manifiesto.</summary>
    [JsonPropertyName("pendingSteps")]
    public List<string> PendingSteps { get; set; } = [];
}

public class SpainEInvoiceSettings : EInvoiceCountrySettings
{
    // The AEAT receives records only; supplier invoices don't come through VERI*FACTU.
    public SpainEInvoiceSettings() => FetchIncoming = false;

    /// <summary>The name or company name exactly as the AEAT's census holds it for the NIF, which every record carries as NombreRazonEmisor.</summary>
    [JsonPropertyName("legalName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalName { get; set; }

    /// <summary>The number that tells this copy of Argo apart from any other invoicing system the business uses, sent as NumeroInstalacion.</summary>
    [JsonPropertyName("installationNumber")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InstallationNumber { get; set; }

    /// <summary>The name on the electronic certificate Argo signs in with, kept so the tab can show it without the password.</summary>
    [JsonPropertyName("certificateName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CertificateName { get; set; }

    [JsonPropertyName("certificateValidTo")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CertificateValidTo { get; set; }

    /// <summary>The fingerprint of the last record in the chain, which the next record quotes.</summary>
    [JsonPropertyName("lastHuella")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastHuella { get; set; }

    /// <summary>How long the AEAT asked Argo to wait before the next batch, in seconds.</summary>
    [JsonPropertyName("waitSeconds")]
    public int WaitSeconds { get; set; } = 60;

    /// <summary>The earliest time the next batch may go, the last send's time plus the wait the AEAT asked for.</summary>
    [JsonPropertyName("nextSendAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? NextSendAt { get; set; }
}

public class PakistanEInvoiceSettings : EInvoiceCountrySettings
{
    // FBR Digital Invoicing carries only the seller's own sales; purchases reach Annex-A from the suppliers' invoices.
    public PakistanEInvoiceSettings() => FetchIncoming = false;

    /// <summary>The business's name exactly as its FBR registration gives it, sent as sellerBusinessName.</summary>
    [JsonPropertyName("registeredName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RegisteredName { get; set; }

    /// <summary>The 7-digit NTN, or the 13-digit CNIC of an individual, sent as sellerNTNCNIC.</summary>
    [JsonPropertyName("ntn")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ntn { get; set; }

    /// <summary>The province the business is registered in, as FBR's province list names it (PUNJAB, SINDH and so on).</summary>
    [JsonPropertyName("province")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Province { get; set; }

    /// <summary>The business activity chosen in IRIS, such as Wholesaler, which decides the sandbox scenarios.</summary>
    [JsonPropertyName("activity")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Activity { get; set; }

    /// <summary>The sector chosen in IRIS, such as Wholesale / Retails.</summary>
    [JsonPropertyName("sector")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Sector { get; set; }

    /// <summary>The fixed internet address PRAL whitelisted for the business, the only one the token works from.</summary>
    [JsonPropertyName("whitelistedIp")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WhitelistedIp { get; set; }

    /// <summary>The last day the production token works, five years from when IRIS issued it.</summary>
    [JsonPropertyName("tokenValidTo")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? TokenValidTo { get; set; }

    /// <summary>The sandbox scenarios (SN001 and so on) the business has passed, with the day each passed.</summary>
    [JsonPropertyName("scenariosPassed")]
    public Dictionary<string, DateTime> ScenariosPassed { get; set; } = [];

    /// <summary>FBR's list of units, from PRAL's uom reference API, as the product window offers them.</summary>
    [JsonPropertyName("units")]
    public List<string> Units { get; set; } = [];

    /// <summary>The units FBR takes for each HS code the business sells, from PRAL's HS_UOM reference API.</summary>
    [JsonPropertyName("hsUnits")]
    public Dictionary<string, List<string>> HsUnits { get; set; } = [];

    /// <summary>When the reference lists were last read from PRAL.</summary>
    [JsonPropertyName("listsReadAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ListsReadAt { get; set; }
}

/// <summary>
/// Every e-invoicing secret. They are kept in the company file, which the file's password encrypts, and are left out of the phone
/// snapshot, accountant copies and exports.
/// </summary>
public class EInvoiceCredentials
{
    [JsonPropertyName("ksefToken")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KsefToken { get; set; }

    /// <summary>A KSeF certificate file (PKCS#12), when one is used instead of a token.</summary>
    [JsonPropertyName("ksefCertificate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? KsefCertificate { get; set; }

    [JsonPropertyName("ksefCertificatePassword")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KsefCertificatePassword { get; set; }

    /// <summary>The offline certificate (type 2) that signs QR code II.</summary>
    [JsonPropertyName("ksefOfflineCertificate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? KsefOfflineCertificate { get; set; }

    [JsonPropertyName("ksefOfflineCertificatePassword")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KsefOfflineCertificatePassword { get; set; }

    [JsonPropertyName("navPassword")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NavPassword { get; set; }

    [JsonPropertyName("navSigningKey")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NavSigningKey { get; set; }

    [JsonPropertyName("navExchangeKey")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NavExchangeKey { get; set; }

    [JsonPropertyName("pecPassword")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PecPassword { get; set; }

    [JsonPropertyName("invopopApiKey")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InvopopApiKey { get; set; }

    [JsonPropertyName("myDataSubscriptionKey")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MyDataSubscriptionKey { get; set; }

    /// <summary>The FINA application certificate file (PKCS#12) for the e-Račun web service.</summary>
    [JsonPropertyName("finaCertificate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? FinaCertificate { get; set; }

    [JsonPropertyName("finaCertificatePassword")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FinaCertificatePassword { get; set; }

    /// <summary>The fiscal certificate file (PKCS#12) that signs ZKI and CIS requests.</summary>
    [JsonPropertyName("fiscalCertificate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? FiscalCertificate { get; set; }

    [JsonPropertyName("fiscalCertificatePassword")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FiscalCertificatePassword { get; set; }

    [JsonPropertyName("b2BrouterApiKey")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? B2BrouterApiKey { get; set; }

    [JsonPropertyName("mailboxPassword")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MailboxPassword { get; set; }

    /// <summary>The secret key of the business's Facturapi organization, sk_test_ for test mode or sk_live_ for stamping with the SAT.</summary>
    [JsonPropertyName("facturapiKey")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FacturapiKey { get; set; }

    /// <summary>The client secret of the API application the business made in its own account on its French registered platform.</summary>
    [JsonPropertyName("frenchPlatformSecret")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FrenchPlatformSecret { get; set; }
    /// <summary>The business's electronic certificate (PKCS#12) that signs in to the AEAT's VERI*FACTU service.</summary>
    [JsonPropertyName("aeatCertificate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? AeatCertificate { get; set; }

    [JsonPropertyName("aeatCertificatePassword")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AeatCertificatePassword { get; set; }

    /// <summary>The business's sandbox token from IRIS, used while it passes its scenarios.</summary>
    [JsonPropertyName("fbrSandboxToken")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FbrSandboxToken { get; set; }

    /// <summary>The business's production token from IRIS, which posts invoices that count for sales tax.</summary>
    [JsonPropertyName("fbrProductionToken")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FbrProductionToken { get; set; }

    [JsonIgnore]
    public bool IsEmpty =>
        KsefToken == null && KsefCertificate == null && KsefCertificatePassword == null && KsefOfflineCertificate == null
        && KsefOfflineCertificatePassword == null && NavPassword == null && NavSigningKey == null && NavExchangeKey == null
        && PecPassword == null && InvopopApiKey == null && MyDataSubscriptionKey == null && FinaCertificate == null
        && FinaCertificatePassword == null && FiscalCertificate == null && FiscalCertificatePassword == null
        && B2BrouterApiKey == null && MailboxPassword == null && FacturapiKey == null && FrenchPlatformSecret == null
        && AeatCertificate == null && AeatCertificatePassword == null && FbrSandboxToken == null && FbrProductionToken == null;
}
