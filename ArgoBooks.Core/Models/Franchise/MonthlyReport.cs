namespace ArgoBooks.Core.Models.Franchise;

/// <summary>An account's amount for the month.</summary>
public sealed class AccountAmount
{
    [JsonPropertyName("account")]
    public string Account { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>For a sales account, whether it counts toward gross sales.</summary>
    [JsonPropertyName("counts")]
    public bool Counts { get; set; }

    [JsonPropertyName("leftOutBecause")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LeftOutBecause { get; set; }
}

/// <summary>One fee on the monthly statement, worked out at the location's rate.</summary>
public sealed class FeeLine
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("basis")]
    public FeeBasis Basis { get; set; }

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("account")]
    public string Account { get; set; } = string.Empty;

    [JsonPropertyName("salesTaxApplies")]
    public bool SalesTaxApplies { get; set; }
}

/// <summary>A location's figures for one month: gross sales, the fees owed on them, and the month's profit and loss by the template's accounts.</summary>
public sealed class MonthlyReport
{
    [JsonPropertyName("location")]
    public int Location { get; set; }

    [JsonPropertyName("locationName")]
    public string LocationName { get; set; } = string.Empty;

    [JsonPropertyName("legalName")]
    public string LegalName { get; set; } = string.Empty;

    [JsonPropertyName("province")]
    public string Province { get; set; } = string.Empty;

    /// <summary>The first day of the month the report covers.</summary>
    [JsonPropertyName("month")]
    public DateTime Month { get; set; }

    [JsonPropertyName("templateVersion")]
    public int TemplateVersion { get; set; }

    [JsonPropertyName("sales")]
    public List<AccountAmount> Sales { get; set; } = [];

    /// <summary>Refunds to customers in the month, before tax, as a positive amount.</summary>
    [JsonPropertyName("refunds")]
    public decimal Refunds { get; set; }

    [JsonPropertyName("grossSales")]
    public decimal GrossSales { get; set; }

    [JsonPropertyName("fees")]
    public List<FeeLine> Fees { get; set; } = [];

    /// <summary>The tax's short name for the location's province, such as GST or HST.</summary>
    [JsonPropertyName("salesTaxName")]
    public string SalesTaxName { get; set; } = string.Empty;

    [JsonPropertyName("salesTaxRate")]
    public decimal SalesTaxRate { get; set; }

    [JsonPropertyName("salesTax")]
    public decimal SalesTax { get; set; }

    /// <summary>Each tax on the fees with its own amount: one for GST or HST, two in Quebec.</summary>
    [JsonPropertyName("taxes")]
    public List<FeeTax> Taxes { get; set; } = [];

    [JsonPropertyName("profitAndLoss")]
    public List<AccountAmount> ProfitAndLoss { get; set; } = [];

    /// <summary>The day head office collects the fees.</summary>
    [JsonPropertyName("paymentDate")]
    public DateTime PaymentDate { get; set; }

    [JsonPropertyName("sentAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SentAt { get; set; }

    [JsonPropertyName("sentBy")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SentBy { get; set; }

    [JsonPropertyName("note")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Note { get; set; }

    /// <summary>How many times the location sent the month again after changing its books; 0 for the first report.</summary>
    [JsonPropertyName("correction")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Correction { get; set; }

    /// <summary>The template's id, so head office can tell a report from another system.</summary>
    [JsonPropertyName("templateId")]
    public string TemplateId { get; set; } = string.Empty;

    public decimal FeesBeforeTax => Fees.Sum(f => f.Amount);

    public decimal Total => FeesBeforeTax + SalesTax;

    public decimal Fee(string key) => Fees.Where(f => f.Key == key).Sum(f => f.Amount);

    public decimal SalesBeforeRefunds => Sales.Where(s => s.Counts).Sum(s => s.Amount);

    public decimal ProfitAndLossTotal(IEnumerable<string> accounts)
    {
        var wanted = accounts.ToHashSet();
        return ProfitAndLoss.Where(p => wanted.Contains(p.Account)).Sum(p => p.Amount);
    }
}

/// <summary>One sales tax on a month's fees.</summary>
public sealed class FeeTax
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}

/// <summary>What a location keeps about the system it belongs to: its template and agreement, and the reports it sent.</summary>
public sealed class FranchiseLink
{
    [JsonPropertyName("template")]
    public FranchiseTemplate Template { get; set; } = new();

    [JsonPropertyName("location")]
    public int Location { get; set; }

    [JsonPropertyName("locationName")]
    public string LocationName { get; set; } = string.Empty;

    /// <summary>The name on the location's sign, which its statement prints under the legal name.</summary>
    [JsonPropertyName("operatingAs")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingAs { get; set; }

    [JsonPropertyName("province")]
    public string Province { get; set; } = string.Empty;

    [JsonPropertyName("agreement")]
    public FranchiseAgreement Agreement { get; set; } = new();

    /// <summary>The key the location's reports are locked with, from its template file.</summary>
    [JsonPropertyName("reportKey")]
    public string ReportKey { get; set; } = string.Empty;

    [JsonPropertyName("startedFromTemplate")]
    public DateTime StartedFromTemplate { get; set; }

    [JsonPropertyName("sent")]
    public List<SentReport> Sent { get; set; } = [];

    /// <summary>Earlier template versions with the agreement that came with each, so a month sent under one is still read the way it was sent.</summary>
    [JsonPropertyName("earlier")]
    public List<FranchiseTerms> Earlier { get; set; } = [];

    /// <summary>The template and agreement of the version, or the current ones when that version isn't held.</summary>
    public FranchiseTerms TermsFor(int version) =>
        version == Template.Version || Earlier.FirstOrDefault(t => t.Template.Version == version) is not { } earlier
            ? new FranchiseTerms { Template = Template, Agreement = Agreement }
            : earlier;
}

/// <summary>One version of the template with the agreement that came with it.</summary>
public sealed class FranchiseTerms
{
    [JsonPropertyName("template")]
    public FranchiseTemplate Template { get; set; } = new();

    [JsonPropertyName("agreement")]
    public FranchiseAgreement Agreement { get; set; } = new();
}

/// <summary>A monthly report the location sent, and whether its fees are paid.</summary>
public sealed class SentReport
{
    [JsonPropertyName("month")]
    public DateTime Month { get; set; }

    [JsonPropertyName("sentAt")]
    public DateTime SentAt { get; set; }

    [JsonPropertyName("delivery")]
    public ReportDelivery Delivery { get; set; }

    [JsonPropertyName("total")]
    public decimal Total { get; set; }

    [JsonPropertyName("grossSales")]
    public decimal GrossSales { get; set; }

    /// <summary>The expense the payment was recorded as, once it is.</summary>
    [JsonPropertyName("expenseId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExpenseId { get; set; }

    /// <summary>The month's figures as they were sent, so a later change to its records shows the report needs correcting.</summary>
    [JsonPropertyName("fingerprint")]
    public string Fingerprint { get; set; } = string.Empty;

    /// <summary>Whether the location opened the month again to correct it, which lifts the lock until the corrected report goes.</summary>
    [JsonPropertyName("reopened")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Reopened { get; set; }

    [JsonPropertyName("correction")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Correction { get; set; }

    /// <summary>The template version the report was built under, which its fingerprint is checked against.</summary>
    [JsonPropertyName("templateVersion")]
    public int TemplateVersion { get; set; }
}

/// <summary>What one location's template file holds: head office's template, the location as head office keeps it, and when it was handed out.</summary>
public sealed class TemplateHandOut
{
    [JsonPropertyName("template")]
    public FranchiseTemplate Template { get; set; } = new();

    /// <summary>The location's number, company, address and agreement, and the key its reports are locked with.</summary>
    [JsonPropertyName("location")]
    public FranchiseLocation Location { get; set; } = new();

    [JsonPropertyName("handedOut")]
    public DateTime HandedOut { get; set; }
}
