namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>A Saudi document's place in its unit's chain of signed documents, and what ZATCA said about it.</summary>
public class ZatcaTrack
{
    [JsonPropertyName("flow")]
    public ZatcaFlow Flow { get; set; }

    /// <summary>388 invoice, 381 credit note or 383 debit note.</summary>
    [JsonPropertyName("typeCode")]
    public string TypeCode { get; set; } = "388";

    /// <summary>The invoice counter value (ICV): this document's place in the unit's unbroken count.</summary>
    [JsonPropertyName("counter")]
    public long Counter { get; set; }

    /// <summary>The base64 SHA-256 of the signed document, which the next document quotes.</summary>
    [JsonPropertyName("hash")]
    public string Hash { get; set; } = string.Empty;

    /// <summary>The hash of the document signed just before this one (PIH).</summary>
    [JsonPropertyName("previousHash")]
    public string PreviousHash { get; set; } = string.Empty;

    /// <summary>The unit that signed it, as named in the Fatoora portal.</summary>
    [JsonPropertyName("unit")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Unit { get; set; }

    /// <summary>The date and time of issue in Saudi time, as the XML and the printed copy give them.</summary>
    [JsonPropertyName("issuedAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? IssuedAt { get; set; }

    /// <summary>When ZATCA was last tried and couldn't be reached, for the log of attempts ZATCA asks to keep.</summary>
    [JsonPropertyName("attempts")]
    public List<DateTime> FailedAttempts { get; set; } = [];

    /// <summary>The latest time a simplified document can reach ZATCA: 24 hours after it was issued.</summary>
    [JsonPropertyName("reportBy")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ReportBy { get; set; }

    /// <summary>The warnings ZATCA gave with an accepted document, which need no resending but are worth fixing next time.</summary>
    [JsonPropertyName("warnings")]
    public List<ZatcaWarning> Warnings { get; set; } = [];

    /// <summary>For a document issued again after a rejection, the number of the rejected one it replaces in the chain.</summary>
    [JsonPropertyName("replacesCounter")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ReplacesCounter { get; set; }

    /// <summary>The credit or debit note reason, one of <see cref="ZatcaFacts.Reasons"/>.</summary>
    [JsonPropertyName("reason")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; set; }
}

/// <summary>A warning ZATCA gave with an accepted document.</summary>
public class ZatcaWarning
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("meaning")]
    public string Meaning { get; set; } = string.Empty;
}
