using System.Text.Json.Serialization;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Models.Transactions;

/// <summary>
/// One line on a loan. The amount is always positive and <see cref="Kind"/> gives the effect. On a payment the
/// amount is the whole payment and <see cref="Interest"/> is the part of it that is interest.
/// </summary>
public class LoanEntry : IRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("loanId")]
    public string LoanId { get; set; } = string.Empty;

    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    [JsonPropertyName("kind")]
    public LoanEntryKind Kind { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("interest")]
    public decimal Interest { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("notes")]
    public string Notes { get; set; } = string.Empty;

    /// <summary>The expense that holds this payment's interest, which is the only place the interest is counted.</summary>
    [JsonPropertyName("interestExpenseId")]
    public string? InterestExpenseId { get; set; }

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

    /// <summary>The part of a payment that reduces what is owed, which is the payment less its interest.</summary>
    [JsonIgnore]
    public decimal Principal => Kind == LoanEntryKind.Payment ? Amount - Interest : 0m;

    /// <summary>How this entry changes what is owed: plus for opening and borrowed, minus the principal for a payment.</summary>
    [JsonIgnore]
    public decimal OwedChange => Kind == LoanEntryKind.Payment ? -Principal : Amount;

    /// <summary>How this entry changes cash, leaving out interest. An opening balance never moves cash.</summary>
    [JsonIgnore]
    public decimal CashChange => Kind switch
    {
        LoanEntryKind.Borrowed => Amount,
        LoanEntryKind.Payment => -Principal,
        _ => 0m
    };

    public LoanEntry Clone() => (LoanEntry)MemberwiseClone();

    /// <summary>Writes another copy's values over this one, except the id.</summary>
    public void CopyFrom(LoanEntry other)
    {
        LoanId = other.LoanId;
        Date = other.Date;
        Kind = other.Kind;
        Amount = other.Amount;
        Interest = other.Interest;
        Description = other.Description;
        Notes = other.Notes;
        InterestExpenseId = other.InterestExpenseId;
        CreatedAt = other.CreatedAt;
        UpdatedAt = other.UpdatedAt;
        BankMatched = other.BankMatched;
        BankMatchedDate = other.BankMatchedDate;
        BankMatchedLineId = other.BankMatchedLineId;
        ImportSource = other.ImportSource;
    }
}
