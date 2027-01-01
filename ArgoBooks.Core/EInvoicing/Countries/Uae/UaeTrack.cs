namespace ArgoBooks.Core.EInvoicing.Emirati;

public enum UaeDelivery
{
    Waiting,
    Delivered,
    Failed,
    /// <summary>The buyer isn't on the system, so the invoice went to the FTA only and the buyer gets a regular tax invoice.</summary>
    ReportedOnly
}

public enum UaeBuyerResponse
{
    None,
    Accepted,
    Rejected
}

public enum UaeReporting
{
    Waiting,
    Accepted,
    Rejected,
    Failed
}

/// <summary>A UAE e-invoice's three answers, which arrive separately: delivery, the buyer's reply and the report to the FTA.</summary>
public class UaeTrack
{
    /// <summary>The provider's ID for the document.</summary>
    [JsonPropertyName("providerId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProviderId { get; set; }

    /// <summary>The buyer's Peppol ID it went to, or one of the FTA-only addresses.</summary>
    [JsonPropertyName("buyerEndpoint")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BuyerEndpoint { get; set; }

    /// <summary>BTAE-02, eight 1s and 0s.</summary>
    [JsonPropertyName("flags")]
    public string Flags { get; set; } = "00000000";

    [JsonPropertyName("delivery")]
    public UaeDelivery Delivery { get; set; }

    [JsonPropertyName("deliveredAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DeliveredAt { get; set; }

    [JsonPropertyName("buyerResponse")]
    public UaeBuyerResponse BuyerResponse { get; set; }

    [JsonPropertyName("respondedAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? RespondedAt { get; set; }

    [JsonPropertyName("reporting")]
    public UaeReporting Reporting { get; set; }

    [JsonPropertyName("reportedAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ReportedAt { get; set; }

    /// <summary>The credit note reason, one of <see cref="UaeFacts.CreditReasons"/>.</summary>
    [JsonPropertyName("creditReason")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CreditReason { get; set; }
}
