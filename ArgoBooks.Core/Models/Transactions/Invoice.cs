using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using CommunityToolkit.Mvvm.ComponentModel;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.Models.Transactions;

/// <summary>
/// Represents an invoice.
/// </summary>
/// <remarks>
/// Inherits from <see cref="ObservableObject"/> so that fields written by
/// <see cref="Services.InvoiceTotalsService.Recalculate"/> during portal sync
/// (Status, AmountPaid, AmountRefunded, Balance, BalanceUSD) raise
/// PropertyChanged and refresh any bound UI immediately. The remaining
/// properties are static after creation and remain plain auto-properties.
/// </remarks>
public partial class Invoice : ObservableObject, IRecord
{
    /// <summary>
    /// Unique identifier (e.g., INV-2024-00001).
    /// </summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// Display invoice number (e.g., #INV-2024-001).
    /// </summary>
    [JsonPropertyName("invoiceNumber")]
    public string InvoiceNumber { get; set; } = string.Empty;

    /// <summary>Where the number sits in an Indian business's document series, or null for an invoice not numbered from one.</summary>
    [JsonPropertyName("series")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Invoices.SeriesNumber? Series { get; set; }

    /// <summary>
    /// Customer ID.
    /// </summary>
    [JsonPropertyName("customerId")]
    public string CustomerId { get; set; } = string.Empty;

    /// <summary>
    /// Date the invoice was issued.
    /// </summary>
    [JsonPropertyName("issueDate")]
    public DateTime IssueDate { get; set; }

    /// <summary>
    /// Payment due date.
    /// </summary>
    [JsonPropertyName("dueDate")]
    public DateTime DueDate { get; set; }

    /// <summary>The day the goods were delivered or the work was done, when it is not the issue date; the invoice prints it only then.</summary>
    [JsonPropertyName("supplyDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SupplyDate { get; set; }

    /// <summary>
    /// Line items on the invoice.
    /// </summary>
    [JsonPropertyName("lineItems")]
    public List<LineItem> LineItems { get; set; } = [];

    /// <summary>
    /// Subtotal before tax.
    /// </summary>
    [JsonPropertyName("subtotal")]
    public decimal Subtotal { get; set; }

    /// <summary>
    /// Tax rate as a percentage, or a flat amount when <see cref="TaxIsFixed"/> is set. 8 means 8%,
    /// not 0.08, which is how a product and a line item hold theirs.
    /// </summary>
    [JsonPropertyName("taxRate")]
    public decimal TaxRate { get; set; }

    /// <summary>
    /// Total tax amount.
    /// </summary>
    [JsonPropertyName("taxAmount")]
    public decimal TaxAmount { get; set; }

    /// <summary>The tax owed to each agency, worked out from the lines' tax codes.</summary>
    [JsonPropertyName("taxParts")]
    public List<RecordedTaxPart> TaxParts { get; set; } = [];

    /// <summary>True when the line prices already include the tax.</summary>
    [JsonPropertyName("pricesIncludeTax")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PricesIncludeTax { get; set; }

    /// <summary>Where the sale is taxed, or null when none was worked out.</summary>
    [JsonPropertyName("supplyPlace")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SupplyPlace? SupplyPlace { get; set; }

    /// <summary>An Indian company's document kind, place of supply, reverse charge and transport, or null for any other company.</summary>
    [JsonPropertyName("india")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Invoices.InvoiceIndia? India { get; set; }

    /// <summary>The IRPF a Spanish professional's customer withholds from the invoice, or null when none is withheld.</summary>
    [JsonPropertyName("spain")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Spain.InvoiceSpain? Spain { get; set; }

    /// <summary>The creditable tax a Philippine company's customer withholds from the invoice, fixed when it was saved, or null when none is withheld.</summary>
    [JsonPropertyName("birCwt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Philippines.BirSaleWithholding? BirCwt { get; set; }

    /// <summary>A Brazilian company's NFS-e facts: the service code, where ISS is due and what the customer withholds. Null for any other company.</summary>
    [JsonPropertyName("brazil")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Brazil.InvoiceBrazil? Brazil { get; set; }
    /// <summary>A Pakistani company's FBR facts: the sale type, whether the buyer is registered and where the goods go. Null for any other company.</summary>
    [JsonPropertyName("pakistan")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Pakistan.InvoicePakistan? Pakistan { get; set; }

    /// <summary>Where the invoice stands with its country's e-invoicing system, or null for an invoice that doesn't go through one.</summary>
    [JsonPropertyName("eInvoice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EInvoicing.Records.EInvoiceRecord? EInvoice { get; set; }

    /// <summary>The invoice's e-invoicing fields beyond what every invoice has, or null when none are set.</summary>
    [JsonPropertyName("eInvoiceDetails")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EInvoicing.Details.InvoiceEInvoiceDetails? EInvoiceDetails { get; set; }

    /// <summary>
    /// Security deposit amount.
    /// </summary>
    [JsonPropertyName("securityDeposit")]
    public decimal SecurityDeposit { get; set; }

    /// <summary>
    /// Custom fee label (e.g., "Setup Fee", "Rush Delivery").
    /// </summary>
    [JsonPropertyName("customFeeLabel")]
    public string CustomFeeLabel { get; set; } = string.Empty;

    /// <summary>
    /// Custom fee value (flat $ or %).
    /// </summary>
    [JsonPropertyName("customFeeAmount")]
    public decimal CustomFeeAmount { get; set; }

    /// <summary>
    /// Whether the custom fee is a percentage of subtotal.
    /// </summary>
    [JsonPropertyName("customFeeIsPercent")]
    public bool CustomFeeIsPercent { get; set; }

    /// <summary>
    /// Discount value (flat $ or %).
    /// </summary>
    [JsonPropertyName("discountAmount")]
    public decimal DiscountAmount { get; set; }

    /// <summary>
    /// Whether the discount is a percentage of subtotal.
    /// </summary>
    [JsonPropertyName("discountIsPercent")]
    public bool DiscountIsPercent { get; set; }

    /// <summary>
    /// Flat shipping amount added to the taxable base.
    /// </summary>
    [JsonPropertyName("shippingAmount")]
    public decimal ShippingAmount { get; set; }

    /// <summary>
    /// Whether the tax value is a flat amount rather than a percentage of the taxable base.
    /// </summary>
    [JsonPropertyName("taxIsFixed")]
    public bool TaxIsFixed { get; set; }

    /// <summary>Id of the template this invoice was created with, so it can be re-rendered (e.g. the
    /// read-only viewer) with the layout the customer received. Empty for older invoices, which fall
    /// back to the default template.</summary>
    [JsonPropertyName("templateId")]
    public string TemplateId { get; set; } = string.Empty;

    // Per-invoice overrides, where null inherits the template, so an invoice's appearance is frozen at creation and later template edits leave it alone.

    /// <summary>Override: pass the card processing fee to the customer on online payments.</summary>
    [JsonPropertyName("passProcessingFee")]
    public bool? PassProcessingFee { get; set; }

    /// <summary>Override: show the company address block.</summary>
    [JsonPropertyName("showCompanyAddress")]
    public bool? ShowCompanyAddress { get; set; }

    /// <summary>Override: show the company phone number.</summary>
    [JsonPropertyName("showCompanyPhone")]
    public bool? ShowCompanyPhone { get; set; }

    /// <summary>Override: show the prominent "due date" badge.</summary>
    [JsonPropertyName("showDueDateProminent")]
    public bool? ShowDueDateProminent { get; set; }

    /// <summary>The logo this went out with, set when the company logo is replaced after it was
    /// sent. Null means it follows whatever the template carries.</summary>
    [JsonPropertyName("logoId")]
    public string? LogoId { get; set; }

    /// <summary>
    /// Total amount due.
    /// </summary>
    [JsonPropertyName("total")]
    public decimal Total { get; set; }

    /// <summary>
    /// Gross amount paid by the customer (sum of positive Payment rows for this invoice).
    /// Refunds do NOT reduce this, see <see cref="AmountRefunded"/> and <see cref="NetPaid"/>.
    /// </summary>
    [ObservableProperty]
    [property: JsonPropertyName("amountPaid")]
    [NotifyPropertyChangedFor(nameof(NetPaid))]
    private decimal _amountPaid;

    /// <summary>
    /// Amount returned to the customer via refunds (absolute value, always &gt;= 0).
    /// Sum of |Amount| over Payment rows where IsRefund is true for this invoice.
    /// </summary>
    [ObservableProperty]
    [property: JsonPropertyName("amountRefunded")]
    [NotifyPropertyChangedFor(nameof(NetPaid))]
    private decimal _amountRefunded;

    /// <summary>
    /// What credit notes for returned goods took off what the customer owed (absolute value, always &gt;= 0).
    /// Sum of |Amount| over Payment rows where IsCreditNote is true for this invoice.
    /// </summary>
    [ObservableProperty]
    [property: JsonPropertyName("amountCredited")]
    private decimal _amountCredited;

    /// <summary>
    /// What was written off as bad debt (absolute value, always &gt;= 0).
    /// Sum of |Amount| over Payment rows where IsBadDebt is true for this invoice.
    /// </summary>
    [ObservableProperty]
    [property: JsonPropertyName("amountWrittenOff")]
    private decimal _amountWrittenOff;

    /// <summary>
    /// Remaining balance the customer still owes. Computed as Math.Max(0, Total - AmountPaid - AmountCredited - AmountWrittenOff).
    /// Refunds do NOT raise the balance, once a customer paid, they don't owe again just
    /// because we returned money to them.
    /// </summary>
    [ObservableProperty]
    [property: JsonPropertyName("balance")]
    [NotifyPropertyChangedFor(nameof(EffectiveBalanceUSD))]
    private decimal _balance;

    /// <summary>
    /// Net amount kept after refunds. Used for revenue/profit aggregations.
    /// </summary>
    [JsonIgnore]
    public decimal NetPaid => AmountPaid - AmountRefunded;

    /// <summary>
    /// Invoice status.
    /// </summary>
    [ObservableProperty]
    [property: JsonPropertyName("status")]
    [NotifyPropertyChangedFor(nameof(IsOverdue))]
    private InvoiceStatus _status = InvoiceStatus.Draft;

    /// <summary>
    /// The lifecycle status (Draft, Sent, ...) the invoice had when a payment moved it to a payment
    /// status, so it can go back there if every payment is removed. Null while no payment has.
    /// </summary>
    [JsonPropertyName("statusBeforePayment")]
    public InvoiceStatus? StatusBeforePayment { get; set; }

    /// <summary>
    /// Additional notes.
    /// </summary>
    [JsonPropertyName("notes")]
    public string Notes { get; set; } = string.Empty;

    /// <summary>
    /// Recurring invoice ID if generated from recurring.
    /// </summary>
    [JsonPropertyName("recurringInvoiceId")]
    public string? RecurringInvoiceId { get; set; }

    /// <summary>
    /// ID of the accountant who created or manages this invoice.
    /// </summary>
    [JsonPropertyName("accountantId")]
    public string? AccountantId { get; set; }

    /// <summary>
    /// Invoice history (actions taken).
    /// </summary>
    [JsonPropertyName("history")]
    public List<InvoiceHistoryEntry> History { get; set; } = [];

    /// <summary>Where the customer views and pays the invoice on the payment portal, kept from its last publish so a WhatsApp message can carry it.</summary>
    [JsonPropertyName("portalUrl")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PortalUrl { get; set; }

    /// <summary>
    /// When the record was created.
    /// </summary>
    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>The phone's id for the op that added this record, so the op is never booked twice and the phone can find it in the books.</summary>
    [JsonPropertyName("phoneUid")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PhoneUid { get; set; }

    /// <summary>
    /// When the record was last updated.
    /// </summary>
    [JsonPropertyName("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Whether the invoice is past due with something still owed (docs/Calculations.md §6). A draft
    /// was never sent, so nothing is owed on it yet; one paid in full and then refunded owes nothing.
    /// Always worked out: a stored Overdue status, from an old file, means nothing here.
    /// </summary>
    [JsonIgnore]
    public bool IsOverdue => Status is not (InvoiceStatus.Draft or InvoiceStatus.Paid
                                 or InvoiceStatus.Cancelled or InvoiceStatus.Refunded or InvoiceStatus.WrittenOff) &&
                             !IsPaidInFull &&
                             Balance > 0 &&
                             DateTime.Today > DueDate.Date;

    /// <summary>
    /// Whether the customer has paid the whole invoice (docs/Calculations.md §6). Refunds don't undo
    /// it: a refund is subtracted from revenue on its own date (§8), so the revenue it refunds has
    /// to stay counted.
    ///
    /// Compared as the invoice reads, to the cent. Totals are stored at full precision and only the
    /// displayed figure is rounded (§2, Rule 3), so a percentage tax, discount or fee routinely
    /// leaves a total like 37.6629 against an invoice that reads $37.66. The customer pays what it
    /// reads, and comparing the stored figures would keep it owing a third of a cent. A payment
    /// that is a displayed cent short has not paid it. A currency shown without cents, such as
    /// the yen, is compared without them.
    /// </summary>
    [JsonIgnore]
    public bool IsPaidInFull
    {
        get
        {
            if (Total <= 0) return false;
            var places = CurrencyInfo.GetByCode(OriginalCurrency).DecimalPlaces;
            // Tax the customer withholds (Spanish IRPF, Brazilian ISS, Philippine creditable tax) is paid to the authority for the business, so it counts toward the invoice.
            var withheld = (Spain?.Withheld ?? 0m) + (Brazil is { IssWithheld: true } brazil ? brazil.IssAmount : 0m) + (BirCwt?.Tax ?? 0m);
            return Math.Round(AmountPaid + AmountCredited + withheld, places, MidpointRounding.AwayFromZero)
                   >= Math.Round(Total, places, MidpointRounding.AwayFromZero);
        }
    }

    #region Currency Support

    /// <summary>
    /// The ISO currency code in which this invoice was originally created (e.g., "USD", "EUR", "CAD").
    /// Defaults to "USD" for backward compatibility with existing data.
    /// </summary>
    [JsonPropertyName("originalCurrency")]
    public string OriginalCurrency { get; set; } = "USD";

    /// <summary>
    /// The total amount converted to USD at the time of creation.
    /// </summary>
    [JsonPropertyName("totalUSD")]
    public decimal TotalUSD { get; set; }

    /// <summary>
    /// The balance converted to USD.
    /// </summary>
    [ObservableProperty]
    [property: JsonPropertyName("balanceUSD")]
    [NotifyPropertyChangedFor(nameof(EffectiveBalanceUSD))]
    private decimal _balanceUSD;

    /// <summary>
    /// Whether this invoice's original currency is USD (including legacy data which defaults to USD).
    /// </summary>
    [JsonIgnore]
    public bool IsUSD => UsdConversion.IsUsd(OriginalCurrency);

    /// <summary>
    /// Whether this invoice was saved offline and is awaiting USD conversion.
    /// When true, all its USD amount properties (EffectiveTotalUSD, EffectiveBalanceUSD) return 0 to prevent wrong cross-currency aggregation.
    /// </summary>
    [JsonPropertyName("isPendingConversion")]
    public bool IsPendingConversion { get; set; }

    /// <summary>
    /// Gets the effective total in USD. For USD invoices (including legacy data), returns Total directly.
    /// For non-USD invoices, returns the converted TotalUSD value.
    /// Returns 0 for pending-conversion invoices.
    /// </summary>
    [JsonIgnore]
    public decimal EffectiveTotalUSD => IsPendingConversion ? 0 : (IsUSD ? Total : TotalUSD);

    /// <summary>
    /// Gets the effective balance in USD. For USD invoices (including legacy data), returns Balance directly.
    /// For non-USD invoices, returns the converted BalanceUSD value.
    /// Returns 0 for pending-conversion invoices.
    /// </summary>
    [JsonIgnore]
    public decimal EffectiveBalanceUSD => IsPendingConversion ? 0 : (IsUSD ? Balance : BalanceUSD);

    #endregion

    #region Bank Matching

    /// <summary>
    /// Whether this invoice has been matched to a line on an imported bank statement.
    /// Defaults to false for backward compatibility with existing files.
    /// </summary>
    [JsonPropertyName("bankMatched")]
    public bool BankMatched { get; set; }

    /// <summary>
    /// When this invoice was matched to a bank statement line, if matched.
    /// </summary>
    [JsonPropertyName("bankMatchedDate")]
    public DateTime? BankMatchedDate { get; set; }

    /// <summary>
    /// Id of the matched bank statement line, if matched.
    /// </summary>
    [JsonPropertyName("bankMatchedLineId")]
    public string? BankMatchedLineId { get; set; }

    #endregion
}
