using ArgoBooks.Core.EInvoicing.Saudi;

namespace ArgoBooks.Core.EInvoicing.Settings;

/// <summary>
/// A Saudi company's unit with ZATCA: the computer Argo runs on, onboarded with a one-time code from the Fatoora portal.
/// Argo signs every invoice with the unit's own key, sends tax invoices to be cleared and reports simplified ones.
/// </summary>
public class SaudiEInvoiceSettings : EInvoiceCountrySettings
{
    /// <summary>The name the unit goes by in the Fatoora portal's list of units, such as "Shop counter".</summary>
    [JsonPropertyName("unitName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UnitName { get; set; }

    /// <summary>The unit's serial in ZATCA's form, 1-solution|2-model|3-serial, made once when the unit is first set up.</summary>
    [JsonPropertyName("unitSerial")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UnitSerial { get; set; }

    /// <summary>The branch the unit issues for, which the certificate request carries.</summary>
    [JsonPropertyName("branchName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BranchName { get; set; }

    /// <summary>The business's line of trade, as the certificate request asks for it.</summary>
    [JsonPropertyName("industry")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Industry { get; set; }

    [JsonPropertyName("invoiceTypes")]
    public ZatcaInvoiceTypes InvoiceTypes { get; set; } = ZatcaInvoiceTypes.Both;

    /// <summary>The request ID ZATCA gave with the compliance certificate, which the production certificate is asked for with.</summary>
    [JsonPropertyName("complianceRequestId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ComplianceRequestId { get; set; }

    /// <summary>The sample documents ZATCA checked before it issued the production certificate.</summary>
    [JsonPropertyName("checks")]
    public List<ZatcaComplianceCheck> Checks { get; set; } = [];

    [JsonPropertyName("certificateIssuedAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CertificateIssuedAt { get; set; }

    [JsonPropertyName("certificateValidUntil")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CertificateValidUntil { get; set; }

    /// <summary>The certificate itself, base64 DER, which goes with every request and is printed into each simplified invoice's QR code.</summary>
    [JsonPropertyName("certificate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Certificate { get; set; }

    /// <summary>The counter of the last document the unit signed (ICV), which only ever goes up by one.</summary>
    [JsonPropertyName("counter")]
    public long Counter { get; set; }

    /// <summary>The hash of the last document the unit signed, which the next one carries as its previous hash (PIH).</summary>
    [JsonPropertyName("lastHash")]
    public string LastHash { get; set; } = ZatcaFacts.FirstPreviousHash;

    /// <summary>The day ZATCA's notice says the business must be connected by, or null when the owner hasn't entered one.</summary>
    [JsonPropertyName("connectBy")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ConnectBy { get; set; }
}
