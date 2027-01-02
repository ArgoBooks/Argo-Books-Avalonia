using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Spanish;

/// <summary>An invoice record (RegistroAlta) or a cancellation record (RegistroAnulacion).</summary>
public enum VerifactuLinkKind
{
    Alta,
    Anulacion
}

/// <summary>What the AEAT answered about one record.</summary>
public enum VerifactuLinkStatus
{
    Waiting,
    Accepted,
    AcceptedWithErrors,
    Rejected
}

/// <summary>
/// One record in the business's VERI*FACTU chain, kept in the order it was made. Its fields and fingerprint never change once made;
/// only the AEAT's answer is added. A record that has to be put right is followed by a new one, never edited.
/// </summary>
public class VerifactuLink
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("kind")]
    public VerifactuLinkKind Kind { get; set; }

    [JsonPropertyName("documentKind")]
    public EInvoiceDocumentKind DocumentKind { get; set; }

    [JsonPropertyName("documentId")]
    public string DocumentId { get; set; } = string.Empty;

    /// <summary>The issuer's NIF (IDEmisorFactura).</summary>
    [JsonPropertyName("nif")]
    public string Nif { get; set; } = string.Empty;

    /// <summary>The invoice's series and number (NumSerieFactura).</summary>
    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    [JsonPropertyName("issueDate")]
    public DateTime IssueDate { get; set; }

    /// <summary>F1, F2 or R1 to R5; none on a cancellation.</summary>
    [JsonPropertyName("invoiceType")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InvoiceType { get; set; }

    [JsonPropertyName("cuotaTotal")]
    public decimal CuotaTotal { get; set; }

    [JsonPropertyName("importeTotal")]
    public decimal ImporteTotal { get; set; }

    /// <summary>FechaHoraHusoGenRegistro exactly as the fingerprint took it.</summary>
    [JsonPropertyName("recordTime")]
    public string RecordTime { get; set; } = string.Empty;

    [JsonPropertyName("madeAt")]
    public DateTime MadeAt { get; set; }

    [JsonPropertyName("huella")]
    public string Huella { get; set; } = string.Empty;

    [JsonPropertyName("previousHuella")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PreviousHuella { get; set; }

    /// <summary>A record that puts right an earlier one for the same invoice (Subsanacion S).</summary>
    [JsonPropertyName("subsanacion")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Subsanacion { get; set; }

    /// <summary>X for an invoice record after the AEAT rejected the first one; S for a cancellation after the last cancellation was rejected.</summary>
    [JsonPropertyName("rechazoPrevio")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RechazoPrevio { get; set; }

    /// <summary>A cancellation of an invoice whose record the AEAT never registered (SinRegistroPrevio S).</summary>
    [JsonPropertyName("sinRegistroPrevio")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SinRegistroPrevio { get; set; }

    [JsonPropertyName("environment")]
    public EInvoiceEnvironment Environment { get; set; } = EInvoiceEnvironment.Production;

    /// <summary>The sf:RegistroAlta or sf:RegistroAnulacion element, sent as made.</summary>
    [JsonPropertyName("xml")]
    public string Xml { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public VerifactuLinkStatus Status { get; set; }

    /// <summary>How many sends failed before an answer came, which marks a late send as an incident.</summary>
    [JsonPropertyName("attempts")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Attempts { get; set; }

    [JsonPropertyName("sentAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SentAt { get; set; }

    [JsonPropertyName("answeredAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? AnsweredAt { get; set; }

    /// <summary>The secure verification code of the batch the record went in.</summary>
    [JsonPropertyName("csv")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Csv { get; set; }

    [JsonPropertyName("errorCode")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorCode { get; set; }

    [JsonPropertyName("errorText")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorText { get; set; }

    /// <summary>The AEAT's answer line for this record (RespuestaLinea), kept as the receipt.</summary>
    [JsonPropertyName("answer")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Answer { get; set; }

    [JsonIgnore]
    public bool IsAnswered => Status != VerifactuLinkStatus.Waiting;
}
