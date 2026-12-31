using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Invoices;

namespace ArgoBooks.Core.EInvoicing.Records;

/// <summary>The self-invoice a business issues to its own tax system for a purchase, as Italy's TD17 to TD19 for one from a supplier abroad.</summary>
public class EInvoiceSelfInvoice
{
    /// <summary>The country's document type, such as TD17.</summary>
    [JsonPropertyName("documentType")]
    public string DocumentType { get; set; } = string.Empty;

    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    [JsonPropertyName("issueDate")]
    public DateTime IssueDate { get; set; }

    [JsonPropertyName("series")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SeriesNumber? Series { get; set; }

    [JsonPropertyName("record")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EInvoiceRecord? Record { get; set; }
}
