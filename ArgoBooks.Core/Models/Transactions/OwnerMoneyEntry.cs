using System.Text.Json.Serialization;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Models.Transactions;

/// <summary>
/// Money the owner put into the business or took out of it. It moves cash but is never revenue, an expense
/// or profit. The amount is always positive, and <see cref="Direction"/> gives the sign.
/// </summary>
public class OwnerMoneyEntry : IRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    [JsonPropertyName("direction")]
    public OwnerMoneyDirection Direction { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The currency the amount is in, which is converted at the entry's own date.</summary>
    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "USD";

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("notes")]
    public string Notes { get; set; } = string.Empty;

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("updatedAt")]
    public DateTime? UpdatedAt { get; set; }

    /// <summary>Whether a bank statement line has been matched to this entry.</summary>
    [JsonPropertyName("bankMatched")]
    public bool BankMatched { get; set; }

    [JsonPropertyName("bankMatchedDate")]
    public DateTime? BankMatchedDate { get; set; }

    [JsonPropertyName("bankMatchedLineId")]
    public string? BankMatchedLineId { get; set; }

    [JsonPropertyName("importSource")]
    public string? ImportSource { get; set; }

    /// <summary>The amount with its sign: plus for money in, minus for money out.</summary>
    [JsonIgnore]
    public decimal SignedAmount => Direction == OwnerMoneyDirection.In ? Amount : -Amount;

    public OwnerMoneyEntry Clone() => (OwnerMoneyEntry)MemberwiseClone();

    /// <summary>Writes another copy's values over this one, except the id.</summary>
    public void CopyFrom(OwnerMoneyEntry other)
    {
        Date = other.Date;
        Direction = other.Direction;
        Amount = other.Amount;
        Currency = other.Currency;
        Description = other.Description;
        Notes = other.Notes;
        CreatedAt = other.CreatedAt;
        UpdatedAt = other.UpdatedAt;
        BankMatched = other.BankMatched;
        BankMatchedDate = other.BankMatchedDate;
        BankMatchedLineId = other.BankMatchedLineId;
        ImportSource = other.ImportSource;
    }
}
