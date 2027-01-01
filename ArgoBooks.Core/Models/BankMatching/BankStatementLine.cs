using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Models.BankMatching;

/// <summary>
/// A single line imported from a bank statement. These are reference data used to
/// verify the books; they are never committed as expense/revenue transactions.
/// </summary>
public class BankStatementLine : IRecord
{
    /// <summary>Unique identifier for this line within its import session.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>Date the bank posted the transaction.</summary>
    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    /// <summary>Raw memo/description from the bank.</summary>
    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Signed canonical amount: negative = money out of the account, positive = money in.
    /// Derived from a signed Amount column when present, otherwise Credit - Debit.
    /// </summary>
    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>Raw debit value as imported, if the statement used separate debit/credit columns.</summary>
    [JsonPropertyName("debit")]
    public decimal? Debit { get; set; }

    /// <summary>Raw credit value as imported, if the statement used separate debit/credit columns.</summary>
    [JsonPropertyName("credit")]
    public decimal? Credit { get; set; }

    /// <summary>Running balance reported by the statement, if present.</summary>
    [JsonPropertyName("balance")]
    public decimal? Balance { get; set; }

    /// <summary>Bank-supplied reference / check number, if present.</summary>
    [JsonPropertyName("rawReference")]
    public string RawReference { get; set; } = string.Empty;

    /// <summary>Current match state of this line.</summary>
    [JsonPropertyName("matchStatus")]
    public BankLineMatchStatus MatchStatus { get; set; } = BankLineMatchStatus.Unmatched;

    /// <summary>The kind of book record this line is matched to, if matched.</summary>
    [JsonPropertyName("matchedRecordType")]
    public BookRecordType? MatchedRecordType { get; set; }

    /// <summary>The id of the matched book record, if matched.</summary>
    [JsonPropertyName("matchedRecordId")]
    public string? MatchedRecordId { get; set; }

    /// <summary>When the match was confirmed.</summary>
    [JsonPropertyName("matchedDate")]
    public DateTime? MatchedDate { get; set; }

    /// <summary>Confidence (0..1) of the confirmed match.</summary>
    [JsonPropertyName("matchConfidence")]
    public double MatchConfidence { get; set; }

    /// <summary>When Ignored, an optional human reason (e.g. an auto-ignored Stripe payout).</summary>
    [JsonPropertyName("ignoreReason")]
    public string? IgnoreReason { get; set; }

    /// <summary>
    /// When auto-ignored as an imported Stripe payout, the payout it was ignored for, so that one
    /// payout never accounts for a second deposit.
    /// </summary>
    [JsonPropertyName("stripePayoutId")]
    public string? StripePayoutId { get; set; }

    /// <summary>When auto-ignored as an imported Shopify payout, the payout it was ignored for, so that one payout never accounts for a second deposit.</summary>
    [JsonPropertyName("shopifyPayoutId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShopifyPayoutId { get; set; }

    /// <summary>The other party's account as the bank wrote it, such as 19-2000145399/0800 or an IBAN.</summary>
    [JsonPropertyName("counterpartyAccount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CounterpartyAccount { get; set; }

    /// <summary>The other party's name as the bank wrote it.</summary>
    [JsonPropertyName("counterpartyName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CounterpartyName { get; set; }

    /// <summary>Czech variable symbol of the payment, which usually carries the invoice number.</summary>
    [JsonPropertyName("variableSymbol")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VariableSymbol { get; set; }

    /// <summary>Czech constant symbol of the payment.</summary>
    [JsonPropertyName("constantSymbol")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ConstantSymbol { get; set; }

    /// <summary>Czech specific symbol of the payment.</summary>
    [JsonPropertyName("specificSymbol")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SpecificSymbol { get; set; }

    /// <summary>The line's currency when it is not the company's, as on a Wise EUR balance in a company that keeps its books in pounds.</summary>
    [JsonPropertyName("currency")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Currency { get; set; }

    /// <summary>The receipts the bank holds for this line, such as the ones added to a card payment in Qonto.</summary>
    [JsonPropertyName("attachments")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<BankLineAttachment>? Attachments { get; set; }

    /// <summary>Zero-based source row index in the imported file (for diagnostics only).</summary>
    [JsonIgnore]
    public int SourceRowIndex { get; set; }
}

/// <summary>A receipt a connected bank holds for a line.</summary>
public class BankLineAttachment
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    /// <summary>The receipt in the company file once it has been attached to the matched expense, or null before.</summary>
    [JsonPropertyName("receiptId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceiptId { get; set; }
}
