using System.Text.Json.Serialization;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Models.Transactions;

/// <summary>A sales tax return filed for one registration's period and the payment made with it, which is never an expense (docs/Calculations.md §17).</summary>
public class SalesTaxFiling : IRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("frequency")]
    public SalesTaxFrequency Frequency { get; set; }

    [JsonPropertyName("periodStart")]
    public DateTime PeriodStart { get; set; }

    [JsonPropertyName("periodEnd")]
    public DateTime PeriodEnd { get; set; }

    /// <summary>The last day the return was due, or null where Argo Books knows no due date.</summary>
    [JsonPropertyName("dueDate")]
    public DateTime? DueDate { get; set; }

    /// <summary>The registrations the return was filed for: one, or every home registration for a return filed as one company-wide figure.</summary>
    [JsonPropertyName("registrationIds")]
    public List<string> RegistrationIds { get; set; } = [];

    /// <summary>What the return reported for each tax part; empty for a return filed as one combined figure.</summary>
    [JsonPropertyName("parts")]
    public List<FiledTaxPart> Parts { get; set; } = [];

    /// <summary>The filing method the return was worked out under, such as regular or quick.</summary>
    [JsonPropertyName("filingMethodId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FilingMethodId { get; set; }

    /// <summary>What the return owed, which a simplified scheme or the reverse charge makes differ from collected less claimed.</summary>
    [JsonPropertyName("owed")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Owed { get; set; }

    /// <summary>The surcharges the return paid on top of the tax, such as China's city construction tax, which Owed includes.</summary>
    [JsonPropertyName("surcharges")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<FiledSurcharge>? Surcharges { get; set; }

    /// <summary>What the return reported in each box of the government's form, by box number, for a return whose corrections are judged box by box, as Singapore's GST F5 is.</summary>
    [JsonPropertyName("boxes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, decimal>? Boxes { get; set; }

    /// <summary>The errors in earlier returns that this return put right in its own boxes, as a GST F5 does for an error small enough to skip a GST F7.</summary>
    [JsonPropertyName("corrections")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<FiledCorrection>? Corrections { get; set; }

    /// <summary>The day a GST F7 replaced what the return reported with corrected totals.</summary>
    [JsonPropertyName("correctedOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CorrectedOn { get; set; }

    /// <summary>Each box of the GST F7 that replaced the return, which IRAS now holds in place of <see cref="Boxes"/>.</summary>
    [JsonPropertyName("correctedBoxes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, decimal>? CorrectedBoxes { get; set; }

    /// <summary>The net tax on the GST F7; the payment recorded with the return stays as it was paid.</summary>
    [JsonPropertyName("correctedOwed")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CorrectedOwed { get; set; }

    /// <summary>The day the payment was made, or the refund received.</summary>
    [JsonPropertyName("paidDate")]
    public DateTime PaidDate { get; set; }

    /// <summary>The currency the amounts below are in, the company's when it was filed.</summary>
    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "USD";

    /// <summary>Tax collected on the period's sales, as the return reported it.</summary>
    [JsonPropertyName("collected")]
    public decimal Collected { get; set; }

    /// <summary>Tax handed back on the period's refunds.</summary>
    [JsonPropertyName("refunded")]
    public decimal Refunded { get; set; }

    /// <summary>Tax on the period's purchases claimed back.</summary>
    [JsonPropertyName("claimedBack")]
    public decimal ClaimedBack { get; set; }

    [JsonPropertyName("paymentMethod")]
    public string PaymentMethod { get; set; } = string.Empty;

    [JsonPropertyName("confirmationNumber")]
    public string ConfirmationNumber { get; set; } = string.Empty;

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Whether a bank statement line has been matched to this payment.</summary>
    [JsonPropertyName("bankMatched")]
    public bool BankMatched { get; set; }

    [JsonPropertyName("bankMatchedDate")]
    public DateTime? BankMatchedDate { get; set; }

    [JsonPropertyName("bankMatchedLineId")]
    public string? BankMatchedLineId { get; set; }

    /// <summary>Whether the owner has opened the period for changes after filing it.</summary>
    [JsonPropertyName("unlocked")]
    public bool Unlocked { get; set; }

    /// <summary>True for tax paid ahead of the return, such as India's PMT-06 for a month of a quarter: it counts as paid but files and locks nothing.</summary>
    [JsonPropertyName("paidAhead")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PaidAhead { get; set; }

    /// <summary>What was paid with the return, or received back when below zero.</summary>
    [JsonIgnore]
    public decimal Amount => Owed ?? Collected - Refunded - ClaimedBack;
}

/// <summary>An earlier return's error that a later return put right: which return it was, and how far each of its boxes moved.</summary>
public class FiledCorrection
{
    [JsonPropertyName("filingId")]
    public string FilingId { get; set; } = string.Empty;

    [JsonPropertyName("periodStart")]
    public DateTime PeriodStart { get; set; }

    [JsonPropertyName("periodEnd")]
    public DateTime PeriodEnd { get; set; }

    /// <summary>The change in each box of the corrected return, by box number; Box 8 is the change in net tax.</summary>
    [JsonPropertyName("boxes")]
    public Dictionary<string, decimal> Boxes { get; set; } = [];

    [JsonIgnore]
    public decimal Net => Boxes.GetValueOrDefault("8");
}
