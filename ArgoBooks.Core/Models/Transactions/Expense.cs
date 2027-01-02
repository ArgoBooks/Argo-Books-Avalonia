namespace ArgoBooks.Core.Models.Transactions;

/// <summary>
/// Represents an expense transaction.
/// </summary>
public class Expense : Transaction
{
    /// <summary>
    /// Supplier ID.
    /// </summary>
    [JsonPropertyName("supplierId")]
    public string? SupplierId { get; set; }

    /// <summary>An Indian company's supplier invoice number, self-invoice and payment voucher for this purchase.</summary>
    [JsonPropertyName("gst")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public India.ExpenseGst? Gst { get; set; }

    /// <summary>The self-invoice issued to the tax system for this purchase, as Italy's TD17 to TD19, or null when none was.</summary>
    [JsonPropertyName("selfInvoice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EInvoicing.Records.EInvoiceSelfInvoice? SelfInvoice { get; set; }

    /// <summary>
    /// When a bill, paid after it was received, is due. Null for an expense paid when it was
    /// recorded, which is every expense saved before bills existed.
    /// </summary>
    [JsonPropertyName("dueDate")]
    public DateTime? DueDate { get; set; }

    /// <summary>When a bill was paid, or null while it is still owed. Only a bill has one.</summary>
    [JsonPropertyName("paidDate")]
    public DateTime? PaidDate { get; set; }

    /// <summary>The bank line whose match marked this bill paid, so unmatching it makes the bill owed again.</summary>
    [JsonPropertyName("paidByBankLineId")]
    public string? PaidByBankLineId { get; set; }

    /// <summary>The purchase order this is the supplier's bill for, whose receipts already put its units in stock.</summary>
    [JsonPropertyName("purchaseOrderId")]
    public string? PurchaseOrderId { get; set; }

    /// <summary>The TDS an Indian company took from this bill, or null when the supplier isn't one it deducts TDS from.</summary>
    [JsonPropertyName("tds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public India.SupplierTdsDeduction? Tds { get; set; }

    /// <summary>The IRPF a Spanish company withheld from this bill, or null when it withheld none.</summary>
    [JsonPropertyName("spain")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Spain.ExpenseSpain? Spain { get; set; }

    /// <summary>Whether this purchase's stock is costed after its discount, left off on older purchases so their past sales keep their cost.</summary>
    [JsonPropertyName("stockCostAfterDiscount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool StockCostAfterDiscount { get; set; }

    /// <summary>Whether this is a bill, paid after it was received rather than on the day.</summary>
    [JsonIgnore]
    public bool IsBill => DueDate != null;

    /// <summary>Whether the money has left the business: always for an expense, once paid for a bill.</summary>
    [JsonIgnore]
    public bool IsPaid => DueDate == null || PaidDate != null;

    /// <summary>The day the money left the business, or null while a bill is unpaid.</summary>
    [JsonIgnore]
    public DateTime? CashDate => DueDate == null ? Date : PaidDate;

    /// <summary>Whether this bill is still owed at the end of <paramref name="asOf"/>.</summary>
    public bool IsOwedOn(DateTime asOf) =>
        IsBill && Date.Date <= asOf.Date && (PaidDate == null || PaidDate.Value.Date > asOf.Date);

    /// <summary>Whether this bill is unpaid and past its due date on <paramref name="today"/>.</summary>
    public bool IsOverdueOn(DateTime today) =>
        !IsPaid && DueDate!.Value.Date < today.Date;

    /// <summary>The expanded withholding tax a Philippine company kept back from this payment, or null when it withheld none.</summary>
    [JsonPropertyName("birEwt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Philippines.BirExpenseWithholding? BirEwt { get; set; }
}
