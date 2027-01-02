using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Models.Philippines;

public sealed partial class CompanyPhilippines
{
    /// <summary>Posted invoices and purchases the business voided, each kept with the reason, who voided it and when.</summary>
    [JsonPropertyName("voids")]
    public List<BirVoid> Voids { get; set; } = [];
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BirVoidKind
{
    Invoice,
    Purchase
}

/// <summary>A posted record the business voided: what it was, why it was voided, by whom and when.</summary>
public sealed class BirVoid
{
    [JsonPropertyName("kind")]
    public BirVoidKind Kind { get; set; }

    /// <summary>The id of the invoice, which stays in the invoice list as cancelled, or of the purchase, which is kept here.</summary>
    [JsonPropertyName("recordId")]
    public string RecordId { get; set; } = string.Empty;

    /// <summary>The invoice number or the supplier's reference, as the void report prints it.</summary>
    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    /// <summary>The customer or supplier.</summary>
    [JsonPropertyName("party")]
    public string Party { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("voidedBy")]
    public string VoidedBy { get; set; } = string.Empty;

    [JsonPropertyName("voidedAt")]
    public DateTime VoidedAt { get; set; }

    /// <summary>The voided purchase as it was, kept out of the expense list so no total, book or return counts it.</summary>
    [JsonPropertyName("purchase")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Expense? Purchase { get; set; }
}
