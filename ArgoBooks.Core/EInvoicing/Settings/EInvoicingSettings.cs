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

    [JsonPropertyName("colombia")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ColombiaEInvoiceSettings? Colombia { get; set; }

    [JsonPropertyName("france")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FranceEInvoiceSettings? France { get; set; }

    [JsonPropertyName("spain")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpainEInvoiceSettings? Spain { get; set; }
    [JsonPropertyName("singapore")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SingaporeEInvoiceSettings? Singapore { get; set; }

    [JsonPropertyName("brazil")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BrazilEInvoiceSettings? Brazil { get; set; }
    [JsonPropertyName("pakistan")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PakistanEInvoiceSettings? Pakistan { get; set; }

    [JsonPropertyName("peru")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PeruEInvoiceSettings? Peru { get; set; }

    [JsonPropertyName("chile")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ChileEInvoiceSettings? Chile { get; set; }

    [JsonPropertyName("saudiArabia")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SaudiEInvoiceSettings? SaudiArabia { get; set; }

    [JsonPropertyName("uae")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UaeEInvoiceSettings? Uae { get; set; }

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
        EInvoiceCountry.Colombia => Colombia,
        EInvoiceCountry.France => France,
        EInvoiceCountry.Peru => Peru,
        EInvoiceCountry.Chile => Chile,
        EInvoiceCountry.Spain => Spain,
        EInvoiceCountry.Singapore => Singapore,
        EInvoiceCountry.Brazil => Brazil,
        EInvoiceCountry.Pakistan => Pakistan,
        EInvoiceCountry.SaudiArabia => SaudiArabia,
        EInvoiceCountry.UnitedArabEmirates => Uae,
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
        EInvoiceCountry.Colombia => Colombia ??= new ColombiaEInvoiceSettings(),
        EInvoiceCountry.France => France ??= new FranceEInvoiceSettings(),
        EInvoiceCountry.Peru => Peru ??= new PeruEInvoiceSettings(),
        EInvoiceCountry.Chile => Chile ??= new ChileEInvoiceSettings(),
        EInvoiceCountry.Spain => Spain ??= new SpainEInvoiceSettings(),
        EInvoiceCountry.Singapore => Singapore ??= new SingaporeEInvoiceSettings(),
        EInvoiceCountry.Brazil => Brazil ??= new BrazilEInvoiceSettings(),
        EInvoiceCountry.Pakistan => Pakistan ??= new PakistanEInvoiceSettings(),
        EInvoiceCountry.SaudiArabia => SaudiArabia ??= new SaudiEInvoiceSettings(),
        EInvoiceCountry.UnitedArabEmirates => Uae ??= new UaeEInvoiceSettings(),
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

/// <summary>Singapore's InvoiceNow through the business's own account at an IMDA-accredited access point, which also passes the business's invoice data to IRAS.</summary>
public class SingaporeEInvoiceSettings : EInvoiceCountrySettings
{
    // The access point account decides where documents go, so Singapore has no test setting of its own.
    public SingaporeEInvoiceSettings() => Environment = EInvoiceEnvironment.Production;

    /// <summary>The access point the business has its account with, as IMDA's list names it.</summary>
    [JsonPropertyName("accessPoint")]
    public string AccessPoint { get; set; } = "Storecove";

    /// <summary>The access point's id for the business, found by Test connection.</summary>
    [JsonPropertyName("legalEntityId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalEntityId { get; set; }

    /// <summary>True once the access point reports the business's Peppol ID registered and able to receive.</summary>
    [JsonPropertyName("peppolIdActive")]
    public bool PeppolIdActive { get; set; }

    /// <summary>Whether invoice data goes to IRAS under the GST InvoiceNow Requirement, which a Corppass Admin authorises once at the access point.</summary>
    [JsonPropertyName("sendToIras")]
    public bool SendToIras { get; set; }

    [JsonPropertyName("corppassAuthorisedOn")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CorppassAuthorisedOn { get; set; }

    /// <summary>The first day the GST InvoiceNow Requirement applies to the business, from the date IRAS gave it.</summary>
    [JsonPropertyName("requirementFrom")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? RequirementFrom { get; set; }

    /// <summary>Whether a day's sales without an invoice, such as till takings, go to IRAS as one summary for the day.</summary>
    [JsonPropertyName("summariseDailySales")]
    public bool SummariseDailySales { get; set; } = true;

    /// <summary>When the access point emailed the Corppass Admin to authorise sending invoice data to IRAS.</summary>
    [JsonPropertyName("irasRequestedOn")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? IrasRequestedOn { get; set; }

    /// <summary>What the access point reported about sent documents, kept until each document's next check reads it.</summary>
    [JsonPropertyName("accessPointEvents")]
    public List<AccessPointEvent> AccessPointEvents { get; set; } = [];
}

/// <summary>One report from an access point about a document it was given, such as a failed delivery.</summary>
public class AccessPointEvent
{
    /// <summary>The access point's id for the document.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("failed")]
    public bool Failed { get; set; }

    /// <summary>The access point's own words.</summary>
    [JsonPropertyName("text")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }

    [JsonPropertyName("at")]
    public DateTime At { get; set; }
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

/// <summary>How a Brazilian company stands with the Simples Nacional, sent in every DPS as opSimpNac.</summary>
public enum BrazilSimplesOption
{
    NotOptant = 1,
    Mei = 2,
    MeEpp = 3
}

/// <summary>Where a Simples Nacional company pays IBS and CBS from March 2027, sent as regApIBSCBSSN.</summary>
public enum BrazilIbsCbsRegime
{
    /// <summary>Inside the DAS with the company's other Simples taxes, which is the default.</summary>
    InDas = 1,
    /// <summary>Outside the DAS under the regular IBS and CBS rules, after the company opted for it in the March or September window.</summary>
    Regular = 3
}

public class BrazilEInvoiceSettings : EInvoiceCountrySettings
{
    // Supplier NFS-e reach the business through the ADN's distribution, which the build adds once issuing works.
    public BrazilEInvoiceSettings() => FetchIncoming = false;

    /// <summary>The company's name exactly as its CNPJ card (cartão CNPJ) gives it.</summary>
    [JsonPropertyName("legalName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalName { get; set; }

    /// <summary>The company's registration with its city (inscrição municipal, in São Paulo the CCM).</summary>
    [JsonPropertyName("municipalRegistration")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MunicipalRegistration { get; set; }

    /// <summary>The IBGE code of the city the company is established in, which every DPS and access key starts with.</summary>
    [JsonPropertyName("municipalityCode")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MunicipalityCode { get; set; }

    [JsonPropertyName("simples")]
    public BrazilSimplesOption Simples { get; set; } = BrazilSimplesOption.MeEpp;

    [JsonPropertyName("ibsCbs")]
    public BrazilIbsCbsRegime IbsCbs { get; set; } = BrazilIbsCbsRegime.InDas;

    /// <summary>The DPS series this copy of Argo numbers in; 00001 to 49999 belong to the company's own software. The invoice's number is the DPS number.</summary>
    [JsonPropertyName("dpsSeries")]
    public string DpsSeries { get; set; } = "00001";

    /// <summary>The national service code (cTribNac) a new invoice starts with.</summary>
    [JsonPropertyName("mainServiceCode")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MainServiceCode { get; set; }

    /// <summary>The name on the e-CNPJ certificate, kept so the tab can show it without the password.</summary>
    [JsonPropertyName("certificateName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CertificateName { get; set; }

    [JsonPropertyName("certificateValidTo")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CertificateValidTo { get; set; }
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

    /// <summary>The Auth-token of the business's own Dataico account, which validates its documents with DIAN.</summary>
    [JsonPropertyName("dataicoToken")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DataicoToken { get; set; }

    /// <summary>The API key of the business's own account at its InvoiceNow access point.</summary>
    [JsonPropertyName("accessPointApiKey")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccessPointApiKey { get; set; }

    /// <summary>The Corppass Admin the access point emails to authorise the Peppol ID and the IRAS data, kept with the secrets as a person's contact details.</summary>
    [JsonPropertyName("corppassAdminName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CorppassAdminName { get; set; }

    [JsonPropertyName("corppassAdminEmail")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CorppassAdminEmail { get; set; }

    /// <summary>The client secret of the API application the business made in its own account on its French registered platform.</summary>
    [JsonPropertyName("frenchPlatformSecret")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FrenchPlatformSecret { get; set; }

    /// <summary>The token of the business's Nubefact account, sent with every call to its ruta.</summary>
    [JsonPropertyName("nubefactToken")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NubefactToken { get; set; }

    /// <summary>The API key of the business's SimpleAPI account.</summary>
    [JsonPropertyName("simpleApiKey")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SimpleApiKey { get; set; }

    /// <summary>The certificado digital (PKCS#12) of the person who signs the business's DTEs, which SimpleAPI needs on every call since it keeps nothing.</summary>
    [JsonPropertyName("chileCertificate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? ChileCertificate { get; set; }

    [JsonPropertyName("chileCertificatePassword")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ChileCertificatePassword { get; set; }

    /// <summary>Each CAF's XML as the SII gave it, with the private key that signs each timbre, by DTE type and folio range such as 33:1201-1400.</summary>
    [JsonPropertyName("chileCafs")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, byte[]>? ChileCafs { get; set; }

    /// <summary>The business's electronic certificate (PKCS#12) that signs in to the AEAT's VERI*FACTU service.</summary>
    [JsonPropertyName("aeatCertificate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? AeatCertificate { get; set; }

    [JsonPropertyName("aeatCertificatePassword")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AeatCertificatePassword { get; set; }

    /// <summary>The company's ICP-Brasil e-CNPJ certificate (A1, PKCS#12), which signs each DPS and opens the connection to the Sefin Nacional.</summary>
    [JsonPropertyName("icpCertificate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? IcpCertificate { get; set; }

    [JsonPropertyName("icpCertificatePassword")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IcpCertificatePassword { get; set; }
    /// <summary>The business's sandbox token from IRIS, used while it passes its scenarios.</summary>
    [JsonPropertyName("fbrSandboxToken")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FbrSandboxToken { get; set; }

    /// <summary>The business's production token from IRIS, which posts invoices that count for sales tax.</summary>
    [JsonPropertyName("fbrProductionToken")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FbrProductionToken { get; set; }

    /// <summary>The private key this computer made for ZATCA, as PKCS#8, which never leaves the company file.</summary>
    [JsonPropertyName("zatcaPrivateKey")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ZatcaPrivateKey { get; set; }

    /// <summary>The secret ZATCA issued with the production certificate, sent with it on every clearance or report.</summary>
    [JsonPropertyName("zatcaSecret")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ZatcaSecret { get; set; }

    /// <summary>The password of the business's own sub-account with its UAE accredited service provider.</summary>
    [JsonPropertyName("uaeProviderPassword")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UaeProviderPassword { get; set; }

    [JsonIgnore]
    public bool IsEmpty =>
        KsefToken == null && KsefCertificate == null && KsefCertificatePassword == null && KsefOfflineCertificate == null
        && KsefOfflineCertificatePassword == null && NavPassword == null && NavSigningKey == null && NavExchangeKey == null
        && PecPassword == null && InvopopApiKey == null && MyDataSubscriptionKey == null && FinaCertificate == null
        && FinaCertificatePassword == null && FiscalCertificate == null && FiscalCertificatePassword == null
        && B2BrouterApiKey == null && MailboxPassword == null && FacturapiKey == null && DataicoToken == null && FrenchPlatformSecret == null
        && AeatCertificate == null && AeatCertificatePassword == null && AccessPointApiKey == null && CorppassAdminName == null && CorppassAdminEmail == null
        && IcpCertificate == null && IcpCertificatePassword == null && NubefactToken == null && SimpleApiKey == null
        && ChileCertificate == null && ChileCertificatePassword == null && ChileCafs is not { Count: > 0 }
        && FbrSandboxToken == null && FbrProductionToken == null
        && ZatcaPrivateKey == null && ZatcaSecret == null && UaeProviderPassword == null;
}
