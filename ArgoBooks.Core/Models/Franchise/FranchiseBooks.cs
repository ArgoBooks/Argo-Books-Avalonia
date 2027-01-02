namespace ArgoBooks.Core.Models.Franchise;

/// <summary>How a location sends its monthly report.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReportDelivery
{
    /// <summary>Uploaded through Argo, which emails head office a link and lists it for head office's app.</summary>
    ThroughArgo,

    /// <summary>Saved as a file the location emails, and added by hand at head office.</summary>
    File
}

/// <summary>How head office collects a location's fees.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FeeCollection
{
    PreAuthorizedDebit,
    Transfer
}

/// <summary>The terms of one location's franchise agreement that the monthly statement uses.</summary>
public sealed class FranchiseAgreement
{
    [JsonPropertyName("signed")]
    public DateTime Signed { get; set; }

    [JsonPropertyName("termEnds")]
    public DateTime TermEnds { get; set; }

    /// <summary>The location's own rate for a fee, keyed by the fee's key, where it differs from the system's.</summary>
    [JsonPropertyName("rates")]
    public Dictionary<string, decimal> Rates { get; set; } = [];

    [JsonPropertyName("collection")]
    public FeeCollection Collection { get; set; } = FeeCollection.PreAuthorizedDebit;

    /// <summary>The last four digits of the account the fees are debited from.</summary>
    [JsonPropertyName("accountEnding")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccountEnding { get; set; }

    /// <summary>The fee at this location's rate: its own where the agreement gives one, otherwise the system's.</summary>
    public FranchiseFee FeeFor(FranchiseFee standard) =>
        Rates.TryGetValue(standard.Key, out var rate)
            ? new FranchiseFee
            {
                Key = standard.Key, Name = standard.Name, Basis = standard.Basis, Rate = rate, AccountNumber = standard.AccountNumber,
                SalesTaxApplies = standard.SalesTaxApplies, Purpose = standard.Purpose
            }
            : standard;
}

/// <summary>One franchised location, as head office keeps it.</summary>
public sealed class FranchiseLocation
{
    /// <summary>The location's number in the system, such as 112.</summary>
    [JsonPropertyName("number")]
    public int Number { get; set; }

    /// <summary>The location's name within the system, usually its neighbourhood.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("city")]
    public string City { get; set; } = string.Empty;

    /// <summary>The province's two-letter code, which sets the sales tax on the fees.</summary>
    [JsonPropertyName("province")]
    public string Province { get; set; } = string.Empty;

    [JsonPropertyName("address")]
    public string Address { get; set; } = string.Empty;

    /// <summary>The franchisee's company, as named in the agreement.</summary>
    [JsonPropertyName("legalName")]
    public string LegalName { get; set; } = string.Empty;

    [JsonPropertyName("owner")]
    public string Owner { get; set; } = string.Empty;

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("phone")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Phone { get; set; }

    [JsonPropertyName("opened")]
    public DateTime Opened { get; set; }

    [JsonPropertyName("agreement")]
    public FranchiseAgreement Agreement { get; set; } = new();

    /// <summary>The customer head office invoices the location's fees to.</summary>
    [JsonPropertyName("customerId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomerId { get; set; }

    /// <summary>The key the location's reports are locked with, which only its template file and head office hold.</summary>
    [JsonPropertyName("reportKey")]
    public string ReportKey { get; set; } = string.Empty;

    [JsonPropertyName("templateVersion")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TemplateVersion { get; set; }

    [JsonPropertyName("templateHandedOut")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? TemplateHandedOut { get; set; }

    /// <summary>The location's number and name, such as "112 Kensington".</summary>
    public string Title => $"{Number} {Name}";
}

/// <summary>What head office did with a received report's fees.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReportPayment
{
    NotInvoiced,
    Invoiced,
    Paid,

    /// <summary>The pre-authorized debit came back unpaid from the location's bank.</summary>
    Returned
}

/// <summary>A location's monthly report as it arrived at head office, with what became of its fees.</summary>
public sealed class ReceivedReport
{
    [JsonPropertyName("report")]
    public MonthlyReport Report { get; set; } = new();

    [JsonPropertyName("receivedAt")]
    public DateTime ReceivedAt { get; set; }

    [JsonPropertyName("delivery")]
    public ReportDelivery Delivery { get; set; }

    [JsonPropertyName("invoiceId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InvoiceId { get; set; }

    [JsonPropertyName("payment")]
    public ReportPayment Payment { get; set; }

    /// <summary>When the fees were paid, or when the debit came back.</summary>
    [JsonPropertyName("paymentDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? PaymentDate { get; set; }

    /// <summary>The payments recorded on the month's invoices for the debit, taken away again if the debit comes back.</summary>
    [JsonPropertyName("paymentIds")]
    public List<string> PaymentIds { get; set; } = [];

    /// <summary>The invoices for what a corrected report added to a month already paid.</summary>
    [JsonPropertyName("adjustmentInvoiceIds")]
    public List<string> AdjustmentInvoiceIds { get; set; } = [];

    /// <summary>What the month's invoices billed for each fee, by the fee's key, so a correction bills only what it adds.</summary>
    [JsonPropertyName("billedFees")]
    public Dictionary<string, decimal> BilledFees { get; set; } = [];

    /// <summary>The month's invoice and any adjustment invoices, by id.</summary>
    public IEnumerable<string> InvoiceIds => InvoiceId == null ? AdjustmentInvoiceIds : AdjustmentInvoiceIds.Prepend(InvoiceId);

    /// <summary>The id Argo's server gave a report sent through Argo, so it is added only once.</summary>
    [JsonPropertyName("transferId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TransferId { get; set; }
}

/// <summary>A reminder head office sent a location whose report is late.</summary>
public sealed class ReportReminder
{
    [JsonPropertyName("location")]
    public int Location { get; set; }

    [JsonPropertyName("month")]
    public DateTime Month { get; set; }

    [JsonPropertyName("sentAt")]
    public DateTime SentAt { get; set; }
}

/// <summary>Head office's franchise records: the template, every location and the reports they sent.</summary>
public sealed class FranchiseBooks
{
    [JsonPropertyName("template")]
    public FranchiseTemplate Template { get; set; } = new();

    [JsonPropertyName("locations")]
    public List<FranchiseLocation> Locations { get; set; } = [];

    [JsonPropertyName("reports")]
    public List<ReceivedReport> Reports { get; set; } = [];

    [JsonPropertyName("reminders")]
    public List<ReportReminder> Reminders { get; set; } = [];

    /// <summary>The brand fund's yearly reports of what it spent, which head office sends to every location.</summary>
    [JsonPropertyName("brandFundReports")]
    public List<BrandFundReport> BrandFundReports { get; set; } = [];

    /// <summary>Earlier versions of the template that were handed out, so a report built under one is checked at its rates.</summary>
    [JsonPropertyName("earlierTemplates")]
    public List<FranchiseTemplate> EarlierTemplates { get; set; } = [];

    /// <summary>Reports sent through Argo that were looked at and added nothing, so they are not downloaded again.</summary>
    [JsonPropertyName("handledTransfers")]
    public List<string> HandledTransfers { get; set; } = [];

    /// <summary>Whether head office turned the franchise pages off in settings; the books stay, hidden.</summary>
    [JsonPropertyName("off")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Off { get; set; }

    /// <summary>The template as it was at the version, or the current one when that version isn't held.</summary>
    public FranchiseTemplate TemplateFor(int version) =>
        version == Template.Version ? Template : EarlierTemplates.FirstOrDefault(t => t.Version == version) ?? Template;

    public ReceivedReport? ReportFor(int location, DateTime month) =>
        Reports.FirstOrDefault(r => r.Report.Location == location && r.Report.Month.Year == month.Year && r.Report.Month.Month == month.Month);
}

/// <summary>One thing the brand fund paid for in a year.</summary>
public sealed class BrandFundSpending
{
    [JsonPropertyName("purpose")]
    public string Purpose { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}

/// <summary>A year of the brand fund: what the locations paid in, what it spent and on what, as the disclosure document promises every location.</summary>
public sealed class BrandFundReport
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    /// <summary>What the fund held at the start of the year.</summary>
    [JsonPropertyName("openingBalance")]
    public decimal OpeningBalance { get; set; }

    [JsonPropertyName("spending")]
    public List<BrandFundSpending> Spending { get; set; } = [];

    [JsonPropertyName("sentAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SentAt { get; set; }
}
