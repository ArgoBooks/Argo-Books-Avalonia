namespace ArgoBooks.Core.EInvoicing.Records;

/// <summary>Where an invoice stands with its country's tax system or provider.</summary>
public enum EInvoiceStatus
{
    WaitingToSend,
    Sending,
    Accepted,
    AcceptedNotDelivered,
    Rejected,
    RejectedByCustomer,
    Exported,
    NotNeeded
}

/// <summary>The file format an e-invoice was written in.</summary>
public enum EInvoiceFormat
{
    KsefFa3,
    NavInvoiceData,
    FatturaPa,
    Gobl,
    MyData,
    UblCiusRo,
    UblHrCius,
    UblPeppol,
    XRechnungUbl,
    XRechnungCii,
    Zugferd,
    PdfOnly,
    /// <summary>Croatia's CIS RacunZahtjev, which fiscalises a sale to a consumer that has no e-invoice.</summary>
    CisRacun,
    /// <summary>Mexico's CFDI 4.0, stamped by an authorised provider.</summary>
    Cfdi40,
    /// <summary>Colombia's DIAN UBL 2.1 documents under Anexo Técnico 1.9, validated through a proveedor tecnológico.</summary>
    DianUbl21,
    /// <summary>France's Factur-X: a PDF/A-3 with the EN 16931 CII inside, sent through a registered platform.</summary>
    FacturX,
    /// <summary>Peru's UBL 2.1 comprobante, which Nubefact writes and signs from the JSON Argo sends.</summary>
    SunatUbl21,
    /// <summary>Chile's DTE XML with its timbre electrónico, signed with the business's certificate and folios.</summary>
    SiiDte,
    /// <summary>Spain's VERI*FACTU invoice record (RegistroAlta or RegistroAnulacion), sent to the AEAT.</summary>
    Verifactu,
    /// <summary>Brazil's DPS, which the Sefin Nacional turns into an NFS-e of the national standard.</summary>
    NfseNacional,
    /// <summary>Pakistan's Digital Invoicing JSON, posted to FBR through PRAL.</summary>
    FbrDigitalInvoice,
    /// <summary>Saudi Arabia's UBL 2.1 invoice, signed by the business and cleared or reported through ZATCA's Fatoora.</summary>
    ZatcaUbl,
    /// <summary>The UAE's PINT AE, sent over Peppol by an accredited service provider.</summary>
    PintAe
}

/// <summary>How a document reaches the tax system.</summary>
public enum EInvoiceRouteKind
{
    /// <summary>Argo calls the tax system's own API.</summary>
    Direct,
    /// <summary>A provider the business has its own account with, such as Invopop, FINA or B2Brouter.</summary>
    Provider,
    /// <summary>Sent and answered by email, as Italy's PEC route is.</summary>
    Mailbox,
    /// <summary>A file the business uploads or sends itself.</summary>
    FileExport
}

public enum EInvoiceEnvironment
{
    Test,
    Production
}

/// <summary>An invoice's or corrective document's e-invoicing state: status, the tax system's identifiers, the file sent and every answer.</summary>
public class EInvoiceRecord
{
    [JsonPropertyName("country")]
    public EInvoiceCountry Country { get; set; }

    [JsonPropertyName("format")]
    public EInvoiceFormat Format { get; set; }

    [JsonPropertyName("route")]
    public EInvoiceRouteKind Route { get; set; }

    [JsonPropertyName("environment")]
    public EInvoiceEnvironment Environment { get; set; } = EInvoiceEnvironment.Production;

    [JsonPropertyName("status")]
    public EInvoiceStatus Status { get; set; }

    [JsonPropertyName("ids")]
    public EInvoiceIdentifiers Ids { get; set; } = new();

    /// <summary>The name the file was sent or saved under. Italy gives a resent file a new name.</summary>
    [JsonPropertyName("fileName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FileName { get; set; }

    /// <summary>The exact bytes sent or saved, which are the legal invoice in most of these countries.</summary>
    [JsonPropertyName("file")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? File { get; set; }

    /// <summary>How many files have been made for this document, which numbers Italy's resent file names.</summary>
    [JsonPropertyName("fileCount")]
    public int FileCount { get; set; }

    [JsonPropertyName("issuedAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? IssuedAt { get; set; }

    [JsonPropertyName("sentAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SentAt { get; set; }

    /// <summary>When the tax system or provider gave its final answer.</summary>
    [JsonPropertyName("decidedAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DecidedAt { get; set; }

    /// <summary>The next legal deadline for this document, such as the latest day to send or resend it.</summary>
    [JsonPropertyName("deadline")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? Deadline { get; set; }

    /// <summary>The limit the last deadline warning was given for, so each limit is warned about once.</summary>
    [JsonPropertyName("deadlineWarnedFor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DeadlineWarnedFor { get; set; }

    /// <summary>Issued while the tax system could not be reached, as Poland's Offline24 and Croatia's ZKI-only receipts allow.</summary>
    [JsonPropertyName("offline")]
    public bool Offline { get; set; }

    /// <summary>Sent without an answer to a system that may have taken it, so it is never sent again until the owner has checked there.</summary>
    [JsonPropertyName("awaitsOwner")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AwaitsOwner { get; set; }

    [JsonPropertyName("receipts")]
    public List<EInvoiceReceipt> Receipts { get; set; } = [];

    [JsonPropertyName("history")]
    public List<EInvoiceHistoryEntry> History { get; set; } = [];

    /// <summary>What stopped the document going out or made the tax system refuse it, cleared when it is sent again.</summary>
    [JsonPropertyName("problems")]
    public List<EInvoiceProblem> Problems { get; set; } = [];

    /// <summary>A French invoice's lifecycle statuses and the platform's id for it.</summary>
    [JsonPropertyName("france")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public French.FrenchInvoiceTrack? France { get; set; }

    /// <summary>A Peruvian comprobante's series and number, SUNAT's answer and any comunicación de baja.</summary>
    [JsonPropertyName("peru")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Peruvian.PeruTrack? Peru { get; set; }

    /// <summary>A Chilean DTE's type and folio, the SII's answer and the customer's acceptance or claim.</summary>
    [JsonPropertyName("chile")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Chilean.ChileTrack? Chile { get; set; }

    /// <summary>A Saudi document's place in the company's unbroken chain of signed invoices, and ZATCA's answer to it.</summary>
    [JsonPropertyName("zatca")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Saudi.ZatcaTrack? Zatca { get; set; }

    /// <summary>A UAE e-invoice's three answers: delivery to the buyer, the buyer's reply and the report to the FTA.</summary>
    [JsonPropertyName("uae")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Emirati.UaeTrack? Uae { get; set; }

    /// <summary>True while the document can't be edited, deleted or cancelled, so every change is a corrective document.</summary>
    [JsonIgnore]
    public bool IsLocked => Status is EInvoiceStatus.Sending or EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered
        or EInvoiceStatus.RejectedByCustomer
        // A signed Saudi document is in its unit's chain, and a simplified one is already in the customer's hands.
        || Zatca != null && (Status == EInvoiceStatus.WaitingToSend || Status == EInvoiceStatus.Rejected && Zatca.Flow == Saudi.ZatcaFlow.Reporting);

    public void Log(DateTime at, string text, EInvoiceHistoryState state = EInvoiceHistoryState.Done) =>
        History.Add(new EInvoiceHistoryEntry { At = at, Text = text, State = state });

    /// <summary>Adds a line whose text has placeholders, filled with <paramref name="values"/> once the text is translated.</summary>
    public void Log(DateTime at, string text, string[] values, EInvoiceHistoryState state = EInvoiceHistoryState.Done) =>
        History.Add(new EInvoiceHistoryEntry { At = at, Text = text, Values = values, State = state });
}

/// <summary>The identifiers a tax system or provider gives a document. Each country fills only its own.</summary>
public class EInvoiceIdentifiers
{
    [JsonPropertyName("ksefNumber")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KsefNumber { get; set; }

    /// <summary>The reference KSeF gives an upload before it has a KSeF number.</summary>
    [JsonPropertyName("ksefReference")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KsefReference { get; set; }

    [JsonPropertyName("ksefSession")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KsefSession { get; set; }

    [JsonPropertyName("ksefAcquiredAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? KsefAcquiredAt { get; set; }

    /// <summary>The SHA-256 of the file, in base64, which KSeF's QR code links to.</summary>
    [JsonPropertyName("fileHash")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FileHash { get; set; }

    [JsonPropertyName("navTransactionId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NavTransactionId { get; set; }

    /// <summary>The position of this document among the changes to its original invoice, which NAV requires on every MODIFY and STORNO.</summary>
    [JsonPropertyName("navModificationIndex")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? NavModificationIndex { get; set; }

    /// <summary>The requestId of the last manageInvoice sent, which NAV's lost-transaction procedure starts from.</summary>
    [JsonPropertyName("navRequestId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NavRequestId { get; set; }

    /// <summary>When a manageInvoice went out without an answer, so Argo checks whether NAV got it before sending again.</summary>
    [JsonPropertyName("navSubmittedAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? NavSubmittedAt { get; set; }

    /// <summary>The transaction of a technical annulment asked for on this document.</summary>
    [JsonPropertyName("navAnnulmentTransactionId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NavAnnulmentTransactionId { get; set; }

    /// <summary>NAV's annulmentVerificationStatus for that annulment.</summary>
    [JsonPropertyName("navAnnulmentStatus")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NavAnnulmentStatus { get; set; }

    [JsonPropertyName("sdiIdentifier")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SdiIdentifier { get; set; }

    /// <summary>The SdI PEC address an Italian file was sent to.</summary>
    [JsonPropertyName("sdiPecAddress")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SdiPecAddress { get; set; }

    [JsonPropertyName("mark")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Mark { get; set; }

    [JsonPropertyName("uid")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Uid { get; set; }

    [JsonPropertyName("authenticationCode")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AuthenticationCode { get; set; }

    /// <summary>The name of the licensed provider that issued a Greek document, which its printed copy carries.</summary>
    [JsonPropertyName("providerName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProviderName { get; set; }

    [JsonPropertyName("providerWebsite")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProviderWebsite { get; set; }

    /// <summary>The provider's ΥΠΑΗΕΣ software licence number, which a Greek printed copy carries.</summary>
    [JsonPropertyName("providerLicence")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProviderLicence { get; set; }

    /// <summary>The address the document's QR code holds.</summary>
    [JsonPropertyName("qrUrl")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? QrUrl { get; set; }

    /// <summary>A second QR code, such as Poland's QR code II for an offline invoice.</summary>
    [JsonPropertyName("qrUrl2")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? QrUrl2 { get; set; }

    [JsonPropertyName("invopopId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InvopopId { get; set; }

    /// <summary>Facturapi's id for a Mexican CFDI, which its downloads and cancellation go through.</summary>
    [JsonPropertyName("facturapiId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FacturapiId { get; set; }

    /// <summary>A Spanish record's fingerprint (huella): the SHA-256 of its own fields and the previous record's fingerprint.</summary>
    [JsonPropertyName("huella")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Huella { get; set; }

    /// <summary>The fingerprint of the record before it in the business's chain, or null for the first record.</summary>
    [JsonPropertyName("previousHuella")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PreviousHuella { get; set; }

    /// <summary>When the Spanish record was made, with its time zone, exactly as the fingerprint took it (FechaHoraHusoGenRegistro).</summary>
    [JsonPropertyName("recordTime")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RecordTime { get; set; }

    /// <summary>The Spanish invoice type the record declares: F1 invoice, F2 simplified, R1 to R5 rectifying.</summary>
    [JsonPropertyName("invoiceType")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InvoiceType { get; set; }

    /// <summary>The secure verification code (CSV) the AEAT answered a batch of Spanish records with.</summary>
    [JsonPropertyName("csv")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Csv { get; set; }

    /// <summary>True for a Spanish cancellation record (RegistroAnulacion), which takes an invoice issued by mistake out of the chain's count.</summary>
    [JsonPropertyName("cancellation")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Cancellation { get; set; }

    /// <summary>The number of the SAT certificate that sealed a Mexican CFDI's stamp.</summary>
    [JsonPropertyName("satCertificateNumber")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SatCertificateNumber { get; set; }

    /// <summary>The CUFE, CUDE or CUDS of a Colombian document: the SHA-384 DIAN looks it up by.</summary>
    [JsonPropertyName("cufe")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Cufe { get; set; }

    /// <summary>The text a Colombian document's QR code holds: its particulars, the CUFE and the address to check it.</summary>
    [JsonPropertyName("dianQrText")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DianQrText { get; set; }

    /// <summary>Dataico's id for the document, which its PDF and XML downloads go through.</summary>
    [JsonPropertyName("dataicoId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DataicoId { get; set; }

    /// <summary>The Invopop job that sends the document, which Argo asks for the answer.</summary>
    [JsonPropertyName("invopopJobId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InvopopJobId { get; set; }

    [JsonPropertyName("anafUploadIndex")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AnafUploadIndex { get; set; }

    [JsonPropertyName("anafDownloadId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AnafDownloadId { get; set; }

    [JsonPropertyName("finaElectronicId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FinaElectronicId { get; set; }

    [JsonPropertyName("jir")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Jir { get; set; }

    [JsonPropertyName("zki")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Zki { get; set; }

    [JsonPropertyName("b2BrouterId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? B2BrouterId { get; set; }

    /// <summary>The document's UUID, which Slovakia and Croatia carry in the file and which is a Mexican CFDI's folio fiscal.</summary>
    [JsonPropertyName("uuid")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Uuid { get; set; }

    /// <summary>The access point's id for a Singapore invoice it sent over InvoiceNow.</summary>
    [JsonPropertyName("accessPointId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccessPointId { get; set; }

    /// <summary>IRAS's answer to the invoice's data under the GST InvoiceNow Requirement: Received, Processing, Successful or Rejected.</summary>
    [JsonPropertyName("irasStatus")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IrasStatus { get; set; }

    /// <summary>A Brazilian NFS-e's 50-digit access key (chave de acesso), which the QR code and the public lookup use.</summary>
    [JsonPropertyName("nfseKey")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NfseKey { get; set; }

    /// <summary>The number the Sefin Nacional gave the NFS-e (nNFSe), counted per município of the provider.</summary>
    [JsonPropertyName("nfseNumber")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NfseNumber { get; set; }

    /// <summary>The 45-character id of the DPS the app signed and sent: DPS, the município, the CNPJ, the série and the DPS number.</summary>
    [JsonPropertyName("dpsId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DpsId { get; set; }

    /// <summary>The access key of the NFS-e this one replaced (substituição), or of the one that replaced it.</summary>
    [JsonPropertyName("nfseReplaces")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NfseReplaces { get; set; }

    [JsonPropertyName("nfseReplacedBy")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NfseReplacedBy { get; set; }

    /// <summary>When the Sefin Nacional registered the cancellation event (e101101), or null while the NFS-e stands.</summary>
    [JsonPropertyName("nfseCancelledAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? NfseCancelledAt { get; set; }

    /// <summary>The number FBR gave a Pakistani invoice or debit note, such as 4821736DI1738127405132, which its QR code carries.</summary>
    [JsonPropertyName("fbrInvoiceNumber")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FbrInvoiceNumber { get; set; }

    /// <summary>The number FBR gave each line, in the invoice's line order.</summary>
    [JsonPropertyName("fbrItemNumbers")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? FbrItemNumbers { get; set; }

    /// <summary>When the business says it cancelled the invoice in IRIS, the only place FBR lets an invoice be cancelled.</summary>
    [JsonPropertyName("fbrCancelledInIrisAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? FbrCancelledInIrisAt { get; set; }
}

/// <summary>A file the tax system or provider sent back, such as KSeF's UPO, SdI's receipt or ANAF's signed ZIP.</summary>
public class EInvoiceReceipt
{
    [JsonPropertyName("at")]
    public DateTime At { get; set; }

    /// <summary>The system's own name for it, such as UPO, RC, NS, MC or ZIP.</summary>
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("content")]
    public byte[] Content { get; set; } = [];

    [JsonPropertyName("summary")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Summary { get; set; }
}

public enum EInvoiceHistoryState
{
    Done,
    Waiting,
    Failed
}

/// <summary>One step in a document's e-invoicing history, as the details window lists it.</summary>
public class EInvoiceHistoryEntry
{
    [JsonPropertyName("at")]
    public DateTime At { get; set; }

    /// <summary>Plain English, translated when shown.</summary>
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    /// <summary>What fills the text's placeholders, such as the numbers a document went under.</summary>
    [JsonPropertyName("values")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Values { get; set; }

    [JsonPropertyName("state")]
    public EInvoiceHistoryState State { get; set; }
}

public enum EInvoiceProblemSource
{
    /// <summary>Argo's own check found it before anything was sent.</summary>
    Check,
    /// <summary>The tax system or provider refused the document.</summary>
    TaxSystem,
    /// <summary>The customer refused the document, as Croatia, Greece and Slovakia allow.</summary>
    Customer
}

/// <summary>What a problem's fix button opens.</summary>
public enum EInvoiceFieldTarget
{
    Invoice,
    Line,
    Customer,
    Company,
    TaxCode,
    Product,
    Settings
}

/// <summary>The field a problem is about, so the details window can open the right window at it.</summary>
public class EInvoiceFieldRef
{
    [JsonPropertyName("target")]
    public EInvoiceFieldTarget Target { get; set; }

    /// <summary>The property's name on its model, such as nameof(Customer.TaxNumber).</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("lineIndex")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LineIndex { get; set; }
}

/// <summary>A reason a document can't go out or was refused, with the system's words and what they mean.</summary>
public class EInvoiceProblem
{
    [JsonPropertyName("source")]
    public EInvoiceProblemSource Source { get; set; }

    /// <summary>The rule or error code, such as BR-CO-10, KSeF 450 or SdI 00305.</summary>
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    /// <summary>The system's message in its own language, shown as it came.</summary>
    [JsonPropertyName("systemText")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SystemText { get; set; }

    /// <summary>A plain-English sentence saying what it means, translated when shown.</summary>
    [JsonPropertyName("meaning")]
    public string Meaning { get; set; } = string.Empty;

    /// <summary>Plain-English steps to fix it, translated when shown.</summary>
    [JsonPropertyName("whatToDo")]
    public List<string> WhatToDo { get; set; } = [];

    [JsonPropertyName("field")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EInvoiceFieldRef? Field { get; set; }

    /// <summary>What fills the placeholders of the meaning and the steps, such as the line a check found.</summary>
    [JsonPropertyName("values")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Values { get; set; }
}
