using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Models.Transactions;

/// <summary>Money the business owes a lender. What was borrowed, repaid and still owed is in its <see cref="LoanEntry"/> records.</summary>
public class Loan : IRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("lender")]
    public string Lender { get; set; } = string.Empty;

    /// <summary>The yearly rate used to suggest interest on a payment, or null when none is set.</summary>
    [JsonPropertyName("annualRatePercent")]
    public decimal? AnnualRatePercent { get; set; }

    /// <summary>The currency every entry on this loan is in, converted at the entry's own date.</summary>
    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "USD";

    [JsonPropertyName("notes")]
    public string Notes { get; set; } = string.Empty;

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("updatedAt")]
    public DateTime? UpdatedAt { get; set; }

    public Loan Clone() => (Loan)MemberwiseClone();

    /// <summary>Writes another copy's values over this one, except the id.</summary>
    public void CopyFrom(Loan other)
    {
        Name = other.Name;
        Lender = other.Lender;
        AnnualRatePercent = other.AnnualRatePercent;
        Currency = other.Currency;
        Notes = other.Notes;
        CreatedAt = other.CreatedAt;
        UpdatedAt = other.UpdatedAt;
    }
}
